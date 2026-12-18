#!/usr/bin/env python3
"""Offline staging planner for legacy Expert question/answer exports; never writes the database."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import tempfile
import unicodedata

MAX_BYTES = 64 * 1024 * 1024
MAX_ROWS = 100_000
MAX_LINE = 128 * 1024

class InvalidExport(ValueError):
    pass

def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise InvalidExport("duplicate JSON property")
        result[key] = value
    return result

def clean(value, max_units):
    if not isinstance(value, str) or not value.strip():
        raise InvalidExport("missing or invalid text")
    if len(value.encode("utf-16-le")) // 2 > max_units or "\x00" in value:
        raise InvalidExport("text exceeds storage limits or contains NUL")
    normalized = unicodedata.normalize("NFC", value.strip())
    if not normalized or len(normalized.encode("utf-16-le")) // 2 > max_units:
        raise InvalidExport("invalid normalized text")
    return normalized

def prepare(path, dataset):
    if not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9_-]{0,63}", dataset):
        raise InvalidExport("dataset identifier invalid")
    if not path.is_file() or path.stat().st_size > MAX_BYTES:
        raise InvalidExport("export absent or too large")
    seen_ids, potential_keys, rows = set(), set(), []
    report = {"schemaVersion": 1, "dataset": dataset, "inputRows": 0, "pendingHuman": 0,
              "pendingVerification": 0, "potentialDuplicates": 0, "verifiedRows": 0,
              "databaseMutated": False}
    digest = hashlib.sha256()
    total_bytes = 0
    with path.open("rb") as source:
        while raw := source.readline(MAX_LINE + 1):
            report["inputRows"] += 1
            total_bytes += len(raw)
            if len(raw) > MAX_LINE or total_bytes > MAX_BYTES or report["inputRows"] > MAX_ROWS:
                raise InvalidExport("export limits exceeded")
            digest.update(raw)
            try:
                legacy = json.loads(raw.decode("utf-8"), object_pairs_hook=unique_object)
                if not isinstance(legacy, dict) or set(legacy) != {"legacyId", "question", "answer"}:
                    raise InvalidExport("strict export schema expected; no claimed verification accepted")
                legacy_id = clean(legacy["legacyId"], 256)
                if legacy_id in seen_ids:
                    raise InvalidExport("duplicate legacy identity")
                seen_ids.add(legacy_id)
                question = clean(legacy["question"], 2000)
                answer = None if legacy["answer"] is None else clean(legacy["answer"], 8000)
                # Casefold is only a conservative review flag; NOT the domain's canonical hash.
                key = question.casefold()
                duplicate = key in potential_keys
                potential_keys.add(key)
                report["potentialDuplicates"] += int(duplicate)
                state = "pending_human" if answer is None else "pending_verification"
                report["pendingHuman" if answer is None else "pendingVerification"] += 1
                rows.append({"dataset":dataset,"legacyId":legacy_id,"question":question,"candidate":answer,
                             "state":state,"verifiedAt":None,"potentialDuplicate":duplicate})
            except (ValueError, UnicodeError, RecursionError):
                # Never leak source text, identifiers or raw exception messages.
                raise InvalidExport(f"invalid row {report['inputRows']}; no staging file written") from None
    if not rows:
        raise InvalidExport("empty export")
    report["inputSha256"] = digest.hexdigest()
    return rows, report

def write_staging(path, rows):
    if path.is_symlink():
        raise InvalidExport("staging output must not be a symlink")
    path = path.resolve()
    # Do not let sensitive historical exports accidentally become Git files.
    if any((parent / ".git").exists() for parent in path.parents):
        raise InvalidExport("staging output must be outside any Git working tree")
    if not path.parent.is_dir():
        raise InvalidExport("create a protected staging directory first")
    if path.exists() or path.is_symlink():
        raise InvalidExport("staging output must not already exist")
    # Write a complete protected temporary file, then publish without overwriting.
    fd, temp = tempfile.mkstemp(prefix=".expert-staging-", dir=path.parent)
    try:
        with os.fdopen(fd, "w", encoding="utf-8", newline="\n") as out:
            for row in rows:
                out.write(json.dumps(row, ensure_ascii=False, separators=(",",":")) + "\n")
            out.flush()
            os.fsync(out.fileno())
        os.link(temp, path)
    finally:
        os.unlink(temp)

def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, required=True, help="Local UTF-8 NDJSON export")
    parser.add_argument("--dataset", required=True, help="Non-sensitive dataset alias")
    parser.add_argument("--staging-output", type=Path, help="Optional protected NDJSON outside any Git tree")
    args = parser.parse_args(argv)
    try:
        rows, report = prepare(args.input, args.dataset)
        if args.staging_output:
            write_staging(args.staging_output, rows)
        report["stagingFileWritten"] = args.staging_output is not None
        print(json.dumps(report, ensure_ascii=False, indent=2))
        return 0
    except InvalidExport as ex:
        print(str(ex), file=sys.stderr)
        return 2
    except OSError:
        print("local I/O failed; check file permissions and filesystem support", file=sys.stderr)
        return 2

if __name__ == "__main__":
    sys.exit(main())

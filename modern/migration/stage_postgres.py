"""Rehearse a synthetic legacy batch in an isolated local PostgreSQL test database."""
import argparse
import json
import os
from pathlib import Path
import sys

import psycopg
from prepare_legacy import InvalidExport, prepare


def connect():
    # Ignore ambient service, hostaddr and multi-host routing.
    if os.getenv("PGSERVICE") or os.getenv("PGHOSTADDR") or os.getenv("PGHOST", "127.0.0.1") != "127.0.0.1":
        raise InvalidExport("local test database required")
    port = int(os.getenv("PGPORT", "5432"))
    if not 1 <= port <= 65535:
        raise InvalidExport("invalid port")
    return psycopg.connect(host="127.0.0.1", hostaddr="127.0.0.1", port=port,
                           dbname="expert_test", user="expert_test", connect_timeout=5,
                           options="-c search_path=pg_catalog -c lock_timeout=5000")


def records(rows):
    for line, row in enumerate(rows, 1):
        yield (row["dataset"], row["legacyId"], line, row["question"], row["candidate"],
               row["state"], row["potentialDuplicate"])


def stage(path, dataset, apply=False):
    if not dataset.startswith("synthetic-"):
        raise InvalidExport("synthetic batch required")
    rows, report = prepare(path, dataset)
    identity = (report["inputSha256"], len(rows), 1)
    with connect() as db, db.transaction(force_rollback=not apply):
        # Serialize first-time DDL and concurrent retries across importer processes.
        db.execute("SELECT pg_advisory_xact_lock(58031042)")
        db.execute(Path(__file__).with_name("staging_v1.sql").read_text(encoding="utf-8"))
        db.execute("LOCK TABLE expert_staging.batch, expert_staging.item IN SHARE ROW EXCLUSIVE MODE")
        existing = db.execute("""SELECT input_sha256, row_count, schema_version
                                 FROM expert_staging.batch WHERE dataset = %s""", (dataset,)).fetchone()
        if existing is None:
            db.execute("""INSERT INTO expert_staging.batch(dataset,input_sha256,row_count,schema_version)
                          VALUES (%s,%s,%s,%s)""", (dataset, *identity))
            with db.cursor() as cursor, cursor.copy("""
                    COPY expert_staging.item
                    (dataset,legacy_id,line_no,question,candidate,state,potential_duplicate)
                    FROM STDIN""") as stream:
                for record in records(rows):
                    stream.write_row(record)
        elif existing != identity:
            raise InvalidExport("batch identity conflict")

        with db.cursor(name="reconcile") as cursor:
            cursor.execute("""SELECT dataset,legacy_id,line_no,question,candidate,state,potential_duplicate
                              FROM expert_staging.item WHERE dataset = %s ORDER BY line_no""", (dataset,))
            for expected, stored in zip(records(rows), cursor, strict=True):
                if expected != stored:
                    raise InvalidExport("staging mismatch")
    report.update(databaseMutated=apply and existing is None, replay=existing is not None,
                  reconciledRows=len(rows), mode="apply" if apply else "rollback")
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--dataset", required=True)
    parser.add_argument("--apply", action="store_true")
    args = parser.parse_args()
    try:
        print(json.dumps(stage(args.input, args.dataset, args.apply)))
    except (OSError, ValueError, psycopg.Error):
        print("Staging failed. Check source, batch identity and test database.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())

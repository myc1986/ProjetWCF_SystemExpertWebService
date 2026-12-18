"""Local-only benchmark for the verified-source selector. Never calls a paid external endpoint."""
import argparse
import ipaddress
import json
import math
import statistics
import time
from decimal import Decimal
from pathlib import Path
from urllib.parse import urlparse
from urllib.request import build_opener, HTTPRedirectHandler, ProxyHandler, Request

ROOT = Path(__file__).resolve().parents[1]
# Use the exact prompt in the C# adapter, not an independently maintained prompt.
PROMPT = (ROOT / "src/Expert.Server/HistoryModelClient.cs").read_text(encoding="utf-8").split(
    'internal const string Instruction = "', 1
)[1].split('";', 1)[0]

class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None

def local_endpoint(url):
    parsed = urlparse(url)
    try:
        address = ipaddress.ip_address(parsed.hostname or "")
    except ValueError as exc:
        raise ValueError("Use literal loopback IP, not a DNS host") from exc
    if (not address.is_loopback or parsed.scheme not in {"http", "https"} or
        parsed.username or parsed.password or parsed.query or parsed.fragment or
        not parsed.path.endswith("/chat/completions")):
        raise ValueError("Only a local loopback chat-completions endpoint is allowed")
    return url

def p95(values):
    return sorted(values)[math.ceil(len(values) * .95) - 1] if values else None

def run(endpoint, model, cases, max_tokens=64, compatibility=False):
    endpoint = local_endpoint(endpoint)
    opener = build_opener(NoRedirect(), ProxyHandler({}))
    correct = accepted = correct_accepted = negatives = abstained_negatives = failures = 0
    latency, input_tokens, output_tokens = [], [], []
    for case in cases:
        query = {"Question":case["question"],"SourceId":case["sourceId"],"SourceQuestion":case["sourceQuestion"]}
        expected = case["expected"]
        if expected is not None and expected != case["sourceId"]:
            raise ValueError("Invalid expected source")
        negatives += int(expected is None)
        body = {"model":model,"messages":[{"role":"system","content":PROMPT},
            {"role":"user","content":json.dumps(query,ensure_ascii=False)}],"stream":False,
            "max_tokens" if compatibility else "max_completion_tokens":max_tokens}
        start = time.monotonic()
        try:
            request = Request(endpoint, json.dumps(body).encode(), {"Content-Type":"application/json"})
            with opener.open(request,timeout=10) as response:
                raw = response.read(65537)
            if len(raw) > 65536: raise ValueError("Oversized response")
            result = json.loads(raw)
            choices = result["choices"]
            if len(choices) != 1: raise ValueError("Expected one choice")
            selected = json.loads(choices[0]["message"]["content"])
            if set(selected) != {"sourceId"}: raise ValueError("Invalid selector result")
            choice = selected["sourceId"]
            if choice is not None and choice != case["sourceId"]: raise ValueError("Unknown source")
            correct += int(choice == expected)
            accepted += int(choice is not None)
            correct_accepted += int(choice is not None and choice == expected)
            abstained_negatives += int(expected is None and choice is None)
            usage = result.get("usage", {})
            inp, out = usage.get("prompt_tokens"),usage.get("completion_tokens")
            if isinstance(inp,int) and inp>0 and isinstance(out,int) and out>0:
                input_tokens.append(inp);output_tokens.append(out)
        except (ValueError, KeyError, TypeError, OSError, IndexError):
            failures += 1
        finally:
            latency.append(round((time.monotonic()-start)*1000,2))
    n = len(cases)
    return {
        "model": model, "cases": n, "failures": failures,
        "accuracy": correct/n, "precision": correct_accepted/accepted if accepted else None,
        "abstentionRecall": abstained_negatives/negatives if negatives else None,
        "falseAcceptanceCount": accepted-correct_accepted,
        "p95LatencyMs": p95(latency),
        "medianInputTokens": statistics.median(input_tokens) if len(input_tokens)==n else None,
        "medianOutputTokens": statistics.median(output_tokens) if len(output_tokens)==n else None,
        "totalInputTokens": sum(input_tokens) if len(input_tokens)==n else None,
        "totalOutputTokens": sum(output_tokens) if len(output_tokens)==n else None,
        "qualified": False,
        "note": "Pilot metrics only. Human-approved representative dataset, review and price verification required before qualification."
    }

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--endpoint", required=True)
    parser.add_argument("--model", required=True)
    parser.add_argument("--dataset", type=Path, default=Path(__file__).with_name("synthetic-cases.json"))
    parser.add_argument("--output", type=Path)
    parser.add_argument("--max-tokens",type=int,default=64,choices=range(32,257))
    parser.add_argument("--compatibility",action="store_true")
    parser.add_argument("--input-eur-per-million", type=Decimal)
    parser.add_argument("--output-eur-per-million", type=Decimal)
    args = parser.parse_args()
    cases = json.loads(args.dataset.read_text(encoding="utf-8"))
    if not isinstance(cases,list) or not cases: raise ValueError("Nonempty test dataset required")
    report = run(args.endpoint,args.model,cases,args.max_tokens,args.compatibility)
    if args.input_eur_per_million is not None and args.output_eur_per_million is not None:
        if args.input_eur_per_million < 0 or args.output_eur_per_million < 0: raise ValueError("Negative cost")
        if report["totalInputTokens"] is not None:
            cost=(args.input_eur_per_million*report["totalInputTokens"]+args.output_eur_per_million*report["totalOutputTokens"])/Decimal(1_000_000)
            report["estimatedTokenCostEur"]=str(cost)
    encoded=json.dumps(report,indent=2,ensure_ascii=False)+"\n"
    if args.output: args.output.write_text(encoded,encoding="utf-8")
    print(encoded,end="")

if __name__ == "__main__":
    main()

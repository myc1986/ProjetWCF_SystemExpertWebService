"""Exercise the local demonstration with synthetic data and fail-closed history."""
import json
import os
import subprocess
import time
from pathlib import Path
from urllib.request import Request, urlopen
from urllib.error import HTTPError, URLError

root = Path(__file__).resolve().parents[2]
base = "http://127.0.0.1:5080"
env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development")

def call(path, payload=None):
    data = None if payload is None else json.dumps(payload).encode()
    req = Request(base + path, data=data, headers={"Content-Type": "application/json"})
    try:
        with urlopen(req, timeout=4) as response:
            raw = response.read()
            return response.status, json.loads(raw) if raw else None
    except HTTPError as exc:
        return exc.code, None

with subprocess.Popen(
    ["dotnet", "run", "--project", "modern/src/Expert.Server", "--configuration", "Release", "--no-build"],
    cwd=root, env=env
) as process:
    try:
        for i in range(60):
            if process.poll() is not None:
                raise RuntimeError("Server exited")
            try:
                if call("/health/live")[0] == 200:
                    break
            except (URLError, TimeoutError):
                time.sleep(1)
        else:
            raise RuntimeError("Server not ready")
        path = "/api/v1/questions"
        ask = "/api/v1/ask"
        status, q = call(ask, {"text": "Question de test"})
        assert status == 200 and q["answer"] is None and q["outcome"] == "pending_human"
        assert call(ask, {"text": "QUESTION DE TEST"})[1]["questionId"] == q["questionId"]
        assert call(ask, {"text": " "})[0] == 400
        item = path + "/" + q["questionId"]
        assert call(item)[0] == 200
        assert call(item + "/answer", {"text": "oui"})[0] == 204
        assert call(item + "/answer", {"text": "non"})[0] == 409
        assert call(item)[1]["answer"] is None
        pending = call(ask, {"text": "question de test"})[1]
        assert pending["outcome"] == "pending_verification" and pending["answer"] is None
        review = call(item + "/review")[1]
        assert review["candidate"] == "oui"
        assert call(item + "/review", {"revision": "00000000-0000-0000-0000-000000000001", "approve": True})[0] == 409
        assert call(item + "/review", {"revision": review["revision"], "approve": True})[0] == 204
        original = call("/api/v1/human-fallback/" + q["humanRequestId"])[1]
        assert original["outcome"] == "resolved_human" and original["answer"] == "oui"
        answer = call(ask, {"text": "QUESTION DE TEST"})[1]
        assert answer["outcome"] == "pending_human" and answer["answer"] is None and answer["humanRequestId"]
        assert answer["questionId"] == q["questionId"]
        fallback = "/api/v1/human-fallback/" + answer["humanRequestId"]
        assert call(fallback)[1]["answer"] is None
        task = next(t for t in call("/api/v1/human-fallback")[1] if t["requestId"] == answer["humanRequestId"])
        assert task["verifiedAnswer"] == "oui"
        assert call(fallback + "/resolve", {"revision": task["verifiedRevision"]})[0] == 204
        resolved = call(fallback)[1]
        assert resolved["outcome"] == "resolved_human" and resolved["answer"] == "oui" and resolved["verifiedAt"]
        assert call(ask, {"text": "question sans rapport"})[1]["answer"] is None
        assert call(path + "?offset=-1")[0] == 400
        print("Verified history HTTP smoke passed")
    finally:
        if process.poll() is None:
            process.terminate()
            try: process.wait(timeout=10)
            except subprocess.TimeoutExpired: process.kill()

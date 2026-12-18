"""Exercise the running local demonstration with synthetic data."""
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
        status, q = call(path, {"text": "Question de test"})
        assert status == 201 and q["answer"] is None
        assert call(path, {"text": "QUESTION DE TEST"})[0] == 409
        assert call(path, {"text": " "})[0] == 400
        item = path + "/" + q["id"]
        assert call(item)[0] == 200
        assert call(item + "/answer", {"text": "oui"})[0] == 204
        assert call(item + "/answer", {"text": "non"})[0] == 409
        assert call(item)[1]["answer"] == "oui"
        assert call(path + "?offset=-1")[0] == 400
        print("HTTP smoke passed")
    finally:
        if process.poll() is None:
            process.terminate()
            try: process.wait(timeout=10)
            except subprocess.TimeoutExpired: process.kill()

import json
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from threading import Thread
from evaluate import run, local_endpoint

class Stub(BaseHTTPRequestHandler):
    def do_POST(self):
        body=json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        data=json.loads(body["messages"][1]["content"])
        reply=json.dumps({"choices":[{"message":{"content":json.dumps({"sourceId":data["SourceId"]})}}],
            "usage":{"prompt_tokens":50,"completion_tokens":12}}).encode()
        self.send_response(200)
        self.send_header("Content-Type","application/json")
        self.send_header("Content-Length",str(len(reply)))
        self.end_headers();self.wfile.write(reply)

class BenchmarkTests(unittest.TestCase):
    def test_refuses_remote(self):
        with self.assertRaises(ValueError): local_endpoint("https://example.com/v1/chat/completions")
    def test_false_acceptance_and_tokens(self):
        fake=ThreadingHTTPServer(("127.0.0.1",0),Stub)
        thread=Thread(target=fake.serve_forever,daemon=True);thread.start()
        source="00000000-0000-0000-0000-000000000001"
        try:
            report=run(f"http://127.0.0.1:{fake.server_port}/v1/chat/completions","fake",[
                {"question":"known","sourceQuestion":"known","sourceId":source,"expected":source},
                {"question":"unrelated","sourceQuestion":"known","sourceId":source,"expected":None}])
            self.assertEqual(report["precision"],.5)
            self.assertEqual(report["abstentionRecall"],0)
            self.assertEqual(report["falseAcceptanceCount"],1)
            self.assertEqual(report["medianInputTokens"],50)
            self.assertEqual(report["medianOutputTokens"],12)
            self.assertFalse(report["qualified"])
        finally:
            fake.shutdown();fake.server_close();thread.join()

if __name__=="__main__": unittest.main()

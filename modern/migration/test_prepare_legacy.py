from pathlib import Path
import json
import tempfile
import unittest
from prepare_legacy import prepare, write_staging, InvalidExport

class LegacyTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.source = self.root / "source.ndjson"
    def tearDown(self):
        self.temp.cleanup()
    def write(self, records):
        self.source.write_text("".join(json.dumps(r, ensure_ascii=False)+"\n" for r in records), encoding="utf-8")
    def test_candidates_never_verified(self):
        self.write([{"legacyId":"q1","question":" Café ","answer":"ancienne réponse"},
                    {"legacyId":"q2","question":"CAFE\u0301","answer":None}])
        rows, report = prepare(self.source, "synthetic")
        self.assertEqual(report["inputRows"],2)
        self.assertEqual(report["verifiedRows"],0)
        self.assertFalse(report["databaseMutated"])
        self.assertEqual(report["potentialDuplicates"],1)
        self.assertEqual([r["state"] for r in rows],["pending_verification","pending_human"])
        self.assertTrue(all(r["verifiedAt"] is None for r in rows))
        self.assertNotIn("ancienne réponse",json.dumps(report))
    def test_reject_verification_fields_and_duplicate_ids(self):
        first = {"legacyId":"q1","question":"Q","answer":"A"}
        for records in [[dict(first,verified=True)],[first,first],[dict(first,question="")],[dict(first,answer="x"*8001)]]:
            self.write(records)
            with self.assertRaises(InvalidExport):
                prepare(self.source,"synthetic")
    def test_duplicate_json_and_invalid_utf8(self):
        for raw in [b'{"legacyId":"x","legacyId":"y","question":"Q","answer":null}\n', b'\xff\n']:
            self.source.write_bytes(raw)
            with self.assertRaises(InvalidExport):
                prepare(self.source,"synthetic")
    def test_write_once_no_git(self):
        self.write([{"legacyId":"q1","question":"Q","answer":"A"}])
        rows,_ = prepare(self.source,"synthetic")
        target = self.root/"staging.ndjson"
        write_staging(target,rows)
        self.assertEqual(json.loads(target.read_text())["state"],"pending_verification")
        with self.assertRaises(InvalidExport):
            write_staging(target,rows)
        repo = self.root/"checkout"
        repo.mkdir()
        (repo/".git").mkdir()
        with self.assertRaises(InvalidExport):
            write_staging(repo/"data.ndjson",rows)
    def test_reject_unsafe_dataset_and_empty(self):
        self.source.write_text("",encoding="utf-8")
        for dataset in ["../bad","synthetic"]:
            with self.assertRaises(InvalidExport):
                prepare(self.source,dataset)

if __name__ == "__main__":
    unittest.main()

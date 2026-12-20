"""Portable relational fixture. A native MySQL rehearsal remains necessary."""
from pathlib import Path
import sqlite3
import tempfile
import unittest

from prepare_legacy import InvalidExport, prepare


class ExportTests(unittest.TestCase):
    def setUp(self):
        self.db = sqlite3.connect(":memory:")
        self.addCleanup(self.db.close)
        self.db.create_function("concat", -1, lambda *args: "".join(map(str, args)))
        self.db.executescript("""
            ATTACH DATABASE ':memory:' AS bdd_service_web;
            CREATE TABLE bdd_service_web.questions(question_id INTEGER PRIMARY KEY, question_contenu TEXT);
            CREATE TABLE bdd_service_web.reponses(reponse_id INTEGER PRIMARY KEY, reponse_contenu TEXT, question_fid INTEGER);
            INSERT INTO questions VALUES (1,'Question'),(2,'Sans réponse');
            INSERT INTO reponses VALUES (10,'A',1),(11,'B',1);
        """)

    def export(self):
        sql = Path(__file__).with_name("export_mysql.sql").read_text(encoding="utf-8")
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "export.ndjson"
            path.write_text("".join(row[0]+"\n" for row in self.db.execute(sql)), encoding="utf-8")
            return prepare(path, "synthetic-mapping")

    def test_multiple_and_missing_answers(self):
        rows, report = self.export()
        self.assertEqual({r["legacyId"]: r["candidate"] for r in rows},
                         {"q:1:r:10": "A", "q:1:r:11": "B", "q:2:r:none": None})
        self.assertEqual(report["pendingHuman"], 1)
        self.assertEqual(report["pendingVerification"], 2)

    def test_orphan_rejects_batch(self):
        self.db.execute("INSERT INTO reponses VALUES (12,'C',3)")
        with self.assertRaises(InvalidExport):
            self.export()

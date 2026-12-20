import concurrent.futures
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import uuid

ENABLED = os.getenv("EXPERT_STAGING_TEST") == "1"
if ENABLED:
    import stage_postgres as pg


@unittest.skipUnless(ENABLED, "requires dedicated local PostgreSQL expert_test")
class StagingTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name) / "data.ndjson"
        self.dataset = "synthetic-" + uuid.uuid4().hex
        self.rows = [{"legacyId": "A", "question": "Café", "answer": "privé\n中文\t\\N"},
                     {"legacyId": "B", "question": "CAFE\u0301", "answer": None}]
        self.path.write_text("".join(json.dumps(r)+"\n" for r in self.rows), encoding="utf-8")
        with pg.connect() as db:
            db.execute(Path(pg.__file__).with_name("staging_v1.sql").read_text(encoding="utf-8"))
        self.addCleanup(self.cleanup_batch)

    def cleanup_batch(self):
        with pg.connect() as db:
            db.execute("DELETE FROM expert_staging.item WHERE dataset=%s", (self.dataset,))
            db.execute("DELETE FROM expert_staging.batch WHERE dataset=%s", (self.dataset,))

    def ids(self):
        with pg.connect() as db:
            return db.execute("""SELECT b.dataset,i.staging_id FROM expert_staging.batch b
                                 LEFT JOIN expert_staging.item i USING(dataset)
                                 WHERE b.dataset=%s ORDER BY i.line_no""", (self.dataset,)).fetchall()

    def test_rollback_default(self):
        report = pg.stage(self.path, self.dataset)
        self.assertEqual(report["reconciledRows"], 2)
        self.assertFalse(report["databaseMutated"])
        self.assertEqual(self.ids(), [])

    def test_concurrent_replay_and_conflict(self):
        with concurrent.futures.ThreadPoolExecutor(2) as pool:
            reports = list(pool.map(lambda _: pg.stage(self.path, self.dataset, True), range(2)))
        self.assertEqual(sum(r["databaseMutated"] for r in reports), 1)
        ids = self.ids()
        self.assertEqual(len(set(ids)), 2)
        report = pg.stage(self.path, self.dataset, True)
        self.assertTrue(report["replay"])
        self.assertEqual(report["potentialDuplicates"], 1)
        self.assertEqual(report["verifiedRows"], 0)
        self.assertNotIn("privé", str(report))
        self.path.write_text(json.dumps(self.rows[0]), encoding="utf-8")
        with self.assertRaises(pg.InvalidExport):
            pg.stage(self.path, self.dataset, True)
        self.assertEqual(self.ids(), ids)

    def test_partial_copy_rolls_back(self):
        def broken(rows):
            yield first
            yield first
        first = next(pg.records(pg.prepare(self.path, self.dataset)[0]))
        with patch.object(pg, "records", broken), self.assertRaises(pg.psycopg.errors.UniqueViolation):
            pg.stage(self.path, self.dataset, True)
        self.assertEqual(self.ids(), [])

    def test_detect_changed_content_and_missing_line(self):
        pg.stage(self.path, self.dataset, True)
        for sql in ["UPDATE expert_staging.item SET question='changed'", "DELETE FROM expert_staging.item"]:
            with pg.connect() as db:
                db.execute(sql + " WHERE dataset=%s AND line_no=2", (self.dataset,))
            with self.assertRaises(ValueError):
                pg.stage(self.path, self.dataset, True)

    def test_refuse_nonlocal_or_real_batch(self):
        with self.assertRaises(pg.InvalidExport):
            pg.stage(self.path, "real")
        with patch.dict(os.environ, PGHOST="example.invalid"), self.assertRaises(pg.InvalidExport):
            pg.stage(self.path, self.dataset)

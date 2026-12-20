"""Native PostgreSQL reconciliation rehearsal on an isolated temporary schema."""
import os
from pathlib import Path
import unittest

ENABLED = os.getenv("EXPERT_STAGING_TEST") == "1"
if ENABLED:
    import stage_postgres as pg


@unittest.skipUnless(ENABLED, "requires dedicated local PostgreSQL expert_test")
class ReconciliationTests(unittest.TestCase):
    def test_counts_and_no_mutation(self):
        # Temporary table shadows nothing: rewrite only the fixed table name
        # in the checked-in diagnostic, never user input.
        sql = Path(__file__).with_name("reconciliation.sql").read_text(encoding="utf-8")
        with pg.connect() as db:
            db.execute("CREATE TEMP TABLE reconciliation_fixture (dataset text, legacy_id text, question text, candidate text) ON COMMIT PRESERVE ROWS")
            rows = [
                ("a", "1", "Q", "A"), ("b", "1", "Q", "A"),
                ("a", "2", "R", None), ("b", "2", "R", "B"),
                ("a", "3", "S", None), ("b", "4", "S", None),
                ("a", "5", "T", "C"), ("a", "6", "T", "D"),
            ]
            with db.cursor() as cur:
                cur.executemany("INSERT INTO reconciliation_fixture VALUES (%s,%s,%s,%s)", rows)
            db.commit()
            with db.cursor() as cur:
                cur.execute(sql.replace("expert_staging.item", "pg_temp.reconciliation_fixture"))
                results = []
                while True:
                    if cur.description is not None:
                        results.append(cur.fetchone())
                    if not cur.nextset():
                        break
            self.assertEqual(results, [(2, 1), (3, 1)])
            self.assertEqual(db.execute("SELECT * FROM reconciliation_fixture ORDER BY dataset, legacy_id").fetchall(), sorted(rows))

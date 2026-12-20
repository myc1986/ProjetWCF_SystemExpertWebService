-- Diagnostic read-only: counts only, no source text or identifiers.
-- Same legacy ID across datasets is a review signal, not proof of identity.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT count(*) AS repeated_legacy_ids,
       count(*) FILTER (WHERE variants > 1) AS conflicting_legacy_ids
FROM (
    SELECT legacy_id, count(DISTINCT (question, candidate)) AS variants
    FROM expert_staging.item
    GROUP BY legacy_id
    HAVING count(DISTINCT dataset) > 1
) AS repeated;
SELECT count(*) AS questions_across_batches,
       count(*) FILTER (WHERE variants > 1) AS questions_with_distinct_candidates
FROM (
    SELECT question, count(DISTINCT ROW(candidate)) AS variants
    FROM expert_staging.item
    GROUP BY question
    HAVING count(DISTINCT dataset) > 1
) AS repeated;
COMMIT;

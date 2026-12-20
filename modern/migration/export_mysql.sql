-- Run on an authorized, consistent read-only snapshot with mysql -B -N --raw.
-- Preserve every association. An orphan forces rejection by prepare_legacy.
SELECT ndjson FROM (
SELECT q.question_id AS qid, r.reponse_id AS rid, JSON_OBJECT(
    'legacyId', CONCAT('q:', q.question_id, ':r:', COALESCE(CAST(r.reponse_id AS CHAR), 'none')),
    'question', q.question_contenu,
    'answer', r.reponse_contenu
) AS ndjson
FROM bdd_service_web.questions AS q
LEFT JOIN bdd_service_web.reponses AS r ON r.question_fid = q.question_id
UNION ALL
SELECT NULL, r.reponse_id, JSON_OBJECT('error', 'orphan')
FROM bdd_service_web.reponses AS r
LEFT JOIN bdd_service_web.questions AS q ON q.question_id = r.question_fid
WHERE q.question_id IS NULL
) AS associations
ORDER BY qid, rid;

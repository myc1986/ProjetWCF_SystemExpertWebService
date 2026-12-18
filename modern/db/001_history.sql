-- New isolated demonstration database; never import legacy answers as verified by default.
CREATE TABLE IF NOT EXISTS expert_question (
    id uuid PRIMARY KEY,
    key_hash bytea NOT NULL UNIQUE CHECK (octet_length(key_hash) = 32),
    question_text text NOT NULL CHECK (char_length(question_text) BETWEEN 1 AND 2000),
    candidate text NULL CHECK (candidate IS NULL OR char_length(candidate) BETWEEN 1 AND 8000),
    revision uuid NULL,
    verified_at timestamptz NULL,
    CONSTRAINT question_review_state CHECK (
        (candidate IS NULL AND revision IS NULL AND verified_at IS NULL)
        OR (candidate IS NOT NULL AND revision IS NOT NULL)
    )
);

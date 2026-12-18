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

CREATE TABLE IF NOT EXISTS expert_ai_budget (
    month_start date PRIMARY KEY,
    reserved_eur numeric(20,6) NOT NULL CHECK (reserved_eur >= 0)
);
CREATE TABLE IF NOT EXISTS expert_human_fallback (
    id uuid PRIMARY KEY,
    question_id uuid NOT NULL REFERENCES expert_question(id),
    reason text NOT NULL CHECK (char_length(reason) BETWEEN 1 AND 100),
    created_at timestamptz NOT NULL,
    resolved_at timestamptz NULL,
    verified_revision uuid NULL,
    CHECK ((resolved_at IS NULL) = (verified_revision IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS expert_human_fallback_pending_question
    ON expert_human_fallback(question_id) WHERE resolved_at IS NULL;

-- Apply idempotently to existing demonstration databases before running the new server.
CREATE TABLE IF NOT EXISTS expert_human_reassessment (
    id uuid PRIMARY KEY,
    source_id uuid NOT NULL REFERENCES expert_question(id),
    source_revision uuid NOT NULL,
    question_text text NOT NULL CHECK (char_length(question_text) BETWEEN 1 AND 2000),
    created_at timestamptz NOT NULL DEFAULT now(),
    candidate text NULL CHECK (candidate IS NULL OR char_length(candidate) BETWEEN 1 AND 8000),
    revision uuid NULL,
    verified_at timestamptz NULL,
    CHECK ((candidate IS NULL AND revision IS NULL AND verified_at IS NULL) OR (candidate IS NOT NULL AND revision IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS expert_human_reassessment_pending
    ON expert_human_reassessment(source_id,source_revision) WHERE verified_at IS NULL;

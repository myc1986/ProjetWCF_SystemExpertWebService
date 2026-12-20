CREATE SCHEMA IF NOT EXISTS expert_staging;
REVOKE ALL ON SCHEMA expert_staging FROM PUBLIC;

CREATE TABLE IF NOT EXISTS expert_staging.batch (
    dataset text PRIMARY KEY,
    input_sha256 text NOT NULL CHECK (input_sha256 ~ '^[0-9a-f]{64}$'),
    row_count integer NOT NULL CHECK (row_count BETWEEN 1 AND 100000),
    imported_at timestamptz NOT NULL DEFAULT current_timestamp,
    schema_version integer NOT NULL DEFAULT 1 CHECK (schema_version = 1)
);

CREATE TABLE IF NOT EXISTS expert_staging.item (
    dataset text NOT NULL REFERENCES expert_staging.batch,
    legacy_id varchar(256) NOT NULL,
    staging_id uuid NOT NULL UNIQUE DEFAULT gen_random_uuid(),
    line_no integer NOT NULL CHECK (line_no > 0),
    question varchar(2000) NOT NULL,
    candidate varchar(8000),
    state text NOT NULL,
    potential_duplicate boolean NOT NULL,
    PRIMARY KEY (dataset, legacy_id),
    UNIQUE (dataset, line_no),
    CHECK ((candidate IS NULL AND state = 'pending_human')
        OR (candidate IS NOT NULL AND state = 'pending_verification'))
);

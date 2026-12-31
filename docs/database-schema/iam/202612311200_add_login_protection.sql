ALTER TABLE iam.users
    ADD COLUMN last_locked_at timestamptz,
    ADD COLUMN lockout_notice_at timestamptz;

CREATE TABLE iam.login_failures (
    kind text NOT NULL CHECK (kind IN ('EMAIL','IP')),
    key_hash bytea NOT NULL CHECK (octet_length(key_hash) = 32),
    failure_times timestamptz[] NOT NULL DEFAULT '{}',
    blocked_until timestamptz,
    updated_at timestamptz NOT NULL,
    PRIMARY KEY (kind, key_hash)
);

CREATE INDEX ix_login_failures_updated_at ON iam.login_failures (updated_at);

CREATE TABLE iam.security_alerts (
    id uuid PRIMARY KEY,
    type text NOT NULL,
    detail text NOT NULL,
    occurred_at timestamptz NOT NULL,
    sent_at timestamptz
);

CREATE INDEX ix_security_alerts_type_sent_at ON iam.security_alerts (type, sent_at);

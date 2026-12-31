CREATE TABLE iam.login_challenges (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES iam.users,
    hash bytea NOT NULL UNIQUE CHECK (octet_length(hash) = 32),
    method text NOT NULL CHECK (method IN ('EMAIL','APP','APP_SETUP')),
    protected_code text,
    code_expires_at timestamptz,
    email_verified_at timestamptz,
    protected_secret text,
    failed_attempts integer NOT NULL CHECK (failed_attempts BETWEEN 0 AND 5),
    created_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL,
    finished_at timestamptz
);

CREATE INDEX ix_login_challenges_user_id ON iam.login_challenges (user_id);
CREATE INDEX ix_login_challenges_expires_at ON iam.login_challenges (expires_at);

CREATE TABLE iam.authenticator_apps (
    user_id uuid PRIMARY KEY REFERENCES iam.users,
    protected_secret text NOT NULL,
    last_used_step bigint,
    created_at timestamptz NOT NULL
);

CREATE TABLE iam.recovery_codes (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES iam.users,
    hash bytea NOT NULL CHECK (octet_length(hash) = 32),
    used_at timestamptz,
    UNIQUE (user_id, hash)
);

CREATE TABLE iam.trusted_devices (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES iam.users,
    hash bytea NOT NULL UNIQUE CHECK (octet_length(hash) = 32),
    created_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL
);

CREATE INDEX ix_trusted_devices_user_id ON iam.trusted_devices (user_id);

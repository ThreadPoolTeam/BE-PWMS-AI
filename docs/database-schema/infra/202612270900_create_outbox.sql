CREATE SCHEMA infra;

CREATE TABLE infra.outbox (
    event_id uuid NOT NULL,
    destination text NOT NULL CHECK (destination IN ('MONGO','INBOX','SIGNALR','EXPORT','MAIL')),
    event_type text NOT NULL,
    state text NOT NULL CHECK (state IN ('PENDING','LEASED','SENT','DEAD')),
    payload jsonb NOT NULL,
    attempts integer NOT NULL CHECK (attempts >= 0),
    next_attempt_at timestamptz NOT NULL,
    lease_until timestamptz,
    created_at timestamptz NOT NULL,
    PRIMARY KEY (event_id, destination)
);

CREATE INDEX ix_outbox_state_next_attempt_at ON infra.outbox (state, next_attempt_at);

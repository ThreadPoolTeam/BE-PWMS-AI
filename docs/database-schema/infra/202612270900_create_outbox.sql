CREATE SCHEMA infra;

CREATE TABLE infra.outbox (
    event_id uuid NOT NULL,
    destination text NOT NULL CHECK (destination IN ('MONGO','INBOX','SIGNALR','EXPORT','MAIL')),
    event_type text NOT NULL,
    state text NOT NULL CHECK (state IN ('PENDING','LEASED','SENT','DEAD','SKIPPED')),
    payload jsonb NOT NULL,
    attempts integer NOT NULL CHECK (attempts >= 0),
    next_attempt_at timestamptz NOT NULL,
    lease_until timestamptz,
    created_at timestamptz NOT NULL,
    PRIMARY KEY (event_id, destination)
);

CREATE INDEX ix_outbox_state_next_attempt_at ON infra.outbox (state, next_attempt_at);

CREATE INDEX ix_outbox_mail_reset_ip_time ON infra.outbox ((payload->>'ip'), created_at DESC)
    WHERE destination = 'MAIL' AND event_type = 'PASSWORD_RESET_REQUESTED';

CREATE INDEX ix_outbox_mail_reset_email_time ON infra.outbox ((payload->>'emailKey'), created_at DESC)
    WHERE destination = 'MAIL' AND event_type = 'PASSWORD_RESET_REQUESTED';

CREATE INDEX ix_outbox_mail_verification_user_time ON infra.outbox ((payload->>'userId'), created_at DESC)
    WHERE destination = 'MAIL' AND event_type = 'EMAIL_VERIFICATION_REQUESTED';

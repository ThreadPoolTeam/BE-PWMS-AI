CREATE SCHEMA audit;

CREATE TABLE audit.audit_events (
    id uuid PRIMARY KEY,
    occurred_at timestamptz NOT NULL,
    actor_id uuid,
    actor_name varchar(150),
    action text NOT NULL,
    target_type text NOT NULL,
    target_id uuid,
    succeeded boolean NOT NULL,
    before_json jsonb,
    after_json jsonb,
    ip varchar(45),
    reason varchar(500),
    trace_id varchar(128) NOT NULL
);

CREATE INDEX ix_audit_events_time ON audit.audit_events (occurred_at DESC, id DESC);
CREATE INDEX ix_audit_events_actor ON audit.audit_events (actor_id, occurred_at DESC);
CREATE INDEX ix_audit_events_target ON audit.audit_events (target_type, target_id, occurred_at DESC);

CREATE FUNCTION audit.prevent_event_changes() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'audit events are append-only';
END;
$$;

CREATE TRIGGER audit_events_append_only
    BEFORE UPDATE OR DELETE OR TRUNCATE ON audit.audit_events
    FOR EACH STATEMENT EXECUTE FUNCTION audit.prevent_event_changes();

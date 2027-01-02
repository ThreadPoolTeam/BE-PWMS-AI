ALTER TABLE iam.trusted_devices
    ADD COLUMN user_agent text;

ALTER TABLE iam.authenticator_apps
    ADD COLUMN failed_check_times timestamptz[] NOT NULL DEFAULT '{}';

CREATE SCHEMA iam;

CREATE TABLE iam.users (
    id uuid PRIMARY KEY,
    user_name varchar(64) NOT NULL,
    normalized_user_name varchar(128) NOT NULL UNIQUE,
    email varchar(254) NOT NULL,
    normalized_email varchar(512) NOT NULL UNIQUE,
    password_hash text NOT NULL,
    email_confirmed boolean NOT NULL DEFAULT false,
    activated_at timestamptz,
    temporary_password_expires_at timestamptz,
    phone_number varchar(32),
    access_failed_count integer NOT NULL DEFAULT 0,
    lockout_end timestamptz,
    failed_login_times timestamptz[] NOT NULL DEFAULT '{}',
    employee_code varchar(32) NOT NULL,
    normalized_employee_code varchar(64) NOT NULL UNIQUE,
    full_name varchar(150) NOT NULL,
    department varchar(100) NOT NULL,
    avatar_key text,
    must_change_password boolean NOT NULL,
    is_active boolean NOT NULL,
    deactivation_reason varchar(500),
    version integer NOT NULL CHECK (version > 0),
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL
);

CREATE TABLE iam.roles (
    id uuid PRIMARY KEY DEFAULT uuidv7(),
    code varchar(64) NOT NULL UNIQUE,
    name varchar(100) NOT NULL,
    normalized_name varchar(200) NOT NULL UNIQUE,
    description varchar(500),
    is_system boolean NOT NULL,
    is_active boolean NOT NULL,
    version integer NOT NULL CHECK (version > 0)
);

CREATE TABLE iam.user_roles (
    user_id uuid NOT NULL REFERENCES iam.users,
    role_id uuid NOT NULL REFERENCES iam.roles,
    PRIMARY KEY (user_id, role_id)
);

CREATE INDEX ix_user_roles_role_id ON iam.user_roles (role_id);

CREATE TABLE iam.permissions (
    id uuid PRIMARY KEY DEFAULT uuidv7(),
    code varchar(64) NOT NULL UNIQUE,
    "group" varchar(100) NOT NULL,
    name varchar(150) NOT NULL
);

CREATE TABLE iam.role_permissions (
    role_id uuid NOT NULL REFERENCES iam.roles,
    permission_id uuid NOT NULL REFERENCES iam.permissions,
    PRIMARY KEY (role_id, permission_id)
);

CREATE TABLE iam.user_sessions (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES iam.users,
    created_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL,
    email_verified_at timestamptz,
    revoked_at timestamptz,
    revocation_reason text,
    ip varchar(45),
    user_agent varchar(512),
    failed_password_change_times timestamptz[] NOT NULL DEFAULT '{}'
);

CREATE INDEX ix_user_sessions_user_id ON iam.user_sessions (user_id);

CREATE TABLE iam.refresh_tokens (
    id uuid PRIMARY KEY,
    session_id uuid NOT NULL REFERENCES iam.user_sessions,
    hash bytea NOT NULL UNIQUE CHECK (octet_length(hash) = 32),
    expires_at timestamptz NOT NULL,
    used_at timestamptz,
    replaced_by_id uuid REFERENCES iam.refresh_tokens
);

CREATE INDEX ix_refresh_tokens_session_id ON iam.refresh_tokens (session_id);

CREATE TABLE iam.password_history (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES iam.users,
    password_hash text NOT NULL,
    created_at timestamptz NOT NULL
);

CREATE INDEX ix_password_history_user_created ON iam.password_history (user_id, created_at DESC, id DESC);

CREATE TABLE iam.password_reset_tokens (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES iam.users,
    hash bytea NOT NULL UNIQUE CHECK (octet_length(hash) = 32),
    expires_at timestamptz NOT NULL,
    invalidated_at timestamptz
);

CREATE INDEX ix_password_reset_tokens_user_id ON iam.password_reset_tokens (user_id);

CREATE TABLE iam.settings (
    id uuid PRIMARY KEY DEFAULT uuidv7(),
    key text NOT NULL,
    version integer NOT NULL CHECK (version > 0),
    value_json jsonb NOT NULL,
    reason varchar(500) NOT NULL,
    changed_by uuid REFERENCES iam.users,
    changed_at timestamptz NOT NULL,
    UNIQUE (key, version)
);

INSERT INTO iam.roles (code, name, normalized_name, is_system, is_active, version) VALUES
    ('SYSTEM_ADMIN', 'Quản trị viên hệ thống', 'QUẢN TRỊ VIÊN HỆ THỐNG', true, true, 1),
    ('OPERATIONS_STAFF', 'Nhân viên khai thác', 'NHÂN VIÊN KHAI THÁC', true, true, 1),
    ('WAREHOUSE_STAFF', 'Nhân viên kho', 'NHÂN VIÊN KHO', true, true, 1),
    ('AUTHORIZED_MANAGER', 'Quản lý được ủy quyền', 'QUẢN LÝ ĐƯỢC ỦY QUYỀN', true, true, 1);

INSERT INTO iam.permissions (code, "group", name) VALUES
    ('USER_MANAGE', 'Quản trị', 'Quản lý tài khoản'),
    ('ROLE_MANAGE', 'Quản trị', 'Quản lý vai trò và quyền'),
    ('CONFIG_MANAGE', 'Quản trị', 'Quản lý cấu hình bảo mật'),
    ('AUDIT_VIEW', 'Quản trị', 'Tra cứu nhật ký');

INSERT INTO iam.role_permissions (role_id, permission_id)
    SELECT r.id, p.id FROM iam.roles r CROSS JOIN iam.permissions p WHERE r.code = 'SYSTEM_ADMIN';

INSERT INTO iam.settings (key, version, value_json, reason, changed_at)
    VALUES ('security', 1,
        '{"passwordMinLength":10,"passwordHistoryCount":3,"failedLoginLimit":5,"failedLoginWindowMinutes":15,"lockoutMinutes":15,"sessionIdleMinutes":30,"sessionMaxHours":12}',
        'Cấu hình mặc định', now());


CREATE TABLE iam.email_otps (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES iam.users,
    delivery_id uuid NOT NULL UNIQUE DEFAULT uuidv7(),
    purpose text NOT NULL CHECK (purpose IN ('VERIFY_EMAIL','RESET_PASSWORD')),
    protected_code text NOT NULL,
    created_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL,
    failed_attempts integer NOT NULL CHECK (failed_attempts BETWEEN 0 AND 5),
    invalidated_at timestamptz
);

CREATE INDEX ix_email_otps_user_purpose_created ON iam.email_otps (user_id, purpose, created_at DESC);

CREATE TABLE iam.user_imports (
    id uuid PRIMARY KEY,
    created_by uuid NOT NULL REFERENCES iam.users,
    total integer NOT NULL CHECK (total BETWEEN 1 AND 500),
    created_at timestamptz NOT NULL
);

CREATE TABLE iam.account_invitations (
    user_id uuid PRIMARY KEY REFERENCES iam.users,
    import_id uuid REFERENCES iam.user_imports,
    delivery_id uuid NOT NULL UNIQUE,
    replaces_email boolean NOT NULL DEFAULT false,
    status text NOT NULL CHECK (status IN ('PENDING','SENT','FAILED')),
    attempts integer NOT NULL CHECK (attempts >= 0),
    queued_at timestamptz NOT NULL,
    sent_at timestamptz,
    expires_at timestamptz
);

CREATE INDEX ix_account_invitations_import_id ON iam.account_invitations (import_id);

CREATE FUNCTION iam.prevent_setting_changes() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'security settings are append-only';
END;
$$;

CREATE TRIGGER settings_append_only
    BEFORE UPDATE OR DELETE OR TRUNCATE ON iam.settings
    FOR EACH STATEMENT EXECUTE FUNCTION iam.prevent_setting_changes();

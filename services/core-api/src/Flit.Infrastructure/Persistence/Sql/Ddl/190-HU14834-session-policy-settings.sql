-- =============================================================================
-- HU #14834 (Epica #14492, ADR-0097 Propuesto, decision C) - minutos de inactividad y de aviso de la sesion.
-- Migracion: 20261202130000_HU14834_SessionPolicySettings. Idempotente.
-- Configuracion GLOBAL de FLIT (fila unica id = 1): sin tenant_id/RLS, igual que admin.notification_test_settings.
-- Sin fila rigen los valores por defecto del codigo (60 y 55 min); no se siembra para no pisar un cambio al reaplicar.
-- =============================================================================

CREATE TABLE IF NOT EXISTS security.session_policy_settings (
    id smallint NOT NULL DEFAULT 1,
    CONSTRAINT pk_session_policy_settings PRIMARY KEY (id),
    CONSTRAINT ck_session_policy_settings_singleton CHECK (id = 1),
    idle_timeout_minutes integer NOT NULL,
    warn_after_minutes integer NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by uuid NULL,
    CONSTRAINT ck_session_policy_settings_positive CHECK (idle_timeout_minutes > 0 AND warn_after_minutes > 0),
    CONSTRAINT ck_session_policy_settings_warn_lt_idle CHECK (warn_after_minutes < idle_timeout_minutes)
);

COMMENT ON TABLE security.session_policy_settings IS
    'HU #14834 - minutos de inactividad (cierre) y de aviso de la sesion; configuracion global de FLIT, fila unica.';

-- =============================================================================
-- HU #14825 (Epica #14492, ADR-0097 Propuesto, decisiones A1 y B1) - corte de sesion por permiso y por inactividad.
-- Migracion: 20261202120000_HU14825_SchemaSesion. Idempotente.
--
--   1. identity.users.session_valid_after (timestamptz NULL): marca de corte; un token con iat anterior deja de servir.
--      Nula en usuarios existentes: sus tokens vigentes siguen sirviendo.
--   2. security.session_activity: ultima actividad real por sesion (sid), con upsert por sid (latido ~1/min).
--      Sin tenant_id/RLS: es por usuario (el usuario es global, igual que security.password_reset_tokens) y se consulta
--      al validar el token, antes de fijar tenant. Sin soft delete ni triggers de row_version/auditoria: es efimera,
--      se actualiza ~1/min por sesion activa y se poda fisicamente.
--   3. Poda: DELETE FROM security.session_activity WHERE last_activity_at < now() - interval '1 day'
--      (la inactividad se corta a los 60 min; la fila vencida ya no aporta). Usa ix_session_activity_last_activity_at.
-- =============================================================================

ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS session_valid_after timestamptz NULL;

COMMENT ON COLUMN identity.users.session_valid_after IS
    'HU #14825 - marca de corte de sesion: un token emitido antes de este instante deja de servir. Nula = sin corte.';

CREATE TABLE IF NOT EXISTS security.session_activity (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_session_activity PRIMARY KEY (id),
    sid varchar(128) NOT NULL,
    user_id uuid NOT NULL,
    last_activity_at timestamptz NOT NULL,
    CONSTRAINT uq_session_activity_sid UNIQUE (sid),
    CONSTRAINT fk_session_activity_users FOREIGN KEY (user_id)
        REFERENCES identity.users(id) ON DELETE CASCADE ON UPDATE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_session_activity_user_id ON security.session_activity (user_id);
CREATE INDEX IF NOT EXISTS ix_session_activity_last_activity_at ON security.session_activity (last_activity_at);

COMMENT ON TABLE security.session_activity IS
    'HU #14825 - ultima actividad real por sesion (sid). Efimera: se poda por last_activity_at.';

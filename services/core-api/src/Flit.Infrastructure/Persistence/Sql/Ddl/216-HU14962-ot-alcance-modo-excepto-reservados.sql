-- =============================================================================
-- HU #14962 (A1) — Épica #14724 / Feature #14961 — modo de alcance 'excepto_reservados' para usuarios de un OT.
-- Migración: 20261211130000_HU14962_OtAlcanceExceptoReservados. ADR-0099 (Propuesto).
--
--   1) admin.ot_user_client_scopes.mode pasa a varchar(24) y el CHECK acepta todos | especificos | excepto_reservados
--      (ensanchar varchar es cambio de metadato: sin reescritura de tabla).
--   2) Índice parcial para el cálculo de clientes reservados (A2).
--   3) admin.ot_invitation_client_scopes: cabecera del alcance de una invitación; SOLO se escribe con 'excepto_reservados'
--      ('especificos' sigue en ot_invitation_client_scope_clients y 'todos' sigue siendo ausencia de filas).
--   4) Backfill idempotente: cada usuario del OT sin fila queda con 'todos' EXPLÍCITO.
--
-- AUSENCIA DE FILA SIGUE SIGNIFICANDO 'todos' (compatibilidad y rollback seguro); el backfill solo hace explícito el estado.
-- RIESGO DE DESPLIEGUE: el código previo que lea una fila 'excepto_reservados' la trataría como «sin restricción». Por eso
-- esta HU no expone el modo en ninguna API (lo hace A4, tras migrar los consumidores en A2/A3) y el lector actual falla
-- CERRADO ante cualquier modo desconocido. No revertir el backend con filas del modo nuevo sin devolver antes a esos usuarios a 'todos'.
-- Sin PII (solo identificadores). Sin RLS ni trigger de auditoría en la cabecera (igual que DDL 197/198). Idempotente.
-- =============================================================================

-- 1) Ensanchar y ampliar el CHECK.
ALTER TABLE admin.ot_user_client_scopes ALTER COLUMN mode TYPE varchar(24);
ALTER TABLE admin.ot_user_client_scopes DROP CONSTRAINT IF EXISTS ck_ot_user_client_scopes_mode;
ALTER TABLE admin.ot_user_client_scopes ADD CONSTRAINT ck_ot_user_client_scopes_mode
    CHECK (mode IN ('todos', 'especificos', 'excepto_reservados'));

COMMENT ON COLUMN admin.ot_user_client_scopes.mode IS
    'todos | especificos (lista en ot_user_client_scope_clients) | excepto_reservados (todo el OT menos los clientes que otro usuario activo tiene en especificos).';

-- 2) Índice parcial: reservados = scopes 'especificos' del organismo.
CREATE INDEX IF NOT EXISTS ix_ot_user_client_scopes_office_especificos
    ON admin.ot_user_client_scopes (transit_office_id) INCLUDE (user_id) WHERE mode = 'especificos';

-- 3) Cabecera de invitación.
CREATE TABLE IF NOT EXISTS admin.ot_invitation_client_scopes (
    invitation_id uuid        NOT NULL,
    mode          varchar(24) NOT NULL,
    created_at    timestamptz NOT NULL DEFAULT now(),
    created_by    uuid        NULL,

    CONSTRAINT pk_ot_invitation_client_scopes PRIMARY KEY (invitation_id),
    CONSTRAINT fk_ot_invitation_client_scopes_invitations FOREIGN KEY (invitation_id)
        REFERENCES security.user_invitations (id) ON DELETE CASCADE ON UPDATE RESTRICT,
    CONSTRAINT ck_ot_invitation_client_scopes_mode CHECK (mode = 'excepto_reservados')
);

COMMENT ON TABLE admin.ot_invitation_client_scopes IS
    'Modo de alcance de una invitación a un OT cuando es excepto_reservados (especificos vive en ot_invitation_client_scope_clients; todos = ausencia). Sin PII. Sin RLS (igual que DDL 197/198).';

-- Sin trigger trg_audit_log: esa función lee NEW.id y esta tabla (PK invitation_id) no tiene columna id (ver DDL 197).
DROP TRIGGER IF EXISTS tr_ot_invitation_client_scopes_audit ON admin.ot_invitation_client_scopes;

-- 4) Backfill idempotente: usuarios del OT (cuenta propia o con rol asignado en el tenant del OT) sin fila -> 'todos'.
--    transit_office_profiles y user_role_assignments tienen RLS decorativa (la app conecta como owner); se fuerza
--    row_security = off solo para la transacción de la migración.
SET LOCAL row_security = off;

INSERT INTO admin.ot_user_client_scopes (tenant_id, user_id, transit_office_id, mode)
SELECT DISTINCT p.tenant_id, u.id, p.transit_office_id, 'todos'
FROM admin.transit_office_profiles p
JOIN identity.users u
  ON u.deleted_at IS NULL
 AND (u.home_tenant_id = p.tenant_id
      OR EXISTS (SELECT 1 FROM security.user_role_assignments a
                 WHERE a.user_id = u.id AND a.tenant_id = p.tenant_id AND a.deleted_at IS NULL))
WHERE NOT EXISTS (SELECT 1 FROM admin.ot_user_client_scopes s
                  WHERE s.user_id = u.id AND s.transit_office_id = p.transit_office_id)
ON CONFLICT (user_id, transit_office_id) DO NOTHING;

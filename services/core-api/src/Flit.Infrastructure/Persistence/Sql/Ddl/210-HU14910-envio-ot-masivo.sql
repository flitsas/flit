-- ─────────────────────────────────────────────────────────────────────────────
-- HU #14910 — Cambio masivo de trámites asignado → entregado («Enviar al OT» en lote).
-- Migración EF: 20261209120000_HU14910_EnvioOtMasivo.
--
--   tramites.envio_ot_masivo_lotes  cabecera del lote; UNIQUE (clave) GLOBAL = idempotencia (la clave LT-NNNN la genera
--                                   FLITO y no se reutiliza). Origen 'superadmin' (precedente ADR-0070): tenant_id NULL, el
--                                   lote puede abarcar varias compañías; scope_tenant_id = X-Tenant-Id opcional.
--   tramites.envio_ot_masivo_items  una fila por trámite del lote, con su resultado y el tenant_id de SU trámite.
--
-- Con tenant_id y RLS (tenant_isolation). El worker corre sin contexto de tenant: igual que el resto de motores de
-- lotes, el aislamiento real es el filtro por tenant del repositorio (RLS decorativa).
-- IDEMPOTENTE: CREATE ... IF NOT EXISTS.
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS tramites.envio_ot_masivo_lotes (
    id               uuid        NOT NULL DEFAULT uuidv7(),
    tenant_id        uuid        NULL,
    origen           text        NOT NULL DEFAULT 'tramites',
    scope_tenant_id  uuid        NULL,
    clave            text        NOT NULL,
    destino          text        NOT NULL DEFAULT 'entregado',
    estado           text        NOT NULL DEFAULT 'en_cola',
    total            integer     NOT NULL,
    listos           integer     NOT NULL,
    created_by       uuid        NOT NULL,
    created_at       timestamptz NOT NULL DEFAULT now(),
    started_at       timestamptz NULL,
    finished_at      timestamptz NULL,
    last_progress_at timestamptz NULL,
    updated_at       timestamptz NULL,
    row_version      bigint      NOT NULL DEFAULT 0,
    CONSTRAINT pk_envio_ot_masivo_lotes PRIMARY KEY (id),
    CONSTRAINT uq_envio_ot_masivo_lotes_clave UNIQUE (clave),
    CONSTRAINT fk_envio_ot_masivo_lotes_tenants FOREIGN KEY (tenant_id)
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_envio_ot_masivo_lotes_tenants_scope FOREIGN KEY (scope_tenant_id)
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT ck_envio_ot_masivo_lotes_origen CHECK (origen IN ('tramites', 'superadmin')),
    -- ADR-0070 E5: el único lote sin compañía es el de Super Admin, y el de Super Admin nunca lleva compañía.
    CONSTRAINT ck_envio_ot_masivo_lotes_tenant_origen CHECK ((origen = 'superadmin') = (tenant_id IS NULL)),
    CONSTRAINT ck_envio_ot_masivo_lotes_scope_origen CHECK (scope_tenant_id IS NULL OR origen = 'superadmin'),
    CONSTRAINT fk_envio_ot_masivo_lotes_users FOREIGN KEY (created_by)
        REFERENCES identity.users (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT ck_envio_ot_masivo_lotes_destino CHECK (destino IN ('entregado')),
    CONSTRAINT ck_envio_ot_masivo_lotes_estado CHECK (estado IN ('en_cola', 'en_proceso', 'terminado')),
    CONSTRAINT ck_envio_ot_masivo_lotes_counts CHECK (total >= 1 AND listos >= 0 AND listos <= total)
);

CREATE INDEX IF NOT EXISTS ix_envio_ot_masivo_lotes_tenant ON tramites.envio_ot_masivo_lotes (tenant_id) WHERE tenant_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_envio_ot_masivo_lotes_scope_tenant
    ON tramites.envio_ot_masivo_lotes (scope_tenant_id) WHERE scope_tenant_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_envio_ot_masivo_lotes_created_by ON tramites.envio_ot_masivo_lotes (created_by);
CREATE INDEX IF NOT EXISTS ix_envio_ot_masivo_lotes_cola
    ON tramites.envio_ot_masivo_lotes (last_progress_at, created_at)
    WHERE estado IN ('en_cola', 'en_proceso');

CREATE TABLE IF NOT EXISTS tramites.envio_ot_masivo_items (
    id                    uuid        NOT NULL DEFAULT uuidv7(),
    lote_id               uuid        NOT NULL,
    -- Compañía DUEÑA del trámite (el worker aplica con este tenant). NULL en un ítem no_encontrado: no se guarda la compañía ajena.
    tenant_id             uuid        NULL,
    linea                 integer     NOT NULL,
    procedure_instance_id uuid        NOT NULL,
    radicado              text        NOT NULL,
    resultado             text        NOT NULL DEFAULT 'pendiente',
    codigo                text        NULL,
    detalle               text        NULL,
    procesado_en          timestamptz NULL,
    created_at            timestamptz NOT NULL DEFAULT now(),
    row_version           bigint      NOT NULL DEFAULT 0,
    CONSTRAINT pk_envio_ot_masivo_items PRIMARY KEY (id),
    CONSTRAINT fk_envio_ot_masivo_items_lotes FOREIGN KEY (lote_id)
        REFERENCES tramites.envio_ot_masivo_lotes (id) ON DELETE CASCADE,
    CONSTRAINT fk_envio_ot_masivo_items_tenants FOREIGN KEY (tenant_id)
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    -- Sin FK al trámite a propósito: el ítem conserva el Guid pegado aunque no exista (veredicto no_encontrado).
    CONSTRAINT uq_envio_ot_masivo_items_lote_linea UNIQUE (lote_id, linea),
    CONSTRAINT ck_envio_ot_masivo_items_resultado CHECK (
        resultado IN ('pendiente', 'entregado', 'entregado_advertencia', 'fallido', 'omitido'))
);

CREATE INDEX IF NOT EXISTS ix_envio_ot_masivo_items_lote_resultado ON tramites.envio_ot_masivo_items (lote_id, resultado);
CREATE INDEX IF NOT EXISTS ix_envio_ot_masivo_items_tenant ON tramites.envio_ot_masivo_items (tenant_id) WHERE tenant_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_envio_ot_masivo_items_procedure_instance ON tramites.envio_ot_masivo_items (procedure_instance_id);

ALTER TABLE tramites.envio_ot_masivo_lotes ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.envio_ot_masivo_lotes;
CREATE POLICY tenant_isolation ON tramites.envio_ot_masivo_lotes
    USING (
        current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

ALTER TABLE tramites.envio_ot_masivo_items ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.envio_ot_masivo_items;
CREATE POLICY tenant_isolation ON tramites.envio_ot_masivo_items
    USING (
        current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

DROP TRIGGER IF EXISTS tr_envio_ot_masivo_lotes_row_version ON tramites.envio_ot_masivo_lotes;
CREATE TRIGGER tr_envio_ot_masivo_lotes_row_version
    BEFORE UPDATE ON tramites.envio_ot_masivo_lotes
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_envio_ot_masivo_lotes_audit ON tramites.envio_ot_masivo_lotes;
CREATE TRIGGER tr_envio_ot_masivo_lotes_audit
    AFTER INSERT OR UPDATE OR DELETE ON tramites.envio_ot_masivo_lotes
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_envio_ot_masivo_items_row_version ON tramites.envio_ot_masivo_items;
CREATE TRIGGER tr_envio_ot_masivo_items_row_version
    BEFORE UPDATE ON tramites.envio_ot_masivo_items
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
-- Los ítems NO llevan trg_audit_log: son muchos y su traza de negocio es el historial del trámite (cambio de estado)
-- más el propio resultado del ítem.

COMMENT ON TABLE tramites.envio_ot_masivo_lotes IS
    'HU #14910 — lote de cambio masivo asignado → entregado. UNIQUE (clave) GLOBAL: la clave LT-NNNN de FLITO es la idempotencia. Origen superadmin: tenant_id NULL (varias compañías). FLITO nunca llama a este flujo: concilia por el feed de sync.';
COMMENT ON COLUMN tramites.envio_ot_masivo_lotes.listos IS 'Ítems que quedaron pendientes al crear (veredicto listo); el resto nació omitido.';
COMMENT ON COLUMN tramites.envio_ot_masivo_lotes.created_by IS 'Usuario que creó el lote: es el changedBy de cada transición.';
COMMENT ON COLUMN tramites.envio_ot_masivo_lotes.last_progress_at IS 'Último avance; un lote en_proceso sin avance se reclama como huérfano.';
COMMENT ON TABLE tramites.envio_ot_masivo_items IS
    'HU #14910 — un trámite del lote y su resultado (pendiente|entregado|entregado_advertencia|fallido|omitido). linea = línea del texto pegado (cabecera = 1).';
COMMENT ON COLUMN tramites.envio_ot_masivo_items.codigo IS 'omitido: veredicto (ya_entregado, no_asignado, ...). fallido: código de error. entregado_advertencia: soat_no_vigente_advertencia.';

-- HU #15120 — tabla de solicitudes de devolución del estado de un trámite (Aprobado → Asignado o viceversa).
-- Independiente de TramiteEstado/TramiteStateMachine: el estado del trámite NO se toca aquí.
-- NO es una revocatoria (no reutiliza procedure_revocation_requests).
--
-- Regla fundamental: una sola fila por trámite, para siempre.
-- uq_procedure_return_requests_per_instance: UNIQUE (procedure_instance_id), sin filtro de estado.
-- Una vez creada la fila (Pendiente, Aprobada o Rechazada), ninguna otra puede crearse para el mismo
-- trámite. No hay segundo intento (a diferencia de revocatoria, que permite reintentos tras rechazo).
--
-- origin_state: estado del trámite en el momento de la solicitud ('aprobado' | 'asignado').
-- status: 'pendiente' (creada) → 'aprobada' | 'rechazada' (decisión final, otras HUs).
-- DDL IDEMPOTENTE (CREATE ... IF NOT EXISTS + guardas para índices/políticas/triggers).

CREATE TABLE IF NOT EXISTS tramites.procedure_return_requests (
    id                        uuid          NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_return_requests PRIMARY KEY (id),
    tenant_id                 uuid          NOT NULL
        REFERENCES identity.tenants(id) ON DELETE RESTRICT ON UPDATE CASCADE,
    procedure_instance_id     uuid          NOT NULL
        REFERENCES tramites.procedure_instances(id) ON DELETE CASCADE ON UPDATE CASCADE,
    origin_state              varchar(20)   NOT NULL
        CONSTRAINT ck_procedure_return_requests_origin_state
            CHECK (origin_state IN ('aprobado', 'asignado')),
    status                    varchar(20)   NOT NULL DEFAULT 'pendiente'
        CONSTRAINT ck_procedure_return_requests_status
            CHECK (status IN ('pendiente', 'aprobada', 'rechazada')),
    requester_observations    varchar(1000) NOT NULL,
    requested_by_name         varchar(150)  NOT NULL,
    requested_at              timestamptz   NOT NULL DEFAULT now(),
    decision_observations     varchar(1000) NULL,
    decided_by_name           varchar(150)  NULL,
    decided_at                timestamptz   NULL,
    row_version               bigint        NOT NULL DEFAULT 0,
    CONSTRAINT ck_procedure_return_requests_decision_consistency CHECK (
        (status = 'pendiente' AND decided_at IS NULL AND decided_by_name IS NULL)
        OR
        (status IN ('aprobada', 'rechazada') AND decided_at IS NOT NULL AND decided_by_name IS NOT NULL)
    )
);

-- AC1/AC2/AC3: una sola fila por trámite, para siempre (sin filtro de estado: Pendiente, Aprobada
-- o Rechazada impiden otra fila; no hay reintento). Un SELECT previo en memoria no es suficiente:
-- este índice cierra la carrera concurrente.
CREATE UNIQUE INDEX IF NOT EXISTS uq_procedure_return_requests_per_instance
    ON tramites.procedure_return_requests(procedure_instance_id);

-- Consumo principal: buscar la solicitud de un trámite por tenant (gate + decisión).
CREATE INDEX IF NOT EXISTS ix_procedure_return_requests_tenant_instance
    ON tramites.procedure_return_requests(tenant_id, procedure_instance_id);

COMMENT ON TABLE tramites.procedure_return_requests IS
    'HU #15120: solicitud de devolución del estado de un trámite. Una única fila por procedure_instance_id, para siempre; no hay reintentos (distinto de revocatoria). No toca procedure_instances ni TramiteStateMachine.';
COMMENT ON COLUMN tramites.procedure_return_requests.origin_state IS
    'Estado del trámite al momento de la solicitud: aprobado | asignado.';
COMMENT ON COLUMN tramites.procedure_return_requests.status IS
    'pendiente (recién creada) | aprobada | rechazada. Una vez rechazada, no se puede crear otra.';
COMMENT ON COLUMN tramites.procedure_return_requests.requested_by_name IS
    '@pii:low — Nombre del solicitante, denormalizado para trazabilidad sin JOIN (ver AC1).';
COMMENT ON COLUMN tramites.procedure_return_requests.decided_by_name IS
    '@pii:low — Nombre del decisor, denormalizado para trazabilidad sin JOIN.';

ALTER TABLE tramites.procedure_return_requests ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_return_requests;
CREATE POLICY tenant_isolation ON tramites.procedure_return_requests
    USING (tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

-- Triggers estándar de negocio (checklist A16): row_version en UPDATE + audit_log en I/U/D.
DROP TRIGGER IF EXISTS tr_procedure_return_requests_row_version ON tramites.procedure_return_requests;
CREATE TRIGGER tr_procedure_return_requests_row_version BEFORE UPDATE ON tramites.procedure_return_requests
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_procedure_return_requests_audit ON tramites.procedure_return_requests;
CREATE TRIGGER tr_procedure_return_requests_audit AFTER INSERT OR UPDATE OR DELETE ON tramites.procedure_return_requests
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

-- ─────────────────────────────────────────────────────────────────────────────
-- HU #14790 (Feature #14787, Épica #12975) — Avisos diarios de vencimiento de la identidad del mandatario.
-- Migración EF: 20261130100000_HU14790_MandateSignerIdentityExpiryNotices.
--
-- Auditoría e idempotencia de los correos «tu validación de identidad vence»: UNA fila por (mandatario, día de aviso).
-- UNIQUE (mandate_signer_id, fecha_aviso) = guardia de idempotencia: el job inserta ANTES de enviar con
-- ON CONFLICT DO NOTHING, así que dos corridas del mismo día o dos réplicas nunca mandan dos correos al mismo mandatario.
--
-- GLOBAL de plataforma (sin tenant_id ni RLS): los mandatarios son de varios organismos y compañías y el job los recorre
-- todos (mismo precedente que admin.identity_rounds_alert_audit). NO guarda el correo del destinatario ni el contenido:
-- el destinatario sale cada día de la validación aprobada del mandatario.
-- IDEMPOTENTE: CREATE ... IF NOT EXISTS.
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS admin.mandate_signer_identity_expiry_notices (
  id                uuid        NOT NULL DEFAULT uuidv7(),
  mandate_signer_id uuid        NOT NULL,
  fecha_aviso       date        NOT NULL,
  dias_restantes    smallint    NOT NULL,
  resultado         text        NOT NULL DEFAULT 'pendiente',
  created_at        timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT pk_mandate_signer_identity_expiry_notices PRIMARY KEY (id),
  CONSTRAINT fk_mandate_signer_identity_expiry_notices_signer
    FOREIGN KEY (mandate_signer_id) REFERENCES admin.mandate_signers (id) ON DELETE CASCADE,
  CONSTRAINT uq_mandate_signer_identity_expiry_notices_signer_fecha UNIQUE (mandate_signer_id, fecha_aviso),
  CONSTRAINT ck_mandate_signer_identity_expiry_notices_dias CHECK (dias_restantes BETWEEN 0 AND 5),
  CONSTRAINT ck_mandate_signer_identity_expiry_notices_resultado
    CHECK (resultado IN ('pendiente', 'enviado', 'fallido', 'sin_destinatario'))
);

CREATE INDEX IF NOT EXISTS ix_mandate_signer_identity_expiry_notices_fecha
  ON admin.mandate_signer_identity_expiry_notices (fecha_aviso DESC);

COMMENT ON TABLE admin.mandate_signer_identity_expiry_notices IS
  'HU #14790 — un aviso por (mandatario, día) de vencimiento de su identidad por fin de rango. UNIQUE (mandate_signer_id, fecha_aviso): idempotencia del job diario. Global de plataforma: sin tenant_id ni RLS. No guarda correo ni contenido.';
COMMENT ON COLUMN admin.mandate_signer_identity_expiry_notices.fecha_aviso IS
  'Día calendario de Colombia (America/Bogota) en que se evaluó y avisó.';
COMMENT ON COLUMN admin.mandate_signer_identity_expiry_notices.dias_restantes IS
  'Días que faltaban para el fin del rango ese día: 5 … 0 (0 = vence hoy).';
COMMENT ON COLUMN admin.mandate_signer_identity_expiry_notices.resultado IS
  'pendiente (reclamado, enviando) | enviado | fallido | sin_destinatario (la validación aprobada no tiene correo).';

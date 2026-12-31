-- Aprobaciones: desde qué valor un derecho de petición necesita visto bueno antes de enviarse, quién lo dio, y las
-- solicitudes de pago de un comparendo con su decisión.
ALTER TABLE empresas ADD COLUMN aprobacion_desde numeric(14, 2) CHECK (aprobacion_desde >= 0);

ALTER TABLE peticiones
  ADD COLUMN aprobado_at timestamptz,
  ADD COLUMN aprobado_por integer REFERENCES users (id);

CREATE TABLE solicitudes_pago (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numero text NOT NULL,
  valor numeric(14, 2),
  motivo text NOT NULL DEFAULT '',
  estado text NOT NULL DEFAULT 'pendiente' CHECK (estado IN ('pendiente', 'aprobada', 'rechazada')),
  nota text NOT NULL DEFAULT '',
  solicitado_por integer REFERENCES users (id),
  decidido_por integer REFERENCES users (id),
  decidido_at timestamptz,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX solicitudes_pago_empresa_idx ON solicitudes_pago (empresa_id, estado);
-- Un comparendo tiene a lo sumo una solicitud viva (pendiente o aprobada).
CREATE UNIQUE INDEX solicitudes_pago_viva_idx ON solicitudes_pago (empresa_id, numero) WHERE estado <> 'rechazada';

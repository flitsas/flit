-- Radicación automática del cambio de infractor en la sede electrónica, con autorización del banco (18/11/2026).
-- 1. La credencial de la empresa ante la sede, cifrada (AES-256-GCM con PII_KEY): el sistema entra solo.
-- 2. El conductor de cada placa (archivo del banco o escrito a mano, que se recuerda), cifrado.
-- 3. La preparación nocturna: lo que la sede ya validó y espera la confirmación de una persona para radicarse.
CREATE TABLE sede_credenciales (
  empresa_id integer PRIMARY KEY REFERENCES empresas (id) ON DELETE CASCADE,
  usuario text NOT NULL CHECK (usuario ~ '^[0-9]{5,12}$'),
  clave bytea NOT NULL,
  guardada_por integer REFERENCES users (id),
  guardada_at timestamptz NOT NULL DEFAULT now(),
  ingreso_at timestamptz,
  ingreso_ok boolean,
  ingreso_error text CHECK (length(ingreso_error) <= 300)
);

CREATE TABLE traslado_conductores (
  empresa_id integer NOT NULL REFERENCES empresas (id) ON DELETE CASCADE,
  placa text NOT NULL CHECK (placa ~ '^[A-Z0-9]{5,7}$'),
  tipo text NOT NULL CHECK (tipo IN ('CC', 'CE', 'PPT', 'PA', 'TI')),
  documento bytea NOT NULL,
  nombre bytea,
  origen text NOT NULL CHECK (origen IN ('archivo', 'manual')),
  actualizado_por integer REFERENCES users (id),
  actualizado_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (empresa_id, placa)
);

CREATE TABLE traslado_preparados (
  empresa_id integer NOT NULL REFERENCES empresas (id) ON DELETE CASCADE,
  numero text NOT NULL,
  estado text NOT NULL CHECK (estado IN ('listo', 'rechazado', 'en_cola', 'radicando', 'error')),
  conductor bytea,
  motivo text CHECK (length(motivo) <= 300),
  total numeric(14, 2),
  preparado_at timestamptz NOT NULL DEFAULT now(),
  confirmado_por integer REFERENCES users (id),
  confirmado_at timestamptz,
  PRIMARY KEY (empresa_id, numero)
);
CREATE INDEX traslado_preparados_estado ON traslado_preparados (empresa_id, estado);

-- Cambio de infractor: seguimiento del traslado de un comparendo de cámara al conductor que lo asume.
-- No se guarda el nombre ni el documento del conductor: solo en qué va el trámite de cada comparendo.
CREATE TABLE traslados (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numero text NOT NULL,
  estado text NOT NULL CHECK (estado IN ('solicitado', 'aceptado', 'aprobado', 'rechazado')),
  via text NOT NULL DEFAULT 'linea' CHECK (via IN ('linea', 'autoridad')),
  nota text CHECK (length(nota) <= 300),
  solicitado_at timestamptz NOT NULL DEFAULT now(),
  actualizado_at timestamptz NOT NULL DEFAULT now(),
  actualizado_por integer REFERENCES users (id),
  PRIMARY KEY (empresa_id, numero)
);

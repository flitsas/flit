-- Conductores y licencias. Cada conductor es un código interno de la empresa: no se guardan nombres ni documentos.
CREATE TABLE conductores (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  codigo text NOT NULL CHECK (codigo ~ '^[A-Z0-9][A-Z0-9._-]{0,19}$' AND codigo ~ '[0-9]' AND regexp_replace(codigo, '[._-]', '', 'g') !~ '[0-9]{5,}'),
  categoria text CHECK (categoria IN ('A1', 'A2', 'B1', 'B2', 'B3', 'C1', 'C2', 'C3')),
  licencia_vence date,
  created_at timestamptz NOT NULL DEFAULT now(),
  updated_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (empresa_id, codigo)
);

-- Qué vehículo tuvo cada conductor y en qué fechas. Sin fecha de fin, sigue asignado.
CREATE TABLE asignaciones (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL,
  placa text NOT NULL,
  conductor text NOT NULL,
  desde date NOT NULL,
  hasta date CHECK (hasta IS NULL OR hasta >= desde),
  created_at timestamptz NOT NULL DEFAULT now(),
  FOREIGN KEY (empresa_id, conductor) REFERENCES conductores (empresa_id, codigo) ON DELETE CASCADE,
  UNIQUE (empresa_id, placa, conductor, desde)
);
CREATE INDEX asignaciones_placa_idx ON asignaciones (empresa_id, placa, desde);

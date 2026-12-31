-- Contratos por vehículo: en qué fechas cada placa estuvo entregada bajo un contrato de la empresa (leasing, renting,
-- arrendamiento). Con eso cada comparendo se atribuye al contrato vigente el día de la infracción.
-- No se guardan nombres ni documentos del cliente: solo la referencia con que la empresa identifica el contrato.
CREATE TABLE contratos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL CHECK (placa ~ '^[A-Z0-9]{4,8}$'),
  referencia text NOT NULL CHECK (length(referencia) BETWEEN 1 AND 40),
  desde date NOT NULL,
  hasta date,
  created_at timestamptz NOT NULL DEFAULT now(),
  updated_at timestamptz NOT NULL DEFAULT now(),
  CHECK (hasta IS NULL OR hasta >= desde),
  UNIQUE (empresa_id, placa, referencia)
);
CREATE INDEX contratos_placa_idx ON contratos (empresa_id, placa, desde);

-- Recobro: en qué va el cobro de cada comparendo al cliente del contrato. Sin fila, está por cobrar.
CREATE TABLE recobros (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numero text NOT NULL,
  estado text NOT NULL CHECK (estado IN ('cobrado', 'recuperado', 'no_aplica')),
  nota text CHECK (length(nota) <= 300),
  actualizado_at timestamptz NOT NULL DEFAULT now(),
  actualizado_por integer REFERENCES users (id),
  PRIMARY KEY (empresa_id, numero)
);

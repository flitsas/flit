-- Impuesto vehicular por vehículo y vigencia (año). Se le paga al departamento donde está matriculado el vehículo.
-- Cada fila es una vigencia adeudada o al día de una placa. La fuente es el archivo que carga la empresa o, más
-- adelante, el portal del departamento. No se guarda ningún dato del propietario.
CREATE TABLE impuestos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL,
  vigencia integer NOT NULL CHECK (vigencia BETWEEN 1990 AND 2100),
  departamento text,
  valor numeric(14, 2),
  estado text NOT NULL DEFAULT 'en_mora' CHECK (estado IN ('al_dia', 'en_mora', 'en_cobro')),
  vence date,
  descuento_hasta date,
  descuento_valor numeric(14, 2),
  fuente text NOT NULL DEFAULT 'archivo',
  consultado_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (empresa_id, placa, vigencia)
);
CREATE INDEX impuestos_empresa_placa_idx ON impuestos (empresa_id, placa);
CREATE INDEX impuestos_departamento_idx ON impuestos (empresa_id, departamento);

-- Marca en el vehículo cuándo y con qué resultado se consultó su impuesto, sin borrar las vigencias ya guardadas.
ALTER TABLE vehiculos
  ADD COLUMN impuesto_at timestamptz,
  ADD COLUMN impuesto_resultado text;

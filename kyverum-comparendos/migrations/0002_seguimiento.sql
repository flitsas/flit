-- Seguimiento: comparendos, derechos de petición, sus envíos y las consultas de estado en fuentes oficiales.
CREATE TABLE importaciones (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  archivo text NOT NULL,
  sha256 text NOT NULL UNIQUE,
  filas integer NOT NULL,
  importado_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE derechos_peticion (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  codigo text NOT NULL UNIQUE,
  fecha_envio_inicial timestamptz NOT NULL
);

CREATE TABLE comparendos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  numero text NOT NULL UNIQUE,
  placa text NOT NULL,
  secretaria text NOT NULL,
  codigo_infraccion text NOT NULL,
  descripcion_infraccion text NOT NULL,
  fecha_infraccion timestamptz NOT NULL,
  fecha_notificacion date,
  infractor text NOT NULL,
  derecho_id integer NOT NULL REFERENCES derechos_peticion (id),
  -- Estado según la última consulta en una fuente oficial; 'sin_consultar' mientras no haya ninguna.
  estado text NOT NULL DEFAULT 'sin_consultar',
  estado_desde timestamptz,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX comparendos_secretaria_idx ON comparendos (secretaria);
CREATE INDEX comparendos_placa_idx ON comparendos (placa);
CREATE INDEX comparendos_estado_idx ON comparendos (estado);
CREATE INDEX comparendos_derecho_idx ON comparendos (derecho_id);

CREATE TABLE envios (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  comparendo_id integer NOT NULL REFERENCES comparendos (id),
  fecha_envio timestamptz NOT NULL,
  importacion_id integer NOT NULL REFERENCES importaciones (id),
  UNIQUE (comparendo_id, fecha_envio)
);

CREATE TABLE consultas (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  comparendo_id integer NOT NULL REFERENCES comparendos (id),
  fuente text NOT NULL,
  consultado_at timestamptz NOT NULL DEFAULT now(),
  estado text NOT NULL,
  valor numeric(14, 2),
  detalle jsonb NOT NULL DEFAULT '{}'::jsonb
);
CREATE INDEX consultas_comparendo_idx ON consultas (comparendo_id, consultado_at DESC);

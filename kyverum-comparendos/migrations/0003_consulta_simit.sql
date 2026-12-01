-- Resultado de la última consulta en cada comparendo y bitácora de las corridas de consulta.
ALTER TABLE comparendos ADD COLUMN valor numeric(14, 2), ADD COLUMN consultado_at timestamptz;

CREATE TABLE corridas (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  fuente text NOT NULL,
  inicio timestamptz NOT NULL DEFAULT now(),
  fin timestamptz,
  placas integer NOT NULL DEFAULT 0,
  errores integer NOT NULL DEFAULT 0,
  nota text
);
ALTER TABLE consultas ADD COLUMN corrida_id integer REFERENCES corridas (id);

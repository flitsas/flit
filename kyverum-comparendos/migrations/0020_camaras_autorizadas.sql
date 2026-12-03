-- Registro de ubicaciones autorizadas para detección por medios tecnológicos: con él se verifica si la autoridad
-- que impuso un comparendo de cámara tenía, en la fecha del hecho, alguna ubicación autorizada para esa infracción.
CREATE TABLE camaras_autorizadas (
  id integer PRIMARY KEY,
  solicitud text NOT NULL,
  codigo_unico text,
  departamento text NOT NULL,
  municipio text NOT NULL,
  jurisdiccion text NOT NULL DEFAULT '',
  solicitante text NOT NULL DEFAULT '',
  direccion text NOT NULL DEFAULT '',
  codigo text,
  tecnologia text,
  estado_operacion text NOT NULL DEFAULT '',
  infracciones text[] NOT NULL DEFAULT '{}',
  aprobada date,
  inicio date,
  vence date,
  prorroga date
);
CREATE INDEX camaras_autorizadas_municipio_idx ON camaras_autorizadas (municipio);

-- Cada actualización del registro: de cuándo es el dato y cuántas ubicaciones trajo.
CREATE TABLE camaras_cargas (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  corte timestamptz,
  ubicaciones integer NOT NULL,
  created_at timestamptz NOT NULL DEFAULT now()
);

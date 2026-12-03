-- Derechos de petición generados en la plataforma: uno por secretaría de tránsito, con los comparendos que cubre
-- y los argumentos que aplican a cada uno. Al marcarlo como enviado, sus comparendos entran al seguimiento.

-- Datos del comparendo que deciden qué argumentos aplican.
ALTER TABLE cartera
  ADD COLUMN electronico boolean,
  ADD COLUMN fecha_resolucion date,
  ADD COLUMN fecha_coactivo date,
  ADD COLUMN descripcion_infraccion text;

-- Quién firma las peticiones de la empresa y dónde recibe la respuesta.
ALTER TABLE empresas ADD COLUMN peticionario jsonb NOT NULL DEFAULT '{}'::jsonb;

CREATE TABLE peticiones (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  codigo text NOT NULL UNIQUE,
  secretaria text NOT NULL,
  estado text NOT NULL DEFAULT 'generado' CHECK (estado IN ('generado', 'enviado')),
  comparendos integer NOT NULL,
  valor numeric(14, 2) NOT NULL DEFAULT 0,
  -- Copia de los datos del peticionario al generar: el documento no cambia si después se editan.
  peticionario jsonb NOT NULL DEFAULT '{}'::jsonb,
  creado_por integer REFERENCES users (id),
  created_at timestamptz NOT NULL DEFAULT now(),
  enviado_at timestamptz,
  canal text,
  radicado text,
  enviado_por integer REFERENCES users (id)
);
CREATE INDEX peticiones_empresa_idx ON peticiones (empresa_id, estado);

CREATE TABLE peticion_items (
  peticion_id integer NOT NULL REFERENCES peticiones (id) ON DELETE CASCADE,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numero text NOT NULL,
  placa text,
  codigo_infraccion text,
  descripcion_infraccion text,
  fecha_comparendo date,
  fecha_notificacion date,
  valor numeric(14, 2),
  causales text[] NOT NULL,
  PRIMARY KEY (peticion_id, numero),
  -- Un comparendo va en un solo derecho de petición generado por la plataforma.
  UNIQUE (empresa_id, numero)
);

-- Los envíos que nacen en la plataforma no vienen de un archivo importado.
ALTER TABLE envios ALTER COLUMN importacion_id DROP NOT NULL;
ALTER TABLE derechos_peticion ADD COLUMN peticion_id integer REFERENCES peticiones (id);

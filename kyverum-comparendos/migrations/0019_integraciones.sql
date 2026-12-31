-- Integraciones: claves para que el sistema de la empresa consulte la plataforma, y direcciones a las que la
-- plataforma avisa cuando algo cambia.
CREATE TABLE api_claves (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  nombre text NOT NULL,
  -- Lo que se muestra para reconocerla; la clave completa no se guarda, solo su huella.
  prefijo text NOT NULL,
  huella text NOT NULL UNIQUE,
  escritura boolean NOT NULL DEFAULT false,
  creado_por integer REFERENCES users (id),
  created_at timestamptz NOT NULL DEFAULT now(),
  ultimo_uso_at timestamptz,
  revocada_at timestamptz
);
CREATE INDEX api_claves_empresa_idx ON api_claves (empresa_id);

CREATE TABLE avisos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  url text NOT NULL,
  -- Con este secreto se firma cada aviso para que quien lo recibe compruebe que viene de la plataforma.
  secreto text NOT NULL,
  activo boolean NOT NULL DEFAULT true,
  -- Hasta dónde se avisó: lo ocurrido después de este momento está por entregar.
  desde timestamptz NOT NULL DEFAULT now(),
  entregados integer NOT NULL DEFAULT 0,
  fallos integer NOT NULL DEFAULT 0,
  ultimo_ok_at timestamptz,
  ultimo_error text,
  creado_por integer REFERENCES users (id),
  created_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (empresa_id, url)
);

-- Cuándo se registraron en la plataforma el envío y la respuesta (la fecha del hecho la escribe la persona y puede
-- ser anterior): es lo que ordena los avisos.
ALTER TABLE peticiones ADD COLUMN envio_registrado_at timestamptz, ADD COLUMN respuesta_registrada_at timestamptz;

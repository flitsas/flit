-- Directorio de autoridades de tránsito: a dónde se envía un derecho de petición y dónde responde cada una.
-- Es de la plataforma, común a todas las empresas, y lo administran las cuentas de plataforma.

-- El mismo organismo llega escrito de varias formas (mayúsculas, tildes, espacios): la clave las iguala.
CREATE FUNCTION clave_autoridad(nombre text) RETURNS text LANGUAGE sql IMMUTABLE AS $$
  SELECT upper(translate(btrim(regexp_replace(nombre, '\s+', ' ', 'g')), 'áéíóúüñÁÉÍÓÚÜÑ', 'aeiouunAEIOUUN'))
$$;

CREATE TABLE autoridades (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  clave text NOT NULL UNIQUE,
  nombre text NOT NULL,
  nombre_oficial text NOT NULL DEFAULT '',
  correo_peticiones text NOT NULL DEFAULT '',
  correo_notificaciones text NOT NULL DEFAULT '',
  ventanilla_url text NOT NULL DEFAULT '',
  direccion text NOT NULL DEFAULT '',
  ciudad text NOT NULL DEFAULT '',
  telefono text NOT NULL DEFAULT '',
  sitio_web text NOT NULL DEFAULT '',
  -- Cómo pide la autoridad que se radiquen estas solicitudes, si lo dice.
  canal_indicado text NOT NULL DEFAULT '',
  notas text NOT NULL DEFAULT '',
  fuentes jsonb NOT NULL DEFAULT '[]'::jsonb,
  -- Si alguien comprobó los datos de contacto en la página oficial.
  verificada boolean NOT NULL DEFAULT false,
  actualizado_por integer REFERENCES users (id),
  updated_at timestamptz NOT NULL DEFAULT now()
);

-- Una fila por cada autoridad que ya aparece en los comparendos, con el nombre tal como llega de la verificación.
INSERT INTO autoridades (clave, nombre)
SELECT clave_autoridad(secretaria), (array_agg(secretaria ORDER BY (secretaria = upper(secretaria)), secretaria))[1]
FROM (SELECT secretaria FROM cartera WHERE secretaria IS NOT NULL UNION SELECT secretaria FROM comparendos UNION SELECT secretaria FROM peticiones) t
WHERE btrim(secretaria) <> ''
GROUP BY 1;

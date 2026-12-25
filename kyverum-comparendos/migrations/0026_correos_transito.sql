-- Cada autoridad con su código de organismo de tránsito en el registro nacional (los primeros ocho dígitos de sus
-- comparendos) y con los correos propios de la oficina de tránsito, que son distintos de los correos generales de la
-- alcaldía o la gobernación. Cada correo lleva para qué sirve y la página oficial donde se vio.
ALTER TABLE autoridades
  ADD COLUMN codigo_runt text CHECK (codigo_runt ~ '^[0-9]{8}$'),
  ADD COLUMN nombre_runt text NOT NULL DEFAULT '',
  ADD COLUMN correos_transito jsonb NOT NULL DEFAULT '[]'::jsonb CHECK (jsonb_typeof(correos_transito) = 'array');

-- El código se toma de los propios comparendos: el prefijo más frecuente entre los de esa autoridad.
UPDATE autoridades a SET codigo_runt = t.codigo
FROM (
  SELECT DISTINCT ON (clave) clave, codigo FROM (
    SELECT clave_autoridad(secretaria) AS clave, left(numero, 8) AS codigo, count(*) AS n FROM cartera
    WHERE secretaria IS NOT NULL AND numero ~ '^[0-9]{20}$' AND left(numero, 8) <> '99999999' GROUP BY 1, 2
  ) x ORDER BY clave, n DESC, codigo
) t WHERE t.clave = a.clave;

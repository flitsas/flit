-- Si un documento nació exigiendo aprobación, la sigue exigiendo aunque después se cambie la regla.
ALTER TABLE peticiones ADD COLUMN exige_aprobacion boolean NOT NULL DEFAULT false;
UPDATE peticiones p SET exige_aprobacion = true FROM empresas e
WHERE e.id = p.empresa_id AND p.estado = 'generado' AND e.aprobacion_desde IS NOT NULL AND p.valor >= e.aprobacion_desde;

-- Una misma insistencia no se registra dos veces el mismo día.
DELETE FROM peticion_insistencias a USING peticion_insistencias b WHERE a.peticion_id = b.peticion_id AND a.fecha = b.fecha AND a.id > b.id;
CREATE UNIQUE INDEX peticion_insistencias_unica ON peticion_insistencias (peticion_id, fecha);

-- Sesiones cerradas con «Salir»: su huella deja de valer aunque la cookie siga en algún lado.
CREATE TABLE sesiones_cerradas (
  huella text PRIMARY KEY,
  vence timestamptz NOT NULL
);

-- El valor estimado de un comparendo sale solo de los comparendos de su misma empresa.
DROP VIEW comparendos_valor;
CREATE VIEW comparendos_valor AS
WITH por_anio AS (
  SELECT empresa_id, codigo_infraccion AS codigo, extract(year FROM fecha_infraccion AT TIME ZONE 'America/Bogota')::int AS anio,
         percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce(valor_infraccion, pago_abierto_valor)) AS valor
  FROM comparendos WHERE coalesce(valor_infraccion, pago_abierto_valor) IS NOT NULL GROUP BY 1, 2, 3
), por_codigo AS (
  SELECT empresa_id, codigo_infraccion AS codigo, percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce(valor_infraccion, pago_abierto_valor)) AS valor
  FROM comparendos WHERE coalesce(valor_infraccion, pago_abierto_valor) IS NOT NULL GROUP BY 1, 2
)
SELECT c.id,
       round(coalesce(c.valor_infraccion, c.pago_abierto_valor, a.valor::numeric, k.valor::numeric), 0) AS valor_referencia,
       (c.valor_infraccion IS NULL AND c.pago_abierto_valor IS NULL) AS valor_estimado,
       CASE WHEN c.estado = 'retirado' THEN round(coalesce(c.valor_infraccion, c.pago_abierto_valor, a.valor::numeric, k.valor::numeric), 0) END AS ahorro
FROM comparendos c
LEFT JOIN por_anio a ON a.empresa_id = c.empresa_id AND a.codigo = c.codigo_infraccion AND a.anio = extract(year FROM c.fecha_infraccion AT TIME ZONE 'America/Bogota')::int
LEFT JOIN por_codigo k ON k.empresa_id = c.empresa_id AND k.codigo = c.codigo_infraccion;

-- La fuente rellena con el 1 de enero de 1900 la notificación que no tiene: eso no es una fecha.
UPDATE cartera SET fecha_notificacion = NULL WHERE fecha_notificacion < '1950-01-01';
UPDATE comparendos SET fecha_notificacion = NULL WHERE fecha_notificacion < '1950-01-01';
UPDATE peticion_items SET fecha_notificacion = NULL WHERE fecha_notificacion < '1950-01-01';

-- Una misma autoridad escrita de dos formas (por ejemplo «MEDELLIN» y «Medellin») se cuenta como dos: se deja una sola.
UPDATE comparendos c SET secretaria = a.nombre FROM autoridades a WHERE a.clave = clave_autoridad(c.secretaria) AND c.secretaria IS DISTINCT FROM a.nombre;

-- El canal de radicación que ve el cliente no lleva notas de cómo se averiguó el dato.
UPDATE autoridades SET canal_indicado = btrim(regexp_replace(canal_indicado, '\s*[^.]*(extracto|buscador|no cargó|no se abrió|no se pudo abrir|no se pudo leer|sin verificar|falta confirmar)[^.]*(\.|$)', '', 'gi'))
WHERE canal_indicado ~* '(extracto|buscador|no cargó|no se abrió|no se pudo abrir|no se pudo leer|sin verificar|falta confirmar)';

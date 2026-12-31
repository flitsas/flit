-- Valor de referencia y ahorro de cada comparendo.
-- Mientras un comparendo figura en la fuente, su valor de infracción es el que la fuente informa. Cuando deja de
-- figurar, la fuente ya no informa valor: se usa el último que informó o, si nunca se alcanzó a ver, la mediana de
-- los comparendos con la misma infracción y el mismo año (y, a falta de eso, la de la misma infracción).
CREATE VIEW comparendos_valor AS
WITH por_anio AS (
  SELECT codigo_infraccion AS codigo, extract(year FROM fecha_infraccion AT TIME ZONE 'America/Bogota')::int AS anio,
         percentile_cont(0.5) WITHIN GROUP (ORDER BY valor_infraccion) AS valor
  FROM comparendos WHERE valor_infraccion IS NOT NULL GROUP BY 1, 2
), por_codigo AS (
  SELECT codigo_infraccion AS codigo, percentile_cont(0.5) WITHIN GROUP (ORDER BY valor_infraccion) AS valor
  FROM comparendos WHERE valor_infraccion IS NOT NULL GROUP BY 1
)
SELECT c.id,
       round(coalesce(c.valor_infraccion, a.valor::numeric, k.valor::numeric), 0) AS valor_referencia,
       (c.valor_infraccion IS NULL) AS valor_estimado,
       CASE WHEN c.estado = 'retirado' THEN round(coalesce(c.valor_infraccion, a.valor::numeric, k.valor::numeric), 0) END AS ahorro
FROM comparendos c
LEFT JOIN por_anio a ON a.codigo = c.codigo_infraccion AND a.anio = extract(year FROM c.fecha_infraccion AT TIME ZONE 'America/Bogota')::int
LEFT JOIN por_codigo k ON k.codigo = c.codigo_infraccion;

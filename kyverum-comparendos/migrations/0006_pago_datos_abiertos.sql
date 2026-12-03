-- Verificación de pago con los datos abiertos de la Federación Colombiana de Municipios
-- («Historial de multas reportadas en el SIMIT», datos.gov.co 72nf-y4v3): pagado sí o no por placa y fecha.
ALTER TABLE comparendos
  ADD COLUMN pago_abierto text CHECK (pago_abierto IN ('SI', 'NO')),
  ADD COLUMN pago_abierto_valor numeric(14, 2),
  ADD COLUMN pago_abierto_corte timestamptz,
  ADD COLUMN pago_abierto_at timestamptz;

-- El valor de la sanción también puede venir de esa fuente cuando SIMIT ya no lo informa.
DROP VIEW comparendos_valor;
CREATE VIEW comparendos_valor AS
WITH por_anio AS (
  SELECT codigo_infraccion AS codigo, extract(year FROM fecha_infraccion AT TIME ZONE 'America/Bogota')::int AS anio,
         percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce(valor_infraccion, pago_abierto_valor)) AS valor
  FROM comparendos WHERE coalesce(valor_infraccion, pago_abierto_valor) IS NOT NULL GROUP BY 1, 2
), por_codigo AS (
  SELECT codigo_infraccion AS codigo, percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce(valor_infraccion, pago_abierto_valor)) AS valor
  FROM comparendos WHERE coalesce(valor_infraccion, pago_abierto_valor) IS NOT NULL GROUP BY 1
)
SELECT c.id,
       round(coalesce(c.valor_infraccion, c.pago_abierto_valor, a.valor::numeric, k.valor::numeric), 0) AS valor_referencia,
       (c.valor_infraccion IS NULL AND c.pago_abierto_valor IS NULL) AS valor_estimado,
       CASE WHEN c.estado = 'retirado' THEN round(coalesce(c.valor_infraccion, c.pago_abierto_valor, a.valor::numeric, k.valor::numeric), 0) END AS ahorro
FROM comparendos c
LEFT JOIN por_anio a ON a.codigo = c.codigo_infraccion AND a.anio = extract(year FROM c.fecha_infraccion AT TIME ZONE 'America/Bogota')::int
LEFT JOIN por_codigo k ON k.codigo = c.codigo_infraccion;

-- Un comparendo que dejó de figurar solo se cuenta como éxito del derecho de petición (y su sanción como ahorro) cuando
-- además consta que no se pagó y que no salió por otra vía. Mientras tanto queda «por confirmar», con su propia cifra:
--   * el pago aún no está verificado (la fuente de pagos no trae dato de ese comparendo);
--   * la empresa registró el cambio de infractor al conductor (el comparendo pudo salir por el traslado);
--   * la consulta por NIT de la empresa todavía lo muestra pendiente (las dos fuentes no coinciden).
-- Las cifras que se muestran al cliente y al banco usan esta sola regla.
CREATE OR REPLACE FUNCTION exito_confirmado(p_empresa integer, p_numero text, p_estado text, p_pago text) RETURNS boolean LANGUAGE sql STABLE AS $$
  SELECT p_estado = 'retirado' AND p_pago IS NOT DISTINCT FROM 'NO'
     AND NOT EXISTS (SELECT 1 FROM traslados t WHERE t.empresa_id = p_empresa AND t.numero = p_numero AND t.estado <> 'rechazado')
     AND NOT EXISTS (SELECT 1 FROM cartera k WHERE k.empresa_id = p_empresa AND k.numero = p_numero AND k.figura)
$$;

DROP VIEW comparendos_valor;
CREATE VIEW comparendos_valor AS
WITH por_anio AS (
  SELECT empresa_id, codigo_infraccion AS codigo, extract(year FROM fecha_infraccion AT TIME ZONE 'America/Bogota')::int AS anio,
         percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce(valor_infraccion, pago_abierto_valor)) AS valor
  FROM comparendos WHERE coalesce(valor_infraccion, pago_abierto_valor) IS NOT NULL GROUP BY 1, 2, 3
), por_codigo AS (
  SELECT empresa_id, codigo_infraccion AS codigo, percentile_cont(0.5) WITHIN GROUP (ORDER BY coalesce(valor_infraccion, pago_abierto_valor)) AS valor
  FROM comparendos WHERE coalesce(valor_infraccion, pago_abierto_valor) IS NOT NULL GROUP BY 1, 2
), base AS (
  SELECT c.id, c.estado,
         round(coalesce(c.valor_infraccion, c.pago_abierto_valor, a.valor::numeric, k.valor::numeric), 0) AS valor_referencia,
         (c.valor_infraccion IS NULL AND c.pago_abierto_valor IS NULL) AS valor_estimado,
         exito_confirmado(c.empresa_id, c.numero, c.estado, c.pago_abierto) AS exito_confirmado
  FROM comparendos c
  LEFT JOIN por_anio a ON a.empresa_id = c.empresa_id AND a.codigo = c.codigo_infraccion AND a.anio = extract(year FROM c.fecha_infraccion AT TIME ZONE 'America/Bogota')::int
  LEFT JOIN por_codigo k ON k.empresa_id = c.empresa_id AND k.codigo = c.codigo_infraccion
)
SELECT id, valor_referencia, valor_estimado, exito_confirmado,
       CASE WHEN exito_confirmado THEN valor_referencia END AS ahorro,
       CASE WHEN estado = 'retirado' AND NOT exito_confirmado THEN valor_referencia END AS ahorro_por_confirmar
FROM base;

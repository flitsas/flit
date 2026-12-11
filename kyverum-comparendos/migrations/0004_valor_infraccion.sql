-- Valor de la sanción según la tarifa de la infracción, tal como lo informa la fuente mientras el comparendo figura.
ALTER TABLE comparendos ADD COLUMN valor_infraccion numeric(14, 2);

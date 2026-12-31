-- Señales de pago que acompañan a cada comparendo mientras está pendiente (pago en línea en curso, liquidación
-- generada, curso). Al dejar de estar pendiente, la última foto dice por qué pudo haber salido.
ALTER TABLE cartera
  ADD COLUMN senales jsonb NOT NULL DEFAULT '{}'::jsonb,
  ADD COLUMN salida text CHECK (salida IN ('pago_en_linea', 'probable_volante', 'probable_saldo'));

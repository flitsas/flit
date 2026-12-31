-- Pago de los comparendos de la cartera que dejaron de estar pendientes: con esto se distingue el que salió
-- porque se pagó del que salió sin pago registrado.
ALTER TABLE cartera
  ADD COLUMN pago_abierto text CHECK (pago_abierto IN ('SI', 'NO')),
  ADD COLUMN pago_abierto_valor numeric(14, 2),
  ADD COLUMN pago_abierto_at timestamptz;

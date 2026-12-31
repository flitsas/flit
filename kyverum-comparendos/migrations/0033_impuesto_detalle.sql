-- Detalle completo de cada vigencia del impuesto: cuándo y cuánto se pagó, con qué formulario, el avalúo con que se
-- liquidó y el estado del proceso fiscal si lo hay. Antes solo se guardaba el estado y el saldo.
ALTER TABLE impuestos
  ADD COLUMN fecha_pago date,
  ADD COLUMN valor_pagado numeric(14, 2),
  ADD COLUMN avaluo numeric(14, 2),
  ADD COLUMN formulario text,
  ADD COLUMN proceso text;

-- Datos del tenedor del vehículo (persona natural que lo tiene en leasing/renting), para consultar los portales de
-- impuesto departamental que facturan al tenedor, no al propietario registrado (el banco). Es dato personal de un
-- tercero: por Ley 1581/2012 solo se guarda con instrucción documentada del Responsable (Bancolombia), se minimiza al
-- tipo de documento, el número y el nombre, se cifra en reposo (columnas bytea; la plataforma descifra solo al usar),
-- se audita y se borra al retirar el conductor (ON DELETE CASCADE ya definido en la tabla conductores/asignaciones).
-- El número y el nombre NUNCA se guardan en texto plano.
ALTER TABLE conductores
  ADD COLUMN tenedor_tipo text CHECK (tenedor_tipo IS NULL OR tenedor_tipo IN ('CC', 'CE', 'PA', 'PT', 'NIT')),
  ADD COLUMN tenedor_doc bytea,
  ADD COLUMN tenedor_nombre bytea,
  ADD COLUMN tenedor_at timestamptz,
  ADD COLUMN tenedor_por integer REFERENCES users (id);

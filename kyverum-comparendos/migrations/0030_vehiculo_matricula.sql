-- Datos del vehículo que trae la verificación nocturna y que definen su impuesto: dónde está matriculado (el
-- departamento al que se le paga), si es de servicio particular o público, y su clase, modelo y cilindraje.
ALTER TABLE vehiculos
  ADD COLUMN organismo_matricula text,
  ADD COLUMN departamento_matricula text,
  ADD COLUMN ciudad_matricula text,
  ADD COLUMN servicio text,
  ADD COLUMN clase text,
  ADD COLUMN modelo integer CHECK (modelo IS NULL OR modelo BETWEEN 1900 AND 2100),
  ADD COLUMN cilindraje integer CHECK (cilindraje IS NULL OR cilindraje BETWEEN 0 AND 100000);
CREATE INDEX vehiculos_departamento_idx ON vehiculos (empresa_id, departamento_matricula);

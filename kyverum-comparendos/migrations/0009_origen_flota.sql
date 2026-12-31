-- De dónde salió cada vehículo de la flota: lo registró la empresa o apareció al verificar su NIT.
-- Los que aparecen por NIT se actualizan con esa misma verificación y no hace falta revisarlos placa por placa.
ALTER TABLE vehiculos ADD COLUMN origen text NOT NULL DEFAULT 'manual' CHECK (origen IN ('manual', 'nit'));
CREATE INDEX cartera_secretaria_idx ON cartera (empresa_id, secretaria);

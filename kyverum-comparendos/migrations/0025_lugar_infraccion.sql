-- Lugar de la infracción de cada comparendo de cámara, tal como lo informa la sede electrónica a la empresa
-- propietaria. Con él cada comparendo se atribuye al punto de fotodetección exacto.
ALTER TABLE cartera
  ADD COLUMN direccion text CHECK (length(direccion) <= 300),
  ADD COLUMN direccion_at timestamptz;

-- Vencimientos de los documentos de cada vehículo: seguro obligatorio y revisión técnico-mecánica. Los carga la
-- empresa desde un archivo o los edita a mano.
ALTER TABLE vehiculos
  ADD COLUMN soat_vence date,
  ADD COLUMN rtm_vence date,
  ADD COLUMN documentos_at timestamptz;

-- De dónde salió el dato vigente ('empresa': archivo o edición; 'plataforma': verificación automática), cuándo se
-- verificó por última vez y con qué resultado ('ok', 'otro_propietario', 'sin_datos').
ALTER TABLE vehiculos
  ADD COLUMN documentos_origen text CHECK (documentos_origen IN ('empresa', 'plataforma')),
  ADD COLUMN documentos_verificado_at timestamptz,
  ADD COLUMN documentos_resultado text CHECK (documentos_resultado IN ('ok', 'otro_propietario', 'sin_datos'));

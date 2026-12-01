-- Control del activo: lo que la empresa necesita saber de cada vehículo como propietaria, además de sus comparendos.
-- Ficha del activo (marca, línea, VIN, entrega, valor), estado en el inventario, siniestros declarados,
-- mantenimientos y lecturas del odómetro. Por regla del proyecto no se guardan personas: un siniestro registra
-- cuántos heridos y fallecidos hubo, nunca quiénes; el conductor, si se sabe, va por su código interno.

ALTER TABLE vehiculos
  ADD COLUMN marca text CHECK (length(marca) BETWEEN 1 AND 40),
  ADD COLUMN linea text CHECK (length(linea) BETWEEN 1 AND 60),
  ADD COLUMN vin text CHECK (vin ~ '^[A-HJ-NPR-Z0-9]{17}$'),
  ADD COLUMN entregado date,
  ADD COLUMN valor_activo numeric(14, 2) CHECK (valor_activo >= 0),
  -- Estado del vehículo en el inventario de la empresa. 'activo' es el de siempre; los demás los marca una persona
  -- al conciliar, sobre todo los que el registro de tránsito ya no muestra a nombre de la empresa.
  ADD COLUMN estado_activo text NOT NULL DEFAULT 'activo' CHECK (estado_activo IN ('activo', 'por_aclarar', 'vendido', 'traspasado', 'baja')),
  ADD COLUMN estado_nota text CHECK (length(estado_nota) <= 300),
  ADD COLUMN estado_desde date,
  ADD COLUMN estado_at timestamptz,
  ADD COLUMN estado_por integer REFERENCES users (id);

-- Siniestros que declara el locatario, la aseguradora o la propia empresa. Los niveles siguen la pirámide de la
-- metodología del PESV (Res. 40595 de 2022): solo daños, heridos leves, heridos graves, fatalidad; más hurto.
CREATE TABLE siniestros (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL CHECK (placa ~ '^[A-Z0-9]{4,8}$'),
  ocurrido date NOT NULL,
  municipio text CHECK (length(municipio) <= 80),
  tipo text NOT NULL CHECK (tipo IN ('solo_danos', 'heridos_leves', 'heridos_graves', 'fatalidad', 'hurto', 'otro')),
  heridos integer NOT NULL DEFAULT 0 CHECK (heridos BETWEEN 0 AND 500),
  fallecidos integer NOT NULL DEFAULT 0 CHECK (fallecidos BETWEEN 0 AND 500),
  -- Si el vehículo iba en un desplazamiento laboral del locatario; lo declara el locatario, puede no saberse.
  laboral boolean,
  conductor text CHECK (conductor ~ '^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$'),
  costo_directo numeric(14, 2) CHECK (costo_directo >= 0),
  costo_indirecto numeric(14, 2) CHECK (costo_indirecto >= 0),
  indemnizado numeric(14, 2) CHECK (indemnizado >= 0),
  reclamo text NOT NULL DEFAULT 'sin_reclamo' CHECK (reclamo IN ('sin_reclamo', 'en_tramite', 'pagado', 'negado')),
  origen text NOT NULL CHECK (origen IN ('locatario', 'aseguradora', 'empresa')),
  nota text CHECK (length(nota) <= 300),
  created_at timestamptz NOT NULL DEFAULT now(),
  created_by integer REFERENCES users (id),
  updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX siniestros_placa_idx ON siniestros (empresa_id, placa, ocurrido DESC);

-- Mantenimientos que hace el taller o el locatario: alimentan la hoja de vida del vehículo.
CREATE TABLE mantenimientos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL CHECK (placa ~ '^[A-Z0-9]{4,8}$'),
  fecha date NOT NULL,
  kilometraje integer CHECK (kilometraje BETWEEN 0 AND 5000000),
  tipo text NOT NULL CHECK (tipo IN ('preventivo', 'correctivo')),
  descripcion text CHECK (length(descripcion) <= 300),
  taller text CHECK (length(taller) <= 80),
  costo numeric(14, 2) CHECK (costo >= 0),
  origen text NOT NULL DEFAULT 'empresa' CHECK (origen IN ('empresa', 'archivo', 'api')),
  created_at timestamptz NOT NULL DEFAULT now(),
  created_by integer REFERENCES users (id)
);
CREATE INDEX mantenimientos_placa_idx ON mantenimientos (empresa_id, placa, fecha DESC);
-- Una misma fila cargada dos veces desde el archivo no se duplica.
CREATE UNIQUE INDEX mantenimientos_unico_idx ON mantenimientos (empresa_id, placa, fecha, tipo, coalesce(descripcion, ''));

-- Lecturas del odómetro: una por vehículo y día. Sin kilometraje no se puede medir la siniestralidad.
CREATE TABLE lecturas_odometro (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL CHECK (placa ~ '^[A-Z0-9]{4,8}$'),
  leido date NOT NULL,
  kilometraje integer NOT NULL CHECK (kilometraje BETWEEN 0 AND 5000000),
  origen text NOT NULL CHECK (origen IN ('empresa', 'archivo', 'mantenimiento', 'api')),
  created_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (empresa_id, placa, leido)
);

-- Plan Estratégico de Seguridad Vial (Res. 40595 de 2022): configuración de la organización, avance de los 24 pasos
-- por año, metas, plan anual de trabajo, mediciones manuales de indicadores y hallazgos con su acción. Los
-- responsables van por cargo, nunca por nombre: el PESV se opera por roles.

CREATE TABLE pesv_config (
  empresa_id integer PRIMARY KEY REFERENCES empresas (id),
  misionalidad smallint NOT NULL DEFAULT 2 CHECK (misionalidad IN (1, 2)),
  conductores integer NOT NULL DEFAULT 0 CHECK (conductores BETWEEN 0 AND 1000000),
  colaboradores integer NOT NULL DEFAULT 0 CHECK (colaboradores BETWEEN 0 AND 1000000),
  contratistas integer NOT NULL DEFAULT 0 CHECK (contratistas BETWEEN 0 AND 1000000),
  -- Vehículos que cuenta el PESV de la organización. Nulo: los de la flota en el inventario.
  vehiculos integer CHECK (vehiculos BETWEEN 0 AND 1000000),
  cargo_lider text CHECK (length(cargo_lider) <= 120),
  updated_at timestamptz NOT NULL DEFAULT now(),
  updated_by integer REFERENCES users (id)
);

CREATE TABLE pesv_pasos (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  anio integer NOT NULL CHECK (anio BETWEEN 2022 AND 2100),
  paso integer NOT NULL CHECK (paso BETWEEN 1 AND 24),
  estado text NOT NULL DEFAULT 'pendiente' CHECK (estado IN ('pendiente', 'en_curso', 'cumplido', 'no_aplica')),
  evidencia text CHECK (length(evidencia) <= 600),
  responsable text CHECK (length(responsable) <= 120),
  revisado date,
  updated_at timestamptz NOT NULL DEFAULT now(),
  updated_by integer REFERENCES users (id),
  PRIMARY KEY (empresa_id, anio, paso)
);

CREATE TABLE pesv_metas (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  anio integer NOT NULL CHECK (anio BETWEEN 2022 AND 2100),
  descripcion text NOT NULL CHECK (length(descripcion) BETWEEN 3 AND 300),
  indicador integer CHECK (indicador BETWEEN 1 AND 13),
  alcanzada boolean,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX pesv_metas_idx ON pesv_metas (empresa_id, anio);

CREATE TABLE pesv_actividades (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  anio integer NOT NULL CHECK (anio BETWEEN 2022 AND 2100),
  paso integer CHECK (paso BETWEEN 1 AND 24),
  tipo text NOT NULL DEFAULT 'general' CHECK (tipo IN ('general', 'formacion', 'mantenimiento', 'inspeccion', 'comunicacion', 'simulacro', 'auditoria')),
  descripcion text NOT NULL CHECK (length(descripcion) BETWEEN 3 AND 300),
  responsable text CHECK (length(responsable) <= 120),
  programada date NOT NULL,
  ejecutada date,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX pesv_actividades_idx ON pesv_actividades (empresa_id, anio, programada);

-- Mediciones de los indicadores que el sistema no puede calcular (jornada, velocidad, preoperacionales, cobertura de
-- formación, riesgos). `periodo`: 'A' para el año, 'T1'..'T4' o 'M01'..'M12'.
CREATE TABLE pesv_mediciones (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  anio integer NOT NULL CHECK (anio BETWEEN 2022 AND 2100),
  indicador integer NOT NULL CHECK (indicador BETWEEN 1 AND 13),
  periodo text NOT NULL CHECK (periodo ~ '^(A|T[1-4]|M(0[1-9]|1[0-2]))$'),
  numerador numeric(16, 2) NOT NULL CHECK (numerador >= 0),
  denominador numeric(16, 2) CHECK (denominador >= 0),
  nota text CHECK (length(nota) <= 300),
  updated_at timestamptz NOT NULL DEFAULT now(),
  updated_by integer REFERENCES users (id),
  PRIMARY KEY (empresa_id, anio, indicador, periodo)
);

CREATE TABLE pesv_hallazgos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  anio integer NOT NULL CHECK (anio BETWEEN 2022 AND 2100),
  origen text NOT NULL CHECK (origen IN ('auditoria', 'inspeccion', 'siniestro', 'otro')),
  descripcion text NOT NULL CHECK (length(descripcion) BETWEEN 3 AND 400),
  accion text CHECK (length(accion) <= 400),
  responsable text CHECK (length(responsable) <= 120),
  vence date,
  cerrado date,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX pesv_hallazgos_idx ON pesv_hallazgos (empresa_id, anio);

-- Multiempresa: cada empresa (por NIT) tiene sus usuarios, su flota y sus comparendos, aislados de las demás.
-- Un usuario sin empresa es de la plataforma y puede ver cualquiera.
CREATE TABLE empresas (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  nit text NOT NULL UNIQUE CHECK (nit ~ '^[0-9]{6,12}$'),
  nombre text NOT NULL CHECK (length(nombre) BETWEEN 2 AND 160),
  activa boolean NOT NULL DEFAULT true,
  creada_por integer REFERENCES users (id),
  created_at timestamptz NOT NULL DEFAULT now(),
  consultada_at timestamptz
);

-- Los comparendos cargados hasta hoy son todos de un mismo titular.
INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'BANCOLOMBIA S.A.');

ALTER TABLE users ADD COLUMN empresa_id integer REFERENCES empresas (id);
ALTER TABLE comparendos ADD COLUMN empresa_id integer REFERENCES empresas (id);
UPDATE comparendos SET empresa_id = (SELECT id FROM empresas WHERE nit = '890903938');
ALTER TABLE comparendos ALTER COLUMN empresa_id SET NOT NULL;
CREATE INDEX comparendos_empresa_idx ON comparendos (empresa_id);
-- El mismo número de comparendo podría estar en dos empresas; dentro de una empresa es único.
ALTER TABLE comparendos DROP CONSTRAINT comparendos_numero_key;
ALTER TABLE comparendos ADD CONSTRAINT comparendos_empresa_numero_key UNIQUE (empresa_id, numero);

-- Flota: las placas que la empresa pide vigilar.
CREATE TABLE vehiculos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL CHECK (placa ~ '^[A-Z0-9]{4,8}$'),
  created_at timestamptz NOT NULL DEFAULT now(),
  consultada_at timestamptz,
  UNIQUE (empresa_id, placa)
);
INSERT INTO vehiculos (empresa_id, placa) SELECT DISTINCT empresa_id, placa FROM comparendos WHERE placa ~ '^[A-Z0-9]{4,8}$';

-- Cartera: todo comparendo que la fuente oficial registra para la flota o el NIT de la empresa,
-- tenga o no derecho de petición. `figura` dice si apareció en la última consulta.
CREATE TABLE cartera (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numero text NOT NULL,
  placa text,
  secretaria text,
  codigo_infraccion text,
  fecha_comparendo date,
  fecha_notificacion date,
  estado_comparendo text,
  estado_cartera text,
  valor numeric(14, 2),
  valor_pagar numeric(14, 2),
  valor_infraccion numeric(14, 2),
  numero_resolucion text,
  nro_coactivo text,
  origen text NOT NULL DEFAULT 'placa',
  figura boolean NOT NULL DEFAULT true,
  primera_vez timestamptz NOT NULL DEFAULT now(),
  ultima_vez timestamptz NOT NULL DEFAULT now(),
  dejo_de_figurar_at timestamptz,
  UNIQUE (empresa_id, numero)
);
CREATE INDEX cartera_empresa_idx ON cartera (empresa_id, figura);
CREATE INDEX cartera_placa_idx ON cartera (empresa_id, placa);

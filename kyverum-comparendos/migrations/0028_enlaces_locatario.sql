-- Portal del locatario: la empresa le comparte a su cliente un enlace de solo lectura con los comparendos atribuidos
-- a un contrato. El locatario no tiene cuenta ni se guarda quién es: solo la huella del enlace, su vigencia y su uso.
CREATE TABLE enlaces_locatario (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  referencia text NOT NULL,
  prefijo text NOT NULL,
  huella text NOT NULL UNIQUE,
  vence timestamptz NOT NULL,
  revocado_at timestamptz,
  creado_por integer REFERENCES users (id),
  created_at timestamptz NOT NULL DEFAULT now(),
  ultimo_uso timestamptz,
  usos integer NOT NULL DEFAULT 0
);
CREATE INDEX enlaces_locatario_contrato_idx ON enlaces_locatario (empresa_id, referencia);

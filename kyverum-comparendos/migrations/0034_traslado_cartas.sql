-- La carta de cambio de infractor que se genera en la plataforma queda guardada y unida al trámite de cada
-- comparendo, para abrirla de nuevo al registrar o radicar la solicitud. Lleva el nombre y el documento del
-- conductor: el PDF se guarda cifrado (AES-256-GCM con PII_KEY), solo lo abre quien gestiona y cada lectura queda
-- en auditoría (Ley 1581/2012). Los datos del conductor no se guardan sueltos en ninguna columna.
CREATE TABLE traslado_cartas (
  id serial PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numeros text[] NOT NULL CHECK (cardinality(numeros) BETWEEN 1 AND 40),
  pdf bytea NOT NULL,
  creado_por integer REFERENCES users (id),
  creado_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX traslado_cartas_numeros ON traslado_cartas USING gin (numeros);
CREATE INDEX traslado_cartas_empresa ON traslado_cartas (empresa_id, id DESC);

ALTER TABLE traslados ADD COLUMN carta_id integer REFERENCES traslado_cartas (id) ON DELETE SET NULL;

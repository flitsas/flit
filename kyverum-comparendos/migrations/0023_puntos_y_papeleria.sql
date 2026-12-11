-- Coordenadas y velocidad máxima de cada ubicación autorizada: con ellas se arma el análisis de puntos de fotodetección.
ALTER TABLE camaras_autorizadas
  ADD COLUMN latitud double precision,
  ADD COLUMN longitud double precision,
  ADD COLUMN velocidad text;

-- Papelería de cada empresa para sus derechos de petición: membrete, firma y una línea de pie de página.
CREATE TABLE empresa_papeleria (
  empresa_id integer PRIMARY KEY REFERENCES empresas (id),
  membrete bytea CHECK (octet_length(membrete) <= 500000),
  firma bytea CHECK (octet_length(firma) <= 500000),
  pie text NOT NULL DEFAULT '' CHECK (length(pie) <= 200),
  updated_at timestamptz NOT NULL DEFAULT now(),
  updated_by integer REFERENCES users (id)
);

-- Resumen diario por correo: quién lo recibe y qué se envió cada día a cada empresa.
ALTER TABLE users ADD COLUMN alertas boolean NOT NULL DEFAULT false;

CREATE TABLE resumenes_enviados (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  dia date NOT NULL,
  destinatarios integer NOT NULL,
  tareas integer NOT NULL,
  created_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (empresa_id, dia)
);

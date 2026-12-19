-- Insistencias: cada vez que la empresa reitera un derecho de petición que venció sin respuesta.
CREATE TABLE peticion_insistencias (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  peticion_id integer NOT NULL REFERENCES peticiones (id) ON DELETE CASCADE,
  fecha date NOT NULL,
  canal text NOT NULL,
  registrado_por integer REFERENCES users (id),
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX peticion_insistencias_peticion_idx ON peticion_insistencias (peticion_id);

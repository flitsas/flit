-- Dos fuentes más de pago: los cursos pedagógicos aplicados que la verificación trae por empresa (un curso aplicado
-- a un comparendo es un pago con descuento) y los pagos que la propia empresa registra.
CREATE TABLE cursos (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numero text NOT NULL,
  curso text NOT NULL,
  fecha date,
  estado text,
  ciudad text,
  centro text,
  PRIMARY KEY (empresa_id, numero, curso)
);
CREATE INDEX cursos_fecha_idx ON cursos (empresa_id, fecha);

CREATE TABLE pagos_registrados (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  numero text NOT NULL,
  fecha date,
  valor numeric(14, 2),
  registrado_por integer REFERENCES users (id),
  created_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (empresa_id, numero)
);

-- Un comparendo está pagado si la empresa lo registró, si tiene un curso aplicado o si la fuente de pagos lo dice.
CREATE FUNCTION pago_conocido(empresa integer, comparendo text) RETURNS boolean LANGUAGE sql STABLE AS $$
  SELECT EXISTS (SELECT 1 FROM pagos_registrados p WHERE p.empresa_id = empresa AND p.numero = comparendo)
      OR EXISTS (SELECT 1 FROM cursos c WHERE c.empresa_id = empresa AND c.numero = comparendo AND lower(c.estado) = 'aplicado')
$$;

-- Un derecho de petición enviado debe salir siempre con la papelería (membrete, firma, pie) del momento del envío, igual
-- que ya conserva a su firmante. Antes tomaba la plantilla de hoy: un documento del 3/10 salía con una firma cargada
-- después, sobre el nombre del firmante de entonces. La papelería se guarda por versiones (una por contenido distinto)
-- y cada documento enviado apunta a la suya. La insistencia registrada guarda su radicado.
CREATE TABLE papeleria_versiones (
  id serial PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id) ON DELETE CASCADE,
  huella text NOT NULL,
  membrete bytea CHECK (octet_length(membrete) <= 500000),
  firma bytea CHECK (octet_length(firma) <= 500000),
  pie text NOT NULL DEFAULT '' CHECK (length(pie) <= 200),
  created_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (empresa_id, huella)
);

ALTER TABLE peticiones ADD COLUMN papeleria_id integer REFERENCES papeleria_versiones (id);
ALTER TABLE peticion_insistencias ADD COLUMN radicado text CHECK (length(radicado) <= 60);

-- Documentos ya enviados: solo se congela lo que se puede probar. Si la empresa nunca tuvo papelería, salieron sin ella;
-- si su papelería no cambió después del envío, salieron con la actual. Los demás quedan sin versión y siguen tomando
-- la de hoy, como antes (no se inventa una papelería que no consta).
INSERT INTO papeleria_versiones (empresa_id, huella)
SELECT DISTINCT p.empresa_id, md5('||') FROM peticiones p
WHERE p.estado = 'enviado' AND NOT EXISTS (SELECT 1 FROM empresa_papeleria ep WHERE ep.empresa_id = p.empresa_id)
ON CONFLICT (empresa_id, huella) DO NOTHING;
UPDATE peticiones p SET papeleria_id = v.id FROM papeleria_versiones v
WHERE p.estado = 'enviado' AND p.papeleria_id IS NULL AND v.empresa_id = p.empresa_id AND v.huella = md5('||')
  AND NOT EXISTS (SELECT 1 FROM empresa_papeleria ep WHERE ep.empresa_id = p.empresa_id);

INSERT INTO papeleria_versiones (empresa_id, huella, membrete, firma, pie)
SELECT ep.empresa_id, md5(coalesce(encode(ep.membrete, 'hex'), '') || '|' || coalesce(encode(ep.firma, 'hex'), '') || '|' || ep.pie), ep.membrete, ep.firma, ep.pie
FROM empresa_papeleria ep
WHERE EXISTS (SELECT 1 FROM peticiones p WHERE p.empresa_id = ep.empresa_id AND p.estado = 'enviado' AND p.enviado_at >= ep.updated_at)
ON CONFLICT (empresa_id, huella) DO NOTHING;
UPDATE peticiones p SET papeleria_id = v.id
FROM empresa_papeleria ep JOIN papeleria_versiones v ON v.empresa_id = ep.empresa_id
  AND v.huella = md5(coalesce(encode(ep.membrete, 'hex'), '') || '|' || coalesce(encode(ep.firma, 'hex'), '') || '|' || ep.pie)
WHERE p.estado = 'enviado' AND p.papeleria_id IS NULL AND p.empresa_id = ep.empresa_id AND p.enviado_at >= ep.updated_at;

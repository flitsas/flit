-- SOLO DESARROLLO LOCAL (base flit_iruc_e2e). NO aplicar en QA ni PDN.
-- Registra el cliente OIDC publico "iruc" (client_id = codigo de producto, como OidcClientSync para tramites, etc.).
-- OidcClientSync solo recorre ProductCodes.All, que NO incluye "iruc": sin esta fila el hub no puede iniciar el login.
-- Requiere que core-api ya haya migrado la base (tablas identity.oidc_applications y platform.*).
-- Idempotente. Uso:
--   psql -h 127.0.0.1 -U postgres -d flit_iruc_e2e -v ON_ERROR_STOP=1 -v iruc_url=http://127.0.0.1:4040 \
--        [-v tenant_tax_id=9000000001] -f dev-iruc-identidad.sql

\if :{?iruc_url} \else \set iruc_url http://127.0.0.1:4040 \endif

-- 1. Cliente OIDC publico, authorization code + PKCE + refresh (mismos permisos que ProductClient()).
INSERT INTO identity.oidc_applications
    (id, client_id, display_name, client_type, consent_type, concurrency_token,
     permissions, redirect_uris, post_logout_redirect_uris, requirements)
SELECT gen_random_uuid(), 'iruc', 'iruc', 'public', 'implicit', gen_random_uuid()::text,
       '["ept:authorization","ept:token","ept:end_session","gt:authorization_code","gt:refresh_token","rst:code","scp:email","scp:profile","scp:offline_access"]',
       '["' || :'iruc_url' || '/auth/callback"]',
       '["' || :'iruc_url' || '/"]',
       '["ft:pkce"]'
WHERE NOT EXISTS (SELECT 1 FROM identity.oidc_applications WHERE client_id = 'iruc');

UPDATE identity.oidc_applications
   SET redirect_uris = '["' || :'iruc_url' || '/auth/callback","https://oauth.pstmn.io/v1/callback"]',
       post_logout_redirect_uris = '["' || :'iruc_url' || '/"]'
 WHERE client_id = 'iruc';

-- 2. Catalogo de productos (la FK de tenant_products lo exige). Columnas: DDL 119-HU12958-platform-products.sql.
INSERT INTO platform.products (code, name, icon, status, sort_order)
VALUES ('iruc', 'IRUC', 'file-text', 'active', 50)
ON CONFLICT (code) DO NOTHING;

-- 3. Habilitar IRUC para un tenant (ADR-0063), solo si se pasa -v tenant_tax_id=<NIT>. Por defecto el SuperAdmin demo
--    (demo@flit.local, tenant NIT 9000000001) NO lo necesita: el SuperAdmin entra a todo producto (OidcPrincipalFactory).
\if :{?tenant_tax_id}
INSERT INTO platform.tenant_products (tenant_id, product_code, enabled, notes)
SELECT t.id, 'iruc', true, 'Dev local IRUC (Epica #14780)'
  FROM identity.tenants t WHERE t.tax_id = :'tenant_tax_id'
ON CONFLICT (tenant_id, product_code) DO UPDATE SET enabled = true;
\endif

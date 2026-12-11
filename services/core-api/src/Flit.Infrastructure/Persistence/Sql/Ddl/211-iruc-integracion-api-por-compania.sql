-- =============================================================================
-- Épica #14780 (IRUC) — integración de API de consultas ligada a una compañía (tipo 'iruc').
-- Migración: 20261204130000_Epica14780_IrucIntegracionApi.
--
-- Qué hace:
--   1. Permite el tipo 'iruc' en integrations.external_clients (la compañía es obligatoria, como en persona_natural,
--      ck_external_clients_company_por_tipo de la DDL 162).
--
-- El alcance external.iruc.consultas no se guarda en una columna nueva: viaja en scopes (jsonb) y solo lo acepta el
-- tipo 'iruc' (ExternalScopes.EsValidoPara). Idempotente: se reemplaza la restricción por su nueva versión.
-- =============================================================================

ALTER TABLE integrations.external_clients DROP CONSTRAINT IF EXISTS ck_external_clients_tipo;
ALTER TABLE integrations.external_clients
    ADD CONSTRAINT ck_external_clients_tipo CHECK (tipo IN ('externa', 'persona_natural', 'iruc'));

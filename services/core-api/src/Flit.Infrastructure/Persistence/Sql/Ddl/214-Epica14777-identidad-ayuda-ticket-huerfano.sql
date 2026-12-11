-- =============================================================================
-- Épica #14777 — corrección de revisión: Bug creado en ADO cuyo id no alcanzó a guardarse.
-- Migración EF: 20261211110000_Epica14777_IdentidadAyudaTicketHuerfano. Aditiva e idempotente (no toca el DDL 213 ya aplicado).
--
-- ticket_orphan_id: id del work item (Bug) que el despacho creó en el proyecto de soporte pero cuyo guardado en ticket_id falló. Con
-- él el despacho NO vuelve a crear un Bug para esa solicitud: lo reutiliza (y lo promueve a ticket_id). NULL en lo normal.
-- =============================================================================

ALTER TABLE tramites.identity_help_requests
    ADD COLUMN IF NOT EXISTS ticket_orphan_id integer NULL;

COMMENT ON COLUMN tramites.identity_help_requests.ticket_orphan_id IS
    'Bug ya creado en ADO cuyo id no se pudo guardar en ticket_id; impide crear un segundo Bug. NULL en lo normal.';

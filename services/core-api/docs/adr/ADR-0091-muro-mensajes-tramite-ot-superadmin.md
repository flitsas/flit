# ADR-0091: Muro de mensajes por trámite (OT – Super Admin), configuración global y despacho SMTP multi-destinatario

- **Estado:** Propuesto
- **Fecha:** 2026-12-14
- **Contexto:** Épica #14775 — `[ Tramites ] Muro de mensajes por tramite (OT - Super Admin)`
- **Autores:** architecture-agent (FLIT 2.0) — aprobación definitiva exclusiva del Líder Técnico humano.

## Contexto

La coordinación operativa entre los organismos de tránsito (OT) y Super Admin / Ops sobre un trámite radicado ocurre actualmente por canales externos (correo suelto, WhatsApp), sin quedar anclada al radicado. Se requiere incorporar un muro de mensajes visible exclusivamente para OT y Super Admin, con:

1. Parametrización general en Administración (correos del Super Admin, correos por organismo y límite de caracteres por mensaje), sin configuración por trámite.
2. Edición de mensajes conservando todas las versiones anteriores («editado» + «ver original»), visible para ambos lados y sin borrado.
3. Notificación por correo institucional FLIT (SMTP) al otro lado al publicar, con uno o varios destinatarios en el campo `Para` (`To`) y enlace profundo al trámite, garantizando que un fallo de correo nunca pierda el mensaje y se reintente en segundo plano sin duplicar.

Se deben decidir tres puntos estructurales: (A) aislamiento de la configuración general respecto a `tenant_id`, (B) modelo de persistencia de ediciones y (C) mecanismo de envío multi-destinatario con tolerancia a fallos.

## Alternativas evaluadas

### A. Persistencia de la configuración general de mensajes

1. **Opción A1 (Elegida) — Tablas globales de plataforma en schema `admin` sin `tenant_id` ni RLS:** `admin.procedure_message_settings` (singleton con índice único sobre `(true)`) y `admin.transit_office_message_recipients` (1:1 contra `catalogs.transit_offices`).
   - *Pros:* Alineada con el precedente establecido en `admin.dr_flit_settings` (DDL 207), `admin.quipux_settings` (DDL 32) y `admin.notification_test_settings` (DDL 67); permite parametrizar correos incluso para organismos del catálogo que todavía no tienen tenant OT activo; un único punto de verdad para toda la plataforma.
   - *Contras:* Excepción explícita a la regla A4/A10 de `db-schema-validator` (justificada aquí como configuración global de plataforma exclusiva de `SuperAdmin`).
2. **Opción A2 — Almacenar correos en `admin.transit_office_profiles` y `appsettings.json`:**
   - *Pros:* Reutiliza una tabla existente.
   - *Contras:* Deja fuera organismos sin perfil OT propio y obliga a redesplegar para cambiar correos del Super Admin o el límite de caracteres.
3. **Opción A3 — Configuración por `tenant_id` en `admin.tenant_operational_policies`:**
   - *Pros:* Cumple A4/A10 automáticamente.
   - *Contras:* Contradice la regla de negocio #4/#5 de la Épica #14775 (la configuración es general de plataforma, no por empresa gestora ni por trámite).

### B. Modelo de historial de ediciones

1. **Opción B1 (Elegida) — Tabla hija append-only `tramites.procedure_instance_message_revisions`:**
   - *Pros:* Cada edición conserva `revision_number`, `previous_body`, `previous_recorded_at`, `edited_at` y `edited_by` con integridad referencial, orden determinista e inmutabilidad real; fácil de consultar y auditar.
   - *Contras:* Una tabla adicional y un `JOIN` simple al leer el hilo.
2. **Opción B2 — Arreglo `jsonb` dentro de `tramites.procedure_instance_messages`:**
   - *Pros:* Una sola tabla.
   - *Contras:* Menor control estructural de concurrencia y restricciones de esquema sobre cada revisión; dificulta consultas analíticas o de auditoría.

### C. Envío de avisos por correo con múltiples destinatarios en `Para` (`To`)

1. **Opción C1 (Elegida) — Tabla de despacho `tramites.procedure_message_email_dispatches` (`UNIQUE(message_id)`) + worker con `lease_until` + `AdditionalToEmails` en `EmailMessage`/`TrabajoCorreo`/`SmtpEmailSender`:**
   - *Pros:* La escritura del mensaje y su despacho ocurren en una sola transacción (el mensaje nunca se pierde); el `UNIQUE(message_id)` y el arrendamiento `lease_until` (mismo patrón que `IdentityHelpDispatchProcessor`, DDL 213) garantizan cero duplicados; el estado `omitido` con `failure_reason='sin_destinatario_configurado'` cumple la regla de negocio #9; `AdditionalToEmails` es aditivo y retrocompatible con todos los envíos existentes, manteniendo un único correo institucional FLIT (`PlatformTenants.Plataforma` -> `flit_smtp`) con todos los destinatarios en `MimeMessage.To`.
   - *Contras:* Introduce un `BackgroundService` adicional en `core-api` (liviano, patrón ya estándar en `InfrastructureExtensions`).
2. **Opción C2 — Enviar un correo individual por cada destinatario:**
   - *Pros:* No toca `EmailMessage` ni `SmtpEmailSender`.
   - *Contras:* No cumple el requerimiento explícito de la Épica #14775 («El campo Para admite uno o varios destinatarios») e impide que los destinatarios del mismo lado vean a quién más llegó el aviso.
3. **Opción C3 — Envío síncrono dentro del `POST /messages`:**
   - *Pros:* Sin tabla ni worker.
   - *Contras:* Acopla la publicación a la disponibilidad del bus/SMTP y viola la regla de negocio #8 (reintento en segundo plano sin perder el mensaje).

## Decisión

Adoptar **A1 + B1 + C1**:
- Tablas globales `admin.procedure_message_settings` (singleton) y `admin.transit_office_message_recipients` (por `catalogs.transit_offices`), con `row_version` y `trg_audit_log`, documentando la excepción a `tenant_id`/RLS por ser parametrización global exclusiva de `SuperAdmin`.
- Tablas de dominio `tramites.procedure_instance_messages`, `tramites.procedure_instance_message_revisions` y `tramites.procedure_message_email_dispatches` con `tenant_id`, RLS `tenant_isolation`, `row_version`, triggers de auditoría y comentarios `@pii:*` (Ley 1581).
- Extensión aditiva `AdditionalToEmails` en `EmailMessage` / `TrabajoCorreo` / `SmtpEmailSender` y plantilla registrada `"tramites.muro-mensaje"` en `NotificationTemplateCatalog`, enviada siempre por `PlatformTenants.Plataforma` (`flit_smtp`).

## Consecuencias

- **Positivas:** Cero pérdida de mensajes ante fallos de correo; trazabilidad completa de ediciones; cumplimiento de Habeas Data (sin PII en logs de aplicación); separación estricta de permisos entre `SuperAdmin`, `OT` y usuarios de empresa gestora.
- **Riesgos y mitigaciones:** En entornos multi-réplica, el worker utiliza `lease_until` + actualización condicional y `UNIQUE(message_id)` para evitar dobles envíos. Las tablas de configuración global se protegen estrictamente con `SuperAdminPolicy` en API y regla `superAdminOnly` en frontend.

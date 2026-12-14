# Diseño Técnico — Épica #14775: Muro de mensajes por trámite (OT – Super Admin)

> **Estado:** Diseño técnico aprobado localmente en plan de sesión (2026-12-14).
> **ADR asociado:** `services/core-api/docs/adr/ADR-0091-muro-mensajes-tramite-ot-superadmin.md` (estado `Propuesto`).

## 1. Arquitectura de componentes

| Capa | Proyecto / Ruta | Responsabilidad |
|---|---|---|
| Base de datos | `Flit.Infrastructure/Persistence/Sql/Ddl/217-*.sql`, `218-*.sql` + migraciones EF | Tablas de configuración global (`admin.*`), hilo, revisiones append-only y cola de avisos (`tramites.*`) |
| Dominio Admin | `Flit.Admin.Domain/ProcedureMessages/` | Validación/normalización de listas de correo, límites (`1..5000`), puerto `IProcedureMessageSettingsRepository` |
| Aplicación Admin | `Flit.Admin.Application/ProcedureMessages/` | `GetProcedureMessageSettingsHandler`, `UpdateProcedureMessageSettingsHandler` |
| Dominio Trámites | `Flit.Tramites.Domain/ProcedureMessages/` | Vocabularios (`ProcedureMessageAuthorSide`, `ProcedureMessageDispatchStatus`), modelos y puerto `IProcedureMessageRepository` |
| Aplicación Trámites | `Flit.Tramites.Application/UseCases/ProcedureMessages/` | `ListProcedureMessagesHandler`, `PublishProcedureMessageHandler`, `EditProcedureMessageHandler` |
| Notificaciones / SMTP | `Flit.Modules.Security.Domain`, `Flit.Modules.Notificaciones`, `Flit.Identity.Infrastructure`, `Flit.Infrastructure/Messaging/` | `AdditionalToEmails` en `EmailMessage`/`TrabajoCorreo`/`SmtpEmailSender`, plantilla `tramites.muro-mensaje`, `ProcedureMessageEmailComposer`, `ProcedureMessageEmailDispatcher`, `ProcedureMessageEmailDispatchProcessor` |
| API | `Flit.Api/Endpoints/SuperAdmin/`, `Flit.Api/Endpoints/AdminOtProcedureMessagesEndpoints.cs` | 8 endpoints REST protegidos por `SuperAdminPolicy` y `OtModulePolicy` + `OtProcedureOutOfScopeFilter` |
| Contrato | `contracts/openapi/core-api.v1.yaml` | Definición OpenAPI 3.1 con marcas `x-pii` |
| Frontend | `frontend/components/tramites/mensajes/`, `frontend/components/admin/plataforma/`, `frontend/app/admin/plataforma/configuracion-mensajes/` | Componente compartido `TramiteMuroMensajesCard`, vista admin con `EncabezadoFiltrable`/`useTablaFiltros`, integración OT y Super Admin + deep links |

## 2. Diagrama de secuencia (publicación y aviso asíncrono)

```mermaid
sequenceDiagram
    autonumber
    participant UI as "UI Muro (OT / SuperAdmin)"
    participant API as "Flit.Api"
    participant UseCase as "PublishProcedureMessageHandler"
    participant DB as "PostgreSQL"
    participant Worker as "ProcedureMessageEmailDispatchProcessor"
    participant Sender as "CorreoPorBusEmailSender / SmtpEmailSender"

    UI->>API: "POST .../messages { body }"
    API->>UseCase: "PublishAsync(caller, instanceId, body)"
    UseCase->>DB: "Valida acceso OT/SA, transit_office_id, max_characters y destinatarios contraparte"
    UseCase->>DB: "TX única: INSERT message + INSERT dispatch (pendiente | omitido)"
    DB-->>UseCase: "Commit OK"
    UseCase-->>UI: "201 Created (mensaje visible en el hilo)"
    Worker->>DB: "Reclama despachos pendiente/fallido vencidos (lease_until)"
    Worker->>Sender: "SendAsync(Plataforma/flit_smtp, To=recipients[0], AdditionalTo=recipients[1..])"
    Sender-->>Worker: "Queued/Sent o Failed(Outcome)"
    Worker->>DB: "Marca encolado/enviado o reprograma backoff sin duplicar"
```

## 3. Contratos API

| Método | Ruta | Policy | Propósito |
|---|---|---|---|
| `GET` | `/api/v1/superadmin/procedure-message-settings` | `SuperAdminPolicy` | Lee correos Super Admin, `maxCharacters` y tabla de organismos activos con correos |
| `PUT` | `/api/v1/superadmin/procedure-message-settings` | `SuperAdminPolicy` | Actualiza configuración general y correos por organismo + auditoría |
| `GET` | `/api/v1/admin/ot/client-procedures/{id}/messages` | `OtModulePolicy` (no `ot_caja`) | Lista hilo, revisiones y metadata del muro para el OT titular (o SuperAdmin con `?transitOfficeId=`) |
| `POST` | `/api/v1/admin/ot/client-procedures/{id}/messages` | `OtModulePolicy` (no `ot_caja`) | Publica mensaje del lado `OT` (o `SUPER_ADMIN` si el caller es SuperAdmin) |
| `PATCH` | `/api/v1/admin/ot/client-procedures/{id}/messages/{messageId}` | `OtModulePolicy` (no `ot_caja`) | Edita mensaje propio conservando revisión anterior |
| `GET` | `/api/v1/superadmin/tramites/instances/{id}/messages` | `SuperAdminPolicy` | Lista hilo espejo desde Operación `/tramites` |
| `POST` | `/api/v1/superadmin/tramites/instances/{id}/messages` | `SuperAdminPolicy` | Publica mensaje del lado `SUPER_ADMIN` |
| `PATCH` | `/api/v1/superadmin/tramites/instances/{id}/messages/{messageId}` | `SuperAdminPolicy` | Edita mensaje propio del `SUPER_ADMIN` conservando revisión anterior |

## 4. Seguridad y Habeas Data (Ley 1581)

- **Aislamiento de roles:** los endpoints de Operación viven bajo `/api/v1/superadmin/...` (`SuperAdminPolicy`) y los de OT bajo `/api/v1/admin/ot/...` (`OtModulePolicy` + validación de alcance de organismo y clientes vía `IOtUserClientScopeResolver` + rechazo explícito a rol exclusivo `ot_caja`). `AdminCompany` y `Radicador` nunca tienen ruta válida -> `403`.
- **Autoría inmutable:** `author_side` y `author_user_id` se toman siempre del JWT autenticado, nunca del payload HTTP.
- **PII:** correos configurados (`@pii:medium`), nombre de autor y cuerpo operativo (`@pii:low`) documentados con `COMMENT ON COLUMN` y `x-pii` en OpenAPI. Los logs estructurados registran únicamente `MessageId`, `ProcedureInstanceId`, `DispatchId` y códigos genéricos de error — nunca direcciones de correo ni cuerpo de mensajes.

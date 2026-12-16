# Handoff – HU #15121–#15123 «devolver estado»

**Rama:** `feature/AB-15121-pedir-devolucion-runt`  
**Worktree:** `c:\FLIT 2.0\wt-15121`  
**Base:** `develop` (commit `7abfa840a`)

---

## Commits

| # | Hash | Descripción |
|---|------|-------------|
| 1 | `f17d47a7d` | HU15121: pedir devolucion estado y consultar RUNT |
| 2 | `eb5f195ee` | HU15122: encolar aviso correo FLIT hacia operaciones |
| 3 | `5002bd9a5` | HU15123: decidir la devolucion (super admin) |

---

## Rutas HTTP

| Verbo | Ruta | Rol | Descripción |
|-------|------|-----|-------------|
| `POST` | `/api/v1/tramites/{procedureId}/devolucion-estado` | Organismo (tenant-scoped) | Pide la devolución; consulta RUNT síncrono |
| `GET` | `/api/v1/tramites/{procedureId}/devolucion-estado` | Organismo (tenant-scoped) | Consulta estado de la solicitud |
| `POST` | `/api/v1/admin/tramites/{procedureId}/devolucion-estado/decision` | Super admin (`tramites.devolucion.decidir`) | Aprueba o rechaza |

Header requerido en todos: `X-Tenant-Id`.

---

## Códigos HTTP relevantes

| Scenario | HTTP |
|----------|------|
| Solicitud creada | 201 |
| Solicitud recuperada | 200 |
| Sin solicitud (tramite existe) | 204 |
| Tramite no encontrado | 404 |
| RUNT ya confirmado | 409 (`runt_ya_confirmado_en_envio`) |
| Solicitud ya existe | 409 (`solicitud_devolucion_existente`) |
| Solicitud no pendiente | 409 (`solicitud_devolucion_no_pendiente`) |
| Sin observaciones (pedir) | 422 (`observaciones_requeridas`) |
| Sin observaciones (decidir) | 422 (`observaciones_decision_requeridas`) |
| Estado de trámite no permitido | 422 (`estado_no_permitido_devolucion`) |
| Consulta RUNT fallida | **503** (`consulta_runt_fallida_en_envio`) — cliente puede reintentar |

---

## Dónde se encola el correo (HU #15122)

- **Mecanismo:** `IPlatformOutbox.EnqueueJob(TrabajoCorreo.Tipo = "notificaciones.email.send", version=1, tenantId, trabajoCorreo)`
- **Clase:** `Flit.Infrastructure.Messaging.ReturnRequestNotificationEnqueuer`
- **Template key:** `tramites.devolucion-solicitada`
- **Destino:** `TramitesNotificacionesSettings.OperacionesEmail` (clave appsettings `Tramites:Notificaciones:OperacionesEmail`)
- **Estado en producción:** ⚠️ La clave **no está declarada** en `appsettings.json` ni `appsettings.Production.json` del proyecto `Flit.Api`. Hay que añadirla con el valor `operaciones@flitsas.com` antes de mergear.
- **Comportamiento si falta:** el enqueuer omite el correo con log `Warning` (no falla la solicitud).

---

## Qué falta de la migración HU #15120 (database-agent)

El database-agent debe crear la tabla `tramites.procedure_return_requests` con este contrato mínimo para que la implementación funcione:

```sql
CREATE TABLE tramites.procedure_return_requests (
    id                      UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    procedure_instance_id   UUID        NOT NULL REFERENCES tramites.procedure_instances(id),
    tenant_id               UUID        NOT NULL,
    origin_state            TEXT        NOT NULL CHECK (origin_state IN ('aprobado','asignado')),
    status                  TEXT        NOT NULL DEFAULT 'pendiente'
                                        CHECK (status IN ('pendiente','aprobada','rechazada')),
    requester_observations  TEXT        NOT NULL,
    requested_by_name       TEXT        NOT NULL DEFAULT '',
    requested_at            TIMESTAMPTZ NOT NULL DEFAULT now(),
    decision_observations   TEXT,
    decided_by_name         TEXT,
    decided_at              TIMESTAMPTZ,
    row_version             BIGINT      NOT NULL DEFAULT 0
);

-- UNA sola fila por trámite (para siempre; sin filtro parcial como en revocatoria)
CREATE UNIQUE INDEX uq_procedure_return_requests_per_instance
    ON tramites.procedure_return_requests (procedure_instance_id);
```

**EF Core:** el `DbSet<ProcedureReturnRequest> ProcedureReturnRequests` ya está declarado en `FlitDbContext.cs` (commit de HU15121). El database-agent **no** debe generar migración EF ni editar `FlitDbContextModelSnapshot`. La tabla se gestiona con SQL crudo (mismo patrón que revocatoria, confirmación RUNT, etc.). El DbSet sirve para que los tests con `EnsureCreated()` puedan materializar la tabla en InMemory.

---

## Archivos creados / modificados

### Nuevos
- `src/Flit.Tramites.Domain/ReturnRequests/ProcedureReturnRequest.cs`
- `src/Flit.Tramites.Domain/Repositories/IProcedureReturnRequestRepository.cs`
- `src/Flit.Tramites.Domain/Integration/IReturnRequestNotifier.cs`
- `src/Flit.Tramites.Application/UseCases/ReturnRequests/SubmitReturnRequestHandler.cs`
- `src/Flit.Tramites.Application/UseCases/ReturnRequests/GetReturnRequestHandler.cs`
- `src/Flit.Tramites.Application/UseCases/ReturnRequests/DecideReturnRequestHandler.cs`
- `src/Flit.Infrastructure/Persistence/Repositories/ProcedureReturnRequestRepository.cs`
- `src/Flit.Infrastructure/Messaging/ReturnRequestNotificationEnqueuer.cs` (+ `TramitesNotificacionesSettings`)
- `src/Flit.Infrastructure/Runt/RuntReturnRequestChecker.cs`
- `src/Flit.Api/Endpoints/Tramites/ReturnRequestEndpoints.cs`
- `tests/Flit.Tramites.Application.Tests/UseCases/ReturnRequests/SubmitReturnRequestHandlerTests.cs`
- `tests/Flit.Tramites.Application.Tests/UseCases/ReturnRequests/DecideReturnRequestHandlerTests.cs`
- `tests/Flit.Infrastructure.Tests/Messaging/ReturnRequestNotificationEnqueuerTests.cs`

### Modificados
- `src/Flit.Tramites.Application/DependencyInjection.cs` — registro de los 3 handlers
- `src/Flit.Infrastructure/Persistence/FlitDbContext.cs` — DbSet `ProcedureReturnRequests`
- `src/Flit.Infrastructure/InfrastructureExtensions.cs` — registro de repositorio, checker, notifier y settings
- `src/Flit.Api/Hosting/ApiEndpoints.cs` — `app.MapReturnRequestEndpoints()`

---

## Decisiones técnicas relevantes

| Tema | Decisión |
|------|----------|
| `Aprobado → Entregado` | Bypass de `TramiteStateMachine` (la arista no existe). Se usa `ITramiteTransitionRecorder` directamente + actualización directa de `instance.Status`, igual que `AdminCambiarEstadoHandler` pero permitiendo `aprobado` como origen. |
| `Asignado → Preasignacion` | Usa `ITramiteLifecycleService.TransitionAsync` con `TramiteActor.Ot` para liberar la placa mediante el mecanismo existente. |
| Verificación RUNT | `IRuntReturnRequestChecker` (interface en Application): primero verifica `RuntConfirmedAt != null`; si null, llama al `IRuntVehicleRawClient` con el proveedor configurado en `RuntConfirmationSettings`. |
| Email | `IPlatformOutbox.EnqueueJob` (no la cola propia de revocatoria). Es síncrono-en-memoria: se encola en la misma sesión de DI pero en una operación separada (best-effort). |
| Unicidad | Una sola fila por `ProcedureInstanceId`, para siempre. El índice único de BD lo garantiza; no hay `attempt_number`. |
| Rechazo final | Un rechazo NO habilita otra solicitud (a diferencia de la revocatoria). |

---

## Tests — resultados

```
Pruebas totales: 25
     Correcto: 25  (SubmitReturnRequest: 16, DecideReturnRequest: 9)
Tiempo: ~4.5s
```

Los tests de `ReturnRequestNotificationEnqueuerTests` (3 tests) están en `Flit.Infrastructure.Tests`
y compilan correctamente; no se ejecutaron en este handoff porque ese proyecto depende transitivamente
de `Flit.Api` que tiene el error pre-existente `NU1903` (vulnerabilidad en `Microsoft.Bcl.Cryptography`
no relacionada con este PR).

---

## Permiso de super admin

El endpoint `POST /api/v1/admin/tramites/{id}/devolucion-estado/decision` usa el slug
`tramites.devolucion.decidir`. Hay que registrarlo en la tabla de permisos
(`security.rbac_actions`) antes de poder usarlo en producción.

---

*Generado por backend-agent · HU #15121–#15123 · 2026-12-16*

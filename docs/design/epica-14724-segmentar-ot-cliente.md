# Diseño: Épica #14724 — El organismo segmenta usuarios OT por cliente (delta)

> Estado: **Propuesto** (architecture-agent, 2026-12-11). Línea base leída en `origin/develop`. ADR asociado: `docs/decisions/ADR-0099-alcance-ot-modo-excepto-reservados.md` (Propuesto; número a confirmar contra ramas al abrir el PR: el máximo visto es ADR-0098).
> Recorrido UX: `docs/design/epica-14724-recorrido-ux.md`.

## 1. Contexto

Ya existe en PDN (mejora del 17/11): `admin.ot_user_client_scopes` (`mode` todos|especificos; sin fila = todos), `admin.ot_user_client_scope_clients`, `IOtUserClientScopeResolver` (`null` = sin restricción; lista = solo esas), y ~12 consumidores. Falta un tercer modo, **«Todos excepto reservados»**: todo el OT menos los clientes que algún usuario activo del OT tiene en `especificos`.

Hallazgos de la lectura del código que condicionan el diseño:

1. **El contrato actual es una lista permitida y fallaría abierto con un modo nuevo.** `OtUserClientScopeReader.ReadAsync` devuelve `null` (= sin restricción) para todo modo distinto de `especificos`. Si se escribe `excepto_reservados` y algún consumidor sigue con el código viejo, ese usuario vería TODO. Hay que cambiar el contrato de forma que no compile hasta migrar todos los sitios.
2. **El resolver no conoce el convenio.** Cada consumidor decide su universo: `OtTenantScope` intersecta con el convenio efectivo, pero `OtClientProcedureRepository.BuildAccessibleQuery` filtra `p.TenantId IN allowed` sin convenio (ve trámites ya entregados de clientes que perdieron el grant). Devolver «convenio − reservados» como lista permitida **haría desaparecer trámites históricos de clientes fuera de convenio** (regresión silenciosa) y congelaría la membresía por petición.
3. **Hay lecturas directas que se saltan el resolver**: `OtUserClientScopeReader` lo usan también `ConsolidadoLoteAccessChecker` (revalida por ítem en background) y `OtInvitationClientScopeActivationHook` (hereda del invitador).
4. **Hoy fuera de alcance = 404.** `BuildAccessibleQuery` filtra por alcance, `FindAccessibleProcedureAsync` devuelve `null` y ~13 sitios de `AdminOtEndpoints.cs` (1591, 1691, 1775, 1821, 1892, 1947, 2089, 2126, 2164, 2232, 2284, 2369, 2415) lo traducen a `Results.NotFound("Trámite no encontrado")`. El 403 pedido exige distinguir «no existe» de «existe y no es tuyo».
5. **La lista del filtro Empresa ya sale acotada**: `GetBandejaFilterFieldsAsync` toma los tenants de `BuildAccessibleQuery` (trámites recibidos y en alcance). Con el nuevo contrato queda acotada por construcción; el trabajo es del front (limpiar el valor guardado).
6. **`identity.users` no tiene RLS** (no hay política en los DDL) y las dos tablas de alcance tampoco. El cálculo de reservados no necesita `row_security = off`. En todo el repo no hay `SECURITY DEFINER`: introducirlo sería un patrón nuevo.
7. **Hay una pieza ausente**: una invitación `excepto_reservados` no se puede guardar hoy (`ot_invitation_client_scope_clients` solo guarda clientes; ausencia = todos).

## 2. Alternativas

### 2.1 Cálculo de clientes reservados

| | A. Consulta en el resolver (EF), por petición | B. Función SQL `admin.fn_ot_reserved_clients(office)` | C. Tabla materializada `admin.ot_client_reservations` |
|---|---|---|---|
| Idea | Un `SELECT DISTINCT` sobre scopes→clients→users, cacheado por petición | Misma lógica en una función `STABLE`; el resolver la llama con `FromSql` | Fila por (cliente, usuario) mantenida al escribir |
| Pros | Sin DDL nuevo salvo índice; coherente al instante (decisión 8); una sola definición de «activo» en C#; testeable con EF in-memory/Testcontainers; sin patrón nuevo | Una definición también para BI/SQL; plan cacheable | Lectura O(1) por cliente; «quién reserva» trivial |
| Contras | +1 consulta por petición solo para usuarios en el modo nuevo (barata, ver §5) | Regla «activo» duplicada en SQL y C#; EF poco amigable; si se quiere SECURITY DEFINER es patrón nuevo | Hay que sincronizar en cada ciclo de vida del usuario (desactivar, eliminar, suspender, aceptar invitación, borrar cliente): un olvido = fuga o pérdida de visibilidad |
| Esfuerzo | S | M | L |
| Riesgo | Bajo | Medio (divergencia) | **Alto** (deriva) |

**Recomendación: A**, encapsulada en una única clase `OtClientReservations` (Infrastructure). Si el volumen lo exigiera, se pasa a B sin tocar consumidores porque el contrato del resolver no cambia. C se descarta: la decisión 8 (liberar al desactivar/eliminar, efecto inmediato) lo vuelve una fuente de deriva.

### 2.2 Contrato del resolver

| | 1. Lista permitida = convenio − reservados (contrato actual) | 2. Tipo `OtClientRestriction` (lista permitida **o** lista excluida) | 3. Híbrido: lista para repos que cruzan convenio, tipo nuevo para el resto |
|---|---|---|---|
| Pros | Cero cambios en consumidores | Fiel a la semántica «todo excepto»; trámites históricos fuera de convenio siguen visibles; clientes nuevos del OT entran solos; el compilador obliga a migrar todos los sitios (cierra el fail-open) | Menos cambios |
| Contras | Regresión en trámites de clientes sin convenio vigente; el resolver depende del convenio (acoplamiento); un consumidor que olvide el cambio sigue compilando | ~15 sitios cambian de tipo | Dos contratos para la misma regla = el desincronizado que `OtTenantScope` quiso evitar |
| Esfuerzo | S | M | M |

**Recomendación: 2.** Contrato:

```csharp
// Flit.Admin.Domain/Companies/TransitOffices
public enum OtClientRestrictionKind { Specific, ExceptReserved }

public sealed record OtClientRestriction(OtClientRestrictionKind Kind, IReadOnlyList<Guid> Ids)
{
    // Specific: Ids = clientes permitidos (vacío = no ve nada, falla cerrado).
    // ExceptReserved: Ids = clientes reservados por OTROS (excluidos).
    public bool Allows(Guid clientTenantId);
    public IReadOnlyList<Guid> Apply(IReadOnlyList<Guid> universe);          // Intersect | Except
    public IQueryable<T> Apply<T>(IQueryable<T> q, Expression<Func<T, Guid>> tenant); // Contains | !Contains
}

public interface IOtUserClientScopeResolver
{
    Task<OtClientRestriction?> GetRestrictionAsync(Guid transitOfficeId, CancellationToken ct = default);
    Task<OtClientRestriction?> GetRestrictionForUserAsync(Guid userId, Guid transitOfficeId, CancellationToken ct = default);
}
```

`null` sigue siendo «sin restricción». SuperAdmin, jobs e integraciones por API key siguen devolviendo `null` (invariante vigente). Caché por petición y por organismo se conserva; `GetRestrictionForUserAsync` sigue sin caché. `OtUserClientScopeReader` se vuelve la **única** lectura (la usan resolver, `ConsolidadoLoteAccessChecker` y el hook), y se vuelve `internal` con el mismo tipo de retorno para que no queden lecturas con la semántica vieja.

**Respuesta a «¿el resolver sigue devolviendo lista permitida = convenio − reservados?»: no.** Devuelve la lista de reservados a excluir; cada consumidor aplica el recorte sobre su propio universo (convenio efectivo en `OtTenantScope`, trámites recibidos en `OtClientProcedureRepository`).

### 2.3 Fuera de alcance → 403

| | X. Estado nuevo `OutOfScope` en cada handler/enum (13 sitios) | Y. Excepción de dominio + filtro de endpoint | Z. Resultado discriminado en el repo (`Found/NotFound/OutOfScope`) |
|---|---|---|---|
| Pros | Explícito | Un punto de decisión (repo) y un punto de mapeo (filtro); patrón ya usado (`OtClientScopeExceedsActorException` + `MandateSignerLinkConflictFilter`) | Sin excepciones |
| Contras | 13 handlers, 13 `switch`, tests de cada uno | Excepción para flujo esperado | Cambia la firma de `GetByIdAsync` usada por revocatorias, placas y mandato |
| Esfuerzo | L | S | M |

**Recomendación: Y.** `FindAccessibleProcedureAsync` consulta primero con el filtro de alcance; si no encuentra y hay restricción, hace UNA segunda consulta sin filtro de alcance (mismo organismo, mismos estados recibidos, mismo id) y, si existe y `!restriction.Allows(tenant)`, lanza `OtProcedureOutOfClientScopeException`. Un filtro de endpoint aplicado al grupo de trámites del OT lo traduce a `403 { error: "OT_PROCEDURE_OUT_OF_SCOPE", message: "No tienes alcance sobre este trámite: el cliente no está en tu asignación." }`, sin datos del trámite. Si el trámite no existe o no es de este OT, se mantiene 404. La segunda consulta solo corre en el camino de error (no cuesta en el camino feliz).

## 3. Decisiones de diseño derivadas

**Reserva (decisión 1).** Cliente reservado en el organismo O = existe un `ot_user_client_scopes` con `transit_office_id = O`, `mode = 'especificos'`, el usuario `status = 'active'` y `deleted_at IS NULL`, y el cliente figura en `ot_user_client_scope_clients`. La invitación pendiente no reserva porque el scope solo se crea al activarse la cuenta (`OtInvitationClientScopeActivationHook`, misma transacción). Varios designados por cliente: es una relación N:M ya soportada.

**Ausencia de fila sigue siendo «todos»** (aunque el backfill la vuelva explícita). Razones: compatibilidad con integraciones, tests y ramas en vuelo; rollback seguro; los usuarios creados por otras rutas (alta directa, rol añadido luego) no quedan en un estado indefinido. El backfill (decisión 2) es para que el estado sea explícito y visible en el listado/auditoría, y deja de depender de la ausencia. El hook de activación pasa a **escribir siempre** una fila (`todos` por defecto al invitar, decisión 2).

**Nombre y almacenamiento del modo**: `excepto_reservados` (18 caracteres) no cabe en `varchar(12)`: el DDL ensancha a `varchar(24)` (cambio de metadato, sin reescritura de tabla) y amplía el CHECK.

**Actor restringido (decisión 5)** — propuesta. «Restringido» pasa a significar `restriction != null`; lo que puede entregar depende del tipo:

| Actor | Puede dar `todos` | Puede dar `excepto_reservados` | Puede dar `especificos` con ids |
|---|---|---|---|
| Sin restricción (Admin OT `todos`, SuperAdmin) | sí | sí | cualquiera del OT |
| `Specific` (tiene lista) | no | **no** (ampliaría más allá de su lista) | solo ids en su lista |
| `ExceptReserved` | **no** (incluiría reservados que él no ve) | **sí**: el invitado/destinatario ve exactamente lo mismo que el actor, porque el conjunto reservado es el mismo para cualquier usuario que no esté en `especificos` | solo ids que `Allows` (no reservados por otros) |

`OtActorClientScope.Exceeds` se reescribe sobre `OtClientRestriction.Allows`. «Nadie cambia su propio alcance» y «solo Super Admin y Admin OT asignan» no cambian. **Herencia al invitar** (Gestor restringido → invitado limitado): `Specific` hereda la lista; `ExceptReserved` hereda el modo `excepto_reservados` (no una foto de ids: debe seguir el conjunto vivo). Para guardarlo en invitaciones se crea una cabecera mínima `admin.ot_invitation_client_scopes(invitation_id, mode)` que solo se escribe cuando el modo es `excepto_reservados`; `especificos` sigue en la tabla hija y `todos` sigue siendo ausencia. Se aplica también a `BulkInvitationService`.

**Alcance vacío.** En `ExceptReserved` con todos los clientes reservados el usuario ve nada: sale naturalmente de `!Contains` sobre cada universo (no requiere lista vacía). `Specific` con lista huérfana sigue fallando cerrado.

**Quién reserva cada cliente (decisión 3).** No se crea endpoint nuevo: se **enriquece `GET /api/v1/admin/ot/client-companies`** (aditivo, misma autorización: Admin OT/SuperAdmin) con `reservedBy: [{ userId, name }]` por cliente y un query opcional `excludeUserId` para que, al editar al usuario X, «Reservado por» no se nombre a sí mismo. Solo se devuelve para clientes que el actor puede ver (el listado ya viene recortado a su alcance), de modo que un actor `ExceptReserved` no ve reservados ajenos y la pregunta UX #3 de ocultar nombres queda resuelta por construcción. Solo nombre visible (sin correo). Si el PO prefiere endpoint separado, se parte en `GET /api/v1/admin/ot/client-reservations`; el cálculo es el mismo.

**Filtro Empresa (decisión 7).** Backend: sin trabajo adicional, sale de `BuildAccessibleQuery` ya recortado. Frontend: al cargar `queryFields`, si un valor aplicado de Empresa no está en las opciones, se quita de `appliedCondiciones`/borrador y se muestra «Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.». Pendiente confirmar de dónde se rehidrata «el guardado» (§9, pregunta 2).

**Efecto inmediato (decisión 8).** Sin caché entre peticiones; el resolver por petición lee del estado actual; el background (`GetRestrictionForUserAsync`, `ConsolidadoLoteAccessChecker`) lo evalúa por ítem. Desactivar/eliminar libera porque la consulta de reservados filtra por `users.status`/`deleted_at`.

## 4. Sequence diagram

```mermaid
sequenceDiagram
    autonumber
    actor Op as Usuario OT (excepto_reservados)
    participant API as Endpoint OT
    participant Repo as OtClientProcedureRepository
    participant Res as HttpOtUserClientScopeResolver
    participant DB as PostgreSQL
    Op->>API: GET /ot/client-procedures/{id}
    API->>Repo: GetByIdAsync(ot, id)
    Repo->>Res: GetRestrictionAsync(office)
    Res->>DB: scope del usuario (modo)
    Res->>DB: reservados por OTROS (scopes+clients+users activos)
    Res-->>Repo: ExceptReserved{ids}  (cache por peticion)
    Repo->>DB: trámite WHERE office, estado recibido, id, tenant NOT IN ids
    alt encontrado
        Repo-->>API: trámite
        API-->>Op: 200
    else no encontrado
        Repo->>DB: existe id en office SIN filtro de alcance?
        alt existe y el cliente esta reservado
            Repo-->>API: throw OtProcedureOutOfClientScopeException
            API-->>Op: 403 OT_PROCEDURE_OUT_OF_SCOPE
        else no existe
            API-->>Op: 404 Trámite no encontrado
        end
    end
    Note over Op,DB: Admin reserva C1 para U2 (PUT client-scope): la siguiente peticion de Op ya excluye C1
```

## 5. Rendimiento e índices

Consulta de reservados (una vez por petición y organismo, solo si el usuario está en el modo nuevo):

```sql
SELECT DISTINCT c.client_tenant_id
FROM admin.ot_user_client_scopes s
JOIN admin.ot_user_client_scope_clients c ON c.scope_id = s.id
JOIN identity.users u ON u.id = s.user_id
WHERE s.transit_office_id = @office AND s.mode = 'especificos'
  AND u.deleted_at IS NULL AND u.status = 'active' AND s.user_id <> @self;
```

- Índice parcial nuevo `ix_ot_user_client_scopes_office_especificos ON admin.ot_user_client_scopes (transit_office_id) INCLUDE (user_id) WHERE mode = 'especificos'` (el índice actual `ix_ot_user_client_scopes_transit_office_id` no filtra por modo). El join a la hija usa la PK `(scope_id, client_tenant_id)` y `users` su PK. Volumen esperado: decenas de usuarios por OT, centenares de filas: milisegundos.
- Todos los consumidores aplican `!Contains(ids)` con la lista de reservados, que es pequeña; en el modo `Specific` la lista puede ser grande y no cambia respecto a hoy.
- Sin RLS: ni las tablas de alcance ni `identity.users` la tienen, por lo que el resolver no necesita `SET LOCAL row_security = off`; los consumidores que ya lo abren (OtTenantScope, OtClientProcedureRepository) no se alteran. Si el PO decide que la suspensión por producto (HU #14587, `security.product_role_suspensions`, con RLS) también libera, el cálculo debe correr bajo `row_security = off` (§9, pregunta 1).
- No hay caché entre peticiones (requisito de efecto inmediato).

## 6. Modelo de datos

Conceptual (bounded context Admin/OT): `OtUserClientScope(user, office, mode∈{todos, especificos, excepto_reservados})` 1—N `OtUserClientScopeClient`; `OtInvitationClientScope(invitation, mode)` (nueva, solo `excepto_reservados`) y `OtInvitationClientScopeClient` (existente). «Reserva» es una vista lógica, no una entidad.

DDL de referencia **`216-HU{n}-ot-alcance-modo-excepto-reservados.sql`** (siguiente libre: en `origin/develop` y en todas las ramas remotas el máximo es 211; 209-215 están ocupados/reservados según el encargo). Migración EF sugerida `20261211xxxxxx_OtAlcanceExceptoReservados` con Designer (o `[DbContext]/[Migration]` inline). El `database-agent` lo materializa según `checklist-validacion-schema.md`:

```sql
-- 1) Ensanchar y ampliar el CHECK (idempotente)
ALTER TABLE admin.ot_user_client_scopes ALTER COLUMN mode TYPE varchar(24);
ALTER TABLE admin.ot_user_client_scopes DROP CONSTRAINT IF EXISTS ck_ot_user_client_scopes_mode;
ALTER TABLE admin.ot_user_client_scopes ADD CONSTRAINT ck_ot_user_client_scopes_mode
    CHECK (mode IN ('todos', 'especificos', 'excepto_reservados'));
COMMENT ON COLUMN admin.ot_user_client_scopes.mode IS
    'todos | especificos (lista) | excepto_reservados (todo el OT menos los clientes que otro usuario activo tiene en especificos).';

-- 2) Índice parcial para el cálculo de reservados
CREATE INDEX IF NOT EXISTS ix_ot_user_client_scopes_office_especificos
    ON admin.ot_user_client_scopes (transit_office_id) INCLUDE (user_id) WHERE mode = 'especificos';

-- 3) Cabecera de invitación (solo se escribe con excepto_reservados)
CREATE TABLE IF NOT EXISTS admin.ot_invitation_client_scopes (
    invitation_id uuid        NOT NULL,
    mode          varchar(24) NOT NULL,
    created_at    timestamptz NOT NULL DEFAULT now(),
    created_by    uuid        NULL,
    CONSTRAINT pk_ot_invitation_client_scopes PRIMARY KEY (invitation_id),
    CONSTRAINT fk_ot_invitation_client_scopes_invitations FOREIGN KEY (invitation_id)
        REFERENCES security.user_invitations (id) ON DELETE CASCADE ON UPDATE RESTRICT,
    CONSTRAINT ck_ot_invitation_client_scopes_mode CHECK (mode = 'excepto_reservados')
);
COMMENT ON TABLE admin.ot_invitation_client_scopes IS
    'Modo de alcance de una invitación a un OT cuando no es todos/especificos. Sin PII. Sin RLS (igual que DDL 197/198).';
-- Sin trg_audit_log: PK sin columna id (misma razón que DDL 197/198).

-- 4) Backfill idempotente: usuarios del OT sin fila -> 'todos' explícito
INSERT INTO admin.ot_user_client_scopes (tenant_id, user_id, transit_office_id, mode)
SELECT DISTINCT p.tenant_id, u.id, p.transit_office_id, 'todos'
FROM catalogs.transit_office_profiles p            -- confirmar nombre real de la tabla de perfiles
JOIN identity.users u ON u.deleted_at IS NULL
 AND (u.home_tenant_id = p.tenant_id OR EXISTS (
        SELECT 1 FROM security.user_role_assignments a
        WHERE a.user_id = u.id AND a.tenant_id = p.tenant_id AND a.deleted_at IS NULL))
WHERE NOT EXISTS (SELECT 1 FROM admin.ot_user_client_scopes s
                  WHERE s.user_id = u.id AND s.transit_office_id = p.transit_office_id)
ON CONFLICT (user_id, transit_office_id) DO NOTHING;
```

Notas para el `database-agent`: (a) el backfill debe correr bajo `row_security = off` si `user_role_assignments` tiene RLS en el contexto de migración; (b) validar el nombre/esquema real de `transit_office_profiles` y los nombres de columnas de `identity.users` (`home_tenant_id`, `deleted_at`, `status`) contra el DDL; (c) la auditoría `security.user_permission_audit.reason_code` guarda hoy `antes>después:n` (p. ej. `todos>especificos:3`): con `excepto_reservados` la cadena crece, verificar el largo de la columna o usar códigos cortos (`exc`); (d) actualizar `OtUserClientScopeConfiguration` (`HasMaxLength(24)`, constantes), `OtUserClientScopeModes`, snapshot y Designer; (e) el backfill no es reversible por sí solo: `down` solo revierte CHECK/ancho si no hay filas con el modo nuevo.

## 7. Contrato API (`contracts/openapi/core-api.v1.yaml`, ~líneas 3845-3900)

- `PUT /api/v1/admin/ot/users/{userId}/client-scope` y `GET`: `mode` enum `[todos, especificos, excepto_reservados]`; `clientTenantIds` se ignora con `todos` y `excepto_reservados`. Errores nuevos: `CLIENT_SCOPE_INVALID_MODE` (mensaje actualizado), `CLIENT_SCOPE_EXCEEDS_ACTOR` (403, ya existe) para el actor `Specific` que da `excepto_reservados`.
- `GET /api/v1/admin/ot/client-companies`: query opcional `excludeUserId`; cada item añade `reservedBy: [{ userId: uuid, name: string }]`. Respuesta conserva `actorRestricted`.
- Invitar usuario / invitación masiva: `clientScope.mode` acepta el valor nuevo.
- Listado de usuarios: `clientScope.mode` con el valor nuevo (`clientCount` = 0).
- Endpoints de trámite del OT (detalle, aprobar, rechazar, asignar/revocar placa, revocatorias, adjuntos, consolidado, mandato): nueva respuesta `403 { error: "OT_PROCEDURE_OUT_OF_SCOPE", message }` (hoy 404 en estos casos).

## 8. Archivos a crear/modificar

**Crear**
- `services/core-api/src/Flit.Infrastructure/Persistence/Sql/Ddl/216-HU{n}-ot-alcance-modo-excepto-reservados.sql` y migración EF (+ Designer) en `Flit.Infrastructure/Migrations/`.
- `Flit.Admin.Domain/Companies/TransitOffices/OtClientRestriction.cs` (tipo + `Apply`/`Allows`).
- `Flit.Admin.Domain/Companies/TransitOffices/OtProcedureOutOfClientScopeException.cs`.
- `Flit.Infrastructure/Persistence/Repositories/OtClientReservations.cs` (consulta de reservados; reutilizada por resolver y por `client-companies`).
- `Flit.Infrastructure/Persistence/Entities/Admin/OtInvitationClientScopeEntity.cs` + `Configurations/Admin/OtInvitationClientScopeConfiguration.cs`.
- `Flit.Api/Authorization/OtProcedureOutOfScopeFilter.cs` (mapea la excepción a 403; patrón de `MandateSignerLinkConflictFilter`).
- Tests: `Flit.Admin.Tests/OtClientProcedures/OtClientRestrictionTests.cs`, ampliar `OtUserClientScopeTests.cs`, `Flit.Integration.Tests/TransitOffices/OtAlcanceExceptoReservadosIntegrationTests.cs`.

**Modificar (backend, `services/core-api/src/`)**
- `Flit.Admin.Domain/Companies/TransitOffices/IOtUserClientScopeResolver.cs` (nuevo retorno), `IOtUserClientScopeRepository.cs` (`OtClientScopeModes.ExceptoReservados`, `IsValid`, `OtClientCompanyItem` + `ReservedBy`).
- `Flit.Infrastructure/Persistence/Repositories/HttpOtUserClientScopeResolver.cs` (incluye `OtUserClientScopeReader`).
- `OtTenantScope.cs` (`Intersect` → `Apply`), `OtQueryRepository.cs`, `OtMetricsReadRepository.cs`, `ReportePortalReadRepository.cs` (línea ~134).
- `OtClientProcedureRepository.cs` (líneas ~401, 2146-2150, 2187, 2227-2230, 2282; `FindAccessibleProcedureAsync` con segunda consulta; `PlateInUseMessage`).
- `DbQuipuxSubmissionConsoleRepository.cs` (líneas 43 y 231).
- `Flit.Api/UseCases/RevocationRequests/ListOtRevocationRequestsHandler.cs`, `Flit.Tramites.Domain/RevocationRequests/RevocationRequestListing.cs` (añadir `ExcludedClientTenantIds`), `ProcedureRevocationRequestRepository.cs` (línea ~141).
- `Flit.Infrastructure/ConsolidadoLotes/Ot/OtConsolidadoLoteEntregador.cs` (líneas ~72), `Flit.Infrastructure/Security/ConsolidadoLoteAccessChecker.cs` (~113).
- Mandatarios: `MandateSignerClientScopeGuard.cs` (HashSet → `OtClientRestriction`), `CreateMandateSignerHandler.cs`, `UpdateMandateSignerHandler.cs`, `AdminMandateSignersEndpoints.cs` (~317), `DbMandateSignerReader.cs` (~125, ~435), `MandateConfigAdminService.cs` (~991).
- `Flit.Admin.Application/OtClientScopes/OtUserClientScopeHandlers.cs` (`OtActorClientScope`, `Exceeds`, `InheritFromActor`, `ListOtClientCompaniesHandler` con `reservedBy`), `OtUserClientScopeRepository.cs` (modo nuevo en `SetAsync`/`GetAsync`/`GetSummariesAsync`, auditoría, cabecera de invitación), `OtInvitationClientScopeActivationHook.cs` (escribe siempre fila; modo de la cabecera; herencia), `Flit.Modules.Security.Application/Auth/BulkInvitation/BulkInvitationService.cs`.
- `Flit.Api/Endpoints/AdminOtEndpoints.cs` (`ClientScopeError`, `ListClientCompaniesAsync`, invitaciones ~2742-2880, listado ~3056; registro del filtro 403 en el grupo de trámites), `FlitDbContext.cs`, `AdminInfrastructureExtensions.cs`, `Persistence/Entities/Admin/OtUserClientScopeEntity.cs` y `Configurations/Admin/OtUserClientScopeConfiguration.cs`.
- `contracts/openapi/core-api.v1.yaml`.
- Tests existentes a adaptar: `MandatarioAlcanceClientesTests`, `OtUserClientScopeTests`, `OtConsolidadoLoteEntregadorTests`, `OtAlcanceClientesActorIntegrationTests`, `OtConsolidadoLoteEntregadorIntegrationTests`, `OtUsuarioAlcanceClientesIntegrationTests`, `BulkInvitationClientScopeInheritanceTests`.

**Modificar (frontend)**
- `frontend/components/admin/transit-offices/OtClientScope.tsx` (3 opciones, `clientScopeLabel`, `toClientScopeInput`, `isClientScopeValid`, «Reservado por …» vía `detalle`/`ariaLabel` de `MultiSelectBuscable`, reglas del actor restringido, mensajes).
- `frontend/components/admin/transit-offices/OtUsersSection.tsx` (columna de alcance y toast «Asignación de clientes guardada.»).
- `frontend/lib/api/admin-ot-security.ts` (`OtClientScopeMode`, `reservedBy`, `excludeUserId`).
- `frontend/components/admin/transit-offices/ClientProceduresSection.tsx` (limpieza de Empresa tras `fetchOtBandejaFilterFields` con aviso; toast/estado ante `OT_PROCEDURE_OUT_OF_SCOPE`; pantalla «Sin alcance» según el recorrido UX) y el modal de detalle/acciones que dispare esas llamadas.
- Tests: `OtUsersSection.client-scope.test.tsx` y los demás `OtUsersSection.*.test.tsx`, nuevo test de la bandeja para limpieza de Empresa y 403.
- Manual funcional (`frontend/lib/manual/`, regla `flit-manual-updater`): artículo de usuarios OT.

## 9. Riesgos y preguntas abiertas

Riesgos:
1. **Fail-open en despliegue/rollback.** Código viejo leyendo la fila `excepto_reservados` la trata como «sin restricción». Mitigación: desplegar backend (DDL + contrato) completo antes de exponer el modo en la UI; **no** revertir el backend con filas del modo nuevo (primero volver esos usuarios a `todos`). Lo anota el ADR.
2. **Migración incompleta de consumidores** = fuga. Mitigación: cambio de tipo (no compila hasta migrar todo), un test por consumidor, y prueba de integración «un reservado no aparece en bandeja, métricas, consultas, reportes PN, revocatorias, Quipux, mandatarios y lote consolidado».
3. **Enumeración por 403/404.** El 403 confirma que un id existe en el OT. El radicado puede ser predecible (no el UUID); se acepta por decisión 6 y no devuelve datos. Dejarlo documentado.
4. **Auto-bloqueo de clientes.** Si todos los designados se desactivan, el cliente vuelve a ser de todos (comportamiento pedido, decisión 8).
5. **Carrera entre edición y lectura.** Efecto «en la siguiente petición»: una petición ya iniciada termina con su caché; el background revalida por ítem.
6. **Auditoría.** Reservar un cliente cambia la visibilidad de OTROS usuarios; el rastro `CLIENT_SCOPE_CHANGED` queda solo en el usuario editado. Se propone no añadir filas por usuario afectado (ruido) y confirmar con el PO.
7. **Habeas Data / Ley 1581**: el diseño solo reduce lo que ve cada usuario; `reservedBy` expone nombre visible a Admin OT/SuperAdmin del mismo OT (sin correo ni documento).

Preguntas abiertas (con propuesta por defecto):
1. ¿**Suspender** a un usuario por producto (HU #14587) libera su reserva como desactivar/eliminar? Default: **no** (solo `status != active` o eliminado); si la respuesta es sí, el cálculo requiere `row_security = off`.
2. Decisión 6 menciona «búsqueda por ID»: ¿aplica a la caja de búsqueda de la bandeja o solo a abrir el detalle/deep-link/acción por ID? Default: solo detalle/acciones; la búsqueda en la lista sigue dentro de alcance y, sin resultados, muestra «No hay trámites en tu alcance.» (la lista no puede 403 sin una consulta extra y sin romper la paginación). Confirmar.
3. ¿De dónde se rehidrata el filtro Empresa «guardado» (preferencia de usuario, URL o estado de sesión)? No se identificó persistencia en `ClientProceduresSection.tsx`; el front debe confirmarlo antes de estimar HU-F3.
4. ¿La reserva debe impedir que otro usuario elija ese cliente en `especificos`? Default (decisión 1): no, varios designados; «Reservado por» es informativo (coincide con UX #1).
5. Un actor `ExceptReserved` (p. ej. Gestor) que invita: ¿hereda `excepto_reservados` en vez de una lista? Default: sí (§3).

## 10. Propuesta de corte en HUs (Fibonacci)

Una sola rama/PR por Feature (regla vigente). Orden: B1 → B2 → B3/B4 → F1 → F2/F3.

**Feature A — Backend** (todas con DoD de tests por consumidor)
| HU | Alcance | SP |
|---|---|---|
| A1 | DDL 216 + migración + entidades/EF: modo nuevo, ensanchado, índice parcial, cabecera de invitación, backfill idempotente; hook de activación escribe siempre fila | 5 |
| A2 | Contrato `OtClientRestriction` + `OtClientReservations` + resolver/Reader; migración de `OtTenantScope` (consultas, métricas, reportes PN) y de background (entregador y access checker de lotes) | 5 |
| A3 | Migración de `OtClientProcedureRepository` (bandeja, contadores, filtro Empresa, salud, placas), Quipux, revocatorias y mandatarios | 5 |
| A4 | Reglas de asignación: `Set/Validate/Inherit/Exceeds` con modo nuevo, invitaciones y masivas, auditoría, `client-companies` con `reservedBy`, errores y OpenAPI | 5 |
| A5 | 403 `OT_PROCEDURE_OUT_OF_SCOPE`: excepción + segunda consulta + filtro + OpenAPI + tests de los 13 sitios | 3 |

**Feature B — Frontend** (depende de A1-A5 desplegado en DEV)
| HU | Alcance | SP |
|---|---|---|
| B1 | `OtClientScope.tsx`/`OtUsersSection.tsx`: 3 opciones, «Reservado por …», reglas del actor restringido, etiqueta de listado, toast, tests y manual | 5 |
| B2 | Manejo del 403 (toast, pantalla «Sin alcance») en detalle y acciones de la bandeja + manual | 3 |
| B3 | Limpieza del filtro Empresa con aviso + estado vacío «No hay trámites en tu alcance.» | 2 |

Total ≈ 33 SP. A3 podría dividirse por repositorio si el PR de la HU supera 800 líneas (regla 9).

## 11. Notas operativas

- **Database Agent**: materializar §6 con el checklist; confirmar nombre real de la tabla de perfiles de OT y el largo de `reason_code`; probar backfill sobre copia de PDN (conteo antes/después = usuarios OT sin fila).
- **Backend Agent**: no dejar ningún `GetRestrictionAsync` con el tipo viejo; test «`ExceptReserved` no devuelve cliente reservado» por cada consumidor; el 403 solo en el camino de error.
- **Frontend Agent**: reutilizar `MultiSelectBuscable` y `TablaFiltrosBar`; textos exactos del recorrido UX; el modal es el estándar vigente de mandatos.
- **QA Agent**: casos clave: reservar/liberar al desactivar, invitación pendiente no reserva, aceptada sí, actor `Specific`/`ExceptReserved` asignando, lote consolidado creado antes de reservar, mandatarios, 403 sin datos.
- **Security Agent**: revisar fail-open del Reader, enumeración por 403 y exposición de `reservedBy`.
- **Infra Agent**: orden de despliegue backend → UI; sin variables nuevas.

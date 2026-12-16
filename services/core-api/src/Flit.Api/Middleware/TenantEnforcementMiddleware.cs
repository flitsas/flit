using System.Text.Json;
using Flit.Api.Authorization;
using Flit.Queries.Domain.Tenancy;

namespace Flit.Api.Middleware;

/// <summary>
/// Enforcement multi-tenant para los endpoints RUNTIME de trámites
/// (<c>/api/v1/tramites/instances*</c>, <c>/transit-offices</c>, <c>/biometric-validations</c>,
/// <c>/identity-validation/*</c>).
/// El tenant se resuelve desde el JWT, NO del header que mande el cliente:
/// <list type="bullet">
///   <item>No autenticado → 401.</item>
///   <item>Usuario de compañía (rol ≠ SuperAdmin): se SOBRESCRIBE <c>X-Tenant-Id</c> con el
///   <c>tenant_id</c> del token (no puede leer otra empresa cambiando el header). Sin
///   <c>tenant_id</c> en el token → 403.</item>
///   <item>SuperAdmin: acceso multi-tenant. Respeta el <c>X-Tenant-Id</c> que mande (para acotar
///   a una empresa) o su ausencia (ver todo en el listado).</item>
/// </list>
/// El tenant resuelto (o <c>null</c> = todos, solo superadmin) y <c>isSuperAdmin</c> quedan en
/// <see cref="HttpContext.Items"/> para el create (que toma el tenant del body) y otros consumidores.
/// NO aplica a la parametrización (<c>/api/v1/tramites/procedure-types</c>, etc.), que usa la
/// policy <c>SuperAdmin</c> unificada por rol JWT (HU #10508), ni al portal público
/// (<c>/api/v1/public/*</c>).
/// </summary>
public sealed class TenantEnforcementMiddleware(RequestDelegate next)
{
    /// <summary>Clave en <see cref="HttpContext.Items"/> del tenant resuelto (Guid? — null = todos).</summary>
    public const string TenantItemKey = TenantRequestItems.Tenant;

    /// <summary>Clave en <see cref="HttpContext.Items"/> de si el caller es SuperAdmin (bool).</summary>
    public const string SuperAdminItemKey = TenantRequestItems.SuperAdmin;

    /// <summary>
    /// Clave en <see cref="HttpContext.Items"/> del <see cref="TenantScope"/> de la petición (HU #12321).
    /// Canal NUEVO y paralelo: <see cref="TenantItemKey"/> y <see cref="SuperAdminItemKey"/> conservan
    /// exactamente el mismo valor que antes; un endpoint que ignore el scope devuelve lo mismo.
    /// </summary>
    public const string TenantScopeItemKey = TenantRequestItems.TenantScope;

    private const string TenantHeader = "X-Tenant-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsRuntimeScoped(context.Request.Path))
        {
            await next(context);
            return;
        }

        var user = context.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            await WriteProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized",
                "Se requiere autenticación para acceder a los trámites.");
            return;
        }

        // Regla única de SuperAdmin (HU #12320): vive en RequestTenantResolver (evalúa TODOS los claims de rol).
        var isSuperAdmin = RequestTenantResolver.IsSuperAdmin(user);

        if (isSuperAdmin)
        {
            // SuperAdmin: respeta el tenant del header si lo manda (acota a una empresa); si no, null = todos.
            context.Items[SuperAdminItemKey] = true;
            context.Items[TenantItemKey] = TryReadHeaderTenant(context, out var selected) ? selected : (Guid?)null;
            // HU #12321 — All() solo aquí (fábrica internal): ningún resolver puede fabricarlo.
            context.Items[TenantScopeItemKey] = TenantScope.All();
            await next(context);
            return;
        }

        // Usuario de compañía: el tenant SALE del token; se ignora/sobreescribe el header del cliente.
        if (!RequestTenantResolver.TryResolveNonEmptyTenantId(user, out var tenantId))
        {
            await WriteProblemAsync(context, StatusCodes.Status403Forbidden, "Forbidden",
                "El usuario autenticado no tiene una compañía asignada.");
            return;
        }

        context.Request.Headers[TenantHeader] = tenantId.ToString();
        context.Items[SuperAdminItemKey] = false;
        context.Items[TenantItemKey] = tenantId;
        // HU #12321 — alcance tipado calculado SOLO desde la BD (nunca de headers/body/token).
        context.Items[TenantScopeItemKey] = await ResolveScopeFailClosedAsync(context, tenantId);
        await next(context);
    }

    /// <summary>
    /// Resuelve el <see cref="TenantScope"/> del company-user vía <see cref="ITenantScopeResolver"/>
    /// (scoped, desde <see cref="HttpContext.RequestServices"/>). Cerrado por defecto: sin resolver
    /// registrado, con excepción o con resultado nulo ⇒ <see cref="TenantScope.Single"/> del propio
    /// tenant. Jamás <c>All</c>.
    /// </summary>
    private static async Task<TenantScope> ResolveScopeFailClosedAsync(HttpContext context, Guid tenantId)
    {
        try
        {
            var resolver = context.RequestServices?.GetService<ITenantScopeResolver>();
            if (resolver is null)
                return TenantScope.Single(tenantId);

            var scope = await resolver.ResolveAsync(tenantId, context.RequestAborted);
            return scope is null || scope.IsAll ? TenantScope.Single(tenantId) : scope;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return TenantScope.Single(tenantId);
        }
    }

    /// <summary>Cómo se compara la ruta de la petición con el patrón declarado.</summary>
    public enum RouteMatch
    {
        /// <summary><see cref="PathString.StartsWithSegments(string, StringComparison)"/> — cubre rutas hijas.</summary>
        Prefix,

        /// <summary>
        /// Solo la ruta exacta, tolerando únicamente la barra final (<c>/ruta</c> y <c>/ruta/</c>): el
        /// routing de ASP.NET Core sirve ambas y con <see cref="PathString.Equals(PathString, StringComparison)"/>
        /// la segunda saltaba el middleware (Bug #12564). Ni sufijos pegados ni rutas hijas.
        /// </summary>
        Exact,
    }

    /// <summary>Entrada declarativa de la lista de rutas runtime tenant-scoped.</summary>
    public sealed record RuntimeScopedRoute(string Path, RouteMatch Match)
    {
        /// <summary><c>true</c> si <paramref name="requestPath"/> cae bajo esta declaración.</summary>
        public bool Matches(PathString requestPath) => Match == RouteMatch.Prefix
            ? requestPath.StartsWithSegments(Path, StringComparison.OrdinalIgnoreCase)
            : requestPath.StartsWithSegments(Path, StringComparison.OrdinalIgnoreCase, out var remaining)
                && (!remaining.HasValue || remaining.Value == "/");
    }

    /// <summary>Prefijo bajo el que viven los endpoints runtime de trámites que este middleware protege.</summary>
    public const string RuntimeRoutePrefix = "/api/v1/tramites";

    /// <summary>
    /// Lista declarativa (enumerable y testeable — HU #12320 AC3) de los endpoints runtime tenant-scoped
    /// (excluye parametrización y portal público). Cada entrada conserva su comparación:
    /// <see cref="RouteMatch.Prefix"/> = StartsWithSegments (cubre rutas hijas) y
    /// <see cref="RouteMatch.Exact"/> = StartsWithSegments con resto vacío o <c>/</c> (solo la ruta y
    /// su variante con barra final — Bug #12564: <c>Equals</c> dejaba pasar <c>/ruta/</c>, que el routing
    /// sí sirve). Un test de arquitectura enumera las rutas registradas bajo
    /// <see cref="RuntimeRoutePrefix"/> y falla nombrando la que no esté cubierta aquí.
    /// </summary>
    public static readonly IReadOnlyList<RuntimeScopedRoute> RuntimeScopedRoutes =
    [
        new("/api/v1/tramites/instances", RouteMatch.Prefix),
        new("/api/v1/tramites/transit-offices", RouteMatch.Exact),
        // CF-02 (HU #10879) — consulta del paso 1 ANTES de crear el trámite: no lleva instancia en la
        // ruta, pero es tan tenant-scoped como el resto del runtime (usa los proveedores de consulta de
        // la compañía y busca duplicidad entre SUS trámites). Sin esta entrada el middleware no poblaba
        // http.Items y el endpoint respondía 403 "sin compañía asignada" a un usuario que sí la tiene.
        new("/api/v1/tramites/preflight-preview", RouteMatch.Exact),
        // HU sin ADO 2026-08-11 — consulta RUES del paso 1 SIN trámite creado (casilla 19 del FUR):
        // mismo caso que preflight-preview justo arriba, sin instancia en la ruta pero tan
        // tenant-scoped como el resto (usa el proveedor RUES de la compañía). Sin esta entrada el
        // endpoint confiaría en el X-Tenant-Id crudo del cliente.
        new("/api/v1/tramites/rues-preview", RouteMatch.Exact),
        // HU #10943 — Prefix (StartsWithSegments), NO Exact: con la comparación exacta el listado y el
        // create quedaban scopeados, pero las rutas hijas (PATCH /{id} y POST /{id}/resend, edición y
        // reenvío de una prevalidación) caían fuera y el backend confiaba en el X-Tenant-Id crudo del
        // cliente — un caller podía editar el correo (PII) o gastar reenvíos de OTRA compañía. Mismo bug
        // y mismo fix que ya se aplicó a identity-validation más abajo.
        new("/api/v1/tramites/biometric-validations", RouteMatch.Prefix),
        // HU #12853 (Feature #12846, Épica #12751) — ambas rutas bajo este prefijo responden 410 Gone
        // (DeprecatedPlatePreassignEndpoints) y ya NO leen el tenant de http.Items. La entrada se
        // conserva a propósito: sigue exigiendo autenticación (401) ANTES de llegar al endpoint, mismo
        // gate que el resto del runtime de trámites — un caller no autenticado no debe distinguir por
        // el código de estado si la ruta existe o no. Antes (Feature #10587): placas disponibles para
        // el wizard (Flujo A), retirado por HU #12853.
        new("/api/v1/tramites/plate-preassign", RouteMatch.Prefix),
        // Colas de dead-letter de validación de identidad (stuck/requeue): el tenant se impone desde el
        // JWT igual que el resto del runtime; sin esto el endpoint confiaba en el header crudo del cliente
        // y un company-user podía leer/reencolar las atascadas de otra compañía.
        new("/api/v1/tramites/identity-validation", RouteMatch.Prefix),
        // HU #10903 — consumo del wizard (escrituras vigentes + lookup de representante por NIT): el
        // operador de la compañía solo lee SU tenant. El tenant se impone desde el JWT (no del header),
        // para que un company-user no consulte el directorio de otra compañía cambiando X-Tenant-Id.
        new("/api/v1/tramites/deeds", RouteMatch.Prefix),
        new("/api/v1/tramites/legal-representatives", RouteMatch.Prefix),
        // HU #10955 (AC5) — lookup de contacto de actores por documento: sin instancia en la ruta,
        // pero tan tenant-scoped como el resto del runtime (mismo bug de fondo que b68b71e3 si se
        // quedara fuera: el operador podría leer el contacto de una persona capturado por OTRA
        // compañía cambiando X-Tenant-Id). El tenant se impone desde el JWT, no del header crudo.
        new("/api/v1/tramites/actors", RouteMatch.Prefix),
        // HU #12358 (Feature #12257) — vista consolidada de la red: TODAS las rutas de lectura ancha
        // (listado, detalle, conteos y las que sumen las HUs hermanas: documentos, estadísticas,
        // reportes) viven bajo este único prefijo, así una sola entrada puebla el TenantScope y el test
        // de arquitectura las cubre. Fuera de aquí ScopeFromItems sería null y la policy de cabeza
        // (GroupHeadReadFilter) respondería 403 siempre — un olvido produce «no ve», nunca una fuga.
        new("/api/v1/tramites/network", RouteMatch.Prefix),
        // HU #12922 (Épica #12718, ADR-0060) — DR. FLIT: el tope diario del chat se cuenta por tenant y
        // usuario. Si el tenant saliera del header crudo, un company-user conseguiría cupo nuevo cambiando
        // X-Tenant-Id. Prefix para cubrir también los casos de soporte (/support-cases, Feature #12915).
        new("/api/v1/dr-flit", RouteMatch.Prefix),
        // HU #12361 (Feature #12257) — el cliente HIJO consulta quién accedió a sus datos
        // (/network-access-audit/mine): el tenant sale de aquí (tramites.tenantId), nunca del caller.
        // Prefijo distinto de /network (StartsWithSegments compara segmentos completos): entrada propia.
        new("/api/v1/tramites/network-access-audit", RouteMatch.Prefix),
        // Feature #12519 — carga masiva de trámites: plantilla (organismos habilitados de la
        // compañía), lotes y resultados son de UNA compañía. El tenant se impone desde el JWT igual
        // que el resto del runtime; el SuperAdmin acota con X-Tenant-Id como en /instances.
        new("/api/v1/tramites/carga-masiva", RouteMatch.Prefix),
        // Epic #12543 — aceptación de T&C antes de crear trámite: la evidencia lleva el tenant desde
        // el que se radicaba, y ese tenant sale del JWT (el SuperAdmin acota con X-Tenant-Id). Prefix
        // para cubrir también GET /current.
        new("/api/v1/tramites/terms-acceptances", RouteMatch.Prefix),
        // Bug #12554 — gestión avanzada del admin sobre trámites (Feature #12155: cambiar estado,
        // anular, reasignar gestor, reenviar validación de identidad, limpiar/cargar consolidado y el
        // selector de gestores disponibles): los 6 endpoints leían [FromHeader(Name = "X-Tenant-Id")]
        // SIN pasar por este middleware (prefijo /api/v1/admin/tramites, fuera de RuntimeRoutePrefix),
        // así que un usuario NO-SuperAdmin con el permiso RBAC de la acción pero SIN jerarquía (alcance
        // Single — TenantWriteGuard solo protege cabezas de grupo, HU #12358) podía mandar el
        // X-Tenant-Id de OTRA compañía y operar sobre su trámite. Prefix para cubrir también
        // /gestores-disponibles.
        new("/api/v1/admin/tramites", RouteMatch.Prefix),
        // Bug #12558 — GET/PUT /api/v1/me/ui-preferences/{scope} leían [FromHeader(Name = "X-Tenant-Id")]
        // SIN pasar por este middleware (prefijo fuera de RuntimeRoutePrefix, igual que el caso de
        // /api/v1/admin/tramites arriba): cualquier usuario autenticado NO-SuperAdmin podía mandar el
        // X-Tenant-Id de OTRA compañía y leer/sobrescribir la preferencia de UI guardada bajo ese tenant
        // ajeno. El user_id ya salía del JWT (correcto); solo el tenant confiaba en el header crudo. Los
        // endpoints NO cambiaron: siguen leyendo [FromHeader] — este middleware sobrescribe el propio
        // header del request con el tenant del JWT para cualquier caller NO-SuperAdmin (línea de abajo),
        // así que el binding del endpoint ve el valor correcto sin tocar el handler.
        new("/api/v1/me/ui-preferences", RouteMatch.Prefix),
        // Bug #12564 (hallado en la revisión de seguridad del PR #374) — GET
        // /api/v1/tramites/consultation-config (HU #10478) leía [FromHeader(Name = "X-Tenant-Id")] y
        // estaba congelado como deuda en LegacyUncoveredRoutes desde HU #12320: cualquier usuario
        // autenticado NO-SuperAdmin del tenant A podía mandar el X-Tenant-Id de OTRA compañía y ver su
        // proveedor primario de consulta (VIN/placa/conductor) y sus flags OnlyOwnVehicles* /
        // BlockProcedureFamily*. Mismo fix que /api/v1/me/ui-preferences: el endpoint NO cambia — este
        // middleware sobrescribe el header con el tenant del JWT para cualquier caller NO-SuperAdmin y
        // el SuperAdmin sigue acotando con el header. Exact: no hay rutas hijas; Exact tolera solo la
        // barra final (/consultation-config/ también pasa por aquí, PR #377).
        new("/api/v1/tramites/consultation-config", RouteMatch.Exact),
        // HU #12412 (Feature #12366, ADR-0060 D1) — autogestión de marca por la cabeza de grupo:
        // /api/v1/company/branding resuelve el tenant SIEMPRE por RequestTenantResolver/JWT (nunca por
        // header), pero se declara aquí para que los tests de arquitectura de la épica Marca Blanca
        // (TenantResolutionArchitectureTests) confirmen que toda ruta nueva bajo /company está en la
        // lista blanca del middleware. Prefix: cubre /company/branding/logo y /publish.
        new("/api/v1/company/branding", RouteMatch.Prefix),
        // HU #12416 (Feature #12368, ADR-0060 D1) — autogestión de dominio por la cabeza de grupo
        // (solo lectura, AC7): mismo motivo que /company/branding arriba.
        new("/api/v1/company/domain", RouteMatch.Prefix),
        // HU #12418 (Feature #12366, ADR-0060 D2) — herencia de marca YA autenticado: el tenant
        // SIEMPRE sale de RequestTenantResolver/JWT dentro del propio handler (no de X-Tenant-Id),
        // igual que /api/v1/company/branding; se declara aquí para que la enumeración de rutas de la
        // épica Marca Blanca la reconozca como tenant-scoped. Exact: sin rutas hijas.
        new("/api/v1/me/branding", RouteMatch.Exact),
        // HU #12578 (Feature #12565) — GET .../revocation-requests: listado dedicado "Revocatorias"
        // del lado gestor. Lee [FromHeader(Name = "X-Tenant-Id")] igual que el POST hermano de HU
        // #12572 (ya cubierto por /instances, Prefix); esta ruta es TOP-LEVEL (no cuelga de
        // /instances) así que necesita su propia entrada — sin ella el middleware no la intercepta y
        // el endpoint confiaría en el X-Tenant-Id crudo del cliente (mismo defecto de fondo que Bug
        // #12554/#12558/#12564).
        new("/api/v1/tramites/revocation-requests", RouteMatch.Exact),
        // Épica #13216 (HU #13374, ADR-0070 A4.1) — lote de descarga masiva de consolidados. BLOQUEANTE de
        // seguridad: fuera de esta lista RequestTenantResolver.FromItems devuelve (null, false) y el lote de un
        // Gestor abarcaría TODAS las compañías. El origen (tramites / superadmin) también sale de aquí
        // (IsSuperAdmin), nunca del cuerpo. Prefix: cubre la creación y cualquier ruta hija futura.
        new("/api/v1/tramites/consolidados", RouteMatch.Prefix),
        // Épica #14676 (HU #14997) — carga masiva de documentos entre trámites: el lote es de UNA compañía y su dueño. BLOQUEANTE de
        // seguridad: sin esta entrada el tenant saldría del header crudo y se podría crear o leer un lote de OTRA compañía. El
        // tenant se impone desde el JWT; el Super Admin acota con X-Tenant-Id. Prefix: cubre faltantes, plantilla, lotes y archivos.
        new("/api/v1/tramites/carga-documentos", RouteMatch.Prefix),
        // HU #14910 — cambio masivo asignado → entregado («Enviar al OT» en lote). BLOQUEANTE de seguridad: sin esta
        // entrada el tenant saldría del header crudo y un operador podría ver/aplicar/reintentar lotes de OTRA compañía.
        // Prefix: cubre vista-previa, lotes, items y reintentar.
        new("/api/v1/tramites/envio-ot-masivo", RouteMatch.Prefix),
    ];

    /// <summary>Endpoints runtime tenant-scoped (excluye parametrización y portal público).</summary>
    public static bool IsRuntimeScoped(PathString path)
    {
        foreach (var route in RuntimeScopedRoutes)
        {
            if (route.Matches(path))
                return true;
        }

        return false;
    }

    private static bool TryReadHeaderTenant(HttpContext context, out Guid tenantId)
    {
        tenantId = Guid.Empty;
        var raw = context.Request.Headers[TenantHeader].ToString();
        return Guid.TryParse(raw, out tenantId) && tenantId != Guid.Empty;
    }

    private static Task WriteProblemAsync(HttpContext context, int status, string title, string detail)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            type = "about:blank",
            title,
            status,
            detail,
        }));
    }
}

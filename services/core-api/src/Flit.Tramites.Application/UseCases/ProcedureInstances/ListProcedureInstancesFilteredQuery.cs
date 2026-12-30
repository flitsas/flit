using Flit.Queries.Domain.Time;
using Flit.Queries.Domain;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Solicitud de listado FILTRADO y ORDENADO server-side — a diferencia de
/// <see cref="ListProcedureInstancesHandler"/> (trae el TOP-N más reciente sin filtros ni paginación
/// real). <see cref="SortBy"/> viaja SIN VALIDAR: la whitelist la aplica
/// <see cref="ProcedureInstanceSortFields.Resolve"/> dentro del handler.
/// </summary>
public sealed record ProcedureInstanceListRequest
{
    public Guid? TenantId { get; init; }
    public int Skip { get; init; }
    public int Take { get; init; } = ListProcedureInstancesHandler.MaxItems;

    public string? Vin { get; init; }
    public string? Placa { get; init; }
    public string? Vendedor { get; init; }
    public string? Comprador { get; init; }
    public string? Gestor { get; init; }
    public bool? Firmado { get; init; }
    public DateTimeOffset? CreatedFrom { get; init; }
    public DateTimeOffset? CreatedTo { get; init; }
    public DateTimeOffset? UpdatedFrom { get; init; }
    public DateTimeOffset? UpdatedTo { get; init; }

    /// <summary>Estados a incluir (OR). Vacío = todos.</summary>
    public IReadOnlyList<string>? Estados { get; init; }
    /// <summary>Familia del trámite (MATRICULAS / TRASPASO / OTROS).</summary>
    public string? Modalidad { get; init; }
    /// <summary>Nombre del organismo de tránsito, por subcadena.</summary>
    public string? OrganismoTransito { get; init; }
    /// <summary>Código del tipo concreto de trámite, no la familia.</summary>
    public string? TipoCodigo { get; init; }

    /// <summary>HU #13664 — familias que el usuario puede VER (códigos de <c>ProcedureFamilyCodes</c>); <c>null</c> = todas. Lo pone el endpoint.</summary>
    public IReadOnlyList<string>? AllowedFamilies { get; init; }

    /// <summary>HU #12187 — texto libre transversal (radicado exacto; el resto por subcadena).</summary>
    public string? Busqueda { get; init; }

    /// <summary>HU #12187 — <c>true</c> = solo los marcados como prioritarios.</summary>
    public bool? Prioritario { get; init; }

    /// <summary>
    /// Condiciones armadas con la gramática de Consultas (HU #12106). Llegan validadas contra
    /// <see cref="TramitesQueryFieldCatalog"/>; ver <see cref="TramitesQueryConditions"/>.
    /// </summary>
    public IReadOnlyList<QueryCondition>? Condiciones { get; init; }

    /// <summary>Epic #12686 — atajo de la búsqueda rápida (<see cref="BusquedaRapida"/>).</summary>
    public string? BusquedaRapida { get; init; }

    /// <summary>Epic #12686 — usuario autenticado, para «Mis trámites». Lo pone el endpoint desde el token.</summary>
    public Guid? UsuarioActualId { get; init; }

    public string? SortBy { get; init; }
    public bool SortDescending { get; init; } = true;
}

/// <summary>
/// Valida las condiciones contra el catálogo ANTES de que lleguen al repositorio.
///
/// <para>Es la pieza que sostiene el AC5: un campo o un operador que no está en el catálogo se
/// rechaza con un mensaje que lo nombra, en vez de ignorarse. Ignorarlo sería lo peligroso —
/// devolvería un listado MÁS AMPLIO del que el usuario pidió con la apariencia de estar filtrado, y
/// nadie revisa un resultado que parece correcto.</para>
///
/// <para>El texto del cliente no llega nunca a la consulta: lo único que se acepta son
/// identificadores de una lista cerrada, y los valores viajan como parámetros.</para>
/// </summary>
public static class TramitesQueryConditions
{
    /// <summary>Mensaje del primer problema encontrado, o <c>null</c> si todas son válidas.</summary>
    public static string? Validate(IReadOnlyList<QueryCondition>? condiciones) =>
        QueryConditionValidator.Validate(
            TramitesQueryFieldCatalog.Instance, condiciones, "el listado de trámites");
}

/// <summary>
/// Lista blanca de valores aceptados para el parámetro público <c>sortBy</c> del endpoint. RNF de la
/// HU: un valor no reconocido (typo, campo inexistente, intento de inyección) SIEMPRE cae al orden por
/// defecto — nunca lanza, nunca se concatena en SQL. Acepta alias camelCase y snake_case porque ambos
/// circulan en distintos consumidores (frontend TS en camelCase; algunos scripts/QA en snake_case).
/// </summary>
public static class ProcedureInstanceSortFields
{
    private static readonly Dictionary<string, ProcedureInstanceSortBy> Whitelist =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["comprador"] = ProcedureInstanceSortBy.Comprador,
            ["createdAt"] = ProcedureInstanceSortBy.CreatedAt,
            ["created_at"] = ProcedureInstanceSortBy.CreatedAt,
            ["updatedAt"] = ProcedureInstanceSortBy.UpdatedAt,
            ["updated_at"] = ProcedureInstanceSortBy.UpdatedAt,
            ["gestor"] = ProcedureInstanceSortBy.Gestor,
            ["placa"] = ProcedureInstanceSortBy.Placa,
            ["plate"] = ProcedureInstanceSortBy.Placa,
            ["vin"] = ProcedureInstanceSortBy.Vin,
            // HU #12108 — subcampos de las celdas compuestas. Se aceptan los alias del catálogo
            // (`TramitesQuerySort`) y también el nombre de la columna donde el cliente lo teclea
            // distinto, por el mismo motivo que arriba: los dos circulan.
            ["radicado"] = ProcedureInstanceSortBy.Radicado,
            ["referenceNumber"] = ProcedureInstanceSortBy.Radicado,
            ["reference_number"] = ProcedureInstanceSortBy.Radicado,
            ["estado"] = ProcedureInstanceSortBy.Estado,
            ["status"] = ProcedureInstanceSortBy.Estado,
            ["tipo_tramite"] = ProcedureInstanceSortBy.TipoTramite,
            ["tipoTramite"] = ProcedureInstanceSortBy.TipoTramite,
            ["fuente"] = ProcedureInstanceSortBy.Fuente,
            ["vendedor"] = ProcedureInstanceSortBy.Vendedor,
            ["organismo"] = ProcedureInstanceSortBy.Organismo,
            ["compania"] = ProcedureInstanceSortBy.Compania,
        };

    /// <summary>
    /// Épica #13216 (L3) — ¿<paramref name="sortBy"/> está en la lista blanca? Lo usa la auditoría del lote para
    /// guardar el literal solo si es un campo ordenable conocido.
    /// </summary>
    public static bool EsConocido(string? sortBy) =>
        !string.IsNullOrWhiteSpace(sortBy) && Whitelist.ContainsKey(sortBy.Trim());

    /// <summary>
    /// Resuelve <paramref name="sortBy"/> contra la lista blanca; <see cref="ProcedureInstanceSortBy.Default"/>
    /// para null/vacío o cualquier valor no reconocido (incluidos intentos de inyección: nunca se usa el
    /// string crudo para construir SQL, así que lo peor que puede pasar es caer al orden por defecto).
    /// </summary>
    public static ProcedureInstanceSortBy Resolve(string? sortBy) =>
        !string.IsNullOrWhiteSpace(sortBy) && Whitelist.TryGetValue(sortBy.Trim(), out var field)
            ? field
            : ProcedureInstanceSortBy.Default;
}

/// <summary>
/// Orquesta el listado filtrado/ordenado: delega el <c>WHERE</c>/<c>ORDER BY</c> al repositorio (SQL) y
/// reutiliza el mismo mapeo a <see cref="InstanceSummaryDto"/> de <see cref="ListProcedureInstancesHandler"/>
/// (nombres de compañía/gestor en lote, identidad vigente por persona, vigencia del baúl) para que las
/// dos rutas del listado (histórica y filtrada) muestren exactamente las mismas columnas derivadas.
/// </summary>
public sealed class ListProcedureInstancesFilteredHandler(
    IProcedureInstanceRepository repo, BusquedaRapidaResolver? busquedaRapida = null,
    ITransitOfficeQuipuxCanalReader? quipuxCanalReader = null)
{
    private static readonly IReadOnlyDictionary<Guid, string> EmptyNames = new Dictionary<Guid, string>();
    private static readonly IReadOnlyDictionary<string, bool> EmptyFirmaBaul = new Dictionary<string, bool>();

    public async Task<(IReadOnlyList<InstanceSummaryDto> Items, int Total)> HandleAsync(
        ProcedureInstanceListRequest request, CancellationToken ct = default)
    {
        var sortBy = ProcedureInstanceSortFields.Resolve(request.SortBy);
        var direction = request.SortDescending ? SortDirection.Descending : SortDirection.Ascending;
        var filter = BuildFilter(request);
        var take = ClampTake(request.Take);
        filter = await AplicarBusquedaRapidaAsync(repo, busquedaRapida, request, filter, ct);

        var (instances, total) = await repo.ListWithSummaryGraphFilteredAsync(
            request.TenantId, Math.Max(0, request.Skip), take, filter, sortBy, direction, ct);

        var items = await ToSummariesAsync(repo, instances, ct, quipuxCanalReader);
        return (items, total);
    }

    /// <summary>
    /// Épica #13216 (HU #13370) — todos los trámites que el listado devolvería para
    /// <paramref name="request"/>, sin el tope de página y en el mismo orden. Mismo
    /// <see cref="BuildFilter"/>, misma búsqueda rápida (propaga
    /// <see cref="BusquedaRapidaDemasiadoAmpliaException"/>) y mismo orden que <see cref="HandleAsync"/>;
    /// <c>Skip</c>/<c>Take</c> se ignoran. Code review #13216 (Obs2): <paramref name="limite"/> corta la lectura en SQL
    /// (<c>LIMIT</c> tras el mismo orden); <c>null</c> = sin límite.
    /// </summary>
    public async Task<IReadOnlyList<ProcedureInstanceRef>> ResolveIdsAsync(
        ProcedureInstanceListRequest request, int? limite = null, CancellationToken ct = default)
    {
        var sortBy = ProcedureInstanceSortFields.Resolve(request.SortBy);
        var direction = request.SortDescending ? SortDirection.Descending : SortDirection.Ascending;
        var filter = BuildFilter(request);
        filter = await AplicarBusquedaRapidaAsync(repo, busquedaRapida, request, filter, ct);

        return await repo.ListIdsFilteredAsync(request.TenantId, filter, sortBy, direction, limite, ct);
    }

    /// <summary>
    /// Code review épica #13216 (Obs2) — cuántos trámites devolvería <see cref="ResolveIdsAsync"/> sin límite: mismo
    /// <see cref="BuildFilter"/> y misma búsqueda rápida, contados en SQL. Con <paramref name="soloIds"/> cuenta solo los
    /// de esa lista que cumplen el filtro (se intersecan con los ids que ya fije el atajo, si los fija); una
    /// intersección vacía es 0 sin consultar.
    /// </summary>
    public async Task<int> CountIdsAsync(
        ProcedureInstanceListRequest request, IReadOnlyCollection<Guid>? soloIds = null, CancellationToken ct = default)
    {
        var filter = BuildFilter(request);
        filter = await AplicarBusquedaRapidaAsync(repo, busquedaRapida, request, filter, ct);

        if (AcotarAIds(filter, soloIds) is not { } acotado)
            return 0;

        return await repo.CountIdsFilteredAsync(request.TenantId, acotado, ct);
    }

    /// <summary>
    /// Filtro del conteo con <paramref name="soloIds"/>: sin lista, el filtro intacto; con lista, sus ids intersecados con
    /// los que ya fije el atajo. <c>null</c> = intersección vacía (el conteo es 0 sin consultar). Compartido con el
    /// conteo de red (HU #13417).
    /// </summary>
    internal static ProcedureInstanceListFilter? AcotarAIds(ProcedureInstanceListFilter filter, IReadOnlyCollection<Guid>? soloIds)
    {
        if (soloIds is null)
            return filter;

        var ids = filter.IdsIncluidos is { } yaAcotados
            ? soloIds.Where(yaAcotados.ToHashSet().Contains).Distinct().ToList()
            : soloIds.Distinct().ToList();
        return ids.Count == 0 ? null : filter with { IdsIncluidos = ids };
    }

    /// <summary>
    /// Epic #12686 — aplica el atajo de la búsqueda rápida sobre el universo de la compañía (o todas,
    /// para el SuperAdmin). Compartido con el conteo por estado para que la tira y la tabla coincidan.
    /// </summary>
    internal static async Task<ProcedureInstanceListFilter> AplicarBusquedaRapidaAsync(
        IProcedureInstanceRepository repo,
        BusquedaRapidaResolver? resolver,
        ProcedureInstanceListRequest request,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.BusquedaRapida))
            return filter;
        resolver ??= new BusquedaRapidaResolver(repo);
        return await resolver.AplicarAsync(
            filter,
            request.BusquedaRapida,
            (f, take, token) => repo.ListWithSummaryGraphFilteredAsync(
                request.TenantId, 0, take, f, ProcedureInstanceSortBy.Default, SortDirection.Descending, token),
            request.UsuarioActualId,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Tope de página acotado en el servidor: <c>&lt;= 0</c> o mayor que
    /// <see cref="ListProcedureInstancesHandler.MaxItems"/> cae al máximo. Compartido con las rutas
    /// consolidadas de la red (HU #12358, AC10) para que ninguna devuelva el conjunto completo.
    /// </summary>
    public static int ClampTake(int take) =>
        take <= 0 || take > ListProcedureInstancesHandler.MaxItems
            ? ListProcedureInstancesHandler.MaxItems
            : take;

    /// <summary>Traduce la solicitud al filtro del repositorio (mismo mapeo para la ruta propia y la de red).</summary>
    internal static ProcedureInstanceListFilter BuildFilter(ProcedureInstanceListRequest request) =>
        new()
        {
            Vin = request.Vin,
            Placa = request.Placa,
            Vendedor = request.Vendedor,
            Comprador = request.Comprador,
            Gestor = request.Gestor,
            Firmado = request.Firmado,
            CreatedFrom = request.CreatedFrom,
            CreatedTo = request.CreatedTo,
            UpdatedFrom = request.UpdatedFrom,
            UpdatedTo = request.UpdatedTo,
            Estados = request.Estados,
            Modalidad = request.Modalidad,
            OrganismoTransito = request.OrganismoTransito,
            TipoCodigo = request.TipoCodigo,
            AllowedFamilies = request.AllowedFamilies,
            Busqueda = request.Busqueda,
            Prioritario = request.Prioritario,
            Condiciones = request.Condiciones,
        };

    /// <summary>
    /// Enriquecimiento en lote (sin N+1) de una página ya cargada: nombres de compañía y gestor,
    /// identidad vigente, vigencia del baúl y marca de prenda. Compartido con
    /// <see cref="NetworkListProcedureInstancesHandler"/> (HU #12358) para que la fila consolidada
    /// muestre EXACTAMENTE las mismas columnas derivadas que la fila propia.
    /// </summary>
    internal static async Task<IReadOnlyList<InstanceSummaryDto>> ToSummariesAsync(
        IProcedureInstanceRepository repo, IReadOnlyList<ProcedureInstance> instances, CancellationToken ct,
        ITransitOfficeQuipuxCanalReader? quipuxCanalReader = null)
    {
        // Mismo enriquecimiento en lote (sin N+1) que ListProcedureInstancesHandler.HandleAsync.
        IReadOnlyDictionary<Guid, string> nombres =
            await repo.GetTenantNamesAsync(instances.Select(i => i.TenantId).ToList(), ct) ?? EmptyNames;

        // HU #12162 — el «gestor» que se muestra es el EFECTIVO (responsable de hoy, o quien radicó
        // si nunca se reasignó), igual que en el listado sin filtros. Esta ruta se quedó con
        // `CreatedByUserId` cuando entró la reasignación, así que la misma fila cambiaba de gestor
        // en cuanto se aplicaba cualquier filtro. Ver `ProcedureInstance.GestorEfectivoUserId`.
        IReadOnlyDictionary<Guid, string> gestores =
            await repo.GetUserDisplayNamesAsync(
                instances.Select(i => i.GestorEfectivoUserId).ToList(), ct)
            ?? EmptyNames;

        var now = DateTimeOffset.UtcNow;
        IReadOnlySet<string> identidadKeys = await repo.ListVigenteApprovedIdentityKeysAsync(
            instances.Select(i => i.TenantId).Distinct().ToList(), now, ct) ?? new HashSet<string>();

        // Identidades ya vencidas (a mano, HU #13824, o por tiempo) que los trámites fuera de borrador siguen honrando
        // (consultas en lote; la de vencidas por tiempo se acota a las personas de esta página).
        IReadOnlyDictionary<string, IReadOnlyList<IdentidadVencidaManual>> protegidasKeys = await IdentityApprovalResolver.ListarProtegidasAsync(
            repo, instances, instances.Select(i => i.TenantId).Distinct().ToList(), now, ct);

        // Salida de borrador (en lote, sin N+1) de los tramites a los que importa: una identidad ya vencida solo
        // vale para quien salio de borrador ANTES del vencimiento (BiometricRules.EsAprobadaVigenteParaTramite).
        var salidas = await ListProcedureInstancesHandler
            .ResolverSalidasDeBorradorAsync(repo, instances, protegidasKeys, now, ct).ConfigureAwait(false);
        var aprobaciones = await ListProcedureInstancesHandler.ResolverAprobacionesAsync(repo, instances, now, protegidasKeys, ct)
            .ConfigureAwait(false);

        var hoy = DateOnly.FromDateTime(now.ToOffset(ColombiaTime.Offset).DateTime);
        IReadOnlyDictionary<string, bool> firmaBaul = await repo.ListFirmaBaulVigenciaKeysAsync(
            instances.Select(i => i.TenantId).Distinct().ToList(), hoy, ct) ?? EmptyFirmaBaul;

        // HU #12182 — misma marca de prenda que el listado sin filtros, y por el mismo camino: una
        // consulta en lote. Las dos rutas comparten `ToSummary`, así que también tienen que
        // compartir lo que le pasan; si esta se quedara sin la marca, el listado la perdería en
        // cuanto el gestor aplicara cualquier filtro.
        IReadOnlySet<Guid> conPrenda = await repo.ListInstanceIdsConPrendaVigenteAsync(
            instances.Select(i => i.Id).ToList(), ct) ?? new HashSet<Guid>();

        // Feature #12565 — mismo indicativo de revocatoria activa que el listado sin filtros.
        IReadOnlyDictionary<Guid, string> revocacionesActivas = await repo.GetRevocationBadgeStatusesAsync(
            instances.Select(i => i.Id).ToList(), ct) ?? EmptyNames;

        // Marca «Quipux»: misma consulta en lote que el listado sin filtros.
        IReadOnlyDictionary<Guid, QuipuxMarcaListado> quipuxEstados = await repo.GetQuipuxEstadosAsync(
            instances.Select(i => i.Id).ToList(), ct)
            ?? new Dictionary<Guid, QuipuxMarcaListado>();

        var exentas = await ListProcedureInstancesHandler
            .ResolverExentasAsync(instances, quipuxCanalReader, ct).ConfigureAwait(false);

        // Radicados con la firma de baúl copiada al radicar: su baúl sale de la copia, no del baúl en vivo.
        var baulPorTramite = await ListProcedureInstancesHandler
            .ResolverBaulPorTramiteAsync(repo, instances, ct).ConfigureAwait(false);

        var items = instances
            .Select(e =>
            {
                var baulDeE = baulPorTramite.TryGetValue(e.Id, out var baulCopiado) ? baulCopiado : firmaBaul;
                var cubiertos = IdentityApprovalResolver.ApprovedActorsFromKeys(
                        e, identidadKeys, now, baulDeE, protegidasKeys, salidas.TryGetValue(e.Id, out var salidaActores) ? salidaActores : null,
                        aprobaciones.TryGetValue(e.Id, out var salidaActoresAprobacion) ? salidaActoresAprobacion : null);
                return ListProcedureInstancesHandler.ToSummary(
                    e,
                    IdentityApprovalResolver.ApprovedPartiesFromKeys(
                        e, identidadKeys, now, baulDeE, protegidasKeys, salidas.TryGetValue(e.Id, out var salida) ? salida : null,
                        aprobaciones.TryGetValue(e.Id, out var salidaAprobacion) ? salidaAprobacion : null),
                    nombres.GetValueOrDefault(e.TenantId),
                    gestores.GetValueOrDefault(e.GestorEfectivoUserId),
                    baulDeE,
                    conPrenda.Contains(e.Id),
                    revocacionesActivas.GetValueOrDefault(e.Id),
                    exentas.Contains(e.Id),
                    // ADR-0053 — misma comprobación, actor por actor, para el desplegable de copropietarios.
                    cubiertos,
                    quipuxEstados.GetValueOrDefault(e.Id),
                    IdentidadVencidaRevalidacion.PartesVencidas(e, cubiertos, now));
            })
            .ToList();

        return items;
    }
}

/// <summary>
/// Conteo por estado para la tira de KPIs del listado. Devuelve SIEMPRE todas las claves del
/// vocabulario (más el pseudo-estado «rechazado desde preasignación», ADR-0059) —con cero donde no
/// hay filas— para que la tira pinte sus tarjetas sin que el cliente tenga que rellenar huecos.
/// </summary>
public sealed class CountProcedureInstancesByStatusHandler(
    IProcedureInstanceRepository repo, BusquedaRapidaResolver? busquedaRapida = null)
{
    public async Task<IReadOnlyDictionary<string, int>> HandleAsync(
        ProcedureInstanceListRequest request, CancellationToken ct = default)
    {
        // `Estados` se ignora a propósito: las tarjetas dicen cuántos hay de CADA estado bajo el resto
        // de criterios. Acotarlas al estado ya seleccionado dejaría las otras seis en cero y el gestor
        // no podría ver a dónde moverse.
        var filter = new ProcedureInstanceListFilter
        {
            Vin = request.Vin,
            Placa = request.Placa,
            Vendedor = request.Vendedor,
            Comprador = request.Comprador,
            Gestor = request.Gestor,
            Firmado = request.Firmado,
            CreatedFrom = request.CreatedFrom,
            CreatedTo = request.CreatedTo,
            UpdatedFrom = request.UpdatedFrom,
            UpdatedTo = request.UpdatedTo,
            Modalidad = request.Modalidad,
            OrganismoTransito = request.OrganismoTransito,
            TipoCodigo = request.TipoCodigo,
            AllowedFamilies = request.AllowedFamilies,
            // La búsqueda y el marcado prioritario SÍ acotan las tarjetas: si la tabla dice «3
            // resultados» para un texto y la tarjeta de borradores dice 40, la pantalla se
            // contradice — que es justo el defecto que esta HU corrige.
            Busqueda = request.Busqueda,
            Prioritario = request.Prioritario,
            // Las condiciones SÍ viajan a los conteos: la tira de KPIs habla del universo que cumple
            // los filtros. Lo único que se descarta es el estado, arriba.
            Condiciones = request.Condiciones,
        };

        // Epic #12686 — el atajo de la búsqueda rápida también acota la tira.
        filter = await ListProcedureInstancesFilteredHandler.AplicarBusquedaRapidaAsync(
            repo, busquedaRapida, request, filter, ct);

        var conteos = await repo.CountByStatusFilteredAsync(request.TenantId, filter, ct);

        // `Todos` MÁS `Subsanacion`: ese último es legado —la subsanación viva es un flag sobre
        // `rechazado`— pero sigue habiendo filas migradas con ese status, y la tira del listado pinta
        // su tarjeta. Omitirlo aquí la dejaría sin número en vez de en cero.
        var resultado = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var estado in TramiteEstado.Todos)
            resultado[estado] = conteos.GetValueOrDefault(estado);
        resultado[TramiteEstado.Subsanacion] = conteos.GetValueOrDefault(TramiteEstado.Subsanacion);
        // ADR-0059 — subconjunto de rechazado que el gestor prioriza; también con cero cuando no hay.
        resultado[TramiteEstado.FiltroRechazadoPreasignacion] =
            conteos.GetValueOrDefault(TramiteEstado.FiltroRechazadoPreasignacion);

        return resultado;
    }
}

/// <summary>Respuesta de los conteos por familia (pestañas del listado): total y detalle por código de familia.</summary>
public sealed record FamiliaCountsResult(int Total, IReadOnlyDictionary<string, int> PorFamilia)
{
    /// <summary>
    /// Arma la respuesta desde el conteo agrupado: SIEMPRE todas las familias permitidas (con cero donde no hay
    /// filas) y ninguna que el usuario no pueda ver; <c>Total</c> = suma de las visibles.
    /// </summary>
    internal static FamiliaCountsResult From(IReadOnlyDictionary<string, int> conteos, IReadOnlyList<string>? allowedFamilies)
    {
        var visibles = (allowedFamilies ?? Flit.Tramites.Domain.Enums.ProcedureFamilyCodes.All)
            .Select(f => f.Trim().ToUpperInvariant())
            .Where(f => f.Length > 0)
            .Distinct();

        var porFamilia = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var familia in visibles)
            porFamilia[familia] = conteos.GetValueOrDefault(familia);

        return new FamiliaCountsResult(porFamilia.Values.Sum(), porFamilia);
    }
}

/// <summary>
/// Conteo por familia para las pestañas del listado (Todos · Matrículas · Traspaso · Otros). Mismo predicado que
/// <see cref="CountProcedureInstancesByStatusHandler"/> (búsqueda, periodo, filtros, estado y alcance), pero IGNORA la
/// familia pedida (<c>Modalidad</c>): se cuentan todas con una sola consulta agrupada. Una familia sin permiso Ver
/// (<see cref="ProcedureInstanceListRequest.AllowedFamilies"/>) no aparece.
/// </summary>
public sealed class CountProcedureInstancesByFamilyHandler(
    IProcedureInstanceRepository repo, BusquedaRapidaResolver? busquedaRapida = null)
{
    public async Task<FamiliaCountsResult> HandleAsync(
        ProcedureInstanceListRequest request, CancellationToken ct = default)
    {
        // A diferencia del conteo por estado, `Estados` SÍ acota (el estado elegido restringe cada pestaña);
        // `Modalidad` se descarta: es lo que las pestañas reparten.
        var filter = ListProcedureInstancesFilteredHandler.BuildFilter(request) with { Modalidad = null };
        filter = await ListProcedureInstancesFilteredHandler.AplicarBusquedaRapidaAsync(
            repo, busquedaRapida, request, filter, ct);

        var conteos = await repo.CountByFamilyFilteredAsync(request.TenantId, filter, ct);
        return FamiliaCountsResult.From(conteos, request.AllowedFamilies);
    }
}

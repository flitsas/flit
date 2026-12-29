using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.ReadModels;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Fila de la grilla agrupada por persona (HU #11270 / CF-05): estado de la más reciente,
/// contador y peor alerta del grupo.
/// </summary>
public sealed record TenantBiometricPersonDto(
    string DocumentType,
    string DocumentNumber,
    string Name,
    string Status,
    int ValidationCount,
    string? WorstAlertKind,
    Guid LatestValidationId,
    Guid? InstanceId,
    string? ReferenceNumber,
    string? Modalidad,
    string? PartyRole,
    string Email,
    string Provider,
    int? Score,
    string? CaptureUrl,
    bool Expired,
    // HU #11505 (AC3) — intentos consumidos y máximo de la validación MÁS RECIENTE del grupo, mismo
    // nombre que el DTO de detalle (BiometricValidationDto) para que la serialización camelCase
    // produzca intentos/maxIntentos y la grilla los pueda leer con el mismo contrato.
    int Intentos,
    int MaxIntentos,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ValidatedAt,
    DateTimeOffset? ValidUntil,
    int? DaysRemaining,
    DateTimeOffset? LinkExpiresAt,
    // HU #12706 — compañía dueña de la persona (la persona es compañía + documento). Aditivos: el
    // front que no los lee sigue funcionando. TenantName null si la compañía no resuelve nombre.
    Guid TenantId = default,
    string? TenantName = null,
    // Validación PROPIA de un mandatario: fila aparte (no se mezcla ni se apalanca con el trámite o la prevalidación del
    // mismo documento). Su aprobación no vence a los 30 días (HU #13130b), por eso no lleva días restantes.
    bool EsMandatario = false,
    // Bug #14720 — rondas de la persona en la compañía (el mismo cupo que decide si sale otro enlace)
    // y el máximo configurado. Van aparte de Intentos, que son los intentos de captura del enlace vigente.
    int Rondas = 1,
    int RondasMaximas = 3,
    // Épica #14777 — el tope mostrado es el de esta validación, no el configurador global de hoy.
    bool LimiteRondasActivo = true,
    // Bug #15279 — última validación vencida, sin firma conservada y en un estado que admite revalidar.
    bool PuedeRevalidar = false);

/// <summary>
/// Respuesta del listado agrupado. <see cref="Stats"/> cuenta PERSONAS por el estado de su validación
/// más reciente — la grilla muestra una fila por documento, así que los KPIs deben cuadrar con ella
/// (antes contaban validaciones, D7, y no coincidían con las filas). <see cref="Total"/> es el total de
/// personas del conjunto filtrado (paginador) y equivale a <c>Stats.Total</c>.
/// </summary>
public sealed record TenantBiometricPersonsResponse(
    IReadOnlyList<TenantBiometricPersonDto> Persons,
    BiometricValidationStatsDto Stats,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// Query string de GET /biometric-validations/by-person: filtros de persona más el número de radicado
/// (<see cref="ReferenceNumber"/>, coincidencia parcial sobre el trámite ligado a la validación).
/// </summary>
public sealed record TenantBiometricPersonListQuery(
    string? Name = null,
    string? DocumentType = null,
    string? DocumentNumber = null,
    string? Status = null,
    DateTimeOffset? CreatedFrom = null,
    DateTimeOffset? CreatedTo = null,
    string? VigenciaEstado = null,
    DateTimeOffset? ExpiraDesde = null,
    DateTimeOffset? ExpiraHasta = null,
    int? VenceEnDias = null,
    int Page = 1,
    int PageSize = 20,
    bool? Standalone = null,
    string? ReferenceNumber = null)
{
    public int SafePage() => Page < 1 ? 1 : Page;
    public int SafePageSize() => Math.Clamp(
        PageSize,
        TenantBiometricValidationListQuery.MinPageSize,
        TenantBiometricValidationListQuery.MaxPageSize);

    public string? Validate()
    {
        // Reusa el validador del listado plano para estado/vigencia/fechas (mismos catálogos).
        var proxy = new TenantBiometricValidationListQuery(
            Status: Status,
            CreatedFrom: CreatedFrom,
            CreatedTo: CreatedTo,
            VigenciaEstado: VigenciaEstado,
            ExpiraDesde: ExpiraDesde,
            ExpiraHasta: ExpiraHasta,
            VenceEnDias: VenceEnDias,
            Page: Page,
            PageSize: PageSize,
            Standalone: Standalone);
        return proxy.Validate();
    }

    public BiometricPersonGroupFilter ToFilter() => new()
    {
        Name = TrimCap(Name),
        DocumentType = TrimCap(DocumentType),
        DocumentNumber = TrimCap(DocumentNumber),
        Status = string.IsNullOrWhiteSpace(Status) ? null : Status.Trim(),
        CreatedFrom = CreatedFrom,
        CreatedTo = CreatedTo,
        VigenciaEstado = string.IsNullOrWhiteSpace(VigenciaEstado)
            ? null
            : VigenciaEstado.Trim().ToLowerInvariant(),
        ExpiraDesde = ExpiraDesde,
        ExpiraHasta = ExpiraHasta,
        VenceEnDias = VenceEnDias,
        Standalone = Standalone,
        // El radicado se guarda en mayúsculas (FT[1-9]-dígitos); el repositorio compara sin distinguirlas.
        ReferenceNumber = TrimCap(ReferenceNumber)?.ToUpperInvariant(),
    };

    private static string? TrimCap(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim();
        return trimmed.Length > TenantBiometricValidationListQuery.TextFilterMaxLength
            ? trimmed[..TenantBiometricValidationListQuery.TextFilterMaxLength]
            : trimmed;
    }
}

/// <summary>
/// Lista personas (documento normalizado) del tenant con su validación más reciente, contador y
/// peor alerta. Endpoint propio — no altera GET /biometric-validations (Dashboard/Prevalidaciones).
/// </summary>
public sealed class ListTenantBiometricPersonsHandler(
    IProcedureInstanceRepository repo,
    IIdentityValidationOutboxRepository outboxRepo,
    Flit.Tramites.Application.Identity.Rounds.IIdentityRoundsStore? rounds = null)
{
    /// <summary>Ventana CF-05 para alertas sobre validaciones terminales.</summary>
    public const int AlertWindowDays = 30;

    private static readonly string[] AlertSeverityOrder =
    [
        IdentityValidationAlertKinds.Atascada,
        IdentityValidationAlertKinds.Rechazada,
        IdentityValidationAlertKinds.Expirada,
        IdentityValidationAlertKinds.PorVencer,
    ];

    public Task<(TenantBiometricPersonsResponse? Result, string? Error)> HandleAsync(
        Guid tenantId,
        TenantBiometricPersonListQuery? query = null,
        CancellationToken ct = default) =>
        HandleAsync(TenantScope.Single(tenantId), query, ct);

    /// <summary>
    /// HU #12706 — grilla por persona acotada por <see cref="TenantScope"/>: <c>All</c> solo lo fabrica
    /// el middleware para el SuperAdmin sin compañía elegida; el resto de roles llega con <c>Single</c>.
    /// </summary>
    public async Task<(TenantBiometricPersonsResponse? Result, string? Error)> HandleAsync(
        TenantScope scope,
        TenantBiometricPersonListQuery? query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        query ??= new TenantBiometricPersonListQuery();
        var validationError = query.Validate();
        if (validationError is not null)
            return (null, validationError);

        var filter = query.ToFilter();
        var activeFilter = filter.HasActiveFilters ? filter : null;
        var page = query.SafePage();
        var pageSize = query.SafePageSize();
        var now = DateTimeOffset.UtcNow;

        // KPIs = PERSONAS, no validaciones: esta grilla pinta una fila por documento, así que los
        // contadores tienen que cuadrar con lo que el gestor ve. Cada persona aporta el estado de su
        // validación más reciente, sobre el mismo conjunto filtrado que la página.
        var stats = ListTenantBiometricValidationsHandler.BuildStats(
            await repo.CountBiometricPersonsByEstadoAsync(scope, activeFilter, now, ct));

        var (rows, totalPersons) = await repo.ListBiometricValidationsGroupedByPersonAsync(
            scope, (page - 1) * pageSize, pageSize, activeFilter, now, ct);

        // La peor alerta se resuelve por compañía (una pasada por compañía presente en la página, no
        // por fila): las atascadas y el escaneo de alertas son de la compañía de la persona, y la misma
        // cédula en otra compañía es otra persona (HU #12706, AC3).
        var worstByPerson = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var byTenant in rows.GroupBy(r => r.TenantId))
        {
            var stuckIds = await StuckIdsAsync(byTenant.Key, ct);
            var worst = await ResolveWorstAlertsAsync(byTenant.Key, byTenant.ToList(), stuckIds, now, ct);
            foreach (var kv in worst)
                worstByPerson[PersonKey(byTenant.Key, kv.Key)] = kv.Value;
        }

        var tenantNames = rows.Count == 0
            ? new Dictionary<Guid, string>()
            : await repo.GetTenantNamesAsync(rows.Select(r => r.TenantId).Distinct().ToList(), ct)
                ?? new Dictionary<Guid, string>();

        // Bug #14720 — Intentos/MaxIntentos son los del enlace. Rondas es el cupo de la persona en la
        // compañía (la misma cuenta que bloquea el enlace siguiente), no solo los reenvíos de esta fila.
        // Épica #14777 — el máximo que se muestra es el de la validación más reciente, no el configurador de hoy.
        var rondasPorPersona = new Dictionary<string, int>(StringComparer.Ordinal);
        if (rounds is not null)
        {
            foreach (var fila in rows.Where(r => !r.EsMandatario))
            {
                var clave = PersonKey(fila.TenantId, $"{fila.DocumentTypeNorm}|{fila.DocumentNumberNorm}");
                if (rondasPorPersona.ContainsKey(clave))
                    continue;
                rondasPorPersona[clave] = await rounds.CountRoundsForPersonAsync(
                    fila.TenantId, fila.DocumentType, fila.DocumentNumber, ct);
            }
        }

        // Bug #15279 — solo la última validación aprobada y vencida de un trámite puede ofrecer revalidar.
        var revalidables = await IdentidadVencidaRevalidacion.ResolverEnLoteAsync(
            repo,
            rows.Where(r => !r.EsMandatario && r.Status == BiometricEstados.Aprobado && r.ProcedureInstanceId is not null
                    && (r.ValidUntil ?? r.ValidatedAt?.AddDays(BiometricRules.VigenciaDias)) <= now)
                .Select(r => r.ProcedureInstanceId!.Value).Distinct().ToList(),
            now, ct);

        var persons = rows.Select(r =>
        {
            var clave = PersonKey(r.TenantId, $"{r.DocumentTypeNorm}|{r.DocumentNumberNorm}");
            worstByPerson.TryGetValue(clave, out var worst);
            var rondasFila = 1 + Math.Max(0, r.ResendCount);
            var rondas = rondasPorPersona.TryGetValue(clave, out var deLaPersona) ? deLaPersona : rondasFila;
            // Las alertas se calculan sobre las validaciones del trámite y la prevalidación de ese documento: no son de la
            // fila del mandatario.
            var maximo = r.RondasMaximasAplicables > 0
                ? r.RondasMaximasAplicables
                : Flit.Tramites.Domain.Identity.IdentityRoundsConfig.DefaultRondas;
            var dto = ToDto(r, r.EsMandatario ? null : worst, now, tenantNames.GetValueOrDefault(r.TenantId), maximo, rondas);
            return dto with
            {
                PuedeRevalidar = !r.EsMandatario && r.Status == BiometricEstados.Aprobado
                    && r.ProcedureInstanceId is { } tramiteId
                    && revalidables.Contains((tramiteId, IdentidadVencidaRevalidacion.ClaveDocumento(r.DocumentNumber))),
            };
        }).ToList();

        return (new TenantBiometricPersonsResponse(persons, stats, page, pageSize, totalPersons), null);
    }

    private static string PersonKey(Guid tenantId, string documentKey) => $"{tenantId:N}|{documentKey}";

    private async Task<IReadOnlyDictionary<string, string?>> ResolveWorstAlertsAsync(
        Guid tenantId,
        List<BiometricPersonGroupProjection> rows,
        IReadOnlySet<Guid> stuckIds,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (rows.Count == 0)
            return new Dictionary<string, string?>();

        var docs = rows
            .Select(r => (r.DocumentTypeNorm, r.DocumentNumberNorm))
            .Distinct()
            .ToList();

        var scan = await repo.ListBiometricValidationsForPersonAlertScanAsync(
            tenantId, docs, AlertWindowDays, now, ct);

        var worst = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var group in scan.GroupBy(v =>
                     $"{DocumentCanonicalNormalization.NormalizePart(v.DocumentType)}|{DocumentCanonicalNormalization.NormalizePart(v.DocumentNumber)}"))
        {
            string? best = null;
            var bestRank = int.MaxValue;
            foreach (var v in group)
            {
                var kind = ClassifyAlert(v, stuckIds, now);
                if (kind is null)
                    continue;
                var rank = Array.IndexOf(AlertSeverityOrder, kind);
                if (rank < 0 || rank >= bestRank)
                    continue;
                bestRank = rank;
                best = kind;
            }

            worst[group.Key] = best;
        }

        return worst;
    }

    /// <summary>
    /// Misma prioridad que <see cref="ListIdentityValidationAlertsHandler"/> Classify, expuesta para
    /// la peor alerta por persona (atascada &gt; rechazada &gt; expirada &gt; por_vencer).
    /// </summary>
    internal static string? ClassifyAlert(
        ProcedureInstanceBiometricValidation v,
        IReadOnlySet<Guid> stuckIds,
        DateTimeOffset now)
    {
        if (stuckIds.Contains(v.Id))
            return IdentityValidationAlertKinds.Atascada;
        if (v.Status == BiometricEstados.Rechazado)
            return IdentityValidationAlertKinds.Rechazada;
        if (v.Status == BiometricEstados.Aprobado)
        {
            if (BiometricRules.EsAprobadaVigente(v, now))
            {
                var dias = BiometricRules.DiasRestantesVigencia(v, now);
                return dias is not null && dias <= BiometricRules.VigenciaPorVencerDias
                    ? IdentityValidationAlertKinds.PorVencer
                    : null;
            }

            return IdentityValidationAlertKinds.Expirada;
        }

        if (v.Status == BiometricEstados.Expirado || now > v.ExpiresAt)
            return IdentityValidationAlertKinds.Expirada;

        return null;
    }

    private async Task<IReadOnlySet<Guid>> StuckIdsAsync(Guid tenantId, CancellationToken ct)
    {
        var stuck = await outboxRepo.ListStuckAsync(tenantId, ListStuckIdentityValidationsHandler.MaxRows, ct);
        return stuck.Select(s => s.ValidationId).ToHashSet();
    }

    private static TenantBiometricPersonDto ToDto(
        BiometricPersonGroupProjection r,
        string? worstAlert,
        DateTimeOffset now,
        string? tenantName,
        int rondasMaximas,
        int rondas)
    {
        // DaysRemaining solo aplica a aprobadas; reusa BiometricRules vía proyección mínima.
        int? daysRemaining = null;
        if (!r.EsMandatario && r.Status == BiometricEstados.Aprobado && r.ValidatedAt is { } validatedAt)
        {
            var validUntil = r.ValidUntil ?? validatedAt.AddDays(BiometricRules.VigenciaDias);
            var days = (int)Math.Ceiling((validUntil - now).TotalDays);
            daysRemaining = Math.Max(0, days);
        }

        return new TenantBiometricPersonDto(
            r.DocumentType,
            r.DocumentNumber,
            r.Name,
            r.Status,
            r.ValidationCount,
            worstAlert,
            r.LatestValidationId,
            r.ProcedureInstanceId,
            r.ReferenceNumber,
            r.Modalidad,
            r.PartyRole,
            r.Email,
            r.Provider,
            r.Score,
            r.CaptureUrl,
            r.Status != BiometricEstados.Aprobado && now > r.ExpiresAt,
            r.Attempts,
            r.MaxAttempts,
            r.CreatedAt,
            r.ValidatedAt,
            r.ValidUntil,
            daysRemaining,
            r.ExpiresAt,
            r.TenantId,
            tenantName,
            r.EsMandatario,
            rondas,
            rondasMaximas,
            r.LimiteRondasActivo);
    }

    /// <summary>
    /// Traduce filtros de persona a filtro plano solo para KPIs (mismo subconjunto documental).
    /// Sin filtros de validación — coherente con el modo agrupado.
    /// </summary>
    private static BiometricValidationListFilter? ToFlatFilter(BiometricPersonGroupFilter? filter)
    {
        if (filter is null || !filter.HasActiveFilters)
            return null;

        return new BiometricValidationListFilter
        {
            Name = filter.Name,
            DocumentType = filter.DocumentType,
            DocumentNumber = filter.DocumentNumber,
            Status = filter.Status,
            CreatedFrom = filter.CreatedFrom,
            CreatedTo = filter.CreatedTo,
            VigenciaEstado = filter.VigenciaEstado,
            ExpiraDesde = filter.ExpiraDesde,
            ExpiraHasta = filter.ExpiraHasta,
            VenceEnDias = filter.VenceEnDias,
            Standalone = filter.Standalone,
            ReferenceNumber = filter.ReferenceNumber,
        };
    }
}

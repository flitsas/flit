using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.Persons;

/// <summary>
/// Detalle multi-validación por persona (HU #11272 / CF-06 / ADR-0040): una petición devuelve
/// hasta <see cref="MaxPageSize"/> validaciones del documento normalizado, con trámites vinculados
/// y metadatos de tracking. Supersede el ancla exclusivo a <c>validationId</c> de ADR-0036 (decisión 2);
/// el endpoint por id permanece.
/// </summary>
public sealed record PersonBiometricValidationsResponse(
    string DocumentType,
    string DocumentNumber,
    string? Name,
    IReadOnlyList<PersonBiometricValidationDto> Validations,
    int Page,
    int PageSize,
    int Total,
    /// <summary>True si TODAS las validaciones de la página (y, si Total ≤ PageSize, del historial) son terminales.</summary>
    bool AllTerminal);

/// <summary>
/// Validación del detalle por persona: el <see cref="BiometricValidationDto"/> compartido (mismo JSON plano)
/// más <see cref="KyverumVerificationId"/>, que solo este detalle expone (compañía y red). Se extiende en vez
/// de añadir el campo al DTO base porque ese lo sirven muchos otros endpoints.
/// </summary>
public sealed record PersonBiometricValidationDto : BiometricValidationDto
{
    public PersonBiometricValidationDto(
        BiometricValidationDto validation,
        string? kyverumVerificationId,
        string? kyverumVerificationIdPrevious = null,
        bool kyverumRecuperable = false,
        DateTimeOffset? vencidaPorAdminAt = null,
        DateTimeOffset? vigenciaHasta = null)
        : base(validation)
    {
        VencidaPorAdminAt = vencidaPorAdminAt;
        VigenciaHasta = vigenciaHasta;
        KyverumVerificationId = kyverumVerificationId;
        KyverumVerificationIdPrevious = kyverumVerificationIdPrevious;
        KyverumRecuperable = kyverumRecuperable;
    }

    /// <summary>
    /// Id de la verificación en Kyverum Verify (<c>kyverum_verification_id</c>). <c>null</c> si el proveedor no es
    /// Kyverum, si aún no se envió o si la validación se canceló (la entidad lo limpia).
    /// </summary>
    public string? KyverumVerificationId { get; init; }

    /// <summary>
    /// Bug #15020 — id de la verificación Kyverum que canceló la activación del flujo manual (columna
    /// <c>kyverum_verification_id_previous</c> o, en filas anteriores a ella, el de la auditoría <c>kyverum_cancelado_por_manual</c>).
    /// <c>null</c> si no hubo cancelación.
    /// </summary>
    public string? KyverumVerificationIdPrevious { get; init; }

    /// <summary>
    /// Bug #15020 — <c>true</c> si «Actualizar desde Kyverum» (<c>POST …/sync-kyverum</c>) podría proceder: la fila es del flujo manual sin
    /// decisión humana (<c>manual_activo</c> o aprobada sin revisión), el trámite no está anulado/revocado y hay una verificación
    /// previa que consultar.
    /// </summary>
    public bool KyverumRecuperable { get; init; }

    /// <summary>
    /// Bug #15224 — cuándo un Super Admin venció a mano esta aprobación (HU #13824). La fila sigue <c>aprobado</c>, pero ya
    /// no sirve para trámites nuevos. <c>null</c> si nunca se venció a mano.
    /// </summary>
    public DateTimeOffset? VencidaPorAdminAt { get; init; }

    /// <summary>Bug #15224 — hasta cuándo vale la aprobación (solo aprobadas); alimenta el contador del detalle.</summary>
    public DateTimeOffset? VigenciaHasta { get; init; }

    /// <summary>Bug #15279 — vencida, sin firma conservada y en un estado que admite revalidar.</summary>
    public bool PuedeRevalidar { get; init; }
}

public sealed class ListPersonBiometricValidationsHandler(IProcedureInstanceRepository repo)
{
    public const int MinPageSize = 1;
    public const int MaxPageSize = 50;
    public const int DefaultPageSize = 20;

    public async Task<(PersonBiometricValidationsResponse? Result, string? Error)> HandleAsync(
        Guid tenantId,
        string? documentType,
        string? documentNumber,
        int page = 1,
        int pageSize = DefaultPageSize,
        bool mandatario = false,
        CancellationToken ct = default)
    {
        var (tipo, numero) = DocumentCanonicalNormalization.Normalize(documentType, documentNumber);
        if (tipo.Length == 0 || numero.Length == 0)
            return (null, "documento_requerido");

        page = page < 1 ? 1 : page;
        pageSize = Math.Clamp(pageSize, MinPageSize, MaxPageSize);
        var now = DateTimeOffset.UtcNow;

        // mandatario = la fila «Mandatario» del módulo Validaciones: su historial propio, que no cuelga de trámites.
        var (rows, total, anyNonTerminal) = mandatario
            ? await repo.ListMandatarioValidationsByPersonAsync(tenantId, tipo, numero, (page - 1) * pageSize, pageSize, ct)
            : await repo.ListBiometricValidationsByPersonAsync(tenantId, tipo, numero, (page - 1) * pageSize, pageSize, ct);

        if (total == 0)
            return (null, "not_found");

        var linked = mandatario
            ? new Dictionary<string, IReadOnlyList<LinkedProcedureDto>>()
            : await LoadLinkedAsync(tenantId, rows, ct);
        var previos = await ResolverPreviosAsync(rows, ct);
        var soloManual = new HashSet<Guid>();
        foreach (var fila in rows.Where(r => previos.GetValueOrDefault(r.Id) is not null))
            if (fila.EvaluarRecuperacionKyverum() != RecuperacionKyverumElegibilidad.ElegibleMezclada
                && await KyverumIdPrevioResolver.EsSoloManualAsync(repo, fila, ct))
                soloManual.Add(fila.Id);
        var revalidables = await ListTenantBiometricValidationsHandler.RevalidablesAsync(repo, rows, now, ct);
        var dtos = rows
            .Select(v => Enrich(v, now, linked, previos.GetValueOrDefault(v.Id), soloManual.Contains(v.Id)) with
            {
                PuedeRevalidar = ListTenantBiometricValidationsHandler.PuedeRevalidar(v, revalidables, now),
            })
            .ToList();
        var name = rows.Count > 0 ? rows[0].Name : null;

        return (new PersonBiometricValidationsResponse(
            rows[0].DocumentType,
            rows[0].DocumentNumber,
            name,
            dtos,
            page,
            pageSize,
            total,
            AllTerminal: !anyNonTerminal), null);
    }

    /// <summary>
    /// Bug #15020 — id de la verificación cancelada por validación. Solo las filas del flujo manual consultan la auditoría (las
    /// anteriores a la columna nueva): son pocas y evita una consulta por cada fila del historial.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, string?>> ResolverPreviosAsync(
        IReadOnlyList<ProcedureInstanceBiometricValidation> rows, CancellationToken ct)
    {
        var map = new Dictionary<Guid, string?>();
        foreach (var v in rows.Where(r => string.Equals(r.Provider, BiometricProviders.Manual, StringComparison.Ordinal)))
            map[v.Id] = await KyverumIdPrevioResolver.ResolveAsync(repo, v, ct);
        return map;
    }

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<LinkedProcedureDto>>> LoadLinkedAsync(
        Guid tenantId,
        IReadOnlyList<ProcedureInstanceBiometricValidation> rows,
        CancellationToken ct)
    {
        if (rows.Count == 0)
            return new Dictionary<string, IReadOnlyList<LinkedProcedureDto>>();

        var documents = rows
            .Select(v => (v.DocumentType, v.DocumentNumber))
            .Distinct()
            .ToList();

        var summaries = await repo.ListLinkedProceduresByIdentityDocumentsAsync(tenantId, documents, ct);
        return summaries.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<LinkedProcedureDto>)kv.Value
                .Select(s => new LinkedProcedureDto(s.InstanceId, s.ReferenceNumber, s.Status, s.Modalidad))
                .ToList());
    }

    private static PersonBiometricValidationDto Enrich(
        ProcedureInstanceBiometricValidation v,
        DateTimeOffset now,
        IReadOnlyDictionary<string, IReadOnlyList<LinkedProcedureDto>> linkedByIdentity,
        string? kyverumIdPrevio,
        bool soloManual)
    {
        var baseDto = IniciarBiometriaHandler.ToDto(v, now);
        var identityKey = BiometricRules.IdentidadKey(v.TenantId, v.DocumentType, v.DocumentNumber);
        var linked = linkedByIdentity.GetValueOrDefault(identityKey) ?? [];
        var linkedOthers = v.ProcedureInstanceId is { } primaryId
            ? linked.Where(p => p.InstanceId != primaryId).ToList()
            : linked;

        return new PersonBiometricValidationDto(
            baseDto with
            {
                ProcedureInstanceId = v.ProcedureInstanceId,
                ReferenceNumber = v.ProcedureInstance?.ReferenceNumber,
                Modalidad = (v.ProcedureInstance != null && v.ProcedureInstance.ProcedureType != null ? v.ProcedureInstance.ProcedureType.Family : ""),
                LinkedProcedures = linkedOthers,
                ProcedureStatus = v.ProcedureInstance?.Status,
            },
            v.KyverumVerificationId,
            kyverumIdPrevio,
            kyverumRecuperable: !soloManual && !string.IsNullOrWhiteSpace(kyverumIdPrevio)
                && !v.CongeladaPorTramite
                && KyverumIdPrevioResolver.EstadoPermite(v),
            vencidaPorAdminAt: v.ExpiredManuallyAt,
            vigenciaHasta: v.Status == BiometricEstados.Aprobado ? BiometricRules.FinVigenciaEfectiva(v) : null);
    }
}

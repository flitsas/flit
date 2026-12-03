using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.PlatePreassign;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Inventario de rangos de placas (HU #10650, Feature #10587). RLS permisiva a nivel BD; el scope
/// de tenant se fija por consistencia de auditoría. Patrón de <see cref="OtRequirementsRepository"/>.
/// </summary>
internal sealed class PlateRangeRepository : IPlateRangeRepository
{
    private readonly FlitDbContext _context;
    // Bug local 2026-09-16 (preasignación de placa — hijas de Concesión/Marca Blanca): opcional para
    // no romper los ~64 sitios que construyen este repositorio a mano con `new PlateRangeRepository(ctx)`
    // (mismo patrón que IPlateRangeRepository en OtClientProcedureRepository). Si es null, el criterio
    // de grant cae al comportamiento previo (solo grant propio del tenant).
    private readonly IEffectiveTransitOfficeListResolver? _effectiveOffices;

    public PlateRangeRepository(
        FlitDbContext context,
        IEffectiveTransitOfficeListResolver? effectiveOffices = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _effectiveOffices = effectiveOffices;
    }

    public Task<CreatePlateRangeResult> CreateRangeAsync(
        Guid companyTenantId,
        Guid transitOfficeId,
        string prefix,
        int rangeFrom,
        int rangeTo,
        Guid? createdBy,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantScopeAsync(
            companyTenantId,
            async () =>
            {
                var normalizedPrefix = prefix?.Trim().ToUpperInvariant() ?? string.Empty;
                var error = PlateRangeRules.Validate(normalizedPrefix, rangeFrom, rangeTo);
                if (error is not null)
                {
                    return CreatePlateRangeResult.Fail(error);
                }

                var plates = PlateRangeRules.Enumerate(normalizedPrefix, rangeFrom, rangeTo).ToList();

                // Rechaza solapamiento con placas ya registradas para el mismo OT (UNIQUE office+plate).
                var existing = await _context.PlateRangeDetails
                    .AsNoTracking()
                    .Where(d => d.TransitOfficeId == transitOfficeId && plates.Contains(d.Plate))
                    .Select(d => d.Plate)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (existing is not null)
                {
                    return CreatePlateRangeResult.Fail(
                        $"El rango se solapa con placas ya registradas para el OT (ej. {existing}).");
                }

                var now = DateTimeOffset.UtcNow;
                var range = new PlateRangeEntity
                {
                    Id = Guid.NewGuid(),
                    TenantId = companyTenantId,
                    TransitOfficeId = transitOfficeId,
                    Prefix = normalizedPrefix,
                    RangeFrom = rangeFrom,
                    RangeTo = rangeTo,
                    EditableUntil = now.Add(PlateRangeRules.EditWindow),
                    CreatedAt = now,
                    CreatedBy = createdBy,
                };
                _context.PlateRanges.Add(range);

                // HU #10797 — EF no conoce la relación plate_range_details → plate_ranges (PlateRangeId se
                // declara solo como Property, sin navegación ni HasForeignKey), así que NO ordena el INSERT
                // padre-antes-de-hijo y en PostgreSQL insertaba los detalles antes que el rango, violando
                // plate_range_details_plate_range_id_fkey. Persistimos el rango PRIMERO y luego los detalles,
                // en la MISMA transacción (ExecuteInTenantScopeAsync) para conservar la atomicidad.
                // (El proveedor InMemory de los tests no valida FKs, por eso el bug no se detectaba.)
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                foreach (var plate in plates)
                {
                    _context.PlateRangeDetails.Add(new PlateRangeDetailEntity
                    {
                        Id = Guid.NewGuid(),
                        PlateRangeId = range.Id,
                        TenantId = companyTenantId,
                        TransitOfficeId = transitOfficeId,
                        Plate = plate,
                        State = PlateState.Disponible,
                        CreatedAt = now,
                    });
                }

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return CreatePlateRangeResult.Ok(range.Id, plates.Count);
            },
            cancellationToken);

    public Task<IReadOnlyList<PlateRangeSummary>> ListRangesAsync(
        Guid companyTenantId,
        Guid? transitOfficeId,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantScopeAsync(
            companyTenantId,
            async () =>
            {
                var ranges = await _context.PlateRanges
                    .AsNoTracking()
                    .Where(r => r.TenantId == companyTenantId
                        && (transitOfficeId == null || r.TransitOfficeId == transitOfficeId))
                    .OrderByDescending(r => r.CreatedAt)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                var result = new List<PlateRangeSummary>(ranges.Count);
                foreach (var r in ranges)
                {
                    var available = await _context.PlateRangeDetails
                        .AsNoTracking()
                        .CountAsync(
                            d => d.PlateRangeId == r.Id && d.State == PlateState.Disponible,
                            cancellationToken)
                        .ConfigureAwait(false);

                    result.Add(new PlateRangeSummary(
                        r.Id, r.TenantId, r.TransitOfficeId, r.Prefix, r.RangeFrom, r.RangeTo,
                        r.EditableUntil, r.RangeTo - r.RangeFrom + 1, available));
                }

                return (IReadOnlyList<PlateRangeSummary>)result;
            },
            cancellationToken);

    public Task<IReadOnlyList<PlateDetail>> ListDetailsAsync(
        Guid companyTenantId,
        Guid? transitOfficeId,
        string? state,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantScopeAsync(
            companyTenantId,
            async () =>
            {
                var details = await _context.PlateRangeDetails
                    .AsNoTracking()
                    .Where(d => d.TenantId == companyTenantId
                        && (transitOfficeId == null || d.TransitOfficeId == transitOfficeId)
                        && (state == null || d.State == state))
                    .OrderBy(d => d.Plate)
                    .Select(d => new PlateDetail(
                        d.Id, d.PlateRangeId, d.TenantId, d.TransitOfficeId, d.Plate, d.State, d.ProcedureInstanceId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                return (IReadOnlyList<PlateDetail>)details;
            },
            cancellationToken);

    public async Task<Guid?> ResolveOfficeIdAsync(Guid otTenantId, CancellationToken cancellationToken = default)
    {
        var officeId = await _context.TransitOfficeProfiles
            .AsNoTracking()
            .Where(p => p.TenantId == otTenantId)
            .Select(p => p.TransitOfficeId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return officeId == Guid.Empty ? null : officeId;
    }

    // HU #12853 (Feature #12846, Épica #12751) — IsAssignmentAllowedAsync (wrapper booleano de este
    // método) se retiró: se quedó sin llamador al apagarse /plate-preassign/status, su último consumidor.
    // HU #10806 — evalúa el AND de tres flags devolviendo el MOTIVO del corte. Lee bajo el guard
    // cross-tenant (row_security off), consistente con ListEligibleCompaniesAsync, porque toca filas
    // del OT (ot_requirements) y del grant que pertenecen a tenants distintos al de la compañía.
    public Task<PlateAssignmentEligibility> EvaluateAssignmentEligibilityAsync(
        Guid companyTenantId,
        Guid transitOfficeId,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(async () =>
        {
            var companyFlag = await _context.TenantOperationalPolicies
                .AsNoTracking()
                .Where(p => p.TenantId == companyTenantId)
                .Select(p => (bool?)p.PlatePreassignEnabled)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false) ?? false;

            // La compañía no usa preasignación → ruta estándar, sin fricción ni bloqueo.
            if (!companyFlag)
            {
                return PlateAssignmentEligibility.CompanyDisabled;
            }

            var grant = await _context.TenantTransitOfficeGrants
                .AsNoTracking()
                .AnyAsync(
                    g => g.TenantId == companyTenantId && g.TransitOfficeId == transitOfficeId && g.IsEnabled,
                    cancellationToken)
                .ConfigureAwait(false);

            // Bug local 2026-09-16 — una hija de Concesión/Marca Blanca NUNCA tiene grant propio
            // (TransitGrantMutationGuard lo prohíbe); su OT habilitado es el efectivo de la jerarquía
            // (mismo criterio que decide qué OT ve en el wizard). Solo se consulta si el grant directo
            // no alcanzó, para no pagar el costo extra en el caso común (tenant sin padre).
            if (!grant && _effectiveOffices is not null)
            {
                var effectiveOfficeIds = await _effectiveOffices
                    .ListEffectiveOfficeIdsAsync(companyTenantId, cancellationToken)
                    .ConfigureAwait(false);
                grant = effectiveOfficeIds.Contains(transitOfficeId);
            }

            var otAllows = await _context.OtRequirements
                .AsNoTracking()
                .Where(r => r.TransitOfficeId == transitOfficeId)
                .Select(r => (bool?)r.AllowPlatePreassign)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false) ?? false;

            // La compañía SÍ tiene el flag pero el OT no está habilitado (grant/allow) → mala config.
            return grant && otAllows
                ? PlateAssignmentEligibility.Allowed
                : PlateAssignmentEligibility.Misconfigured;
        }, cancellationToken);

    // HU #10797 — compañías elegibles para recibir un rango de este OT (alimenta el selector de la consola,
    // en vez de escribir el tenant id): OT con allow_plate_preassign + grant vigente + preasignación activa
    // de la compañía. Lectura cross-tenant (el OT lee nombres de otras compañías → row_security off).
    public Task<IReadOnlyList<EligibleCompany>> ListEligibleCompaniesAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(async () =>
        {
            var otAllows = await _context.OtRequirements
                .AsNoTracking()
                .Where(r => r.TransitOfficeId == transitOfficeId)
                .Select(r => (bool?)r.AllowPlatePreassign)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false) ?? false;
            if (!otAllows)
            {
                return (IReadOnlyList<EligibleCompany>)Array.Empty<EligibleCompany>();
            }

            var grantedTenantIds = await _context.TenantTransitOfficeGrants
                .AsNoTracking()
                .Where(g => g.TransitOfficeId == transitOfficeId && g.IsEnabled)
                .Select(g => g.TenantId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (grantedTenantIds.Count == 0)
            {
                return Array.Empty<EligibleCompany>();
            }

            var eligibleIds = await _context.TenantOperationalPolicies
                .AsNoTracking()
                .Where(p => grantedTenantIds.Contains(p.TenantId) && p.PlatePreassignEnabled)
                .Select(p => p.TenantId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            // Bug local 2026-09-16 — hijas de Concesión/Marca Blanca con flag propio pero sin grant
            // directo: elegibles si este OT está en su lista efectiva (jerarquía). No duplica las que
            // ya entraron por grant directo (grantedTenantIds las cubre arriba).
            if (_effectiveOffices is not null)
            {
                var candidateChildTenantIds = await _context.TenantOperationalPolicies
                    .AsNoTracking()
                    .Where(p => p.PlatePreassignEnabled && !grantedTenantIds.Contains(p.TenantId))
                    .Join(
                        _context.Tenants.AsNoTracking().Where(t => t.ParentTenantId != null),
                        p => p.TenantId,
                        t => t.Id,
                        (p, t) => t.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                foreach (var candidateId in candidateChildTenantIds)
                {
                    var effectiveOfficeIds = await _effectiveOffices
                        .ListEffectiveOfficeIdsAsync(candidateId, cancellationToken)
                        .ConfigureAwait(false);
                    if (effectiveOfficeIds.Contains(transitOfficeId))
                    {
                        eligibleIds.Add(candidateId);
                    }
                }
            }

            if (eligibleIds.Count == 0)
            {
                return Array.Empty<EligibleCompany>();
            }

            return (IReadOnlyList<EligibleCompany>)await _context.Tenants
                .AsNoTracking()
                .Where(t => eligibleIds.Contains(t.Id))
                .OrderBy(t => t.LegalName)
                .Select(t => new EligibleCompany(t.Id, t.LegalName))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }, cancellationToken);

    public Task<CreatePlateRangeResult> EditRangeAsync(
        Guid rangeId,
        string prefix,
        int rangeFrom,
        int rangeTo,
        Guid? updatedBy,
        CancellationToken cancellationToken = default)
    {
        var normalizedPrefix = prefix?.Trim().ToUpperInvariant() ?? string.Empty;

        return ExecuteInTenantScopeAsync(
            Guid.Empty,
            async () =>
            {
                var range = await _context.PlateRanges
                    .FirstOrDefaultAsync(r => r.Id == rangeId, cancellationToken)
                    .ConfigureAwait(false);

                if (range is null)
                {
                    return CreatePlateRangeResult.Fail("El rango no existe.");
                }

                if (DateTimeOffset.UtcNow >= range.EditableUntil)
                {
                    return CreatePlateRangeResult.Fail("La ventana de edición del rango (60 min) ya venció.");
                }

                var inUse = await _context.PlateRangeDetails
                    .AsNoTracking()
                    .AnyAsync(
                        d => d.PlateRangeId == rangeId
                            && (d.State == PlateState.Preasignada || d.State == PlateState.Utilizada),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (inUse)
                {
                    return CreatePlateRangeResult.Fail("No se puede editar: el rango tiene placas preasignadas o utilizadas.");
                }

                var error = PlateRangeRules.Validate(normalizedPrefix, rangeFrom, rangeTo);
                if (error is not null)
                {
                    return CreatePlateRangeResult.Fail(error);
                }

                var plates = PlateRangeRules.Enumerate(normalizedPrefix, rangeFrom, rangeTo).ToList();

                // Solapamiento con placas de OTROS rangos del mismo OT (excluye las de este rango).
                var overlap = await _context.PlateRangeDetails
                    .AsNoTracking()
                    .Where(d => d.TransitOfficeId == range.TransitOfficeId
                        && d.PlateRangeId != rangeId
                        && plates.Contains(d.Plate))
                    .Select(d => d.Plate)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (overlap is not null)
                {
                    return CreatePlateRangeResult.Fail($"El rango se solapa con placas ya registradas para el OT (ej. {overlap}).");
                }

                var oldDetails = await _context.PlateRangeDetails
                    .Where(d => d.PlateRangeId == rangeId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                _context.PlateRangeDetails.RemoveRange(oldDetails);

                var now = DateTimeOffset.UtcNow;
                range.Prefix = normalizedPrefix;
                range.RangeFrom = rangeFrom;
                range.RangeTo = rangeTo;
                range.UpdatedAt = now;
                range.UpdatedBy = updatedBy;

                foreach (var plate in plates)
                {
                    _context.PlateRangeDetails.Add(new PlateRangeDetailEntity
                    {
                        Id = Guid.NewGuid(),
                        PlateRangeId = range.Id,
                        TenantId = range.TenantId,
                        TransitOfficeId = range.TransitOfficeId,
                        Plate = plate,
                        State = PlateState.Disponible,
                        CreatedAt = now,
                    });
                }

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return CreatePlateRangeResult.Ok(range.Id, plates.Count);
            },
            cancellationToken);
    }

    public Task<PlateOpResult> SetPlateStateAsync(
        Guid plateDetailId,
        string targetState,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantScopeAsync(
            Guid.Empty,
            async () =>
            {
                var detail = await _context.PlateRangeDetails
                    .FirstOrDefaultAsync(d => d.Id == plateDetailId, cancellationToken)
                    .ConfigureAwait(false);

                if (detail is null)
                {
                    return PlateOpResult.Fail("La placa no existe.");
                }

                if (!PlateStateMachine.IsValidTransition(detail.State, targetState))
                {
                    return PlateOpResult.Fail($"Transición de placa no permitida: {detail.State} → {targetState}.");
                }

                detail.State = targetState;
                detail.UpdatedAt = DateTimeOffset.UtcNow;

                // Al liberar/revocar, se suelta el vínculo con el trámite.
                if (targetState is PlateState.Disponible or PlateState.Revocada or PlateState.Bloqueada)
                {
                    detail.ProcedureInstanceId = null;
                    detail.ReservedAt = null;
                }

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return PlateOpResult.Ok;
            },
            cancellationToken);

    public Task<bool> TryReservePlateAsync(
        Guid companyTenantId,
        Guid transitOfficeId,
        string plate,
        Guid procedureInstanceId,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantScopeAsync(
            companyTenantId,
            async () =>
            {
                var normalized = plate?.Trim().ToUpperInvariant() ?? string.Empty;
                var detail = await _context.PlateRangeDetails
                    .FirstOrDefaultAsync(
                        d => d.TenantId == companyTenantId
                            && d.TransitOfficeId == transitOfficeId
                            && d.Plate == normalized,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (detail is null)
                {
                    return false;
                }

                // Idempotencia: ya reservada para este mismo trámite.
                if (detail.State == PlateState.Preasignada && detail.ProcedureInstanceId == procedureInstanceId)
                {
                    return true;
                }

                if (detail.State != PlateState.Disponible)
                {
                    return false;
                }

                detail.State = PlateState.Preasignada;
                detail.ProcedureInstanceId = procedureInstanceId;
                detail.ReservedAt = DateTimeOffset.UtcNow;
                detail.UpdatedAt = detail.ReservedAt;

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    public Task<bool> IsPlateAvailableAsync(
        Guid companyTenantId,
        Guid transitOfficeId,
        string plate,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantScopeAsync(
            companyTenantId,
            async () =>
            {
                var normalized = plate?.Trim().ToUpperInvariant() ?? string.Empty;
                return await _context.PlateRangeDetails
                    .AsNoTracking()
                    .AnyAsync(
                        d => d.TenantId == companyTenantId
                            && d.TransitOfficeId == transitOfficeId
                            && d.Plate == normalized
                            && d.State == PlateState.Disponible,
                        cancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// Bug #14795 — ¿la fila del inventario (no disponible) puede reasignarse? Revocada sin trámite, o
    /// preasignada/utilizada atada a un trámite que ya liberó la placa o ya no existe. La consulta corre
    /// bajo el scope de tenant vigente: la fila es de la misma compañía que el trámite dueño.
    /// </summary>
    private async Task<bool> IsReclaimableAsync(PlateRangeDetailEntity row, CancellationToken cancellationToken)
    {
        if (row.State == PlateState.Revocada && row.ProcedureInstanceId is null)
        {
            return true;
        }

        if (row.State is not (PlateState.Preasignada or PlateState.Utilizada) || row.ProcedureInstanceId is not { } ownerId)
        {
            return false;
        }

        var owner = await _context.ProcedureInstances
            .AsNoTracking()
            .Where(p => p.Id == ownerId)
            .Select(p => new { p.Status, p.DeletedAt })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return owner is null
            || owner.DeletedAt is not null
            || Flit.Tramites.Domain.Tramites.Estados.TramiteEstado.EstadosQueLiberanPlaca.Contains(owner.Status);
    }

    // HU #10800 — asignación de placa FUERA DE RANGO: registra la placa como un rango ad-hoc de 1 placa
    // (prefijo + número parseados) y la reserva al trámite. Respeta el modelo (plate_range_id NOT NULL) y
    // la unicidad (uq_plate_range_details_office_plate) sin cambio de esquema.
    public Task<PlateOpResult> ReserveOutOfRangePlateAsync(
        Guid companyTenantId,
        Guid transitOfficeId,
        string plate,
        Guid procedureInstanceId,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantScopeAsync(
            companyTenantId,
            async () =>
            {
                var normalized = plate?.Trim().ToUpperInvariant() ?? string.Empty;
                var parsed = PlateRangeRules.ParsePlate(normalized);
                if (parsed is null)
                {
                    return PlateOpResult.Fail(PlateRangeRules.InvalidPlateFormatMessage);
                }

                var now = DateTimeOffset.UtcNow;

                // ¿Ya existe la placa en el inventario del (compañía, OT)?
                var existing = await _context.PlateRangeDetails
                    .FirstOrDefaultAsync(
                        d => d.TenantId == companyTenantId
                            && d.TransitOfficeId == transitOfficeId
                            && d.Plate == normalized,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is not null)
                {
                    // Idempotente: ya reservada para este mismo trámite.
                    if (existing.State == PlateState.Preasignada && existing.ProcedureInstanceId == procedureInstanceId)
                    {
                        return PlateOpResult.Ok;
                    }
                    // Disponible → se reserva.
                    if (existing.State == PlateState.Disponible)
                    {
                        existing.State = PlateState.Preasignada;
                        existing.ProcedureInstanceId = procedureInstanceId;
                        existing.ReservedAt = now;
                        existing.UpdatedAt = now;
                        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        return PlateOpResult.Ok;
                    }
                    // Bug #14795 — reserva tolerante: recupera filas que quedaron atascadas aunque nadie
                    // las use. 'revocada' = liberada por el OT («Liberar placa», sin trámite); y una
                    // fila preasignada/utilizada cuyo trámite ya liberó la placa (rechazado, anulado,
                    // revocado) o ya no existe. 'bloqueada' y los trámites vivos siguen fallando.
                    if (await IsReclaimableAsync(existing, cancellationToken).ConfigureAwait(false))
                    {
                        existing.State = PlateState.Preasignada;
                        existing.ProcedureInstanceId = procedureInstanceId;
                        existing.ReservedAt = now;
                        existing.UsedAt = null;
                        existing.UpdatedAt = now;
                        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        return PlateOpResult.Ok;
                    }
                    if (existing.ProcedureInstanceId is not null)
                    {
                        return PlateOpResult.Fail(
                            $"La placa {normalized} ya está asignada a otro trámite de este organismo de tránsito. Elija una placa diferente.");
                    }
                    // Utilizada / bloqueada / revocada sin trámite asociado.
                    return PlateOpResult.Fail(
                        $"La placa {normalized} ya está registrada para este organismo de tránsito y no está disponible. Elija una placa diferente.");
                }

                // La unicidad del inventario es (transit_office_id, plate), SIN tenant, mientras que la
                // consulta anterior corre bajo RLS: una placa registrada por otra compañía del mismo OT
                // es invisible y el INSERT moría contra uq_plate_range_details_office_plate (500 sin
                // motivo para el operador). Se verifica cross-tenant antes de insertar.
                if (await PlateExistsInOfficeAsync(transitOfficeId, normalized, cancellationToken).ConfigureAwait(false))
                {
                    // Bug #14795 — si la fila de la otra compañía quedó atascada (revocada, o su trámite
                    // ya liberó la placa / no existe), se traspasa a la compañía actual.
                    if (await TryReclaimFromOtherCompanyAsync(
                            companyTenantId, transitOfficeId, normalized, parsed.Value, procedureInstanceId, now, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        return PlateOpResult.Ok;
                    }

                    return PlateOpResult.Fail(
                        $"La placa {normalized} ya está asignada en este organismo de tránsito (registrada por otra compañía). Elija una placa diferente.");
                }

                var (prefix, number) = parsed.Value;

                // Rango ad-hoc de 1 placa (contenedor para satisfacer la FK plate_range_id NOT NULL).
                // uq_plate_ranges_office_prefix_bounds es por (OT, prefijo, desde, hasta): si el rango
                // ad-hoc ya existe se reutiliza en vez de insertar un duplicado que rompería la carga.
                var range = await _context.PlateRanges
                    .FirstOrDefaultAsync(
                        r => r.TransitOfficeId == transitOfficeId
                            && r.Prefix == prefix
                            && r.RangeFrom == number
                            && r.RangeTo == number,
                        cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    if (range is null)
                    {
                        range = new PlateRangeEntity
                        {
                            Id = Guid.NewGuid(),
                            TenantId = companyTenantId,
                            TransitOfficeId = transitOfficeId,
                            Prefix = prefix,
                            RangeFrom = number,
                            RangeTo = number,
                            EditableUntil = now, // ad-hoc: sin ventana de edición útil
                            CreatedAt = now,
                        };
                        _context.PlateRanges.Add(range);
                        // FK: el padre primero (mismo criterio que CreateRangeAsync, HU #10797).
                        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }

                    _context.PlateRangeDetails.Add(new PlateRangeDetailEntity
                    {
                        Id = Guid.NewGuid(),
                        PlateRangeId = range.Id,
                        TenantId = companyTenantId,
                        TransitOfficeId = transitOfficeId,
                        Plate = normalized,
                        State = PlateState.Preasignada,
                        ProcedureInstanceId = procedureInstanceId,
                        ReservedAt = now,
                        CreatedAt = now,
                        UpdatedAt = now,
                    });
                    await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (DbUpdateException)
                {
                    // Última defensa ante una carrera por la misma placa: los índices únicos del OT no
                    // pueden escapar como 500 al operador, que necesita saber qué corregir.
                    return PlateOpResult.Fail(
                        $"La placa {normalized} ya está asignada en este organismo de tránsito. Elija una placa diferente.");
                }

                return PlateOpResult.Ok;
            },
            cancellationToken);

    // Bug #14795 — traspasa a la compañía actual una placa del inventario del OT registrada por OTRA
    // compañía y recuperable (misma regla que IsReclaimableAsync). La fila y su trámite dueño son
    // invisibles bajo RLS, así que lectura y escritura van con row_security=off acotado a este método
    // (se reactiva en finally, igual que PlateExistsInOfficeAsync).
    //
    // Rango: se mueve el rango ad-hoc de 1 placa a la compañía actual en vez de dejar el detalle
    // apuntando a un rango ajeno (FK/RLS cruzados). uq_plate_ranges_office_prefix_bounds es por
    // (OT, prefijo, desde, hasta) SIN tenant, por lo que no se puede crear un duplicado para la compañía
    // actual: se reasigna el existente. Si el rango contiene más placas que ésta (no es ad-hoc), se
    // rechaza para no arrebatarle inventario a la otra compañía.
    private async Task<bool> TryReclaimFromOtherCompanyAsync(
        Guid companyTenantId,
        Guid transitOfficeId,
        string plate,
        (string Prefix, int Number) parsed,
        Guid procedureInstanceId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var relational = _context.Database.IsRelational();

        // Flush acotado: con row_security=off el SaveChanges del traspaso escribiría TODO lo pendiente del
        // contexto sin RLS. Este método solo se alcanza desde ReserveOutOfRangePlateAsync, que no deja
        // cambios sin guardar, pero si un llamador futuro los dejara se falla cerrado (no se traspasa)
        // en vez de escribirlos con la RLS apagada.
        if (_context.ChangeTracker.HasChanges())
        {
            return false;
        }

        if (relational)
        {
            await _context.Database
                .ExecuteSqlRawAsync("SET LOCAL row_security = off", cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            var row = await _context.PlateRangeDetails
                .FirstOrDefaultAsync(
                    d => d.TransitOfficeId == transitOfficeId && d.Plate == plate,
                    cancellationToken)
                .ConfigureAwait(false);
            // Una fila 'disponible' sin trámite también se traspasa: es el estado en que quedan las placas
            // al anular o revocar el trámite de la otra compañía (y al rechazarlo). El candado de abajo
            // (rango ad-hoc de 1 placa) impide tomar inventario real de rangos de esa compañía.
            var libre = row is { State: PlateState.Disponible, ProcedureInstanceId: null };
            if (row is null || row.TenantId == companyTenantId
                || (!libre && !await IsReclaimableAsync(row, cancellationToken).ConfigureAwait(false)))
            {
                return false;
            }

            // El rango DEBE existir y ser ad-hoc: de 1 placa, sin otros detalles y creado por
            // ReserveOutOfRangePlateAsync, que lo marca con EditableUntil = CreatedAt (los de la consola de
            // rangos nacen con ventana de edición futura). Sin esa marca un rango real de 1 placa de la otra
            // compañía podría arrebatársele.
            var range = await _context.PlateRanges
                .FirstOrDefaultAsync(r => r.Id == row.PlateRangeId, cancellationToken)
                .ConfigureAwait(false);
            if (range is null
                || range.RangeFrom != range.RangeTo
                || range.EditableUntil > range.CreatedAt + AdHocRangeTolerance
                || await _context.PlateRangeDetails
                    .AnyAsync(d => d.PlateRangeId == range.Id && d.Id != row.Id, cancellationToken)
                    .ConfigureAwait(false))
            {
                return false;
            }

            range.TenantId = companyTenantId;
            row.TenantId = companyTenantId;
            row.State = PlateState.Preasignada;
            row.ProcedureInstanceId = procedureInstanceId;
            row.ReservedAt = now;
            row.UsedAt = null;
            row.UpdatedAt = now;
            try
            {
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                // Incluye DbUpdateConcurrencyException (RowVersion) cuando dos reservas compiten por la
                // misma placa: el perdedor recibe un fallo controlado, no un 500. EF Core usa savepoint
                // automático en SaveChanges dentro de una transacción de usuario, así que la transacción
                // de Postgres no queda abortada. Se sueltan las entidades para que un SaveChanges
                // posterior del llamador no reintente el traspaso fallido.
                _context.Entry(row).State = EntityState.Detached;
                _context.Entry(range).State = EntityState.Detached;
                return false;
            }

            return true;
        }
        finally
        {
            if (relational)
            {
                await RestoreRowSecurityAsync().ConfigureAwait(false);
            }
        }
    }

    // Tolerancia con la que se reconoce un rango ad-hoc (EditableUntil = CreatedAt = now al crearlo).
    private static readonly TimeSpan AdHocRangeTolerance = TimeSpan.FromSeconds(1);

    // Reactiva la RLS con CancellationToken.None: si la operación se canceló, el reset debe correr igual.
    // Si la transacción quedó abortada el reset falla; se traga ese fallo (y no se relanza) para NO
    // enmascarar la excepción original que viaja por el finally. Es seguro: SET LOCAL solo vive hasta el
    // fin de la transacción, y una transacción abortada termina en rollback, que lo revierte igual.
#pragma warning disable CA1031 // Se traga a propósito: ver comentario.
    private async Task RestoreRowSecurityAsync()
    {
        try
        {
            await _context.Database
                .ExecuteSqlRawAsync("SET LOCAL row_security = on", CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            // intencionalmente vacío: ver comentario del método.
        }
    }
#pragma warning restore CA1031

    // ¿La placa ya está en el inventario del OT, sin importar la compañía dueña? Es la pregunta que
    // responde el índice uq_plate_range_details_office_plate, así que debe evaluarse igual que él:
    // sin RLS. Se reactiva row_security al terminar para que el INSERT posterior siga acotado al tenant.
    private async Task<bool> PlateExistsInOfficeAsync(
        Guid transitOfficeId,
        string plate,
        CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            return await _context.PlateRangeDetails
                .AsNoTracking()
                .AnyAsync(d => d.TransitOfficeId == transitOfficeId && d.Plate == plate, cancellationToken)
                .ConfigureAwait(false);
        }

        await _context.Database
            .ExecuteSqlRawAsync("SET LOCAL row_security = off", cancellationToken)
            .ConfigureAwait(false);
        try
        {
            return await _context.PlateRangeDetails
                .AsNoTracking()
                .AnyAsync(d => d.TransitOfficeId == transitOfficeId && d.Plate == plate, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await RestoreRowSecurityAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ExecuteInTenantScopeAsync<T>(
        Guid tenantId,
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            return await action().ConfigureAwait(false);
        }

        // Si ya hay una transacción ambiente (p.ej. este repo se invoca DENTRO del scope de otro,
        // como OtClientProcedureRepository.AssignPlateAsync — Flujo B), NO abrir otra: abrir una
        // segunda transacción sobre la misma conexión lanza "connection is already in a transaction".
        // Nos unimos a la existente, fijamos el tenant (SET LOCAL) y ejecutamos; el commit lo hace el
        // scope externo. Tampoco se usa ExecutionStrategy aquí (ya la aporta el scope externo).
        if (_context.Database.CurrentTransaction is not null)
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('app.current_tenant_id', {tenantId.ToString()}, true)",
                cancellationToken).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var transaction = await _context.Database
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (transaction.ConfigureAwait(false))
            {
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT set_config('app.current_tenant_id', {tenantId.ToString()}, true)",
                    cancellationToken).ConfigureAwait(false);

                var result = await action().ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }).ConfigureAwait(false);
    }

    // HU #10797 — lectura cross-tenant (el OT lee compañías de otros tenants): desactiva RLS localmente
    // dentro de una transacción. Mismo patrón que OtClientProcedureRepository. No-op fuera de relacional.
    private async Task<T> ExecuteCrossTenantReadAsync<T>(
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            return await action().ConfigureAwait(false);
        }

        if (_context.Database.CurrentTransaction is not null)
        {
            await _context.Database.ExecuteSqlRawAsync(
                "SET LOCAL row_security = off", cancellationToken).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var transaction = await _context.Database
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (transaction.ConfigureAwait(false))
            {
                await _context.Database.ExecuteSqlRawAsync(
                    "SET LOCAL row_security = off", cancellationToken).ConfigureAwait(false);
                var result = await action().ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }).ConfigureAwait(false);
    }
}

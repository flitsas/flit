using System.Text.Json;
using Flit.Admin.Domain.Common;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.OtQueries;
using Flit.Admin.Domain.PlatePreassign;
using Flit.Infrastructure.OtClientProcedures;
using Flit.Modules.Quipux.Domain.Envios;
using Flit.Queries.Domain;
using Flit.Queries.Domain.Documentos;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.RevocationRequests;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Trámites de clientes OT — lectura/escritura cross-tenant vía grants (HU #10217).
/// En PostgreSQL desactiva RLS localmente solo para joins autorizados por grant;
/// en InMemory filtra explícitamente por tenant y transit_office_id.
/// </summary>
internal sealed class OtClientProcedureRepository : IOtClientProcedureRepository
{
    // HU #10805 — field_value donde el gestor guarda el dígito de preferencia de placa (0-9).
    private const string PlatePreferredLastDigitFieldKey = "plate_preferred_last_digit";
    private const string PlatePreferredLastDigitDeclaredFieldKey = "plate_preferred_last_digit_declared";
    private const string PlateFieldKey = "plate";
    private const string PlateSourceConsultation = "consultation";

    private readonly FlitDbContext _context;
    private readonly ITramiteTransitionPublisher _transitionPublisher;
    private readonly IPlateRangeRepository? _plateRepo;
    private readonly IConsolidadoRegeneracionQueue? _regeneracionQueue;
    private readonly ILogger<OtClientProcedureRepository> _logger;
    private readonly IEffectiveTransitOfficeListResolver? _effectiveOffices;
    private readonly Flit.Tramites.Application.Documents.IFurTemplateResolver? _furTemplateResolver;
    private readonly IOtUserClientScopeResolver? _clientScope;
    private readonly ITramiteFirmaEvaluator _firma;
    private readonly IAccesoVersionesAnteriores? _accesoVersiones;

    /// <summary>
    /// Alcance de compañías cliente del usuario en curso para la operación actual (<c>null</c> = todas). Lo fija
    /// <see cref="ExecuteOtScopedAsync{T}(Guid,Guid?,Func{Guid,Task{T}},CancellationToken)"/> antes de leer nada
    /// y lo aplica <see cref="BuildAccessibleQuery"/>: es el único punto por donde pasan la bandeja, los contadores,
    /// el detalle y todas las acciones (aprobar, rechazar, revocar, placa…).
    /// <para>Invariante: es estado mutable de un repositorio scoped (una instancia por petición), válido porque las
    /// operaciones de la instancia son SECUENCIALES (nunca se invocan dos en paralelo con <c>Task.WhenAll</c>: tampoco
    /// lo permitiría el <c>DbContext</c>) y cada una lo vuelve a fijar en <c>ExecuteOtScopedAsync</c> antes de leer.</para>
    /// </summary>
    private Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction? _clientRestriction;

    public OtClientProcedureRepository(
        FlitDbContext context,
        ITramiteTransitionPublisher transitionPublisher,
        IPlateRangeRepository? plateRepo = null,
        IConsolidadoRegeneracionQueue? regeneracionQueue = null,
        ILogger<OtClientProcedureRepository>? logger = null,
        IEffectiveTransitOfficeListResolver? effectiveOffices = null,
        Flit.Tramites.Application.Documents.IFurTemplateResolver? furTemplateResolver = null,
        IOtUserClientScopeResolver? clientScope = null,
        ITramiteFirmaEvaluator? firma = null,
        // HU #15252 — sin él el detalle del organismo no nombra ninguna versión anterior.
        IAccesoVersionesAnteriores? accesoVersiones = null)
    {
        _accesoVersiones = accesoVersiones;
        _firma = firma ?? new TramiteFirmaEvaluator(new ProcedureInstanceRepository(context));
        // Alcance de compañías cliente por usuario OT. Null en tests que construyen el repo a mano: todas.
        _clientScope = clientScope;
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _transitionPublisher = transitionPublisher ?? throw new ArgumentNullException(nameof(transitionPublisher));
        _plateRepo = plateRepo;
        // HU #12796 (Épica #12760, D1) — hitos de la decisión del OT y de la asignación de placa. Null en
        // tests que no la ejercitan: sin cola, solo el camino perezoso.
        _regeneracionQueue = regeneracionQueue;
        _logger = logger ?? NullLogger<OtClientProcedureRepository>.Instance;

        // Bug #12912 — salud de la bandeja: «con grant vigente» incluye la red (Concesión / Marca
        // Blanca). Null en tests que construyen el repo a mano: criterio previo de grant propio.
        _effectiveOffices = effectiveOffices;
        // HU8 (Caso C 2026-11-09) — catálogo de clasificación (singleton cacheado) para el grupo de placa
        // REMOLQUE / MAQUINARIA. Null en tests que construyen el repo a mano: solo cuentan las listas exactas.
        _furTemplateResolver = furTemplateResolver;
    }

    public Task<PagedResult<OtClientProcedure>> ListAsync(
        Guid otTenantId,
        OtClientProcedureFilter filter,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            async transitOfficeId =>
            {
                return await ExecuteCrossTenantReadAsync(
                    async () =>
                    {
                        filter = await ResolverFirmaAsync(transitOfficeId, filter, cancellationToken).ConfigureAwait(false);
                        var query = BuildAccessibleQuery(transitOfficeId);
                        query = ApplyListFilters(query, filter);

                        var totalCount = await query.LongCountAsync(cancellationToken).ConfigureAwait(false);
                        if (totalCount == 0)
                        {
                            return PagedResult<OtClientProcedure>.Empty;
                        }

                        var ordered = ApplyListSort(query, filter);
                        var rows = await ordered
                            .Skip((filter.Page - 1) * filter.PageSize)
                            .Take(filter.PageSize)
                            .Select(p => new
                            {
                                RawSubsanacionActiva = p.SubsanacionActiva,
                                Row = new OtClientProcedure
                            {
                                Id = p.Id,
                                ClientTenantId = p.TenantId,
                                ProcedureTypeId = p.ProcedureTypeId,
                                ReferenceNumber = p.ReferenceNumber,
                                Status = p.Status,
                                Familia = (p.ProcedureType != null ? p.ProcedureType.Family : ""),
                                PlateAssignedAt = p.PlateAssignedAt,
                                PlateUpdatedAt = p.PlateUpdatedAt,
                                // HU #10804 — soat_estado por fila (informativo para el OT). Lectura cross-tenant
                                // permitida bajo el 'SET LOCAL row_security = off' de ExecuteCrossTenantReadAsync.
                                SoatEstado = _context.ProcedureInstanceFieldValues
                                    .Where(f => f.ProcedureInstanceId == p.Id
                                        && f.FieldKey == Flit.Tramites.Domain.Tramites.Services.SoatGate.FieldKey)
                                    .Select(f => f.ValueText)
                                    .FirstOrDefault(),
                                // HU #10805 — dígito de preferencia (guía para el OT al asignar placa).
                                PlatePreferredLastDigit = _context.ProcedureInstanceFieldValues
                                    .Where(f => f.ProcedureInstanceId == p.Id
                                        && f.FieldKey == PlatePreferredLastDigitFieldKey)
                                    .Select(f => f.ValueText)
                                    .FirstOrDefault(),
                                // HU #14743 — marca «declarado» y Ruta Corta en la MISMA consulta (subconsultas
                                // correlacionadas por el índice de field_values por instancia; sin N+1 ni RUNT).
                                PlatePreferredLastDigitDeclared = _context.ProcedureInstanceFieldValues
                                    .Any(f => f.ProcedureInstanceId == p.Id
                                        && f.FieldKey == PlatePreferredLastDigitDeclaredFieldKey
                                        && f.ValueText == "true"),
                                PlacaRutaCorta = _context.ProcedureInstanceFieldValues
                                    .Any(f => f.ProcedureInstanceId == p.Id
                                        && f.FieldKey == PlateFieldKey
                                        && f.Source == PlateSourceConsultation
                                        && f.ValueText != null && f.ValueText != ""),
                                // Caso C 2026-11-09 — clase cruda del vehículo: el modal «Asignar placa» decide
                                // si exige el formato de carro ABC123. Mismo patrón de subconsulta correlacionada.
                                Clase = _context.ProcedureInstanceFieldValues
                                    .Where(f => f.ProcedureInstanceId == p.Id
                                        && f.FieldKey == VehicleFieldKeys.Class)
                                    .Select(f => f.ValueText)
                                    .FirstOrDefault(),
                                SoatPagado = _context.ProcedureInstanceFieldValues
                                    .Any(f => f.ProcedureInstanceId == p.Id
                                        && f.FieldKey == Flit.Tramites.Domain.Tramites.Estados.EnvioOtCheckFields.SoatPagado
                                        && f.ValueText == "true"),
                                ImpuestoDepartamentalPagado = _context.ProcedureInstanceFieldValues
                                    .Any(f => f.ProcedureInstanceId == p.Id
                                        && f.FieldKey == Flit.Tramites.Domain.Tramites.Estados.EnvioOtCheckFields.ImpuestoDepartamentalPagado
                                        && f.ValueText == "true"),
                                TransitOfficeId = p.TransitOfficeId,
                                CreatedAt = p.CreatedAt,
                                SubmittedAt = p.SubmittedAt,
                                Prioritario = p.Prioritario,
                                // Columnas denormalizadas para la grilla OT (VIN/placa/actores/gestor).
                                Placa = p.Plate,
                                Vin = p.Vin,
                                VendedorNombre = p.VendedorNombre,
                                CompradorNombre = p.CompradorNombre,
                                GestorNombre = _context.Users
                                    .Where(u => u.Id == p.CreatedByUserId)
                                    .Select(u => u.DisplayName)
                                    .FirstOrDefault(),
                                // Feature #12565 — sub-estado ACTIVO ('solicitada' | 'en_revision') de la solicitud
                                // de revocatoria, para el indicativo de la bandeja OT. Mismo criterio que el resto
                                // de esta proyección: subconsulta correlacionada, sin cambiar la forma de la query.
                                // Bug: filtrar por estado ANTES de ordenar por intento hacía que un
                                // rechazo VIEJO (intento 1) siguiera ganando cuando el intento 2, ya
                                // aprobado, quedaba fuera del WHERE. Ahora se trae el estado del intento
                                // de MAYOR AttemptNumber sin filtrar ('aprobada' compite en igualdad
                                // para saber cuál es el más reciente); el frontend decide no pintar
                                // nada cuando ese último es 'aprobada' (el trámite ya pasó a 'revocado').
                                RevocationRequestStatus = _context.ProcedureRevocationRequests
                                    .Where(r => r.ProcedureInstanceId == p.Id)
                                    .OrderByDescending(r => r.AttemptNumber)
                                    .Select(r => r.Status)
                                    .FirstOrDefault(),
                                DevolucionEstadoStatus = _context.ProcedureReturnRequests
                                    .Where(r => r.ProcedureInstanceId == p.Id)
                                    .Select(r => r.Status)
                                    .FirstOrDefault(),
                                // HU #14945 — motivo del rechazo en la MISMA consulta (subconsulta correlacionada,
                                // sin N+1): última fila del historial a 'rechazado', solo si el estado actual lo es.
                                MotivoRechazo = p.Status == TramiteEstado.Rechazado
                                    ? _context.ProcedureInstanceStatusHistories
                                        .Where(h => h.ProcedureInstanceId == p.Id && h.ToStatus == TramiteEstado.Rechazado)
                                        .OrderByDescending(h => h.ChangedAt)
                                        .ThenByDescending(h => h.Id)
                                        .Select(h => h.Reason)
                                        .FirstOrDefault()
                                    : null,
                            },
                                // HU #12791 — vigencia de los consolidados en la MISMA consulta de la fila:
                                // columnas de la instancia + Source del adjunto más reciente de cada tipo por
                                // subconsulta correlacionada (mismo patrón que el resto de la proyección).
                                // Sin consultas por fila: la derivación ocurre en memoria tras materializar.
                                Consolidado = new ConsolidadoColumnas(
                                    p.Status,
                                    p.IsMigrated,
                                    p.ConsolidadoWizardVigente,
                                    p.ConsolidadoWizardGeneradoEn,
                                    _context.ProcedureInstanceAttachments
                                        .Where(a => a.ProcedureInstanceId == p.Id && a.Tipo == ConsolidadoVigencia.TipoWizard)
                                        .OrderByDescending(a => a.UploadedAt)
                                        .Select(a => a.Source)
                                        .FirstOrDefault(),
                                    p.ConsolidadoMaestroVigente,
                                    p.ConsolidadoMaestroGeneradoEn,
                                    _context.ProcedureInstanceAttachments
                                        .Where(a => a.ProcedureInstanceId == p.Id && a.Tipo == ConsolidadoVigencia.TipoMaestro)
                                        .OrderByDescending(a => a.UploadedAt)
                                        .Select(a => a.Source)
                                        .FirstOrDefault()),
                                // HU #12791 (ampliación #12787 AC2) — última radicación VIGENTE ante Quipux
                                // (RegisteredAt con valor y estado registrado/aprobado; una 'fallido' nunca radicó y
                                // una 'rechazada' ya no es la versión de la secretaría: mismo criterio que
                                // MaestroRadicadoLookup). Subconsulta correlacionada en la misma consulta de la fila.
                                QuipuxRadicadoEn = _context.QuipuxSubmissions
                                        .Where(q => q.ProcedureInstanceId == p.Id
                                            && q.RegisteredAt != null
                                            && (q.Status == QuipuxSubmissionEstado.Registrado || q.Status == QuipuxSubmissionEstado.Aprobado))
                                        .OrderByDescending(q => q.RegisteredAt)
                                        .Select(q => q.RegisteredAt)
                                        .FirstOrDefault(),
                                QuipuxMaestroAttachmentId = _context.QuipuxSubmissions
                                        .Where(q => q.ProcedureInstanceId == p.Id
                                            && q.RegisteredAt != null
                                            && (q.Status == QuipuxSubmissionEstado.Registrado || q.Status == QuipuxSubmissionEstado.Aprobado))
                                        .OrderByDescending(q => q.RegisteredAt)
                                        .Select(q => (Guid?)q.AttachmentId)
                                        .FirstOrDefault(),
                            })
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        // HU8 (Caso C 2026-11-09) — grupo de placa por fila: una resolución por clase
                        // normalizada distinta (el catálogo lo cachea el resolver), nunca una consulta por fila.
                        var grupos = await PlateClassGroupResolution
                            .ResolveManyAsync(rows.Select(r => r.Row.Clase), _furTemplateResolver, cancellationToken)
                            .ConfigureAwait(false);

                        var items = rows
                            .Select(r => r.Row with
                            {
                                GrupoPlaca = PlateClassGroupResolution.Lookup(grupos, r.Row.Clase),
                                SubsanacionActiva = AdmiteCargaDocumentos(r.Row.Status, r.RawSubsanacionActiva),
                                MotivoRechazo = string.IsNullOrWhiteSpace(r.Row.MotivoRechazo) ? null : r.Row.MotivoRechazo,
                                ConsolidadoWizard = r.Consolidado.Wizard(),
                                ConsolidadoMaestro = r.Consolidado.Maestro(),
                                QuipuxRadicadoEn = r.QuipuxRadicadoEn,
                                QuipuxMaestroAttachmentId = r.QuipuxRadicadoEn is null ? null : r.QuipuxMaestroAttachmentId,
                            })
                            .ToList();

                        var enriched = await EnrichDisplayNamesAsync(items, cancellationToken)
                            .ConfigureAwait(false);

                        return new PagedResult<OtClientProcedure>(enriched, totalCount);
                    },
                    cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>
    /// Épica #13216 (HU #13390) — ver XML doc de la interfaz. Misma cadena que <see cref="ListAsync"/>
    /// (<see cref="ExecuteOtScopedAsync{T}(Guid,Guid?,Func{Guid,Task{T}},CancellationToken)"/> →
    /// <see cref="ExecuteCrossTenantReadAsync{T}"/> → <see cref="BuildAccessibleQuery"/> →
    /// <see cref="ApplyListFilters"/> → <see cref="ApplyListSort"/>), sin <c>Skip</c>/<c>Take</c> ni
    /// <c>Include</c>: la selección del lote es exactamente lo que la bandeja mostraría con el mismo filtro.
    /// Code review #13216 (Obs2): <paramref name="limite"/> es un <c>LIMIT</c> en SQL después del orden de la bandeja.
    /// </summary>
    public async Task<IReadOnlyList<OtClientProcedureRef>> ListAccessibleRefsAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        IReadOnlyCollection<Guid>? ids,
        Guid? transitOfficeIdOverride = null,
        int? limite = null,
        CancellationToken cancellationToken = default)
    {
        var refs = await ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            async transitOfficeId => await ExecuteCrossTenantReadAsync(
                async () =>
                {
                    filter = await ResolverFirmaAsync(transitOfficeId, filter, cancellationToken).ConfigureAwait(false);
                    // Modo ids: orden por defecto de la bandeja (prioritario, fecha desc, id desc).
                    var query = ApplyListSort(AccessibleRefsQuery(transitOfficeId, filter, ids), filter ?? new OtClientProcedureFilter())
                        .Select(p => new OtClientProcedureRef(p.Id, p.TenantId, p.ReferenceNumber, p.Plate));
                    if (limite is { } max)
                    {
                        query = query.Take(Math.Max(0, max));
                    }

                    return (IReadOnlyList<OtClientProcedureRef>)await query
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        // Sin organismo resoluble ExecuteOtScopedAsync devuelve default (null) sin leer nada: lista vacía.
        return refs ?? [];
    }

    /// <summary>
    /// Code review épica #13216 (Obs2) — ver XML doc de la interfaz. La misma cadena que
    /// <see cref="ListAccessibleRefsAsync"/> (organismo resuelto, lectura cross-tenant, <see cref="AccessibleRefsQuery"/>),
    /// contada en SQL. Sin organismo resoluble, <c>default(int)</c> = 0 sin leer nada.
    /// </summary>
    public Task<int> CountAccessibleRefsAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        IReadOnlyCollection<Guid>? ids,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            transitOfficeId => ExecuteCrossTenantReadAsync(
                async () =>
                {
                    filter = await ResolverFirmaAsync(transitOfficeId, filter, cancellationToken).ConfigureAwait(false);
                    return await AccessibleRefsQuery(transitOfficeId, filter, ids).CountAsync(cancellationToken)
                        .ConfigureAwait(false);
                },
                cancellationToken),
            cancellationToken);

    /// <summary>Universo, filtros e ids compartidos por la selección del lote y su conteo (#13390, Obs2).</summary>
    private IQueryable<ProcedureInstance> AccessibleRefsQuery(
        Guid transitOfficeId, OtClientProcedureFilter? filter, IReadOnlyCollection<Guid>? ids)
    {
        var query = BuildAccessibleQuery(transitOfficeId);
        if (filter is not null)
        {
            query = ApplyListFilters(query, filter);
        }

        if (ids is not null)
        {
            var idList = ids as List<Guid> ?? ids.ToList();
            query = query.Where(p => idList.Contains(p.Id));
        }

        return query;
    }

    public Task<OtClientProcedure?> GetByIdAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        CancellationToken cancellationToken = default) =>
        GetByIdAsync(otTenantId, procedureInstanceId, transitOfficeIdOverride: null, cancellationToken);

    public Task<OtClientProcedure?> GetByIdAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        Guid? transitOfficeIdOverride,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            transitOfficeId => FindAccessibleProcedureAsync(
                transitOfficeId,
                procedureInstanceId,
                cancellationToken),
            cancellationToken);

    /// <summary>HU #12578 — ver XML doc de la interfaz. Reutiliza <see cref="ExecuteOtScopedAsync{T}(Guid,Guid?,Func{Guid,Task{T}},CancellationToken)"/>
    /// (MISMA resolución que <see cref="ListAsync"/>/<see cref="GetByIdAsync(Guid,Guid,Guid?,CancellationToken)"/>): sin
    /// organismo resoluble, <c>default(Guid?)</c> es exactamente <c>null</c>, así que no hace falta
    /// ninguna rama especial aquí.</summary>
    public Task<Guid?> ResolveTransitOfficeIdAsync(
        Guid otTenantId,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            transitOfficeId => Task.FromResult<Guid?>(transitOfficeId),
            cancellationToken);

    public Task<OtBandejaHealth?> GetDeliveryHealthAsync(
        Guid otTenantId,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            async transitOfficeId =>
            {
                var grantedClientTenantIds = await ListGrantedClientTenantIdsAsync(
                    transitOfficeId,
                    cancellationToken).ConfigureAwait(false);

                return await ExecuteCrossTenantReadAsync(
                    async () =>
                    {
                        // Todos los 'entregado' dirigidos a este organismo, con o sin grant vigente:
                        // los "sin grant" son precisamente los que la bandeja no muestra (R09).
                        // HU #14964: el recorte (Specific o ExceptReserved) se aplica sobre este universo; sin cruzar el convenio.
                        var delivered = _context.ProcedureInstances
                            .Include(x => x.ProcedureType)
                            .AsNoTracking()
                            .Where(p => p.DeletedAt == null
                                && p.Status == TramiteEstado.Entregado
                                && p.TransitOfficeId == transitOfficeId);
                        if (_clientRestriction is { } healthRestriction)
                        {
                            delivered = healthRestriction.Apply(delivered, p => p.TenantId);
                        }

                        var deliveredTotal = await delivered
                            .CountAsync(cancellationToken).ConfigureAwait(false);

                        var deliveredWithGrant = grantedClientTenantIds.Count == 0
                            ? 0
                            : await delivered
                                .Where(p => grantedClientTenantIds.Contains(p.TenantId))
                                .CountAsync(cancellationToken).ConfigureAwait(false);

                        return (OtBandejaHealth?)new OtBandejaHealth(
                            transitOfficeId,
                            deliveredTotal,
                            deliveredWithGrant,
                            deliveredTotal - deliveredWithGrant);
                    },
                    cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<QueryFieldDto>?> GetBandejaFilterFieldsAsync(
        Guid otTenantId,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            async transitOfficeId =>
            {
                var clientTenantIds = await ListClientTenantIdsFromReceivedProceduresAsync(
                    transitOfficeId,
                    cancellationToken).ConfigureAwait(false);

                return await ExecuteCrossTenantReadAsync(
                    async () =>
                    {
                        // Empresas que ya entregaron trámites a este organismo (HU #12350 AC7).
                        var empresas = await _context.Tenants
                            .AsNoTracking()
                            .Where(t => clientTenantIds.Contains(t.Id))
                            .Select(t => new { t.Id, t.LegalName })
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        var empresaOptions = empresas
                            .OrderBy(t => t.LegalName, StringComparer.OrdinalIgnoreCase)
                            .Select(t => new QueryFieldOptionDto(t.Id.ToString(), t.LegalName))
                            .ToList();

                        // Los tipos que este organismo ha recibido de verdad. Aquí sí se mira lo
                        // recibido y no el catálogo entero: los 21 tipos de ADR-0050 en una lista
                        // plana obligarían a buscar entre tipos que este organismo nunca tramita.
                        var tipoIds = clientTenantIds.Count == 0
                            ? []
                            : await _context.ProcedureInstances
                                .AsNoTracking()
                                .Where(p => p.DeletedAt == null
                                    && p.TransitOfficeId == transitOfficeId
                                    && clientTenantIds.Contains(p.TenantId))
                                .SinBorradores()
                                .Select(p => p.ProcedureTypeId)
                                .Distinct()
                                .ToListAsync(cancellationToken)
                                .ConfigureAwait(false);

                        var tipos = await _context.ProcedureTypes
                            .AsNoTracking()
                            .Where(t => tipoIds.Contains(t.Id))
                            .Select(t => new { t.Id, t.Name, t.Family })
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        // Por Id y no por código, igual que el catálogo de Consultas del organismo:
                        // dentro de la superficie OT un tipo de trámite se nombra siempre por su Id.
                        var tipoOptions = TipoTramiteOptionCatalog.Build(
                            tipos.Select(t => (t.Id.ToString(), t.Name, (string?)t.Family)));

                        return (IReadOnlyList<QueryFieldDto>?)OtBandejaQueryFieldCatalog.Fields
                            // Un campo de opciones cuyo catálogo salió vacío NO se ofrece: un filtro
                            // que solo puede devolver cero se lee como que el dato no existe.
                            // Excepción, HU #14969 AC6: Empresa se ofrece siempre. Vacía significa
                            // «ningún cliente en tu alcance» y la UI lo dice con «Sin empresas en tu
                            // alcance»; ocultarla dejaba al usuario sin saber por qué no hay empresas.
                            .Where(f => f.Id != OtBandejaQueryFieldCatalog.TipoTramite
                                    || tipoOptions.Count > 0)
                            .Select(f => f.Id switch
                            {
                                OtBandejaQueryFieldCatalog.Empresa => f with { Options = empresaOptions },
                                OtBandejaQueryFieldCatalog.TipoTramite => f with { Options = tipoOptions },
                                _ => f,
                            })
                            .ToList();
                    },
                    cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    public Task<OtBandejaCounters?> GetBandejaCountersAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            async transitOfficeId =>
            {
                return await ExecuteCrossTenantReadAsync(
                    async () =>
                    {
                        // HU #12350 AC7 — mismo universo que la bandeja: trámites ya recibidos por el organismo.
                        // Epic #12686 (HU #12803) — y con los MISMOS filtros que la tabla (familia, búsqueda,
                        // condiciones…), salvo el estado y la marca de revocatoria: las tarjetas dicen
                        // cuántos hay de CADA clase; acotarlas a la elegida dejaría las demás en cero.
                        var accesibles = BuildAccessibleQuery(transitOfficeId);
                        if (filter is not null)
                        {
                            var sinTarjeta = await ResolverFirmaAsync(
                                transitOfficeId, SinFiltroDeTarjeta(filter), cancellationToken).ConfigureAwait(false);
                            accesibles = ApplyListFilters(accesibles, sinTarjeta);
                        }

                        // UNA consulta agrupada en vez de seis COUNT: la bandeja los pide juntos y
                        // seis viajes a la base para pintar una tira de cabecera no se justifican.
                        // ADR-0059 — cada tarjeta es UN estado del ciclo de vida.
                        var porEstado = await accesibles
                            .GroupBy(p => p.Status)
                            .Select(g => new { Status = g.Key, Total = g.Count() })
                            .ToDictionaryAsync(g => g.Status, g => g.Total, StringComparer.Ordinal, cancellationToken)
                            .ConfigureAwait(false);

                        int De(string estado) => porEstado.TryGetValue(estado, out var total) ? total : 0;

                        // Feature #12565 — Aprobados con solicitud de revocatoria
                        // ACTIVA: consulta aparte (no cabe en el agrupado por Status de
                        // arriba, que no sabe nada de `procedure_revocation_requests`). Cuenta trámites
                        // DISTINTOS, no filas de solicitud: el índice único activo-por-trámite
                        // (`uq_procedure_revocation_requests_active_per_instance`) ya garantiza que
                        // nunca hay más de una activa por instancia, pero `Distinct()` deja la
                        // intención explícita sin depender de ese detalle de esquema.
                        var solicitudesRevocatoria = await accesibles
                            .Where(p => _context.ProcedureRevocationRequests.Any(r =>
                                r.ProcedureInstanceId == p.Id
                                && (r.Status == ProcedureRevocationRequestStatus.Solicitada
                                    || r.Status == ProcedureRevocationRequestStatus.EnRevision)))
                            .Select(p => p.Id)
                            .Distinct()
                            .CountAsync(cancellationToken)
                            .ConfigureAwait(false);

                        return (OtBandejaCounters?)new OtBandejaCounters(
                            Preasignacion: De(TramiteEstado.Preasignacion),
                            Asignados: De(TramiteEstado.Asignado),
                            PorDecidir: De(TramiteEstado.Entregado),
                            Aprobados: De(TramiteEstado.Aprobado),
                            Rechazados: De(TramiteEstado.Rechazado),
                            Revocados: De(TramiteEstado.Revocado),
                            SolicitudesRevocatoria: solicitudesRevocatoria);
                    },
                    cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    public Task<IReadOnlyDictionary<string, int>?> GetBandejaFamilyCountsAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            async transitOfficeId =>
            {
                return await ExecuteCrossTenantReadAsync(
                    async () =>
                    {
                        // Mismo universo y mismo ApplyListFilters que la tabla y que los contadores por estado;
                        // aquí el estado SÍ acota (cada pestaña dice cuántas filas trae la tabla con ese estado)
                        // y la familia se descarta: es justo lo que las pestañas reparten.
                        var accesibles = BuildAccessibleQuery(transitOfficeId);
                        if (filter is not null)
                        {
                            var sinFamilia = await ResolverFirmaAsync(
                                transitOfficeId, SinFamilia(filter), cancellationToken).ConfigureAwait(false);
                            accesibles = ApplyListFilters(accesibles, sinFamilia);
                        }

                        // La familia vive en el TIPO (ADR-0050). Sin tipo no entra a ninguna pestaña.
                        var conteos = await accesibles
                            .Where(p => p.ProcedureType != null)
                            .GroupBy(p => p.ProcedureType!.Family.ToUpper())
                            .Select(g => new { Familia = g.Key, Total = g.Count() })
                            .ToListAsync(cancellationToken)
                            .ConfigureAwait(false);

                        var resultado = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var c in conteos)
                        {
                            var clave = (c.Familia ?? string.Empty).Trim().ToUpperInvariant();
                            resultado[clave] = resultado.GetValueOrDefault(clave) + c.Total;
                        }

                        return (IReadOnlyDictionary<string, int>?)resultado;
                    },
                    cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    public Task<OtClientProcedure?> ApproveAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        Guid? approvedBy,
        string source,
        Guid? mandateSignerId = null,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(
            otTenantId,
            procedureInstanceId,
            TramiteEstado.Aprobado,
            approvedBy,
            reason: null,
            source,
            cancellationToken,
            mandateSignerId,
            transitOfficeIdOverride: transitOfficeIdOverride);

    public Task<OtClientProcedure?> RejectAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string reason,
        Guid? rejectedBy,
        string source,
        Guid? transitOfficeIdOverride = null,
        IReadOnlyList<Guid>? rejectionReasonIds = null,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(
            otTenantId,
            procedureInstanceId,
            TramiteEstado.Rechazado,
            rejectedBy,
            reason,
            source,
            cancellationToken,
            transitOfficeIdOverride: transitOfficeIdOverride,
            rejectionReasonIds: rejectionReasonIds);

    // Observación subsanable: destino 'rechazado' con checklist HÍBRIDO (motivo + items).
    public Task<OtClientProcedure?> ObserveAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string reason,
        IReadOnlyList<OtProcedureObservationItem> items,
        Guid? observedBy,
        string source,
        Guid? transitOfficeIdOverride = null,
        IReadOnlyList<Guid>? rejectionReasonIds = null,
        CancellationToken cancellationToken = default) =>
        TransitionAsync(
            otTenantId,
            procedureInstanceId,
            TramiteEstado.Rechazado,
            observedBy,
            reason,
            source,
            cancellationToken,
            items: items,
            transitOfficeIdOverride: transitOfficeIdOverride,
            rejectionReasonIds: rejectionReasonIds);

    // La decisión del OT (aprobar/rechazar/observar). ADR-0059: aprobar solo existe desde 'entregado';
    // rechazar también desde 'preasignacion' (cola de placa), dejando el origen en rejected_from. La
    // arista la valida TramiteTransitionPolicy con actor Ot, la MISMA política del ciclo de vida del
    // gestor: este repositorio escribe status bajo el scope del tenant cliente, pero no decide aparte.
    private async Task<OtClientProcedure?> TransitionAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string targetStatus,
        Guid? changedBy,
        string? reason,
        string source,
        CancellationToken cancellationToken,
        Guid? mandateSignerId = null,
        IReadOnlyList<OtProcedureObservationItem>? items = null,
        Guid? transitOfficeIdOverride = null,
        IReadOnlyList<Guid>? rejectionReasonIds = null)
    {
        var accessible = await ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            transitOfficeId => FindAccessibleProcedureAsync(
                transitOfficeId,
                procedureInstanceId,
                cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (accessible is null)
        {
            return null;
        }

        string? fromStatus = null;
        var decided = await ExecuteInClientTenantScopeAsync(
            accessible.ClientTenantId,
            async () =>
            {
                var entity = await LoadForOtTransitionAsync(procedureInstanceId, accessible.ClientTenantId, cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return null;
                }

                fromStatus = entity.Status;

                // N 03 (ADR-0022) + ADR-0059: la decisión OT obedece la política única sobre el estado
                // ACTUAL; si la arista no existe para este actor/contexto, no transiciona.
                if (!PuedeTransicionarComoOt(entity, targetStatus))
                {
                    return null;
                }

                var resolvedChangedBy = await ResolveChangedByAsync(changedBy, cancellationToken)
                    .ConfigureAwait(false);
                var now = DateTimeOffset.UtcNow;
                entity.Status = targetStatus;
                entity.UpdatedAt = now;
                entity.UpdatedBy = resolvedChangedBy;

                // ADR-0059 (HU #12597/#12598) — origen del rechazo: el gestor distingue «Rechazado
                // preasignación». Al aprobar se limpia (mismo criterio que el ciclo de vida del gestor).
                entity.RejectedFrom = targetStatus == TramiteEstado.Rechazado ? fromStatus : null;

                // ADR-0036 §D9 (HU #10916) — al aprobar, persistir el mandatario resuelto en el MISMO save
                // que el status (el firmante ya se resolvió/eligió en el endpoint). Solo en aprobación.
                if (targetStatus == TramiteEstado.Aprobado && mandateSignerId is not null)
                {
                    entity.MandateSignerId = mandateSignerId;
                }

                var effectiveFrom = fromStatus;

                // Feature #10587 — al aprobar un trámite de la ruta de placa, la placa reservada pasa a
                // utilizada (terminal); al rechazar, se libera y vuelve al inventario (disponible).
                if (targetStatus == TramiteEstado.Aprobado || targetStatus == TramiteEstado.Rechazado)
                {
                    // Bug #14904 — si el trámite tiene placa vigente, solo se mueve la fila de ESA placa
                    // (una fila vieja preasignada al mismo trámite no debe quedar utilizada).
                    var placaVigente = string.IsNullOrWhiteSpace(entity.Plate)
                        ? null
                        : entity.Plate.Trim().ToUpperInvariant();
                    var plateDetail = await _context.PlateRangeDetails
                        .Where(d => d.ProcedureInstanceId == procedureInstanceId
                            && d.State == Flit.Admin.Domain.PlatePreassign.PlateState.Preasignada
                            && (placaVigente == null || d.Plate == placaVigente))
                        .FirstOrDefaultAsync(cancellationToken)
                        .ConfigureAwait(false);
                    if (plateDetail is not null)
                    {
                        if (targetStatus == TramiteEstado.Aprobado)
                        {
                            plateDetail.State = Flit.Admin.Domain.PlatePreassign.PlateState.Utilizada;
                            plateDetail.UsedAt = now;
                        }
                        else
                        {
                            plateDetail.State = Flit.Admin.Domain.PlatePreassign.PlateState.Disponible;
                            plateDetail.ProcedureInstanceId = null;
                            plateDetail.ReservedAt = null;
                        }
                        plateDetail.UpdatedAt = now;
                    }
                }

                // Feature #10701 / HU #10860 — la decisión del OT (aprobar/rechazar) invalida los
                // consolidados persistidos (maestro y wizard): la próxima generación los regenerará.
                entity.InvalidarConsolidados();

                // RNF01 — la decisión del OT también se publica hacia webhooks en la MISMA unidad
                // de trabajo (antes este flujo no notificaba; solo el submit lo hacía).
                await _transitionPublisher.EnqueueAsync(
                    new TramiteTransitionRecord(
                        accessible.ClientTenantId,
                        entity.Id,
                        effectiveFrom,
                        targetStatus,
                        reason,
                        resolvedChangedBy,
                        now),
                    cancellationToken).ConfigureAwait(false);

                // Snapshot de field_values al observar/rechazar con checklist: baseline del diff
                // de re-radicación (también se recaptura al activar POST /subsanar).
                IReadOnlyDictionary<string, string?>? fieldSnapshot = null;
                if (items is not null)
                {
                    var fieldValues = await _context.ProcedureInstanceFieldValues
                        .AsNoTracking()
                        .Where(f => f.ProcedureInstanceId == procedureInstanceId)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    fieldSnapshot = Flit.Tramites.Domain.Tramites.Services.FieldValueSnapshot.Capture(fieldValues);
                }

                // El historial se escribe aquí (no vía ITramiteTransitionRecorder) para conservar
                // el metadata cross-tenant (ot_tenant_id/source) dentro de la transacción RLS del
                // tenant cliente; la unificación con el recorder queda para la integración N 03.
                var historyId = Guid.NewGuid();
                _context.ProcedureInstanceStatusHistories.Add(new ProcedureInstanceStatusHistory
                {
                    Id = historyId,
                    TenantId = accessible.ClientTenantId,
                    ProcedureInstanceId = entity.Id,
                    FromStatus = effectiveFrom,
                    ToStatus = targetStatus,
                    ChangedAt = now,
                    ChangedBy = resolvedChangedBy,
                    Reason = reason,
                    Metadata = BuildStatusHistoryMetadata(otTenantId, source, reason, items, fieldSnapshot),
                });

                // Causales del catálogo, colgando del evento de rechazo. Van en el MISMO save que la
                // transición: un rechazo cuyas causales no se guardaran dejaría el reporte de motivos
                // contando de menos sin que nadie lo note.
                if (rejectionReasonIds is { Count: > 0 } && targetStatus == TramiteEstado.Rechazado)
                {
                    foreach (var reasonId in rejectionReasonIds.Distinct())
                    {
                        _context.ProcedureInstanceRejectionReasons.Add(new ProcedureInstanceRejectionReason
                        {
                            Id = Guid.NewGuid(),
                            TenantId = accessible.ClientTenantId,
                            ProcedureInstanceId = entity.Id,
                            StatusHistoryId = historyId,
                            RejectionReasonId = reasonId,
                            CreatedAt = now,
                            CreatedBy = resolvedChangedBy,
                        });
                    }
                }

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return await MapRowAsync(entity, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        // HU #12796 (AC2/AC4) — hito de la decisión del OT, YA confirmada (la transacción del scope
        // cliente hizo commit al volver). Un expediente ENTREGADO que el OT rechaza u observa vuelve al
        // gestor para subsanar: se anticipan los dos consolidados. Aprobar es estado final y no anticipa
        // nada; un rechazo desde la cola de placa (preasignacion) no llegó a tener expediente de decisión.
        if (decided is not null
            && targetStatus == TramiteEstado.Rechazado
            && fromStatus == TramiteEstado.Entregado)
        {
            EncolarRegeneracionAnticipada(accessible.ClientTenantId, procedureInstanceId, TipoConsolidado.Wizard);
            EncolarRegeneracionAnticipada(accessible.ClientTenantId, procedureInstanceId, TipoConsolidado.Maestro);
        }

        return decided;
    }

    /// <summary>
    /// HU #12796 — pide la regeneración anticipada de un consolidado con el tenant CLIENTE dueño del
    /// trámite (nunca el del OT). La cola no bloquea; un descarte (<c>false</c>) solo se registra: la
    /// bandera de vigencia ya quedó abajo y el camino perezoso lo reconstruye. Nunca falla el hito.
    /// </summary>
    private void EncolarRegeneracionAnticipada(Guid clientTenantId, Guid procedureInstanceId, TipoConsolidado documento)
    {
        if (_regeneracionQueue is null)
        {
            return;
        }

        if (!_regeneracionQueue.Encolar(clientTenantId, procedureInstanceId, documento))
        {
            OtClientProcedureRepositoryLog.RegeneracionAnticipadaDescartada(
                _logger, procedureInstanceId, clientTenantId, documento);
        }
    }

    /// <summary>
    /// Carga la instancia con su tipo: <see cref="TransitionContext.ForInstance"/> necesita
    /// <c>gate_profile.requiresPlateRequest</c> para decidir las aristas de la ruta de placa, y la placa
    /// la lee de la columna denormalizada <see cref="ProcedureInstance.Plate"/> (el grafo de
    /// <c>field_values</c> no se carga aquí).
    /// </summary>
    private Task<ProcedureInstance?> LoadForOtTransitionAsync(
        Guid procedureInstanceId, Guid clientTenantId, CancellationToken cancellationToken) =>
        _context.ProcedureInstances
            .Include(p => p.ProcedureType)
            .FirstOrDefaultAsync(
                p => p.Id == procedureInstanceId
                    && p.TenantId == clientTenantId
                    && p.DeletedAt == null,
                cancellationToken);

    /// <summary>
    /// ADR-0059 — ¿el organismo puede mover la instancia a <paramref name="targetStatus"/>? Misma
    /// política que el ciclo de vida del gestor, con actor <see cref="TramiteActor.Ot"/>.
    /// </summary>
    private static bool PuedeTransicionarComoOt(ProcedureInstance entity, string targetStatus) =>
        TramiteTransitionPolicy
            .Evaluate(entity.Status, targetStatus, TransitionContext.ForInstance(entity, TramiteActor.Ot))
            .Allowed;

    /// <summary>
    /// Fila de historial de una arista de la cola de placa (asignar / liberar), con la auditoría
    /// cross-tenant que este repositorio ya escribe para la decisión del OT. Va en el MISMO save que
    /// el status; la publicación hacia webhooks (RNF01) se encola con ella.
    /// </summary>
    private async Task RegistrarAristaDePlacaAsync(
        ProcedureInstance entity,
        string fromStatus,
        string reason,
        Guid otTenantId,
        string source,
        Guid? changedBy,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        _context.ProcedureInstanceStatusHistories.Add(new ProcedureInstanceStatusHistory
        {
            Id = Guid.NewGuid(),
            TenantId = entity.TenantId,
            ProcedureInstanceId = entity.Id,
            FromStatus = fromStatus,
            ToStatus = entity.Status,
            ChangedAt = now,
            ChangedBy = changedBy,
            Reason = reason,
            Metadata = BuildStatusHistoryMetadata(otTenantId, source, reason: null, items: null),
        });

        await _transitionPublisher.EnqueueAsync(
            new TramiteTransitionRecord(entity.TenantId, entity.Id, fromStatus, entity.Status, reason, changedBy, now),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Shape del metadata de <c>procedure_instance_status_history</c>. Con checklist/observación
    /// agrega motivo + items + fieldSnapshot; sin ello, solo auditoría cross-tenant.
    /// </summary>
    private static string BuildStatusHistoryMetadata(
        Guid otTenantId,
        string source,
        string? reason,
        IReadOnlyList<OtProcedureObservationItem>? items,
        IReadOnlyDictionary<string, string?>? fieldSnapshot = null)
    {
        if (items is null && fieldSnapshot is null)
        {
            return JsonSerializer.Serialize(new
            {
                ot_tenant_id = otTenantId,
                approver_tenant_id = otTenantId,
                source,
            });
        }

        return JsonSerializer.Serialize(new
        {
            ot_tenant_id = otTenantId,
            approver_tenant_id = otTenantId,
            source,
            motivo = reason,
            items = (items ?? []).Select(i => new { campo = i.Campo, detalle = i.Detalle }),
            fieldSnapshot,
        });
    }

    /// <summary>Caso C 2026-11-09 (HU 3) — <c>source</c> del field_value <c>plate</c> escrito por el OT.</summary>
    private const string OtPlateFieldSource = "ot";

    /// <summary>
    /// Caso C 2026-11-09 + HU8 — regla única de formato por clase, compartida por <see cref="AssignPlateAsync"/>
    /// y <see cref="UpdatePlateAsync"/>: el <c>vehicle_class</c> del trámite se resuelve a un
    /// <see cref="PlateClassGroup"/> (<see cref="PlateClassGroupResolution"/>: listas exactas de carro / moto /
    /// remolque y catálogo de clasificación para remolque / maquinaria) y la placa (ya normalizada) debe
    /// cumplir <see cref="PlateRangeRules.IsValidPlateForGroup"/>. Sin grupo (vacía, «SIN CLASE» o desconocida)
    /// conserva la unión de formatos, que el endpoint ya validó con <see cref="PlateRangeRules.IsValidPlate"/>.
    /// Debe llamarse dentro del scope de tenant del cliente y antes de cualquier escritura. Devuelve el fallo
    /// con el literal del grupo, o <c>null</c> si la placa es admisible.
    /// </summary>
    private async Task<PlateAssignmentOutcome?> FailIfInvalidPlateForVehicleClassAsync(
        Guid procedureInstanceId, string normalizedPlate, CancellationToken cancellationToken)
    {
        var vehicleClass = await _context.ProcedureInstanceFieldValues
            .Where(f => f.ProcedureInstanceId == procedureInstanceId && f.FieldKey == VehicleFieldKeys.Class)
            .Select(f => f.ValueText)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var group = await PlateClassGroupResolution
            .ResolveAsync(vehicleClass, _furTemplateResolver, cancellationToken)
            .ConfigureAwait(false);
        return group is { } g && !PlateRangeRules.IsValidPlateForGroup(g, normalizedPlate)
            ? PlateAssignmentOutcome.Fail(
                PlateAssignmentFailure.InvalidPlateFormatForClass,
                PlateRangeRules.InvalidPlateFormatMessageFor(g))
            : null;
    }

    // HU #10654 → ADR-0059 (HU #12598) — el OT asigna una placa a un trámite en 'preasignacion': reserva
    // la placa, la escribe en field_values (el trigger lo permite en ese estado) y transiciona
    // preasignacion → asignado por la política única, con fila de historial y publicación.
    public async Task<PlateAssignmentOutcome> AssignPlateAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string plate,
        Guid? changedBy,
        string source,
        bool outOfRange = false,
        CancellationToken cancellationToken = default)
    {
        if (_plateRepo is null || string.IsNullOrWhiteSpace(plate))
        {
            return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.MissingPlate);
        }

        var accessible = await ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeId => FindAccessibleProcedureAsync(transitOfficeId, procedureInstanceId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (accessible is null || accessible.TransitOfficeId is not { } officeId)
        {
            return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.ProcedureNotAccessible);
        }

        // Una placa no puede estar viva en dos trámites a la vez. La búsqueda es GLOBAL (cualquier
        // compañía u OT), por eso va fuera del scope de tenant y con lectura cross-tenant: un trámite
        // de otra compañía que ya ocupa la placa es invisible bajo RLS y el conflicto pasaría de largo.
        var enUso = await FindProcedureHoldingPlateAsync(plate, procedureInstanceId, cancellationToken)
            .ConfigureAwait(false);
        if (enUso is not null)
        {
            return PlateAssignmentOutcome.Fail(
                PlateAssignmentFailure.PlateInUseByAnotherProcedure,
                PlateInUseMessage(plate, enUso));
        }

        var assigned = await ExecuteInClientTenantScopeAsync(
            accessible.ClientTenantId,
            async () =>
            {
                var entity = await LoadForOtTransitionAsync(procedureInstanceId, accessible.ClientTenantId, cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.ProcedureNotAccessible);
                }

                // HU #12598 AC3 — solo desde 'preasignacion': en asignado ya hay placa (corregir va por
                // UpdatePlateAsync) y en entregado el trámite ya está en decisión.
                if (entity.Status != TramiteEstado.Preasignacion)
                {
                    return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.NotPreassigned);
                }

                // Caso C 2026-11-09 + HU8 — formato por grupo de clase ANTES de reservar: no se toca el inventario
                // y el trámite sigue en preasignación.
                var normalizedPlate = plate.Trim().ToUpperInvariant();
                if (await FailIfInvalidPlateForVehicleClassAsync(procedureInstanceId, normalizedPlate, cancellationToken)
                        .ConfigureAwait(false) is { } formatFailure)
                {
                    return formatFailure;
                }

                // HU #12849 (Feature #12846, Épica #12751) — la consola de rangos se retiró: la
                // asignación de placa dentro de un trámite SIEMPRE reserva fuera de rango, sin
                // importar el valor de <paramref name="outOfRange"/> recibido (se ignora a propósito,
                // se conserva el parámetro solo para no romper el contrato del método). La rama que
                // reservaba del rango (TryReservePlateAsync) se elimina: ningún rango configurado
                // antes decide ya la asignación.
                var outResult = await _plateRepo
                    .ReserveOutOfRangePlateAsync(accessible.ClientTenantId, officeId, plate, procedureInstanceId, cancellationToken)
                    .ConfigureAwait(false);
                if (!outResult.Success)
                {
                    // Fuera de rango solo falla por formato o porque la placa ya está en el
                    // inventario del OT; el repo ya redactó la causa exacta y se propaga tal cual
                    // (no se re-consulta: la transacción puede venir abortada por el fallo).
                    return PlateAssignmentOutcome.Fail(
                        PlateAssignmentFailure.PlateAlreadyAssigned,
                        outResult.Error);
                }

                // Escribe la placa en field_values ESTANDO en preasignacion (el trigger lo permite) y
                // persiste antes de cambiar el estado (evita el orden de operaciones del trigger).
                // Caso C 2026-11-09 (HU 3) — Source = "ot": el gestor distingue la placa asignada por el OT.
                // El trigger de inmutabilidad solo mira status + field_key, no source.
                var fv = await _context.ProcedureInstanceFieldValues
                    .FirstOrDefaultAsync(
                        f => f.ProcedureInstanceId == procedureInstanceId && f.FieldKey == "plate",
                        cancellationToken)
                    .ConfigureAwait(false);
                if (fv is null)
                {
                    _context.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
                    {
                        Id = Guid.NewGuid(),
                        ProcedureInstanceId = procedureInstanceId,
                        TenantId = accessible.ClientTenantId,
                        FieldKey = "plate",
                        ValueText = normalizedPlate,
                        Source = OtPlateFieldSource,
                    });
                }
                else
                {
                    fv.ValueText = normalizedPlate;
                    fv.Source = OtPlateFieldSource;
                }

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                // tr_procedure_instance_field_values_denorm copia la placa a procedure_instances, y ese
                // UPDATE dispara tr_procedure_instances_row_version. El row_version que EF tiene cargado
                // queda obsoleto, así que el UPDATE del sub-estado afectaría 0 filas y reventaría con
                // DbUpdateConcurrencyException (500). Se recarga el token antes de tocar la instancia.
                await _context.Entry(entity).ReloadAsync(cancellationToken).ConfigureAwait(false);

                // La columna denormalizada la mantiene el trigger en PostgreSQL; se fija también aquí para
                // que la política vea la placa recién escrita sin depender del proveedor (InMemory no tiene
                // triggers) — es el mismo valor que el trigger acaba de copiar.
                entity.Plate = normalizedPlate;

                // ADR-0059 — preasignacion → asignado por la política única (actor Ot). Si el tipo no
                // pide placa la arista no existe: el trámite no debió llegar a preasignacion.
                var fromStatus = entity.Status;
                if (!PuedeTransicionarComoOt(entity, TramiteEstado.Asignado))
                {
                    return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.NotPreassigned);
                }

                var resolvedChangedBy = await ResolveChangedByAsync(changedBy, cancellationToken).ConfigureAwait(false);
                var now = DateTimeOffset.UtcNow;
                entity.Status = TramiteEstado.Asignado;
                // HU #12165/#12167 (Feature #12156) — momento de la asignación ORIGINAL: base de la
                // ventana de 1 hora de UpdatePlateAsync. UpdatedAt no sirve (lo pisa cualquier otra
                // escritura); esta columna solo la toca este método.
                entity.PlateAssignedAt = now;
                entity.UpdatedAt = now;
                entity.UpdatedBy = resolvedChangedBy;
                entity.InvalidarConsolidados();

                await RegistrarAristaDePlacaAsync(
                    entity, fromStatus, $"Placa {normalizedPlate} asignada por el organismo de tránsito.",
                    otTenantId, source, resolvedChangedBy, now, cancellationToken).ConfigureAwait(false);

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return PlateAssignmentOutcome.Ok(await MapRowAsync(entity, cancellationToken).ConfigureAwait(false));
            },
            cancellationToken).ConfigureAwait(false);

        // HU #12796 (AC3) — el hito de asignación de placa SÍ anticipa los dos consolidados, pero lo encola
        // el endpoint (AdminPlateRangesEndpoints) DESPUÉS de regenerar el FUR. Bug #13055: encolar aquí
        // dejaba al worker armando el consolidado con el FUR viejo, sin placa, mientras el endpoint aún
        // regeneraba el nuevo, y lo marcaba vigente.
        return assigned;
    }

    // HU #12167 (Feature #12156) — el OT corrige la placa dentro de la ventana de 1 hora desde
    // plate_assigned_at, una única vez (plate_updated_at nulo). NO reutiliza AssignPlateAsync: ese
    // método exige 'preasignacion' (la placa aún no existe); aquí la placa YA está asignada
    // en 'asignado' (Bug #14904: solo ese estado, igual que la UI) y solo se corrige el valor, sin
    // cambiar de estado (HU #12598 AC4). Bug #14904 — la corrección también mueve el inventario
    // (admin.plate_range_details): reserva la placa nueva y libera la anterior (preasignada → revocada).
    public async Task<PlateAssignmentOutcome> UpdatePlateAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string plate,
        Guid? changedBy,
        string source,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plate))
        {
            return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.MissingPlate);
        }

        var accessible = await ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeId => FindAccessibleProcedureAsync(transitOfficeId, procedureInstanceId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (accessible is null || accessible.TransitOfficeId is not { } officeId)
        {
            return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.ProcedureNotAccessible);
        }

        // Misma regla global de AssignPlateAsync: una placa no puede estar viva en dos trámites a la vez.
        var enUso = await FindProcedureHoldingPlateAsync(plate, procedureInstanceId, cancellationToken)
            .ConfigureAwait(false);
        if (enUso is not null)
        {
            return PlateAssignmentOutcome.Fail(
                PlateAssignmentFailure.PlateInUseByAnotherProcedure,
                PlateInUseMessage(plate, enUso));
        }

        return await ExecuteInClientTenantScopeAsync(
            accessible.ClientTenantId,
            async () =>
            {
                var entity = await _context.ProcedureInstances
                    .FirstOrDefaultAsync(
                        p => p.Id == procedureInstanceId
                            && p.TenantId == accessible.ClientTenantId
                            && p.DeletedAt == null,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.ProcedureNotAccessible);
                }

                var now = DateTimeOffset.UtcNow;

                // AC2 — sin asignación previa registrada, o pasada la hora: rechaza.
                if (entity.PlateAssignedAt is not { } assignedAt || now - assignedAt > TimeSpan.FromHours(1))
                {
                    return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.PlateUpdateWindowExpired);
                }

                // AC3 — una única oportunidad, aunque siga dentro de la hora.
                if (entity.PlateUpdatedAt is not null)
                {
                    return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.PlateUpdateAlreadyUsed);
                }

                // Bug #14904 — solo se corrige en 'asignado' (la UI tampoco lo ofrece en otro estado). Antes de
                // escribir nada: la corrección no se consume.
                if (entity.Status != TramiteEstado.Asignado)
                {
                    return PlateAssignmentOutcome.Fail(PlateAssignmentFailure.NotAssigned);
                }

                var previousPlate = entity.Plate;
                var normalizedPlate = plate.Trim().ToUpperInvariant();

                // Caso C 2026-11-09 (tanda 2) + HU8 — mismo formato por grupo que la asignación, antes de
                // escribir nada: la placa anterior se conserva y la única corrección no se consume.
                if (await FailIfInvalidPlateForVehicleClassAsync(procedureInstanceId, normalizedPlate, cancellationToken)
                        .ConfigureAwait(false) is { } formatFailure)
                {
                    return formatFailure;
                }

                // Bug #14904 — el inventario del OT acompaña a la corrección: la placa nueva se reserva para
                // el trámite y la anterior se libera (revocada, sin trámite) para que otro trámite pueda
                // usarla. Si la nueva no se puede reservar (ocupada) falla ANTES de escribir nada y la
                // corrección no se consume. Misma placa: no se toca el inventario. Sin _plateRepo (repo
                // armado a mano, sin inventario) no hay con qué sincronizar: se conserva el comportamiento previo.
                if (_plateRepo is not null
                    && !string.Equals(previousPlate, normalizedPlate, StringComparison.OrdinalIgnoreCase))
                {
                    var outResult = await _plateRepo
                        .ReserveOutOfRangePlateAsync(
                            accessible.ClientTenantId, officeId, normalizedPlate, procedureInstanceId, cancellationToken)
                        .ConfigureAwait(false);
                    if (!outResult.Success)
                    {
                        return PlateAssignmentOutcome.Fail(
                            PlateAssignmentFailure.PlateAlreadyAssigned,
                            outResult.Error);
                    }

                    // Cualquier otra fila preasignada a ESTE trámite (la placa anterior) se libera.
                    var anteriores = await _context.PlateRangeDetails
                        .Where(d => d.ProcedureInstanceId == procedureInstanceId
                            && d.State == Flit.Admin.Domain.PlatePreassign.PlateState.Preasignada
                            && d.Plate != normalizedPlate)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    foreach (var anterior in anteriores)
                    {
                        anterior.State = Flit.Admin.Domain.PlatePreassign.PlateState.Revocada;
                        anterior.ProcedureInstanceId = null;
                        anterior.ReservedAt = null;
                        anterior.UpdatedAt = now;
                    }
                }

                // Mismo orden que AssignPlateAsync: escribe field_values y persiste ANTES de tocar la
                // instancia (el trigger de denormalización dispara tr_procedure_instances_row_version;
                // recargar después evita el DbUpdateConcurrencyException del token ya obsoleto).
                var fv = await _context.ProcedureInstanceFieldValues
                    .FirstOrDefaultAsync(
                        f => f.ProcedureInstanceId == procedureInstanceId && f.FieldKey == "plate",
                        cancellationToken)
                    .ConfigureAwait(false);
                if (fv is null)
                {
                    _context.ProcedureInstanceFieldValues.Add(new ProcedureInstanceFieldValue
                    {
                        Id = Guid.NewGuid(),
                        ProcedureInstanceId = procedureInstanceId,
                        TenantId = accessible.ClientTenantId,
                        FieldKey = "plate",
                        ValueText = normalizedPlate,
                        Source = OtPlateFieldSource,
                    });
                }
                else
                {
                    fv.ValueText = normalizedPlate;
                    fv.Source = OtPlateFieldSource;
                }

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await _context.Entry(entity).ReloadAsync(cancellationToken).ConfigureAwait(false);

                var resolvedChangedBy = await ResolveChangedByAsync(changedBy, cancellationToken).ConfigureAwait(false);
                // Bug #14904 — como en AssignPlateAsync: la columna denormalizada la copia el trigger en PostgreSQL;
                // se fija aquí para no depender del proveedor (InMemory no tiene triggers).
                entity.Plate = normalizedPlate;
                entity.PlateUpdatedAt = now;
                entity.UpdatedAt = now;
                entity.UpdatedBy = resolvedChangedBy;

                // AC1 — historial de la corrección (placa anterior, nueva, usuario, fecha, hora). No hay
                // transición de status: se registra como evento de bitácora (mismo mecanismo del resto
                // del feature), no como fila de procedure_instance_status_history.
                _context.ProcedureInstanceEvents.Add(new ProcedureInstanceEvent
                {
                    Id = Guid.NewGuid(),
                    TenantId = accessible.ClientTenantId,
                    ProcedureInstanceId = procedureInstanceId,
                    Tipo = "placa_corregida_ot",
                    CreatedAt = now,
                    CreatedBy = resolvedChangedBy,
                    Payload = JsonSerializer.Serialize(new
                    {
                        placa_anterior = previousPlate,
                        placa_nueva = normalizedPlate,
                        ot_tenant_id = otTenantId,
                        source,
                    }),
                });

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return PlateAssignmentOutcome.Ok(await MapRowAsync(entity, cancellationToken).ConfigureAwait(false));
            },
            cancellationToken).ConfigureAwait(false);
    }

    // HU #10655 → ADR-0059 (HU #12598 AC4) — «Liberar placa»: el OT devuelve un trámite 'asignado' a
    // 'preasignacion' para asignar otra placa. Libera la reserva del inventario (preasignada → revocada)
    // y transiciona por la política única. La placa NO se borra de field_values (HU #12077): el
    // expediente conserva lo que se le asignó y la UI lo muestra tal cual.
    public async Task<OtClientProcedure?> ReleasePlateAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string reason,
        Guid? changedBy,
        string source,
        CancellationToken cancellationToken = default)
    {
        var accessible = await ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeId => FindAccessibleProcedureAsync(transitOfficeId, procedureInstanceId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (accessible is null)
        {
            return null;
        }

        return await ExecuteInClientTenantScopeAsync(
            accessible.ClientTenantId,
            async () =>
            {
                var entity = await LoadForOtTransitionAsync(procedureInstanceId, accessible.ClientTenantId, cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null || !PuedeTransicionarComoOt(entity, TramiteEstado.Preasignacion))
                {
                    return null;
                }

                var now = DateTimeOffset.UtcNow;
                var resolvedChangedBy = await ResolveChangedByAsync(changedBy, cancellationToken).ConfigureAwait(false);

                // Bug #14904 — solo la fila de la placa vigente del trámite (si la tiene).
                var placaVigente = string.IsNullOrWhiteSpace(entity.Plate)
                    ? null
                    : entity.Plate.Trim().ToUpperInvariant();
                var plateDetail = await _context.PlateRangeDetails
                    .Where(d => d.ProcedureInstanceId == procedureInstanceId
                        && d.State == Flit.Admin.Domain.PlatePreassign.PlateState.Preasignada
                        && (placaVigente == null || d.Plate == placaVigente))
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (plateDetail is not null)
                {
                    plateDetail.State = Flit.Admin.Domain.PlatePreassign.PlateState.Revocada;
                    plateDetail.ProcedureInstanceId = null;
                    plateDetail.ReservedAt = null;
                    plateDetail.UpdatedAt = now;
                }

                var fromStatus = entity.Status;
                entity.Status = TramiteEstado.Preasignacion;
                entity.UpdatedAt = now;
                entity.UpdatedBy = resolvedChangedBy;
                entity.InvalidarConsolidados();

                await RegistrarAristaDePlacaAsync(
                    entity, fromStatus, reason, otTenantId, source, resolvedChangedBy, now, cancellationToken)
                    .ConfigureAwait(false);

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return await MapRowAsync(entity, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    // HU #12166 (Feature #12156) — el OT deshace su propia aprobación. NO reutiliza TransitionAsync:
    // ese método asume la decisión 'entregado→aprobado|rechazado' (mira PlateRangeDetails en estado
    // Preasignada, que ya no existe para un trámite Aprobado — la placa quedó Utilizada al aprobar).
    // 'aprobado→revocado' es una transición propia con su propio esqueleto, espejo estructural de
    // TransitionAsync/ReleasePlateAsync.
    public async Task<OtClientProcedure?> RevokeAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string? reason,
        Guid? changedBy,
        string source,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default)
    {
        var accessible = await ExecuteOtScopedAsync(
            otTenantId,
            transitOfficeIdOverride,
            transitOfficeId => FindAccessibleProcedureAsync(transitOfficeId, procedureInstanceId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (accessible is null)
        {
            return null;
        }

        return await ExecuteInClientTenantScopeAsync(
            accessible.ClientTenantId,
            async () =>
            {
                var entity = await _context.ProcedureInstances
                    .FirstOrDefaultAsync(
                        p => p.Id == procedureInstanceId
                            && p.TenantId == accessible.ClientTenantId
                            && p.DeletedAt == null,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (entity is null)
                {
                    return null;
                }

                var fromStatus = entity.Status;

                // AC2 (HU #12166) — única transición de la máquina desde 'aprobado' es a 'revocado'; si
                // el trámite ya no está en 'aprobado' (o cualquier otro estado), IsValidTransition
                // rechaza sin necesidad de comparar contra la constante directamente.
                if (!TramiteStateMachine.IsValidTransition(fromStatus, TramiteEstado.Revocado))
                {
                    return null;
                }

                var resolvedChangedBy = await ResolveChangedByAsync(changedBy, cancellationToken)
                    .ConfigureAwait(false);
                var now = DateTimeOffset.UtcNow;
                entity.Status = TramiteEstado.Revocado;
                entity.UpdatedAt = now;
                entity.UpdatedBy = resolvedChangedBy;

                // AC1 — el FUR/certificados vigentes quedan como históricos: visibles, no borrados.
                // Bug #14795 — la placa se libera también en el inventario: la fila del trámite
                // (utilizada al aprobar, o preasignada) vuelve a 'disponible' y se desvincula, para que
                // pueda asignarse a otro trámite. FindProcedureHoldingPlateAsync ya ignora 'revocado'.
                var plateRows = await _context.PlateRangeDetails
                    .Where(d => d.ProcedureInstanceId == procedureInstanceId
                        && (d.State == Flit.Admin.Domain.PlatePreassign.PlateState.Utilizada
                            || d.State == Flit.Admin.Domain.PlatePreassign.PlateState.Preasignada))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var row in plateRows)
                {
                    row.State = Flit.Admin.Domain.PlatePreassign.PlateState.Disponible;
                    row.ProcedureInstanceId = null;
                    row.ReservedAt = null;
                    row.UpdatedAt = now;
                }

                var attachments = await _context.ProcedureInstanceAttachments
                    .Where(a => a.ProcedureInstanceId == procedureInstanceId && !a.IsHistorico)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var attachment in attachments)
                {
                    attachment.IsHistorico = true;
                }

                _context.ProcedureInstanceStatusHistories.Add(new ProcedureInstanceStatusHistory
                {
                    Id = Guid.NewGuid(),
                    TenantId = accessible.ClientTenantId,
                    ProcedureInstanceId = entity.Id,
                    FromStatus = fromStatus,
                    ToStatus = TramiteEstado.Revocado,
                    ChangedAt = now,
                    ChangedBy = resolvedChangedBy,
                    Reason = reason,
                    Metadata = BuildStatusHistoryMetadata(otTenantId, source, reason, items: null),
                });

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return await MapRowAsync(entity, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<OtClientProcedure?> FindAccessibleProcedureAsync(
        Guid transitOfficeId,
        Guid procedureInstanceId,
        CancellationToken cancellationToken)
    {
        return await ExecuteCrossTenantReadAsync(
            async () =>
            {
                // Solo las columnas que viven en la propia instancia. Los datos que están en
                // field_values se resuelven después con UNA lectura de la tabla: una subconsulta
                // correlacionada por atributo escalaba a más de veinte para el detalle completo.
                var mapped = await BuildAccessibleQuery(transitOfficeId)
                    .Where(p => p.Id == procedureInstanceId)
                    .Select(p => new ProcedureInstanceRow(
                        p.Id,
                        p.TenantId,
                        p.ProcedureTypeId,
                        p.ReferenceNumber,
                        p.Status,
                        // La modalidad gobierna qué causales de rechazo aplican: sin ella, el guard
                        // del rechazo descartaría causales válidas por creerlas de otro proceso.
                        p.ProcedureType != null ? p.ProcedureType.Family : "",
                        p.PlateAssignedAt,
                        p.PlateUpdatedAt,
                        p.TransitOfficeId,
                        p.CreatedAt,
                        p.SubmittedAt,
                        p.Prioritario,
                        p.Plate,
                        p.Vin,
                        p.VendedorNombre,
                        p.CompradorNombre,
                        _context.Users
                            .Where(u => u.Id == p.CreatedByUserId)
                            .Select(u => u.DisplayName)
                            .FirstOrDefault(),
                        // HU #12791 — vigencia de los consolidados en la misma lectura de la instancia.
                        new ConsolidadoColumnas(
                            p.Status,
                            p.IsMigrated,
                            p.ConsolidadoWizardVigente,
                            p.ConsolidadoWizardGeneradoEn,
                            _context.ProcedureInstanceAttachments
                                .Where(a => a.ProcedureInstanceId == p.Id && a.Tipo == ConsolidadoVigencia.TipoWizard)
                                .OrderByDescending(a => a.UploadedAt)
                                .Select(a => a.Source)
                                .FirstOrDefault(),
                            p.ConsolidadoMaestroVigente,
                            p.ConsolidadoMaestroGeneradoEn,
                            _context.ProcedureInstanceAttachments
                                .Where(a => a.ProcedureInstanceId == p.Id && a.Tipo == ConsolidadoVigencia.TipoMaestro)
                                .OrderByDescending(a => a.UploadedAt)
                                .Select(a => a.Source)
                                .FirstOrDefault()),
                        // HU #12791 (ampliación #12787 AC2) — última radicación VIGENTE ante Quipux (registrado/aprobado;
                        // mismo criterio que MaestroRadicadoLookup: un rechazo deja de fijar el maestro).
                        _context.QuipuxSubmissions
                            .Where(q => q.ProcedureInstanceId == p.Id
                                && q.RegisteredAt != null
                                && (q.Status == QuipuxSubmissionEstado.Registrado || q.Status == QuipuxSubmissionEstado.Aprobado))
                            .OrderByDescending(q => q.RegisteredAt)
                            .Select(q => q.RegisteredAt)
                            .FirstOrDefault(),
                        _context.QuipuxSubmissions
                            .Where(q => q.ProcedureInstanceId == p.Id
                                && q.RegisteredAt != null
                                && (q.Status == QuipuxSubmissionEstado.Registrado || q.Status == QuipuxSubmissionEstado.Aprobado))
                            .OrderByDescending(q => q.RegisteredAt)
                            .Select(q => (Guid?)q.AttachmentId)
                            .FirstOrDefault(),
                        p.SubsanacionActiva))
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (mapped is null)
                {
                    await ThrowIfExistsOutOfClientScopeAsync(transitOfficeId, procedureInstanceId, cancellationToken)
                        .ConfigureAwait(false);
                    return null;
                }

                var fields = await LoadFieldValuesAsync(mapped.Id, cancellationToken)
                    .ConfigureAwait(false);

                var actors = await _context.ProcedureInstanceActors
                    .AsNoTracking()
                    .Where(a => a.ProcedureInstanceId == mapped.Id)
                    .OrderBy(a => a.ActorType)
                    .ThenBy(a => a.FullName)
                    .Select(a => new OtClientProcedureActor
                    {
                        ActorType = a.ActorType,
                        DocumentType = a.DocumentType,
                        DocumentNumber = a.DocumentNumber,
                        FullName = a.FullName,
                        Email = a.Email,
                        Phone = a.Phone,
                        PersonType = a.PersonType,
                    })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                // HU #14156 — línea de tiempo: mismas filas que escribe Approve/Reject/Observe; actores
                // resueltos en batch (bug #12526) sin inventar nombre/correo/compañía si faltan.
                var statusHistory = await LoadStatusHistoryForDetailAsync(mapped.Id, cancellationToken)
                    .ConfigureAwait(false);

                // HU #14173/#14176/#14180 — modificaciones de datos, estados y actos ya guardados
                // (reasignación, reenvío, revocatoria). El acceso ya está garantizado porque el
                // trámite es visible para el OT (grant vigente). No abre otro permiso. Se pasa
                // statusHistory para no abrir una segunda consulta sobre la misma tabla.
                var modificaciones = await LoadModificacionesForDetailAsync(mapped.Id, statusHistory, cancellationToken)
                    .ConfigureAwait(false);

                var comercial = await _context.ProcedureInstanceCommercials
                    .AsNoTracking()
                    .Where(c => c.ProcedureInstanceId == mapped.Id)
                    .Select(c => new OtClientProcedureCommercial
                    {
                        ValorVenta = c.ValorVenta,
                        Causal = c.Causal,
                        TasaImpuesto = c.TasaImpuesto,
                        Derechos = c.Derechos,
                        MetodoPago = c.MetodoPago,
                    })
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                // Bug #13164 — solo la decisión VIGENTE, la más reciente (CreatedAt de la fila, desempate
                // por Id). Antes se tomaba cualquier fila, sin filtro ni orden, y podía salir una
                // reemplazada con su acreedor. La máscara del acreedor se aplica al materializar con la
                // misma regla de dominio que el PUT/GET de prenda (EF no traduce el método).
                var prendaRow = await _context.ProcedureInstancePrendas
                    .AsNoTracking()
                    .Where(x => x.ProcedureInstanceId == mapped.Id && x.Estado == PrendaEstado.Vigente)
                    .OrderByDescending(x => x.CreatedAt)
                    .ThenByDescending(x => x.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                var prenda = ToOtClientProcedurePrenda(prendaRow);

                // Feature #12565 — intento de revocatoria MÁS RECIENTE (cualquier estado): a lo sumo uno
                // puede estar activo (índice único parcial), así que el más reciente por intento es
                // siempre o el activo o el último decidido — nunca uno viejo que ya no importa.
                var devolucionEstadoStatus = await _context.ProcedureReturnRequests
                    .AsNoTracking()
                    .Where(r => r.ProcedureInstanceId == mapped.Id)
                    .Select(r => r.Status)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                var revocation = await _context.ProcedureRevocationRequests
                    .AsNoTracking()
                    .Where(r => r.ProcedureInstanceId == mapped.Id)
                    .OrderByDescending(r => r.AttemptNumber)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                var revocationActive = revocation is not null && (
                    revocation.Status == Flit.Tramites.Domain.RevocationRequests.ProcedureRevocationRequestStatus.Solicitada
                    || revocation.Status == Flit.Tramites.Domain.RevocationRequests.ProcedureRevocationRequestStatus.EnRevision);
                var revocationDecided = revocation is not null && revocation.DecidedAt is not null && (
                    revocation.Status == Flit.Tramites.Domain.RevocationRequests.ProcedureRevocationRequestStatus.Aprobada
                    || revocation.Status == Flit.Tramites.Domain.RevocationRequests.ProcedureRevocationRequestStatus.Rechazada);

                var procedure = new OtClientProcedure
                {
                    Id = mapped.Id,
                    ClientTenantId = mapped.ClientTenantId,
                    ProcedureTypeId = mapped.ProcedureTypeId,
                    ReferenceNumber = mapped.ReferenceNumber,
                    Status = mapped.Status,
                    Familia = mapped.Familia,
                    PlateAssignedAt = mapped.PlateAssignedAt,
                    PlateUpdatedAt = mapped.PlateUpdatedAt,
                    // HU #10804 — soat_estado también en el detalle (mismo criterio de visibilidad).
                    SoatEstado = Field(fields, Flit.Tramites.Domain.Tramites.Services.SoatGate.FieldKey),
                    // HU #10805 — dígito de preferencia también en el detalle.
                    PlatePreferredLastDigit = Field(fields, PlatePreferredLastDigitFieldKey),
                    PlatePreferredLastDigitDeclared = IsTrue(fields, PlatePreferredLastDigitDeclaredFieldKey),
                    PlacaRutaCorta = await IsPlateFromConsultationAsync(mapped.Id, cancellationToken).ConfigureAwait(false),
                    SoatPagado = IsTrue(fields, Flit.Tramites.Domain.Tramites.Estados.EnvioOtCheckFields.SoatPagado),
                    ImpuestoDepartamentalPagado = IsTrue(
                        fields,
                        Flit.Tramites.Domain.Tramites.Estados.EnvioOtCheckFields.ImpuestoDepartamentalPagado),
                    TransitOfficeId = mapped.TransitOfficeId,
                    CreatedAt = mapped.CreatedAt,
                    SubmittedAt = mapped.SubmittedAt,
                    Prioritario = mapped.Prioritario,
                    SubsanacionActiva = AdmiteCargaDocumentos(mapped.Status, mapped.RawSubsanacionActiva),
                    Actors = actors,
                    StatusHistory = statusHistory,
                    Modificaciones = modificaciones,
                    Placa = mapped.Placa,
                    Vin = mapped.Vin,
                    VendedorNombre = mapped.VendedorNombre,
                    CompradorNombre = mapped.CompradorNombre,
                    GestorNombre = mapped.GestorNombre,
                    Marca = Field(fields, VehicleFieldKeys.Brand),
                    Linea = Field(fields, VehicleFieldKeys.Line),
                    // Bug #11584 — el runtime persiste el año bajo "vehicle_year"; "vehicle_model" solo
                    // aparece en datos históricos migrados, así que sirve de respaldo, no de fuente.
                    Modelo = Field(fields, VehicleFieldKeys.Year) ?? Field(fields, VehicleFieldKeys.LegacyModel),
                    Color = Field(fields, VehicleFieldKeys.Color),
                    Clase = Field(fields, VehicleFieldKeys.Class),
                    // HU8 (Caso C 2026-11-09) — mismo grupo de placa que la bandeja.
                    GrupoPlaca = await PlateClassGroupResolution
                        .ResolveAsync(Field(fields, VehicleFieldKeys.Class), _furTemplateResolver, cancellationToken)
                        .ConfigureAwait(false),
                    Servicio = Field(fields, VehicleFieldKeys.Service),
                    Combustible = Field(fields, VehicleFieldKeys.Fuel),
                    Carroceria = Field(fields, VehicleFieldKeys.BodyType),
                    Cilindraje = Field(fields, VehicleFieldKeys.EngineDisplacement),
                    Capacidad = Field(fields, VehicleFieldKeys.Passengers),
                    Ejes = Field(fields, VehicleFieldKeys.Axles),
                    EstadoVehiculo = Field(fields, VehicleFieldKeys.State),
                    NumeroMotor = Field(fields, VehicleFieldKeys.EngineNumber),
                    NumeroChasis = Field(fields, VehicleFieldKeys.Chassis),
                    NumeroSerie = Field(fields, VehicleFieldKeys.Series),
                    RuntSnapshot = BuildRuntSnapshot(fields),
                    TransformacionesDeclaradas = new OtClientProcedureTransformationFlags
                    {
                        Color = IsTrue(fields, MandatoObjetoComposer.CambioColor),
                        Combustible = IsTrue(fields, MandatoObjetoComposer.CambioCombustible),
                        Carroceria = IsTrue(fields, MandatoObjetoComposer.CambioCarroceria),
                    },
                    Comercial = comercial,
                    Prenda = prenda,
                    RevocationRequestStatus = revocationActive ? revocation!.Status : null,
                    DevolucionEstadoStatus = devolucionEstadoStatus,
                    RevocationDecisionStatus = revocationDecided ? revocation!.Status : null,
                    RevocationDecisionAt = revocationDecided ? revocation!.DecidedAt : null,
                    RevocationRequestReason = revocationDecided ? revocation!.Reason : null,
                    RevocationDecisionReason = revocationDecided ? revocation!.DecisionReason : null,
                    MotivoRechazo = MotivoRechazoDe(mapped.Status, statusHistory),
                    ConsolidadoWizard = mapped.Consolidado.Wizard(),
                    ConsolidadoMaestro = mapped.Consolidado.Maestro(),
                    QuipuxRadicadoEn = mapped.QuipuxRadicadoEn,
                    QuipuxMaestroAttachmentId = mapped.QuipuxRadicadoEn is null ? null : mapped.QuipuxMaestroAttachmentId,
                };

                var enriched = await EnrichDisplayNamesAsync([procedure], cancellationToken)
                    .ConfigureAwait(false);
                return enriched[0];
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// HU #14945 — motivo del rechazo para el detalle: última fila del historial (ya ordenado por fecha
    /// ascendente) a <c>rechazado</c>, solo si el estado actual es <c>rechazado</c>. Sin motivo → null.
    /// </summary>
    internal static string? MotivoRechazoDe(string status, IReadOnlyList<OtClientProcedureStatusHistory> history)
    {
        if (status != TramiteEstado.Rechazado)
            return null;
        var reason = history.LastOrDefault(h => h.ToStatus == TramiteEstado.Rechazado)?.Reason;
        return string.IsNullOrWhiteSpace(reason) ? null : reason;
    }

    /// <summary>
    /// HU #14156 — lee <c>procedure_instance_status_history</c> del detalle OT y resuelve
    /// nombre/correo/compañía del ejecutor en tres consultas batch (mismo criterio que bug #12526 /
    /// GetProcedureInstance). Metadata recortada: solo motivo+items de subsanación (sin fieldSnapshot
    /// ni tenant ids internos).
    /// </summary>
    private async Task<IReadOnlyList<OtClientProcedureStatusHistory>> LoadStatusHistoryForDetailAsync(
        Guid procedureInstanceId,
        CancellationToken cancellationToken)
    {
        var rows = await _context.ProcedureInstanceStatusHistories
            .AsNoTracking()
            .Where(h => h.ProcedureInstanceId == procedureInstanceId)
            .OrderBy(h => h.ChangedAt)
            .ThenBy(h => h.Id)
            .Select(h => new
            {
                h.FromStatus,
                h.ToStatus,
                h.ChangedAt,
                h.Reason,
                h.Metadata,
                h.ChangedBy,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (rows.Count == 0)
            return [];

        var userIds = rows
            .Where(r => r.ChangedBy is not null)
            .Select(r => r.ChangedBy!.Value)
            .Distinct()
            .ToList();

        var names = await LoadUserDisplayNamesAsync(userIds, cancellationToken).ConfigureAwait(false);
        var emails = await LoadUserEmailsAsync(userIds, cancellationToken).ConfigureAwait(false);
        var companias = await LoadUserCompaniasAsync(userIds, cancellationToken).ConfigureAwait(false);

        return rows.Select(h => new OtClientProcedureStatusHistory
        {
            FromStatus = h.FromStatus,
            ToStatus = h.ToStatus,
            ChangedAt = h.ChangedAt,
            Reason = h.Reason,
            Metadata = BuildOtObservationMetadata(h.Metadata),
            ChangedByName = h.ChangedBy is { } cb1 && names.TryGetValue(cb1, out var n) ? n : null,
            ChangedByEmail = h.ChangedBy is { } cb2 && emails.TryGetValue(cb2, out var em) ? em : null,
            ChangedByCompania = h.ChangedBy is { } cb3 && companias.TryGetValue(cb3, out var co) ? co : null,
        }).ToList();
    }

    /// <summary>
    /// Las solicitudes guardadas antes de llevar las observaciones en el evento las leen de la fila.
    /// </summary>
    private static async Task CompletarNotasDeLaSolicitudAsync(
        FlitDbContext db,
        Guid procedureInstanceId,
        List<StatusHistoryModificacionLectura.Fila> projected,
        CancellationToken ct)
    {
        if (!projected.Exists(p => p.Tipo == "solicitud_operaciones_creada" && string.IsNullOrWhiteSpace(p.Nuevo)))
            return;

        var notas = await db.ProcedureReturnRequests.AsNoTracking()
            .Where(r => r.ProcedureInstanceId == procedureInstanceId)
            .Select(r => r.RequesterObservations)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        StatusHistoryModificacionLectura.CompletarObservacionesSolicitud(projected, notas);
    }

    /// <summary>
    /// HU #14173 — lee los eventos <c>dato_modificado</c> del trámite y resuelve nombre y
    /// compañía del actor en batch. No filtra por estado: incluye filas escritas en borrador.
    /// Llama a <see cref="LoadUserDisplayNamesAsync"/> y <see cref="LoadUserCompaniasAsync"/>
    /// (ya definidos en esta clase). No loguea el payload (puede traer PII).
    /// El trámite ya fue validado como visible para el OT antes de llegar aquí: no abre otro permiso.
    /// <para>
    /// HU #14176 — recibe el <paramref name="statusHistory"/> ya cargado por
    /// <see cref="LoadStatusHistoryForDetailAsync"/> para proyectar cada transición como una
    /// modificación con <c>Etiqueta="Estado"</c> / <c>Campo="estado"</c> sin abrir una segunda
    /// consulta. Los <c>dato_modificado</c> con <c>campo="estado"</c> y mismo anterior/nuevo que
    /// una fila del historial se descartan para no duplicar la entrada.
    /// </para>
    /// <para>
    /// HU #14180 — proyecta en la misma lista los actos ya guardados (reasignación, reenvío,
    /// revocatoria), una sola vez. El tiempo se conserva en UTC.
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<OtClientProcedureModificacion>> LoadModificacionesForDetailAsync(
        Guid procedureInstanceId,
        IReadOnlyList<OtClientProcedureStatusHistory> statusHistory,
        CancellationToken ct)
    {
        var tipos = StatusHistoryModificacionLectura.Tipos();
        var raw = await _context.ProcedureInstanceEvents
            .AsNoTracking()
            .Where(e => e.ProcedureInstanceId == procedureInstanceId && tipos.Contains(e.Tipo))
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => new { e.Id, e.Tipo, e.CreatedAt, e.CreatedBy, e.Payload })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        // Payload roto de dato_modificado se omite. Un acto conocido se proyecta con su etiqueta.
        // No se loguea el payload (puede traer PII).
        // HU #15252 — el organismo ve el cambio y su motivo, nunca la versión anterior (el Super Admin sí).
        var ocultacion = new OcultacionDocumentos(
            _accesoVersiones?.Permitido == true,
            await ProcedureInstanceRepository
                .LeerVersionesAnterioresAsync(_context, procedureInstanceId, tenantId: null, ct)
                .ConfigureAwait(false));

        var projected = new List<StatusHistoryModificacionLectura.Fila>(raw.Count);
        foreach (var row in raw)
        {
            if (StatusHistoryModificacionLectura.TryProject(
                    row.Tipo, row.Id, row.CreatedAt, row.CreatedBy, row.Payload, out var fila, ocultacion))
                projected.Add(fila);
        }

        await CompletarNotasDeLaSolicitudAsync(_context, procedureInstanceId, projected, ct).ConfigureAwait(false);

        var deduped = StatusHistoryModificacionLectura.Dedup(projected);

        // HU #14176 — proyección de cada transición de estado como modificación "Estado".
        // Los actores ya están resueltos en statusHistory (no se hace una segunda consulta).
        var statusMods = statusHistory
            .Select(h => new OtClientProcedureModificacion
            {
                Etiqueta = "Estado",
                Campo = "estado",
                Anterior = h.FromStatus ?? "",
                Nuevo = h.ToStatus,
                ChangedAt = h.ChangedAt,
                ActorNombre = h.ChangedByName,
                ActorCompania = h.ChangedByCompania,
                // Bug #14820 — el motivo del paso de estado debe viajar a la línea de tiempo del OT.
                Motivo = h.Reason,
                ActorEmail = h.ChangedByEmail,
            })
            .ToList();

        // Descartar dato_modificado con campo "estado" duplicado respecto a una fila de status history.
        var sinEstadoDuplicado = deduped
            .Where(p => !(p.Campo == "estado" &&
                statusMods.Any(s => s.Anterior == p.Anterior && s.Nuevo == p.Nuevo)))
            .ToList();

        if (sinEstadoDuplicado.Count == 0 && statusMods.Count == 0)
            return [];

        var userIds = sinEstadoDuplicado
            .Where(p => p.CreatedBy is not null)
            .Select(p => p.CreatedBy!.Value)
            .Distinct()
            .ToList();

        var names = userIds.Count > 0
            ? await LoadUserDisplayNamesAsync(userIds, ct).ConfigureAwait(false)
            : new Dictionary<Guid, string>();
        var companias = userIds.Count > 0
            ? await LoadUserCompaniasAsync(userIds, ct).ConfigureAwait(false)
            : new Dictionary<Guid, string>();
        // Bug #14820 — correo de quien hizo cada cambio de dato de la bitácora del OT.
        var emails = userIds.Count > 0
            ? await LoadUserEmailsAsync(userIds, ct).ConfigureAwait(false)
            : new Dictionary<Guid, string>();

        var dataMods = sinEstadoDuplicado.Select(p =>
        {
            var nombre = p.CreatedBy is { } uid && names.TryGetValue(uid, out var n) ? n : null;
            var compania = p.CreatedBy is { } uid2 && companias.TryGetValue(uid2, out var co) ? co : null;
            return new OtClientProcedureModificacion
            {
                Etiqueta = p.Etiqueta,
                Campo = p.Campo,
                Anterior = p.Anterior,
                Nuevo = p.Nuevo,
                ChangedAt = p.ChangedAt,
                ActorNombre = StatusHistoryModificacionLectura.NombreActor(p.Campo, p.CreatedBy, nombre),
                ActorCompania = StatusHistoryModificacionLectura.CompaniaActor(p.Campo, p.CreatedBy, compania),
                ActorEmail = p.CreatedBy is { } uid3 && emails.TryGetValue(uid3, out var em) ? em : null,
                Motivo = p.Motivo,
                ActorRol = p.ActorRol,
                Documento = p.Documento is { } d
                    ? new OtDocumentoActualizado
                    {
                        Tipo = d.Tipo,
                        AttachmentId = d.AttachmentId,
                        Filename = d.Filename,
                        AnteriorAttachmentId = d.AnteriorAttachmentId,
                        AnteriorFilename = d.AnteriorFilename,
                        EsVersion = d.EsVersion,
                        AnteriorEsVersion = d.AnteriorEsVersion,
                    }
                    : null,
            };
        }).ToList();

        // Mezclar y ordenar por ChangedAt DESC (más reciente primero). UTC, sin conversión a Colombia.
        return statusMods
            .Concat(dataMods)
            .OrderByDescending(m => m.ChangedAt)
            .ThenByDescending(m => m.Campo)
            .ToList();
    }

    private async Task<IReadOnlyDictionary<Guid, string>> LoadUserDisplayNamesAsync(
        List<Guid> userIds,
        CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();

        var rows = await _context.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.DisplayName))
            .ToDictionary(r => r.Id, r => r.DisplayName);
    }

    private async Task<IReadOnlyDictionary<Guid, string>> LoadUserEmailsAsync(
        List<Guid> userIds,
        CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();

        var rows = await _context.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Email))
            .ToDictionary(r => r.Id, r => r.Email);
    }

    /// <summary>
    /// Misma resolución de compañía que ProcedureInstanceRepository (HomeTenantId, si no la
    /// asignación de rol activa más antigua). Usuarios sin compañía resoluble se omiten.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, string>> LoadUserCompaniasAsync(
        List<Guid> userIds,
        CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();

        var distinct = userIds.Distinct().ToList();
        var homes = await _context.Users.AsNoTracking()
            .Where(u => distinct.Contains(u.Id))
            .Select(u => new { u.Id, u.HomeTenantId })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var sinHome = homes.Where(h => h.HomeTenantId is null).Select(h => h.Id).ToList();
        var asignaciones = sinHome.Count == 0
            ? []
            : await _context.UserRoleAssignments.AsNoTracking()
                .Where(a => sinHome.Contains(a.UserId) && a.DeletedAt == null)
                .OrderBy(a => a.AssignedAt)
                .Select(a => new { a.UserId, a.TenantId })
                .ToListAsync(ct)
                .ConfigureAwait(false);

        var tenantPorUsuario = new Dictionary<Guid, Guid>();
        foreach (var home in homes)
        {
            if (home.HomeTenantId is { } tid)
                tenantPorUsuario[home.Id] = tid;
        }

        foreach (var asignacion in asignaciones)
            tenantPorUsuario.TryAdd(asignacion.UserId, asignacion.TenantId);

        if (tenantPorUsuario.Count == 0)
            return new Dictionary<Guid, string>();

        var tenantIds = tenantPorUsuario.Values.Distinct().ToList();
        var razones = await _context.Tenants.AsNoTracking()
            .Where(t => tenantIds.Contains(t.Id))
            .Select(t => new { t.Id, t.LegalName })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var legalByTenant = razones
            .Where(t => !string.IsNullOrWhiteSpace(t.LegalName))
            .ToDictionary(t => t.Id, t => t.LegalName);

        var result = new Dictionary<Guid, string>();
        foreach (var (userId, tenantId) in tenantPorUsuario)
        {
            if (legalByTenant.TryGetValue(tenantId, out var name))
                result[userId] = name;
        }

        return result;
    }

    /// <summary>
    /// Recorta metadata de historial al checklist de subsanación (motivo + items). No reexpone
    /// fieldSnapshot ni ot_tenant_id/approver_tenant_id (Habeas Data / plomería interna).
    /// </summary>
    private static string? BuildOtObservationMetadata(string? metadataJson)
    {
        var observation = SubsanacionObservation.FromJson(metadataJson);
        if (observation is null || (observation.Motivo is null && observation.Items.Count == 0))
            return null;

        return JsonSerializer.Serialize(new
        {
            motivo = observation.Motivo,
            items = observation.Items.Select(i => new { campo = i.Campo, detalle = i.Detalle }),
        });
    }

    /// <summary>Columnas del detalle que viven en <c>procedure_instances</c> (o en un join directo).</summary>
    private sealed record ProcedureInstanceRow(
        Guid Id,
        Guid ClientTenantId,
        Guid ProcedureTypeId,
        string ReferenceNumber,
        string Status,
        string Familia,
        DateTimeOffset? PlateAssignedAt,
        DateTimeOffset? PlateUpdatedAt,
        Guid? TransitOfficeId,
        DateTimeOffset CreatedAt,
        DateTimeOffset? SubmittedAt,
        bool Prioritario,
        string? Placa,
        string? Vin,
        string? VendedorNombre,
        string? CompradorNombre,
        string? GestorNombre,
        ConsolidadoColumnas Consolidado,
        DateTimeOffset? QuipuxRadicadoEn,
        Guid? QuipuxMaestroAttachmentId,
        bool RawSubsanacionActiva);

    /// <summary>
    /// HU #12791 (Épica #12760) — insumos de la vigencia de los dos consolidados, proyectados en la
    /// MISMA consulta de la fila (bandeja y detalle). <c>*Source</c> = <c>Source</c> del adjunto más
    /// reciente del tipo, <c>null</c> si no existe. La regla vive en <see cref="ConsolidadoVigencia.Derivar"/>.
    /// </summary>
    private sealed record ConsolidadoColumnas(
        string Status,
        bool IsMigrated,
        bool WizardVigente,
        DateTimeOffset? WizardGeneradoEn,
        string? WizardSource,
        bool MaestroVigente,
        DateTimeOffset? MaestroGeneradoEn,
        string? MaestroSource)
    {
        public ConsolidadoVigenciaDto Wizard() =>
            ConsolidadoVigencia.Derivar(WizardSource, WizardVigente, WizardGeneradoEn, TramiteEstado.EsFinal(Status), IsMigrated);

        public ConsolidadoVigenciaDto Maestro() =>
            ConsolidadoVigencia.Derivar(MaestroSource, MaestroVigente, MaestroGeneradoEn, TramiteEstado.EsFinal(Status), IsMigrated);
    }

    /// <summary>HU #14743 — Ruta Corta: la placa del trámite vino de la consulta al RUNT.</summary>
    private Task<bool> IsPlateFromConsultationAsync(Guid procedureInstanceId, CancellationToken cancellationToken) =>
        _context.ProcedureInstanceFieldValues
            .AsNoTracking()
            .AnyAsync(f => f.ProcedureInstanceId == procedureInstanceId
                && f.FieldKey == PlateFieldKey
                && f.Source == PlateSourceConsultation
                && f.ValueText != null && f.ValueText != "", cancellationToken);

    /// <summary>
    /// Todos los <c>field_values</c> de la instancia en una sola lectura. La última repetición de una
    /// clave gana, que es el criterio que ya aplicaban las subconsultas con <c>FirstOrDefault</c>
    /// sobre una tabla sin orden garantizado; en la práctica la clave es única por instancia.
    /// </summary>
    private async Task<Dictionary<string, string?>> LoadFieldValuesAsync(
        Guid procedureInstanceId,
        CancellationToken cancellationToken)
    {
        var rows = await _context.ProcedureInstanceFieldValues
            .AsNoTracking()
            .Where(f => f.ProcedureInstanceId == procedureInstanceId)
            .Select(f => new { f.FieldKey, f.ValueText })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var fields = new Dictionary<string, string?>(rows.Count, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            fields[row.FieldKey] = row.ValueText;
        }

        return fields;
    }

    /// <summary>Valor de una clave, o <c>null</c> si el trámite no la tiene. Nunca cae en otra clave.</summary>
    private static string? Field(Dictionary<string, string?> fields, string key) =>
        fields.TryGetValue(key, out var value) ? value : null;

    /// <summary>Bandera booleana persistida como texto. Mismo criterio que las consultas previas.</summary>
    private static bool IsTrue(Dictionary<string, string?> fields, string key) =>
        string.Equals(Field(fields, key), "true", StringComparison.Ordinal);

    /// <summary>
    /// Snapshot RUNT de los atributos transformables, o <c>null</c> si el trámite no capturó ninguno
    /// (borradores anteriores a la feature). Devolver un snapshot con las tres caras vacías haría
    /// creer al consumidor que el RUNT no tiene color, y no es lo mismo que no haberlo consultado.
    /// </summary>
    private static OtClientProcedureVehicleSnapshot? BuildRuntSnapshot(Dictionary<string, string?> fields)
    {
        var color = Field(fields, VehicleFieldKeys.ColorRunt);
        var combustible = Field(fields, VehicleFieldKeys.FuelRunt);
        var carroceria = Field(fields, VehicleFieldKeys.BodyTypeRunt);

        if (color is null && combustible is null && carroceria is null)
        {
            return null;
        }

        return new OtClientProcedureVehicleSnapshot
        {
            Color = color,
            Combustible = combustible,
            Carroceria = carroceria,
        };
    }
    /// <summary>
    /// Universo de trámites que este organismo puede ver. Es el cuello de botella de TODA la superficie
    /// OT: de aquí cuelgan la bandeja y <see cref="FindAccessibleProcedureAsync"/>, y de esa última el
    /// detalle por id, aprobar, rechazar, asignar placa y revocar placa.
    ///
    /// <para>El filtro de estado (HU #11945) vive aquí y no en el listado a propósito. Antes, la única
    /// defensa contra ver un borrador era que el cliente mandara un <c>status</c> en la consulta, así
    /// que bastaba con pedir la bandeja sin filtro —o pedir el detalle por id— para leer trámites que la
    /// empresa cliente todavía estaba redactando y no había enviado. Poniéndolo en la consulta base, un
    /// <c>?status=borrador</c> devuelve vacío por construcción y el detalle de un no entregado da 404,
    /// sin lógica adicional en ninguno de los consumidores.</para>
    /// </summary>
    private IQueryable<ProcedureInstance> BuildAccessibleQuery(Guid transitOfficeId, bool applyClientScope = true)
    {
        var query = _context.ProcedureInstances
            .AsNoTracking()
            .Where(p => p.DeletedAt == null
                && p.TransitOfficeId == transitOfficeId
                && TramiteEstado.RecibidosPorOrganismo.Contains(p.Status));

        // Alcance por usuario: un trámite de una compañía no asignada es inexistente para quien pregunta (404).
        if (applyClientScope && _clientRestriction is { } restriction)
        {
            query = restriction.Apply(query, p => p.TenantId);
        }

        return query;
    }

    /// <summary>
    /// HU #14966 (A5, ADR-0099) — solo en el camino de error (la consulta con alcance no halló el trámite) y solo si hay
    /// restricción: una segunda consulta SIN el recorte de clientes (mismo organismo, mismos estados recibidos, mismo id).
    /// Si el trámite existe y su cliente no está permitido, lanza <see cref="OtProcedureOutOfClientScopeException"/> (403).
    /// Si no existe, está borrado, no recibido o es de otro organismo, no lanza nada (el llamador responde 404).
    /// Debe invocarse dentro de la lectura cross-tenant (RLS apagada), igual que la consulta principal.
    /// </summary>
    private async Task ThrowIfExistsOutOfClientScopeAsync(
        Guid transitOfficeId,
        Guid procedureInstanceId,
        CancellationToken cancellationToken)
    {
        if (_clientRestriction is not { } restriction)
        {
            return;
        }

        var clientTenantId = await BuildAccessibleQuery(transitOfficeId, applyClientScope: false)
            .Where(p => p.Id == procedureInstanceId)
            .Select(p => (Guid?)p.TenantId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (clientTenantId is { } tenant && !restriction.Allows(tenant))
        {
            throw new OtProcedureOutOfClientScopeException();
        }
    }

    private async Task<IReadOnlyList<Guid>> ListClientTenantIdsFromReceivedProceduresAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken) =>
        await ExecuteCrossTenantReadAsync(
            async () => (IReadOnlyList<Guid>)await BuildAccessibleQuery(transitOfficeId)
                .Select(p => p.TenantId)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    private async Task<Guid?> ResolveTransitOfficeIdAsync(
        Guid otTenantId,
        CancellationToken cancellationToken)
    {
        var profile = await ExecuteInOtTenantScopeAsync(
            otTenantId,
            async () => await _context.TransitOfficeProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == otTenantId, cancellationToken)
                .ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        return profile?.TransitOfficeId;
    }

    private async Task<IReadOnlyList<Guid>> ListGrantedClientTenantIdsAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken)
    {
        var granted = await ListGrantedClientTenantIdsCoreAsync(transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        return _clientRestriction is { } restriction ? [.. restriction.Apply(granted)] : granted;
    }

    private async Task<IReadOnlyList<Guid>> ListGrantedClientTenantIdsCoreAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken) =>
        await ExecuteCrossTenantReadAsync(
            async () => _effectiveOffices is not null
                // Bug #12912 — «con grant vigente» = en la lista efectiva inversa del OT (HU #12347):
                // un trámite de la hija de una Concesión o de la red Marca Blanca no es una anomalía.
                ? await _effectiveOffices
                    .ListEffectiveTenantIdsForOfficeAsync(transitOfficeId, cancellationToken)
                    .ConfigureAwait(false)
                : (IReadOnlyList<Guid>)await _context.TenantTransitOfficeGrants
                    .AsNoTracking()
                    .Where(g => g.TransitOfficeId == transitOfficeId && g.IsEnabled)
                    .Select(g => g.TenantId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    private async Task<T> ExecuteOtScopedAsync<T>(
        Guid otTenantId,
        Guid? transitOfficeIdOverride,
        Func<Guid, Task<T>> action,
        CancellationToken cancellationToken)
    {
        Guid? transitOfficeId = transitOfficeIdOverride is Guid overrideId && overrideId != Guid.Empty
            ? overrideId
            : await ResolveTransitOfficeIdAsync(otTenantId, cancellationToken).ConfigureAwait(false);

        if (transitOfficeId is null)
        {
            _clientRestriction = null;
            return typeof(T) == typeof(PagedResult<OtClientProcedure>)
                ? (T)(object)PagedResult<OtClientProcedure>.Empty
                : default!;
        }

        // Alcance de compañías del usuario (null = todas). Se resuelve en cada operación y antes de leer.
        _clientRestriction = _clientScope is null
            ? null
            : await ExecuteCrossTenantReadAsync(
                () => _clientScope.GetRestrictionAsync(transitOfficeId.Value, cancellationToken),
                cancellationToken).ConfigureAwait(false);

        return await action(transitOfficeId.Value).ConfigureAwait(false);
    }

    private async Task<T> ExecuteOtScopedAsync<T>(
        Guid otTenantId,
        Func<Guid, Task<T>> action,
        CancellationToken cancellationToken) =>
        await ExecuteOtScopedAsync(otTenantId, null, action, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Primer trámite VIVO (cualquier compañía u OT) que ya tiene esta placa, o <c>null</c> si está
    /// libre. Solo rechazados y anulados liberan la placa; borradores, entregados y aprobados no.
    /// Se lee <c>procedure_instances.plate</c>, la columna denormalizada que mantienen los triggers
    /// de <c>procedure_instance_field_values</c>.
    /// </summary>
    private Task<PlateHolder?> FindProcedureHoldingPlateAsync(
        string plate,
        Guid excludedProcedureInstanceId,
        CancellationToken cancellationToken)
    {
        var normalized = plate.Trim().ToUpperInvariant();

        return ExecuteCrossTenantReadAsync(
            () => _context.ProcedureInstances
                .Include(x => x.ProcedureType)
                .AsNoTracking()
                .Where(p => p.Id != excludedProcedureInstanceId
                    && p.DeletedAt == null
                    && p.Plate == normalized
                    && !TramiteEstado.EstadosQueLiberanPlaca.Contains(p.Status)
                    // Bug #14795 — un trámite en 'preasignacion' está ESPERANDO placa: el valor que
                    // conserva es residuo de «Liberar placa» (HU #12077 lo deja a propósito en el
                    // expediente) y ya no la retiene; si no, el OT no podría reasignarla.
                    && p.Status != TramiteEstado.Preasignacion)
                .OrderBy(p => p.CreatedAt)
                .Select(p => new PlateHolder(p.Id, p.ReferenceNumber, p.Status, p.TenantId))
                .FirstOrDefaultAsync(cancellationToken),
            cancellationToken);
    }

    private sealed record PlateHolder(Guid Id, string ReferenceNumber, string Status, Guid TenantId);

    /// <summary>
    /// Mensaje de «placa en uso». Si el trámite titular es de una compañía fuera del alcance del usuario, no se revela
    /// su radicado ni su estado (sería filtrar un trámite que para él no existe).
    /// </summary>
    private string PlateInUseMessage(string plate, PlateHolder holder)
    {
        var normalized = plate.Trim().ToUpperInvariant();
        return _clientRestriction is { } restriction && !restriction.Allows(holder.TenantId)
            ? $"La placa {normalized} ya está registrada en otro trámite abierto. No se puede asignar a otro trámite mientras ese siga abierto."
            : $"La placa {normalized} ya está registrada en el trámite {holder.ReferenceNumber} ({holder.Status}). No se puede asignar a otro trámite mientras ese siga abierto.";
    }

    private async Task<T> ExecuteCrossTenantReadAsync<T>(
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                var transaction = await _context.Database
                    .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

                await using (transaction.ConfigureAwait(false))
                {
                    await _context.Database.ExecuteSqlRawAsync(
                        "SET LOCAL row_security = off",
                        cancellationToken).ConfigureAwait(false);

                    var result = await action().ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return result;
                }
            }).ConfigureAwait(false);
        }

        return await action().ConfigureAwait(false);
    }

    private Task<T> ExecuteInOtTenantScopeAsync<T>(
        Guid otTenantId,
        Func<Task<T>> action,
        CancellationToken cancellationToken) =>
        ExecuteInTenantTransactionAsync(otTenantId, action, cancellationToken);

    public Task<T> ExecuteInClientTenantScopeAsync<T>(
        Guid clientTenantId,
        Func<Task<T>> action,
        CancellationToken cancellationToken = default) =>
        ExecuteInTenantTransactionAsync(clientTenantId, action, cancellationToken);

    /// <summary>
    /// Transacción con el GUC de tenant (<c>app.current_tenant_id</c>, local a la transacción) alrededor
    /// de <paramref name="action"/>. HU #12797 (F2) — es la transacción GESTIONADA de
    /// <see cref="AccionesPostTransaccion"/>: lo que los casos de uso difieran dentro (borrado de binarios
    /// del consolidado anterior, bitácora de fallos) se ejecuta DESPUÉS de que termine de verdad — los
    /// borrados solo si el commit confirmó; la bitácora siempre, ya fuera de la transacción.
    /// </summary>
    private async Task<T> ExecuteInTenantTransactionAsync<T>(
        Guid tenantId,
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                var transaction = await _context.Database
                    .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                var transactionId = transaction.TransactionId;
                // Re-review #12760 (N2) — una excepción ANTES del commit es un rollback seguro (compensa:
                // borra el binario nuevo); una que sale de CommitAsync deja el resultado DESCONOCIDO: no se
                // borra nada (ni el anterior ni el nuevo) y la bitácora diferida se escribe igual.
                var fin = FinTransaccion.Revertida;
                _context.AccionesPostTransaccion.Abrir(transactionId);

                try
                {
                    await using (transaction.ConfigureAwait(false))
                    {
                        await _context.Database.ExecuteSqlInterpolatedAsync(
                            $"SELECT set_config('app.current_tenant_id', {tenantId.ToString()}, true)",
                            cancellationToken).ConfigureAwait(false);

                        var result = await action().ConfigureAwait(false);
                        fin = FinTransaccion.Desconocida;
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                        fin = FinTransaccion.Confirmada;
                        return result;
                    }
                }
                finally
                {
                    // Tras el Dispose: la transacción ya confirmó, ya se revirtió o quedó en duda.
                    var omitidas = await _context.AccionesPostTransaccion
                        .CerrarAsync(transactionId, fin).ConfigureAwait(false);
                    if (omitidas > 0)
                        OtClientProcedureRepositoryLog.CommitAmbiguo(_logger, transactionId, tenantId, omitidas);
                }
            }).ConfigureAwait(false);
        }

        return await action().ConfigureAwait(false);
    }

    /// <summary>Evita violación FK si el JWT sub no existe en identity.users.</summary>
    private async Task<Guid?> ResolveChangedByAsync(Guid? changedBy, CancellationToken cancellationToken)
    {
        if (changedBy is null || changedBy == Guid.Empty)
        {
            return null;
        }

        var exists = await _context.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == changedBy.Value, cancellationToken)
            .ConfigureAwait(false);

        return exists ? changedBy : null;
    }

    /// <summary>Copia del filtro sin lo que eligen las tarjetas (estado y solicitud de revocatoria).</summary>
    private static OtClientProcedureFilter SinFiltroDeTarjeta(OtClientProcedureFilter f) => new OtClientProcedureFilter
    {
        ProcedureTypeId = f.ProcedureTypeId,
        Familia = f.Familia,
        Vin = f.Vin,
        Placa = f.Placa,
        Vendedor = f.Vendedor,
        Comprador = f.Comprador,
        Gestor = f.Gestor,
        Busqueda = f.Busqueda,
        Condiciones = f.Condiciones,
        CreatedFrom = f.CreatedFrom,
        CreatedTo = f.CreatedTo,
        UpdatedFrom = f.UpdatedFrom,
        UpdatedTo = f.UpdatedTo,
    }.ConIdsPorFirma(f.IdsPorFirmaResueltos());

    /// <summary>Copia del filtro sin la familia (las pestañas la reparten) y sin orden ni página; conserva estado y revocatoria.</summary>
    private static OtClientProcedureFilter SinFamilia(OtClientProcedureFilter f) => new OtClientProcedureFilter
    {
        Status = f.Status,
        HasActiveRevocationRequest = f.HasActiveRevocationRequest,
        ProcedureTypeId = f.ProcedureTypeId,
        Vin = f.Vin,
        Placa = f.Placa,
        Vendedor = f.Vendedor,
        Comprador = f.Comprador,
        Gestor = f.Gestor,
        Busqueda = f.Busqueda,
        Condiciones = f.Condiciones,
        CreatedFrom = f.CreatedFrom,
        CreatedTo = f.CreatedTo,
        UpdatedFrom = f.UpdatedFrom,
        UpdatedTo = f.UpdatedTo,
    }.ConIdsPorFirma(f.IdsPorFirmaResueltos());

    private IQueryable<ProcedureInstance> ApplyListFilters(
        IQueryable<ProcedureInstance> query,
        OtClientProcedureFilter filter)
    {
        // ADR-0059 — varios estados separados por coma: las tarjetas y el desplegable filtran por el
        // estado real, y un enlace profundo puede pedir más de uno (p. ej. la cola de placa completa).
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var estados = filter.Status
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(v => v.ToLowerInvariant())
                .Distinct()
                .ToList();

            query = estados.Count == 1
                ? query.Where(p => p.Status == estados[0])
                : query.Where(p => estados.Contains(p.Status));
        }

        if (filter.HasActiveRevocationRequest == true)
        {
            query = query.Where(p => _context.ProcedureRevocationRequests.Any(r =>
                r.ProcedureInstanceId == p.Id
                && (r.Status == ProcedureRevocationRequestStatus.Solicitada
                    || r.Status == ProcedureRevocationRequestStatus.EnRevision)));
        }

        if (filter.ProcedureTypeId is not null)
        {
            query = query.Where(p => p.ProcedureTypeId == filter.ProcedureTypeId.Value);
        }

        // Epic #12686 — pestaña de familia. La familia vive en el TIPO (ADR-0050), no en la instancia.
        if (!string.IsNullOrWhiteSpace(filter.Familia))
        {
            var familia = filter.Familia.Trim().ToUpperInvariant();
            query = query.Where(p => p.ProcedureType != null && p.ProcedureType.Family.ToUpper() == familia);
        }

        if (!string.IsNullOrWhiteSpace(filter.Vin))
        {
            var vin = filter.Vin.Trim().ToUpperInvariant();
            query = query.Where(p => p.Vin != null && p.Vin.ToUpper().Contains(vin));
        }

        if (!string.IsNullOrWhiteSpace(filter.Placa))
        {
            var placa = filter.Placa.Trim().ToUpperInvariant();
            query = query.Where(p => p.Plate != null && p.Plate.ToUpper().Contains(placa));
        }

        if (!string.IsNullOrWhiteSpace(filter.Vendedor))
        {
            var vendedor = filter.Vendedor.Trim().ToLowerInvariant();
            query = query.Where(p =>
                p.VendedorNombre != null && p.VendedorNombre.ToLower().Contains(vendedor));
        }

        if (!string.IsNullOrWhiteSpace(filter.Comprador))
        {
            var comprador = filter.Comprador.Trim().ToLowerInvariant();
            query = query.Where(p =>
                p.CompradorNombre != null && p.CompradorNombre.ToLower().Contains(comprador));
        }

        if (!string.IsNullOrWhiteSpace(filter.Gestor))
        {
            var gestor = filter.Gestor.Trim().ToLowerInvariant();
            query = query.Where(p =>
                _context.Users.Any(u =>
                    u.Id == p.CreatedByUserId
                    && u.DisplayName.ToLower().Contains(gestor)));
        }

        if (!string.IsNullOrWhiteSpace(filter.Busqueda))
        {
            var termino = filter.Busqueda.Trim();

            // HU #14747 — con coma, lista de IDs / placas / VIN (OR entre tramos), igual que el gestor.
            if (ProcedureInstanceFiltroSql.LeerBusquedaMultivalor(termino) is { } tramos)
                query = ProcedureInstanceFiltroSql.AplicarBusquedaMultivalor(query, tramos);
            else
            {
                var enMinusculas = termino.ToLowerInvariant();
                var enMayusculas = termino.ToUpperInvariant();
                // HU #12371 — el término se LEE como radicado (12, 0000012, FT1-0000012, ft1 12), con la
                // misma lectura que el listado del gestor: sin prefijo casa el consecutivo, con prefijo
                // el texto canónico. Si no es un radicado, ese OR se apaga.
                var (consecutivoBuscado, radicadoCanonico) = ProcedureInstanceFiltroSql.LeerBusquedaRadicado(termino);

                query = query.Where(p =>
                    (consecutivoBuscado != null && p.Consecutivo == consecutivoBuscado)
                    || (radicadoCanonico != null && p.ReferenceNumber.ToUpper().Replace("-", "") == radicadoCanonico)
                    || (p.Plate != null && p.Plate.ToUpper().Contains(enMayusculas))
                    || (p.Vin != null && p.Vin.ToUpper().Contains(enMayusculas))
                    || (p.CompradorNombre != null && p.CompradorNombre.ToLower().Contains(enMinusculas))
                    || (p.VendedorNombre != null && p.VendedorNombre.ToLower().Contains(enMinusculas))
                    || p.Actors.Any(a => a.DocumentNumber != null
                        && a.DocumentNumber.ToLower().Contains(enMinusculas))
                    || _context.Tenants.Any(t => t.Id == p.TenantId
                        && t.LegalName.ToLower().Contains(enMinusculas)));
            }
        }

        // Rango de fechas (HU #12217). Va en SQL, no sobre la página: el total de la cabecera y el
        // recorrido del export tienen que ver el mismo universo que la tabla.
        if (filter.CreatedFrom is { } creadoDesde)
            query = query.Where(p => p.CreatedAt >= creadoDesde);

        if (filter.CreatedTo is { } creadoHasta)
            query = query.Where(p => p.CreatedAt <= creadoHasta);

        if (filter.UpdatedFrom is { } actualizadoDesde)
            query = query.Where(p => p.UpdatedAt >= actualizadoDesde);

        if (filter.UpdatedTo is { } actualizadoHasta)
            query = query.Where(p => p.UpdatedAt <= actualizadoHasta);

        if (filter.Condiciones is { Count: > 0 } condiciones)
        {
            foreach (var condicion in condiciones)
                query = ApplyCondition(query, condicion);
        }

        // HU #14700 — firma ya resuelta en memoria por ResolverFirmaAsync.
        if (filter.IdsPorFirmaResueltos() is { } idsFirma)
        {
            var lista = idsFirma as List<Guid> ?? idsFirma.ToList();
            query = query.Where(p => lista.Contains(p.Id));
        }

        return query;
    }

    /// <summary>
    /// HU #14700 — si el filtro trae «Firmado por todas las partes», resuelve en memoria (criterio único
    /// de <see cref="ITramiteFirmaEvaluator"/>) qué trámites del universo ya filtrado cumplen el Sí/No y
    /// devuelve una copia con esos ids. Sin esa condición devuelve el MISMO filtro (cero costo extra).
    /// Con «Sí» y «No» a la vez no se filtra: es el universo entero.
    /// </summary>
    private async Task<OtClientProcedureFilter> ResolverFirmaAsync(
        Guid transitOfficeId, OtClientProcedureFilter? filter, CancellationToken cancellationToken)
    {
        if (filter?.Condiciones is not { Count: > 0 } condiciones)
            return filter!;

        var firma = condiciones
            .Where(c => c.FieldId == OtBandejaQueryFieldCatalog.FirmadoPorTodas
                && c.Operator == QueryOperator.EsAlguno)
            .ToList();
        if (firma.Count == 0)
            return filter;

        // Cada condición acota a sus valores (varias condiciones = AND, es decir, intersección); una que
        // admite los tres valores no acota. Valores: «true» completas, «false» faltan, «sin_partes».
        HashSet<string>? permitidos = null;
        foreach (var c in firma)
        {
            var valores = c.Values
                .Select(v => v.Trim().ToLowerInvariant())
                .Where(v => v is "true" or "false" or FirmaTextos.ValorSinPartes)
                .ToHashSet();
            if (valores.Count == 0 || valores.Count == 3) continue;
            permitidos = permitidos is null ? valores : [.. permitidos.Intersect(valores)];
        }

        if (permitidos is null)
            return filter;
        if (permitidos.Count == 0)
            return filter.ConIdsPorFirma([]); // p. ej. Completas AND Sin partes = nadie

        // El universo ya acotado por el resto de filtros (sin la parte de firma): solo ese se evalúa.
        var tramites = await ApplyListFilters(BuildAccessibleQuery(transitOfficeId), filter)
            .AsSplitQuery()
            .Include(p => p.ProcedureType)
            .Include(p => p.Actors)
            .Include(p => p.BiometricValidations)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ahora = DateTimeOffset.UtcNow;
        var contexto = await _firma.CargarContextoAsync(tramites, ahora, cancellationToken).ConfigureAwait(false);
        var ids = tramites
            .Where(t => permitidos.Contains(_firma.Evaluar(t, contexto, ahora).ValorFiltro))
            .Select(t => t.Id)
            .ToList();

        return filter.ConIdsPorFirma(ids);
    }

    // ── Condiciones de la gramática de Consultas (HU #12217) ──────────────────────────────────

    /// <summary>
    /// Traduce UNA condición del catálogo de la bandeja a <c>WHERE</c>.
    ///
    /// <para>El <c>switch</c> es de esta superficie —son SUS identificadores de campo y SU
    /// vocabulario de estado— pero los predicados salen de
    /// <see cref="ProcedureInstanceFiltroSql"/>, compartidos con el listado del gestor. Ahí está el
    /// punto: las dos pantallas preguntan sobre la misma tabla, y una placa que casara en una y no
    /// en la otra no daría un error, haría que el producto se contradijera sobre el mismo
    /// trámite.</para>
    ///
    /// <para>Un campo desconocido devuelve la consulta INTACTA en vez de lanzar: el endpoint ya
    /// rechaza con 400 lo que no está en el catálogo, así que llegar aquí con uno significaría que
    /// catálogo y traductor se desincronizaron. Silenciarlo es preferible a tumbar la bandeja, y la
    /// validación de arriba es la que impide que pase inadvertido.</para>
    /// </summary>
    private IQueryable<ProcedureInstance> ApplyCondition(
        IQueryable<ProcedureInstance> query, QueryCondition condicion)
    {
        var op = condicion.Operator;
        var esIdentificador = OtBandejaQueryFieldCatalog.IsIdentifier(condicion.FieldId);
        var valores = ProcedureInstanceFiltroSql.Normalizar(condicion, esIdentificador);

        if (ProcedureInstanceFiltroSql.EsInerte(op, valores))
            return query;

        return condicion.FieldId switch
        {
            OtBandejaQueryFieldCatalog.Radicado =>
                ProcedureInstanceFiltroSql.PorRadicado(query, op, valores),
            OtBandejaQueryFieldCatalog.Placa =>
                ProcedureInstanceFiltroSql.PorPlaca(query, op, valores),
            OtBandejaQueryFieldCatalog.Vin =>
                ProcedureInstanceFiltroSql.PorVin(query, op, valores),

            OtBandejaQueryFieldCatalog.Comprador => ProcedureInstanceFiltroSql.PorActor(
                query, op, valores, ProcedureInstanceFiltroSql.ActorTipoComprador),
            OtBandejaQueryFieldCatalog.Vendedor => ProcedureInstanceFiltroSql.PorActor(
                query, op, valores, ProcedureInstanceFiltroSql.ActorTipoVendedor),

            // «Empresa cliente» para el organismo es la misma columna que «Compañía» para el gestor:
            // el tenant dueño del trámite, mirado desde el otro lado.
            OtBandejaQueryFieldCatalog.Empresa =>
                ProcedureInstanceFiltroSql.PorTenant(query, op, valores),
            // Por Id y NO por el código del tipo, que es como lo compara el listado del gestor: es
            // la convención de la superficie OT —su catálogo de Consultas ya nombra los tipos por
            // Id— y el filtro suelto `procedureTypeId` de esta misma bandeja también. Es la clase de
            // diferencia que no se puede compartir: el predicado compartido compara otra columna.
            OtBandejaQueryFieldCatalog.TipoTramite => PorTipoTramiteId(query, op, valores),

            // El estado CRUDO que el organismo recibe. No es la lectura derivada del informe: ver la
            // justificación en OtBandejaQueryFieldCatalog.
            OtBandejaQueryFieldCatalog.Estado => op switch
            {
                QueryOperator.EsAlguno => query.Where(x => valores.Contains(x.Status.ToUpper())),
                QueryOperator.NoEsNinguno => query.Where(x => !valores.Contains(x.Status.ToUpper())),
                _ => query,
            },

            // Gestor = quien radicó el trámite en la empresa cliente. Es el mismo criterio que ya
            // usaba el filtro suelto de la bandeja: para el organismo, el interlocutor es quien
            // radicó, no a quién se lo reasignaron puertas adentro de la empresa.
            OtBandejaQueryFieldCatalog.Gestor => op switch
            {
                QueryOperator.EsAlguno => query.Where(x => _context.Users.Any(u =>
                    u.Id == x.CreatedByUserId && valores.Contains(u.DisplayName.ToUpper()))),
                QueryOperator.NoEsNinguno => query.Where(x => !_context.Users.Any(u =>
                    u.Id == x.CreatedByUserId && valores.Contains(u.DisplayName.ToUpper()))),
                QueryOperator.Contiene => ProcedureInstanceFiltroSql.ContieneAlguno(query, valores, v => x =>
                    _context.Users.Any(u =>
                        u.Id == x.CreatedByUserId && u.DisplayName.ToUpper().Contains(v))),
                QueryOperator.EstaVacio => query.Where(x =>
                    !_context.Users.Any(u => u.Id == x.CreatedByUserId)),
                QueryOperator.NoEstaVacio => query.Where(x =>
                    _context.Users.Any(u => u.Id == x.CreatedByUserId)),
                _ => query,
            },

            OtBandejaQueryFieldCatalog.Prioritario => ProcedureInstanceFiltroSql.Booleano(
                query, op, valores,
                verdadero: q => q.Where(x => x.Prioritario),
                falso: q => q.Where(x => !x.Prioritario)),

            OtBandejaQueryFieldCatalog.Prenda => ProcedureInstanceFiltroSql.Booleano(
                query, op, valores,
                verdadero: q => q.Where(ProcedureInstanceFiltroSql.TienePrenda(_context)),
                falso: q => q.Where(ProcedureInstanceFiltroSql.Negar(
                    ProcedureInstanceFiltroSql.TienePrenda(_context)))),

            _ => query,
        };
    }

    /// <summary>
    /// Tipo de trámite por identificador. Un valor que no sea un Guid se descarta en vez de tumbar
    /// la consulta; si no queda ninguno, la condición no acota (filtrar por «nada» no debe vaciar
    /// la bandeja).
    /// </summary>
    private static IQueryable<ProcedureInstance> PorTipoTramiteId(
        IQueryable<ProcedureInstance> query, string op, List<string> valores)
    {
        var ids = new List<Guid>();
        foreach (var valor in valores)
            if (Guid.TryParse(valor, out var id)) ids.Add(id);
        if (ids.Count == 0) return query;

        return op switch
        {
            QueryOperator.EsAlguno => query.Where(p => ids.Contains(p.ProcedureTypeId)),
            QueryOperator.NoEsNinguno => query.Where(p => !ids.Contains(p.ProcedureTypeId)),
            _ => query,
        };
    }

    /// <summary>
    /// Prioritario siempre primero (HU #10536). Luego la columna pedida; si no hay SortBy válido,
    /// CreatedAt DESC. Empate estable por Id DESC.
    /// </summary>
    private IOrderedQueryable<ProcedureInstance> ApplyListSort(
        IQueryable<ProcedureInstance> query,
        OtClientProcedureFilter filter)
    {
        var asc = string.Equals(filter.SortDir, OtClientProcedureListSort.Asc, StringComparison.OrdinalIgnoreCase);
        var sortBy = OtClientProcedureListSort.Normalizar(filter.SortBy);

        // Prioritario primero siempre; el resto es ThenBy según la columna elegida.
        var ordered = query.OrderByDescending(p => p.Prioritario);

        return (sortBy, asc) switch
        {
            (OtClientProcedureListSort.Vin, true) => ordered.ThenBy(p => p.Vin).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Vin, false) => ordered.ThenByDescending(p => p.Vin).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Placa, true) => ordered.ThenBy(p => p.Plate).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Placa, false) => ordered.ThenByDescending(p => p.Plate).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Vendedor, true) => ordered.ThenBy(p => p.VendedorNombre).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Vendedor, false) => ordered.ThenByDescending(p => p.VendedorNombre).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Comprador, true) => ordered.ThenBy(p => p.CompradorNombre).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Comprador, false) => ordered.ThenByDescending(p => p.CompradorNombre).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Gestor, true) => ordered
                .ThenBy(p => _context.Users
                    .Where(u => u.Id == p.CreatedByUserId)
                    .Select(u => u.DisplayName)
                    .FirstOrDefault())
                .ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Gestor, false) => ordered
                .ThenByDescending(p => _context.Users
                    .Where(u => u.Id == p.CreatedByUserId)
                    .Select(u => u.DisplayName)
                    .FirstOrDefault())
                .ThenByDescending(p => p.Id),
            // HU #12371 — por la parte numérica, no por el texto: ordenar FT1-…/FT2-… como texto
            // agruparía por familia. Misma regla que el listado del gestor.
            (OtClientProcedureListSort.ReferenceNumber, true) or (OtClientProcedureListSort.Radicado, true) =>
                ordered.ThenBy(p => p.Consecutivo).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.ReferenceNumber, false) or (OtClientProcedureListSort.Radicado, false) =>
                ordered.ThenByDescending(p => p.Consecutivo).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Status, true) or (OtClientProcedureListSort.Estado, true) =>
                ordered.ThenBy(p => p.Status).ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Status, false) or (OtClientProcedureListSort.Estado, false) =>
                ordered.ThenByDescending(p => p.Status).ThenByDescending(p => p.Id),
            // La celda «Empresa / Gestor» apila los dos datos y hasta la HU #12219 solo se podía
            // ordenar por el segundo: la cabecera prometía un orden por empresa que no existía. La
            // razón social vive en otra tabla, así que va por subconsulta correlacionada — el mismo
            // patrón que ya usaba «gestor» contra identity.users.
            (OtClientProcedureListSort.Empresa, true) => ordered
                .ThenBy(p => _context.Tenants
                    .Where(t => t.Id == p.TenantId)
                    .Select(t => t.LegalName)
                    .FirstOrDefault())
                .ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.Empresa, false) => ordered
                .ThenByDescending(p => _context.Tenants
                    .Where(t => t.Id == p.TenantId)
                    .Select(t => t.LegalName)
                    .FirstOrDefault())
                .ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.TipoTramite, true) or (OtClientProcedureListSort.TipoTramiteSinGuion, true) => ordered
                .ThenBy(p => p.ProcedureType != null ? p.ProcedureType.Name : "")
                .ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.TipoTramite, false) or (OtClientProcedureListSort.TipoTramiteSinGuion, false) => ordered
                .ThenByDescending(p => p.ProcedureType != null ? p.ProcedureType.Name : "")
                .ThenByDescending(p => p.Id),
            (OtClientProcedureListSort.CreatedAt, true) or (OtClientProcedureListSort.FechaRadicacion, true) =>
                ordered.ThenBy(p => p.CreatedAt).ThenByDescending(p => p.Id),
            _ => ordered.ThenByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id),
        };
    }

    /// <summary>
    /// Fila que devuelve toda mutación del OT (decidir, asignar, liberar, corregir placa). Completa
    /// <see cref="Map"/> con lo que la grilla proyecta y la entidad no trae —gestor, SOAT, dígito
    /// preferido y los checks de «Enviar al OT»—, porque la bandeja sustituye la fila por esta
    /// respuesta: si viniera recortada, el operador vería desaparecer el gestor y los badges justo
    /// después de decidir. Corre dentro del scope del tenant cliente, igual que el guardado.
    /// </summary>
    private async Task<OtClientProcedure> MapRowAsync(ProcedureInstance entity, CancellationToken cancellationToken)
    {
        var fields = await LoadFieldValuesAsync(entity.Id, cancellationToken).ConfigureAwait(false);
        var gestorId = entity.CreatedByUserId;
        var gestorNombre = await _context.Users
            .AsNoTracking()
            .Where(u => u.Id == gestorId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        var mapped = Map(entity) with
        {
            SoatEstado = Field(fields, Flit.Tramites.Domain.Tramites.Services.SoatGate.FieldKey),
            PlatePreferredLastDigit = Field(fields, PlatePreferredLastDigitFieldKey),
            PlatePreferredLastDigitDeclared = IsTrue(fields, PlatePreferredLastDigitDeclaredFieldKey),
            PlacaRutaCorta = await IsPlateFromConsultationAsync(entity.Id, cancellationToken).ConfigureAwait(false),
            SoatPagado = IsTrue(fields, Flit.Tramites.Domain.Tramites.Estados.EnvioOtCheckFields.SoatPagado),
            ImpuestoDepartamentalPagado = IsTrue(
                fields, Flit.Tramites.Domain.Tramites.Estados.EnvioOtCheckFields.ImpuestoDepartamentalPagado),
            GestorNombre = gestorNombre,
        };
        var enriched = await EnrichDisplayNamesAsync([mapped], cancellationToken).ConfigureAwait(false);
        return enriched[0];
    }

    /// <summary>Épica #14676 — misma regla que la carga masiva de documentos (no se duplica).</summary>
    private static bool AdmiteCargaDocumentos(string? status, bool subsanacionActiva) =>
        Flit.Tramites.Application.UseCases.CargaDocumentos.CargaDocumentosElegibilidad.Evaluar(status, subsanacionActiva).Elegible;

    private static OtClientProcedure Map(ProcedureInstance entity) => new()
    {
        Id = entity.Id,
        ClientTenantId = entity.TenantId,
        ProcedureTypeId = entity.ProcedureTypeId,
        ReferenceNumber = entity.ReferenceNumber,
        Status = entity.Status,
        Familia = entity.ProcedureType != null ? entity.ProcedureType.Family : "",
        PlateAssignedAt = entity.PlateAssignedAt,
        PlateUpdatedAt = entity.PlateUpdatedAt,
        TransitOfficeId = entity.TransitOfficeId,
        CreatedAt = entity.CreatedAt,
        SubmittedAt = entity.SubmittedAt,
        Prioritario = entity.Prioritario,
        SubsanacionActiva = AdmiteCargaDocumentos(entity.Status, entity.SubsanacionActiva),
        Placa = entity.Plate,
        Vin = entity.Vin,
        VendedorNombre = entity.VendedorNombre,
        CompradorNombre = entity.CompradorNombre,
    };

    private async Task<IReadOnlyList<OtClientProcedure>> EnrichDisplayNamesAsync(
        List<OtClientProcedure> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return items;
        }

        var typeIds = items.Select(i => i.ProcedureTypeId).Distinct().ToList();
        var tenantIds = items.Select(i => i.ClientTenantId).Distinct().ToList();

        var typeNames = await _context.ProcedureTypes
            .AsNoTracking()
            .Where(pt => typeIds.Contains(pt.Id))
            .ToDictionaryAsync(pt => pt.Id, pt => pt.Name, cancellationToken)
            .ConfigureAwait(false);

        var tenantNames = await _context.Tenants
            .AsNoTracking()
            .Where(t => tenantIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.LegalName, cancellationToken)
            .ConfigureAwait(false);

        // `with` en vez de un clon a mano: la copia campo a campo descartaba en silencio cualquier
        // propiedad nueva del detalle (así se perdieron las especificaciones del vehículo al añadirlas),
        // y el único cambio real aquí son los dos nombres visibles.
        return items
            .Select(item => item with
            {
                ClientTenantName = tenantNames.GetValueOrDefault(item.ClientTenantId, "\u2014"),
                ProcedureTypeName = typeNames.GetValueOrDefault(item.ProcedureTypeId, "\u2014"),
            })
            .ToList();
    }

    /// <summary>
    /// Bug #13164 — proyecta la fila vigente de prenda al detalle del OT. Con <c>omitir</c>
    /// (<see cref="PrendaDecision.ConservaDatosDeAcreedor"/> = <c>false</c>) el acreedor y la entidad de
    /// levantamiento no se exponen aunque la fila histórica los tenga (Habeas Data, Ley 1581).
    /// </summary>
    internal static OtClientProcedurePrenda? ToOtClientProcedurePrenda(ProcedureInstancePrenda? row)
    {
        if (row is null)
            return null;

        var conserva = PrendaDecision.ConservaDatosDeAcreedor(row.Decision);
        return new OtClientProcedurePrenda
        {
            Decision = row.Decision,
            Estado = row.Estado,
            AcreedorNombre = conserva ? row.AcreedorNombre : null,
            AcreedorDocumento = conserva ? row.AcreedorDocumento : null,
            LevantamientoEntidad = conserva ? row.LevantamientoEntidad : null,
        };
    }
}

/// <summary>Logging source-generated (CA1848) del repositorio OT. Sin PII.</summary>
internal static partial class OtClientProcedureRepositoryLog
{
    [LoggerMessage(Level = LogLevel.Information,
        Message = "HU #12796 — la regeneración anticipada del consolidado {Documento} del trámite {InstanceId} (tenant {TenantId}) se descartó; lo cubre la regeneración perezosa.")]
    public static partial void RegeneracionAnticipadaDescartada(
        ILogger logger, Guid instanceId, Guid tenantId, TipoConsolidado documento);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Re-review #12760 (N2) — commit de resultado desconocido en la transacción {TransactionId} (tenant {TenantId}): se omitieron {Omitidas} borrado(s) de binarios del consolidado; el que sobre queda como huérfano recuperable.")]
    public static partial void CommitAmbiguo(ILogger logger, Guid transactionId, Guid tenantId, int omitidas);
}

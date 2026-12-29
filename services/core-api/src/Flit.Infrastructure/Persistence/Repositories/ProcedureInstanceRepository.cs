using System.Text.Json;
using System.Linq.Expressions;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ExternalSync;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.ReadModels;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.RuntConfirmation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Flit.Tramites.Domain.Enums;
using Flit.Queries.Domain;
using Flit.Queries.Domain.Documentos;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;

namespace Flit.Infrastructure.Persistence.Repositories;

internal sealed partial class ProcedureInstanceRepository(
    FlitDbContext db,
    ILogger<ProcedureInstanceRepository>? logger = null,
    // HU #15252 — sin él no se nombra ninguna versión anterior en la bitácora.
    IAccesoVersionesAnteriores? acceso = null) : IProcedureInstanceRepository
{
    // Bug #13194 — opcional (132 construcciones en tests sin logger); en DI lo resuelve el contenedor.
    private readonly ILogger _logger = logger ?? NullLogger<ProcedureInstanceRepository>.Instance;
    private const string ReferenceUniqueConstraint = "uq_procedure_instances_tenant_reference";
    public Task<ProcedureInstance?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    // HU #10538 (R3) — invariante "un VIN → una matrícula": busca otras matrículas iniciales del tenant
    // con el mismo VIN para ofrecer la ruta de traspaso. El VIN se guarda en field_values (no columna),
    // así que se compara la variante almacenada trim+upper contra el VIN ya normalizado por el caller
    // (VinNormalizer). La secretaría (nombre del OT) y la fecha del registro previo se resuelven con
    // subconsultas de proyección — mismo patrón que GetStatusHistoryPageAsync con identity.users.
    public async Task<IReadOnlyList<VinTramiteExistente>> FindTramitesByVinAsync(
        Guid tenantId, string vinNormalizado, Guid excludeInstanceId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(vinNormalizado))
            return [];

        var rows = await db.ProcedureInstances
            .AsNoTracking()
            .Where(i => i.TenantId == tenantId
                && i.DeletedAt == null
                && i.Id != excludeInstanceId
                && (i.ProcedureType != null ? i.ProcedureType.Family : "") == ProcedureFamilyCodes.Matriculas
                && i.FieldValues.Any(f => f.FieldKey == "vin"
                    && f.ValueText != null
                    && f.ValueText.Trim().ToUpper() == vinNormalizado))
            .Select(i => new
            {
                i.Id,
                i.Status,
                i.SubsanacionActiva,
                i.CompletedAt,
                i.SubmittedAt,
                i.CreatedAt,
                Placa = i.FieldValues
                    .Where(f => f.FieldKey == "plate")
                    .Select(f => f.ValueText)
                    .FirstOrDefault(),
                Secretaria = i.TransitOfficeId == null
                    ? null
                    : db.TransitOffices
                        .Where(o => o.Id == i.TransitOfficeId)
                        .Select(o => o.Name)
                        .FirstOrDefault(),
            })
            .ToListAsync(ct);

        // Orden por recencia (fecha del registro previo) desc en memoria: el primer bloqueante define el
        // mensaje en VinPolicyEvaluator. El conjunto es pequeño (matrículas del mismo VIN en un tenant).
        return rows
            .OrderByDescending(r => r.CompletedAt ?? r.SubmittedAt ?? r.CreatedAt)
            .Select(r => new VinTramiteExistente(
                r.Id,
                r.Status,
                Paso: 0,
                Placa: r.Placa,
                Vin: vinNormalizado,
                Secretaria: r.Secretaria,
                FechaRegistro: r.CompletedAt ?? r.SubmittedAt ?? r.CreatedAt,
                SubsanacionActiva: r.SubsanacionActiva))
            .ToList();
    }

    // HU #10876 (CF-01) — bloqueo de duplicidad EN PROCESO para la familia Traspaso: busca otros
    // trámites de traspaso del tenant con la misma placa. Simétrico a FindTramitesByVinAsync (misma
    // convención de comparación trim+upper contra field_values, mismo patrón de subconsulta), pero
    // sobre ModalidadEntrada == Traspaso y FieldKey == "plate". El VIN (si existe) se proyecta solo
    // como dato informativo del registro previo, no participa en la comparación.
    public async Task<IReadOnlyList<PlacaTramiteExistente>> FindTramitesByPlacaAsync(
        Guid tenantId, string placaNormalizada, Guid excludeInstanceId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(placaNormalizada))
            return [];

        var rows = await db.ProcedureInstances
            .AsNoTracking()
            .Where(i => i.TenantId == tenantId
                && i.DeletedAt == null
                && i.Id != excludeInstanceId
                && (i.ProcedureType != null ? i.ProcedureType.Family : "") == ProcedureFamilyCodes.Traspaso
                && i.FieldValues.Any(f => f.FieldKey == "plate"
                    && f.ValueText != null
                    && f.ValueText.Trim().ToUpper() == placaNormalizada))
            .Select(i => new
            {
                i.Id,
                i.Status,
                i.SubsanacionActiva,
                i.CompletedAt,
                i.SubmittedAt,
                i.CreatedAt,
                Vin = i.FieldValues
                    .Where(f => f.FieldKey == "vin")
                    .Select(f => f.ValueText)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        // Mismo orden por recencia desc que FindTramitesByVinAsync (determinismo, aunque
        // DuplicateActiveProcedurePolicy solo necesita el PRIMER "en proceso", no el más reciente).
        return rows
            .OrderByDescending(r => r.CompletedAt ?? r.SubmittedAt ?? r.CreatedAt)
            .Select(r => new PlacaTramiteExistente(
                r.Id,
                r.Status,
                Placa: placaNormalizada,
                Vin: r.Vin,
                FechaRegistro: r.CompletedAt ?? r.SubmittedAt ?? r.CreatedAt,
                SubsanacionActiva: r.SubsanacionActiva))
            .ToList();
    }

    // AsSplitQuery: en un solo JOIN las colecciones se multiplican entre sí; en PDN daba ~2.800 filas y
    // temporales en disco por cada trámite (321 ms de media, picos de 46 s).
    public Task<ProcedureInstance?> GetByIdWithDetailsAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .AsSplitQuery()
            .Include(x => x.ProcedureType)
            .Include(x => x.FieldValues)
            .Include(x => x.StatusHistory)
            .Include(x => x.Actors)
            // Bug #12376, defectos 3/4 — el detalle exponía StatusHistory/Actors pero nunca la bitácora
            // append-only (reenvío/reasignación admin escribían el evento, pero ningún endpoint lo leía).
            .Include(x => x.Events)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    // HU #12358 — detalle consolidado de la red: mismo grafo que la sobrecarga Guid, alcance por
    // TenantScope (vacío ⇒ WHERE 1=0). AsNoTracking: solo lectura por contrato (AC1 «en solo lectura»).
    public Task<ProcedureInstance?> GetByIdWithDetailsAsync(Guid id, TenantScope scope, CancellationToken ct) =>
        db.ProcedureInstances
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.ProcedureType)
            .Include(x => x.FieldValues)
            .Include(x => x.StatusHistory)
            .Include(x => x.Actors)
            .Include(x => x.Events)
            .WhereTenantInScope(scope, x => x.TenantId)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);

    // Épica #14775 (HU #15079) — acceso de la cabeza al muro de un trámite de la red: mismo alcance que el detalle de red.
    public Task<ProcedureInstance?> GetByIdInScopeAsync(Guid id, TenantScope scope, CancellationToken ct) =>
        db.ProcedureInstances
            .AsNoTracking()
            .Include(x => x.ProcedureType)
            .WhereTenantInScope(scope, x => x.TenantId)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct);

    public Task<ProcedureInstance?> GetByIdWithActorsAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .Include(x => x.Actors)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public async Task<IReadOnlyList<IdentityValidationAuditEvent>> ListIdentityAuditByValidationAsync(
        Guid validationId, CancellationToken ct) =>
        await db.IdentityValidationAudits
            .AsNoTracking()
            .Where(x => x.ValidationId == validationId)
            .OrderBy(x => x.OccurredAt)
            .ToListAsync(ct);

    // HU #12791 — una sola lectura de los adjuntos de consolidado (solo tipo/source/fecha, sin grafo).
    public async Task<IReadOnlyDictionary<string, string>> GetConsolidadoSourcesAsync(
        Guid procedureInstanceId, Guid tenantId, CancellationToken ct)
    {
        var rows = await db.ProcedureInstanceAttachments
            .AsNoTracking()
            .Where(a => a.ProcedureInstanceId == procedureInstanceId
                && a.TenantId == tenantId
                && (a.Tipo == ConsolidadoVigencia.TipoWizard || a.Tipo == ConsolidadoVigencia.TipoMaestro))
            .Select(a => new { a.Tipo, a.Source, a.UploadedAt })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.Tipo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(r => r.UploadedAt).First().Source,
                StringComparer.OrdinalIgnoreCase);
    }

    public Task<ProcedureInstance?> GetByIdWithAttachmentsAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .Include(x => x.Attachments)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public Task<ProcedureInstance?> GetByIdWithChecklistGraphAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .AsSplitQuery()
            .Include(x => x.Attachments)
            .Include(x => x.Actors)
            .Include(x => x.FieldValues)
            .Include(x => x.Participants)
            .Include(x => x.BiometricValidations)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public Task<ProcedureInstance?> GetByIdWithActorsAndAttachmentsAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .AsSplitQuery()
            .Include(x => x.Actors)
            .Include(x => x.Attachments)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public Task<ProcedureInstance?> GetByIdWithWizardGraphAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            // ADR-0050 — el wizard se conforma con los pasos/secciones del tipo cuando la instancia
            // no tiene snapshot congelado. Los dos listados también los cargan —el progreso de cada
            // fila sale del mismo motor—; el resto de consultas se queda con la navegación simple.
            .Include(x => x.ProcedureType)
                .ThenInclude(t => t!.Steps)
                    .ThenInclude(st => st.Sections)
            .AsSplitQuery()
            // ADR-0050 — la clasificación del expediente (familia, código y nombre del trámite) se
            // deriva del tipo, así que el listado no puede proyectarse sin él: `ToSummary` lee
            // `e.Family` y sin esta carga revienta con «navegación no cargada».
            .Include(x => x.ProcedureType)
            .Include(x => x.FieldValues)
            .Include(x => x.Actors)
            .Include(x => x.Attachments)
            // HU #10522 — Participants alimenta TieneTramitador (RF39) en el contexto del checklist:
            // el gate "gestor manda" debe verlo igual que el display (GetByIdWithChecklistGraphAsync).
            .Include(x => x.Participants)
            .Include(x => x.Commercial)
            .Include(x => x.PreflightSnapshots)
            .Include(x => x.BiometricValidations)
            .Include(x => x.Signatures)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public Task<ProcedureInstance?> GetByIdWithSignaturesAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .Include(x => x.Signatures)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    // HU #12116 — cross-tenant a propósito (backfill de plataforma): la fila de auditoría vigente
    // se resuelve con el query filter propio de VehicleSignatureImprintConfiguration
    // (DeletedAt == null), y el WHERE compara contra Attachments (sin query filter propio: los
    // adjuntos que ya no aplican se borran, no se marcan).
    public async Task<IReadOnlyList<(Guid InstanceId, Guid TenantId)>> ListImprontaManualBackfillCandidatesAsync(
        int limit, CancellationToken ct)
    {
        var signedAttachmentIds = db.VehicleSignatureImprints
            .Where(v => v.AttachmentId != null)
            .Select(v => v.AttachmentId!.Value);

        var rows = await db.ProcedureInstances
            .AsNoTracking()
            .Where(i => i.DeletedAt == null
                && (i.Status == TramiteEstado.Entregado || i.Status == TramiteEstado.Aprobado)
                && i.Attachments.Any(a =>
                    !a.IsHistorico && a.Tipo == "impronta"
                    && (a.Provider == null || a.Provider.ToLower() != Flit.Tramites.Domain.Documents.AttachmentProviders.Kyverum)
                    && !signedAttachmentIds.Contains(a.Id)))
            .OrderBy(i => i.CreatedAt)
            .Take(limit)
            .Select(i => new { i.Id, i.TenantId })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows.Select(r => (r.Id, r.TenantId)).ToList();
    }

    public Task<ProcedureInstance?> GetByIdWithFurGraphAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .AsSplitQuery()
            .Include(x => x.ProcedureType)
            .Include(x => x.FieldValues)
            .Include(x => x.Actors)
            .Include(x => x.Attachments)
            .Include(x => x.Commercial)
            .Include(x => x.BiometricValidations)
            .Include(x => x.Signatures)
            .Include(x => x.ProcedureType)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public async Task<IReadOnlyList<ProcedureInstance>> ListPendientesDeFirmaPorSujetoAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct)
    {
        // Bug #13194 (review PR #510, MENOR-5) — tipo y número se comparan SIN distinguir mayúsculas
        // (el consumidor filtra después en memoria con OrdinalIgnoreCase; aquí no se puede perder un trámite
        // por un «cc» frente a «CC»). Columnas: upper() sobre ambos lados.
        var tipoUpper = tipoDoc.Trim().ToUpperInvariant();
        var documentoUpper = documento.Trim().ToUpperInvariant();

        // Persona jurídica: el sujeto es el representante legal en actor.metadata (jsonb, camelCase como
        // lo serializa ActorMetadataReader). `@>` distingue mayúsculas: se prueba el documento tal cual, en
        // MAYÚSCULAS y en minúsculas. Parametrizado, sin concatenar SQL.
        static string Representante(string t, string d) => JsonSerializer.Serialize(new
        {
            representanteLegal = new { tipoDocumento = t, numeroDocumento = d },
        });
        var representanteTalCual = Representante(tipoDoc.Trim(), documento.Trim());
        var representanteMayus = Representante(tipoUpper, documentoUpper);
        var representanteMinus = Representante(tipoDoc.Trim().ToLowerInvariant(), documento.Trim().ToLowerInvariant());
        var radicadosPendientes = TramiteFirmaPendiente.EstadosRadicadosPendientes.ToList();

        return await db.ProcedureInstances
            // ADR-0050 — el consumidor lee `instance.Family` para decidir el reparto por partes.
            .Include(i => i.ProcedureType)
            .Include(i => i.Actors)
            // Review PR #510 (MAYOR-2 ii) — el consumidor omite lo ya firmado: FUR vigente posterior a la
            // aprobación (adjuntos) o compraventa firmada por la parte (firmas).
            .Include(i => i.Attachments)
            .Include(i => i.Signatures)
            .AsSplitQuery()
            .Where(i => i.TenantId == tenantId
                && i.DeletedAt == null
                && ((i.Status == TramiteEstado.Borrador && i.DraftFinalizedAt != null)
                    || (i.Status == TramiteEstado.Rechazado && i.SubsanacionActiva)
                    || radicadosPendientes.Contains(i.Status))
                && i.Actors.Any(a =>
                    (a.ActorType == BiometricRules.ParteComprador || a.ActorType == BiometricRules.ParteVendedor)
                    && ((a.DocumentType.ToUpper() == tipoUpper && a.DocumentNumber.ToUpper() == documentoUpper)
                        || EF.Functions.JsonContains(a.Metadata, representanteTalCual)
                        || EF.Functions.JsonContains(a.Metadata, representanteMayus)
                        || EF.Functions.JsonContains(a.Metadata, representanteMinus))))
            .OrderBy(i => i.DraftFinalizedAt)
            .ThenBy(i => i.Consecutivo)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlySet<Guid>> ListInstanceIdsConEventoDeValidacionAsync(
        Guid tenantId, string tipo, Guid validationId, CancellationToken ct)
    {
        var correlacion = JsonSerializer.Serialize(new { validation_id = validationId });
        var ids = await db.ProcedureInstanceEvents
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && e.Tipo == tipo
                && EF.Functions.JsonContains(e.Payload, correlacion))
            .Select(e => e.ProcedureInstanceId)
            .Distinct()
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    public Task<ProcedureInstance?> GetByIdWithCommercialAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .Include(x => x.Commercial)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public async Task<IReadOnlyList<ProcedureInstance>> ListWithSummaryGraphAsync(Guid? tenantId, int limit, CancellationToken ct)
    {
        // tenantId null = TODOS los tenants (SuperAdmin ve todo, #1). El enforcement de pertenencia
        // se hace antes (middleware): aquí null solo llega para un caller multi-tenant autorizado.
        var query = db.ProcedureInstances
            .AsSplitQuery()
            // ADR-0050 — la clasificación del expediente (familia, código y nombre del trámite) se
            // deriva del tipo, así que el listado no puede proyectarse sin él: `ToSummary` lee
            // `e.Family` y sin esta carga revienta con «navegación no cargada».
            //
            // Y sus PASOS, porque desde ADR-0050 el progreso de la fila (`pasoActual/totalPasos`) y
            // `canSubmit` los computa `GetWizardStateHandler.ComputeState`, que conforma el recorrido
            // desde el catálogo del tipo. Sin los pasos, `FromCatalog` devuelve null, el estado sale
            // vacío y TODA fila del listado —de cualquier familia— reportaba `0/0` y `canSubmit:false`
            // sin que nada fallara: el listado se veía bien, solo mentía sobre el avance.
            .Include(x => x.ProcedureType).ThenInclude(t => t!.Steps).ThenInclude(s => s.Sections)
            .Include(x => x.FieldValues)
            .Include(x => x.Actors)
            .Include(x => x.Attachments)
            .Include(x => x.Commercial)
            .Include(x => x.PreflightSnapshots)
            .Include(x => x.BiometricValidations)
            .Include(x => x.Signatures)
            .Include(x => x.StatusHistory)
            .Where(x => x.DeletedAt == null);

        if (tenantId is { } tid)
            query = query.Where(x => x.TenantId == tid);

        return await query
            // HU #10536 — los prioritarios se listan con primacía; dentro de cada grupo, por recencia.
            .OrderByDescending(x => x.Prioritario)
            .ThenByDescending(x => x.CreatedAt)
            .Take(limit)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlySet<Guid>> ListInstanceIdsConPrendaVigenteAsync(
        IReadOnlyCollection<Guid> instanceIds, CancellationToken ct)
    {
        if (instanceIds.Count == 0)
            return new HashSet<Guid>();

        var distinct = instanceIds.Distinct().ToList();

        // El WHERE es el mismo de CompanyQueryRepository (consulta de la empresa): solo la decisión
        // VIGENTE cuenta —las filas están versionadas— y `omitir`/`sin_prenda` no son tener prenda.
        // No lleva filtro por tenant: los ids salen de un listado que YA está acotado al tenant del
        // caller, así que volver a filtrar aquí no añade aislamiento y sí ocultaría un error de
        // llamada en vez de dejarlo salir.
        var ids = await db.ProcedureInstancePrendas
            .AsNoTracking()
            .Where(p => distinct.Contains(p.ProcedureInstanceId)
                && p.Estado == PrendaEstado.Vigente
                && p.Decision != PrendaDecision.SinPrenda
                && p.Decision != PrendaDecision.Omitir)
            .Select(p => p.ProcedureInstanceId)
            .Distinct()
            .ToListAsync(ct);

        return ids.ToHashSet();
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetRevocationBadgeStatusesAsync(
        IReadOnlyCollection<Guid> instanceIds, CancellationToken ct = default)
    {
        if (instanceIds.Count == 0)
            return new Dictionary<Guid, string>();

        var distinct = instanceIds.Distinct().ToList();

        // Bug: filtrar por estado ANTES de buscar el intento más reciente hacía que un trámite con
        // intento 1 rechazado + intento 2 aprobado (revocado) siguiera mostrando "Revocatoria
        // rechazada" en el listado — el intento 2 (aprobada) quedaba fuera del WHERE y el 1 (rechazada,
        // ya obsoleto) ganaba por ser el único candidato. Ahora se trae el estado del intento de MAYOR
        // AttemptNumber SIN filtrar por estado (así 'aprobada' compite en igualdad para saber cuál es
        // el más reciente); el caller (frontend) decide no pintar nada cuando ese último es 'aprobada'
        // (ese desenlace ya se ve solo, el trámite pasa a 'revocado').
        var rows = await db.ProcedureRevocationRequests
            .AsNoTracking()
            .Where(r => distinct.Contains(r.ProcedureInstanceId))
            .Select(r => new { r.ProcedureInstanceId, r.AttemptNumber, r.Status })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.ProcedureInstanceId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.AttemptNumber).First().Status);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetTenantNamesAsync(
        IReadOnlyCollection<Guid> tenantIds, CancellationToken ct)
    {
        if (tenantIds.Count == 0)
            return new Dictionary<Guid, string>();

        var distinct = tenantIds.Distinct().ToList();
        var rows = await db.Tenants
            .Where(t => distinct.Contains(t.Id))
            .Select(t => new { t.Id, t.LegalName })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.Id, r => r.LegalName);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetTransitOfficeNamesAsync(
        IReadOnlyCollection<Guid> transitOfficeIds, CancellationToken ct)
    {
        if (transitOfficeIds.Count == 0)
            return new Dictionary<Guid, string>();

        var distinct = transitOfficeIds.Distinct().ToList();
        var rows = await db.TransitOffices
            .AsNoTracking()
            .Where(o => distinct.Contains(o.Id))
            .Select(o => new { o.Id, o.Name })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.Id, r => r.Name);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetUserDisplayNamesAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();

        var distinct = userIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (distinct.Count == 0)
            return new Dictionary<Guid, string>();

        var rows = await db.Users
            .Where(u => distinct.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName })
            .ToListAsync(ct);

        // Un usuario sin nombre visible no aporta a la columna: se omite y la fila cae al fallback.
        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.DisplayName))
            .ToDictionary(r => r.Id, r => r.DisplayName);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetUserEmailsAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();

        var distinct = userIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (distinct.Count == 0)
            return new Dictionary<Guid, string>();

        var rows = await db.Users
            .Where(u => distinct.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(ct);

        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Email))
            .ToDictionary(r => r.Id, r => r.Email);
    }

    public Task<IReadOnlyDictionary<Guid, string>> GetUserCompaniasAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
        ResolveCompaniasDeUsuariosAsync(userIds.Where(id => id != Guid.Empty).Distinct().ToList(), ct);

    public async Task<IReadOnlyDictionary<string, bool>> ListFirmaBaulVigenciaKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, DateOnly hoy, CancellationToken ct)
    {
        if (tenantIds.Count == 0)
            return new Dictionary<string, bool>();

        var distinct = tenantIds.Distinct().ToList();

        // Bug #13194 (P4, D1) — el interruptor «Baúl de firmas activo» de la compañía MANDA: solo
        // cuentan las firmas de tenants con signature_vault_enabled activo, igual que en el paso de
        // identidad y el gate (SignatureVaultPolicy.ResolveAsync). Sin fila de configuración = apagado.
        // Es un filtro (subconsulta) en la MISMA consulta: sin N+1 ni lectura extra por tenant.
        var tenantsConBaul = db.TenantOperationalPolicies
            .Where(p => p.SignatureVaultEnabled)
            .Select(p => p.TenantId);

        var rows = await db.SignatureVault
            .AsNoTracking()
            .Where(v => distinct.Contains(v.TenantId) && tenantsConBaul.Contains(v.TenantId))
            .Select(v => new { v.TenantId, v.DocumentType, v.DocumentNumber, v.Estado, v.VigenciaDesde, v.VigenciaHasta })
            .ToListAsync(ct);

        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            // Vigente = activa y hoy dentro de [desde, hasta] (ADR-0025): una revocada o fuera de rango
            // existe pero ya no sirve, y esa diferencia es justo la que la columna necesita mostrar.
            var vigente = string.Equals(r.Estado, SignatureVaultEstadoActiva, StringComparison.OrdinalIgnoreCase)
                && r.VigenciaDesde <= hoy
                && r.VigenciaHasta >= hoy;

            var key = BiometricRules.IdentidadKey(r.TenantId, r.DocumentType, r.DocumentNumber);
            // Con varias firmas de la misma persona, una vigente manda sobre las caducadas.
            result[key] = result.TryGetValue(key, out var previa) ? previa || vigente : vigente;
        }

        return result;
    }

    public async Task<IReadOnlyList<ProcedureInstanceFirmaBaulCopia>> ListFirmaBaulCopiasAsync(
        Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        await db.ProcedureInstanceFirmaBaulCopias
            .Where(c => c.ProcedureInstanceId == procedureInstanceId && c.TenantId == tenantId && c.DeletedAt == null)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ProcedureInstanceFirmaBaulCopia>>> ListFirmaBaulCopiasPorInstanciasAsync(
        IReadOnlyCollection<Guid> procedureInstanceIds, CancellationToken ct)
    {
        if (procedureInstanceIds.Count == 0)
            return new Dictionary<Guid, IReadOnlyList<ProcedureInstanceFirmaBaulCopia>>();

        var ids = procedureInstanceIds.Distinct().ToList();
        var rows = await db.ProcedureInstanceFirmaBaulCopias
            .AsNoTracking()
            .Where(c => ids.Contains(c.ProcedureInstanceId) && c.DeletedAt == null)
            .ToListAsync(ct);

        return rows
            .GroupBy(c => c.ProcedureInstanceId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ProcedureInstanceFirmaBaulCopia>)g.ToList());
    }

    public async Task AddFirmaBaulCopiasAsync(
        IReadOnlyCollection<ProcedureInstanceFirmaBaulCopia> copias, CancellationToken ct) =>
        await db.ProcedureInstanceFirmaBaulCopias.AddRangeAsync(copias, ct);

    /// <summary>Estado "activa" del baúl (ADR-0025): las revocadas no cuentan como vigentes.</summary>
    private const string SignatureVaultEstadoActiva = "activa";

    public Task<ProcedureInstance?> GetByIdWithBiometricsAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .Include(x => x.BiometricValidations)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public async Task<IReadOnlyList<ProcedureInstance>> ListByIdsConActoresYValidacionesAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.ProcedureInstances
            .AsNoTracking()
            .Include(x => x.ProcedureType)
            .Include(x => x.BiometricValidations)
            .Include(x => x.Actors)
            .Where(x => ids.Contains(x.Id) && x.DeletedAt == null)
            .AsSplitQuery()
            .ToListAsync(ct);

    public Task<ProcedureInstance?> GetByIdWithBiometricsAndActorsAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .Include(x => x.Attachments) // Bug #15224 — al cambiar un actor se retira su certificado
            .Include(x => x.BiometricValidations)
            .Include(x => x.Actors)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public async Task<ProcedureInstanceBiometricValidation?> FindVigenteApprovedByDocumentAsync(
        Guid tenantId, string tipoDoc, string documento, DateTimeOffset now, CancellationToken ct)
    {
        // Filtro grueso en SQL por timestamp (validado_at >= corte), con un día de margen para no
        // descartar candidatos cerca del límite; el corte fino por DÍA calendario se aplica en memoria
        // con BiometricRules.EsAprobadaVigente (semántica "día de aprobación = día 1; vence el día 31").
        // Documento, ventana de vigencia y prevalidaciones standalone (HU #10867) son la MISMA cláusula
        // que RepresentativeIdentityLookup, compuesta desde BiometricDocumentMatchQuery (Bug #11583).
        var candidates = await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId
                && v.Status == BiometricEstados.Aprobado
                // Migración V1→V2: una identidad traída de V1 vale SOLO para su trámite (ver
                // BiometricProviders.MigracionV1). Sin esta exclusión apalancaría trámites nativos de V2.
                && v.Provider != BiometricProviders.MigracionV1)
            .WhereDocumentoVigenteCandidato(tipoDoc, documento)
            .WhereVentanaVigencia(now)
            .WhereInstanciaVigente()
            .OrderByDescending(v => v.ValidatedAt)
            .Take(10)
            .ToListAsync(ct);

        return candidates.FirstOrDefault(v => BiometricRules.EsAprobadaVigente(v, now));
    }

    public async Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListInFlightByDocumentAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct = default)
    {
        // HU #11265 — candidatos en vuelo para la precedencia de envío. Misma semántica de documento que
        // FindVigenteApprovedByDocumentAsync (Bug #11583: normalizado vía BiometricDocumentMatchQuery) para
        // no volver a divergir con el gate (AC5).
        return await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId
                && (v.Status == BiometricEstados.PendienteEnvio
                    || v.Status == BiometricEstados.Enviado
                    || v.Status == BiometricEstados.EnProceso))
            .WhereDocumentoVigenteCandidato(tipoDoc, documento)
            .WhereInstanciaVigente()
            // Bug #13885 — una validación en vuelo de un trámite anulado o revocado no representa a la persona: no
            // debe encauzar el reenvío hacia un trámite muerto. El inicio la cierra antes de crear la nueva
            // (ListInFlightBlockersByDocumentAsync), así que excluirla aquí no choca con el índice único.
            .Where(v => v.ProcedureInstanceId == null
                || (v.ProcedureInstance!.Status != TramiteEstado.Anulado && v.ProcedureInstance.Status != TramiteEstado.Revocado))
            .OrderByDescending(v => v.UpdatedAt ?? v.CreatedAt)
            .Take(20)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListInFlightBlockersByDocumentAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct = default)
    {
        // Bug #13885 — MISMO predicado que el índice único uq_biometric_validations_inflight_doc_norm (tenant,
        // upper(btrim(tipo)), upper(btrim(número)), en vuelo, sin mandatario): todas las filas que impedirían guardar una
        // validación nueva de este documento, sin filtrar por trámite ni quedarse con la más reciente. Rastreadas y con el
        // trámite cargado para que el caso de uso decida cuáles cerrar.
        // HU #14044 — el índice excluye además las filas del portal (portal_solicitud_ref IS NOT NULL, que tienen su
        // propio índice por solicitud/parte): este método también las ignora para no cerrar validaciones del portal.
        var tipo =(tipoDoc ?? string.Empty).Trim().ToUpperInvariant();
        var numero = (documento ?? string.Empty).Trim().ToUpperInvariant();
        return await db.ProcedureInstanceBiometricValidations
            .Include(v => v.ProcedureInstance)
            .Where(v => v.TenantId == tenantId
                && v.MandateSignerId == null
                && v.PortalSolicitudRef == null
                && (v.Status == BiometricEstados.PendienteEnvio
                    || v.Status == BiometricEstados.Enviado
                    || v.Status == BiometricEstados.EnProceso)
                && v.DocumentType.Trim().ToUpper() == tipo
                && v.DocumentNumber.Trim().ToUpper() == numero)
            .OrderBy(v => v.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlySet<string>> ListVigenteApprovedIdentityKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, DateTimeOffset now, CancellationToken ct = default)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (tenantIds.Count == 0)
            return keys;

        // Mismo filtro grueso que FindVigenteApproved… (corte por timestamp con un día de margen); el corte
        // fino por día calendario se aplica en memoria con EsAprobadaVigente. Una sola consulta para todos
        // los tenants del listado (WHERE tenant_id IN (...)) → sin N+1.
        var cutoff = now.AddDays(-(BiometricRules.VigenciaDias + 1));
        var candidates = await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => tenantIds.Contains(v.TenantId)
                && v.MandateSignerId == null
                && v.PortalSolicitudRef == null
                && v.Status == BiometricEstados.Aprobado
                && v.DocumentType != null
                && v.DocumentNumber != null
                // Migración V1→V2: una identidad traída de V1 vale SOLO para su trámite (ver
                // BiometricProviders.MigracionV1). Sin esta exclusión apalancaría trámites nativos de V2.
                && v.Provider != BiometricProviders.MigracionV1
                && ((v.ValidUntil != null && v.ValidUntil > now)
                    || (v.ValidUntil == null && v.ValidatedAt != null && v.ValidatedAt >= cutoff))
                // HU #10867 — incluir prevalidaciones standalone (sin trámite) y las ligadas a instancias no eliminadas.
                && (v.ProcedureInstanceId == null
                    || (v.ProcedureInstance != null && v.ProcedureInstance.DeletedAt == null)))
            .ToListAsync(ct);

        foreach (var v in candidates)
            if (BiometricRules.EsAprobadaVigente(v, now))
                keys.Add(BiometricRules.IdentidadKey(v.TenantId, v.DocumentType, v.DocumentNumber));

        return keys;
    }

    public async Task<ProcedureInstanceBiometricValidation?> FindProtegidaPorVencimientoManualAsync(
        Guid tenantId, string tipoDoc, string documento, DateTimeOffset now,
        DateTimeOffset? salidaDeBorradorAt, CancellationToken ct)
    {
        // HU #13824 — identidad vencida a mano que los trámites fuera de borrador siguen honrando hasta su fin previo,
        // siempre que el trámite haya salido de borrador antes del vencimiento (ConservaFirmaTrasVencimientoManual).
        // Vencida por TIEMPO: solo con salida conocida, aprobada antes de salir y aún vigente en ese instante
        // (ConservaFirmaTrasVencimientoNatural). La identidad migrada de V1 vale solo para su trámite: no se referencia.
        var porTiempo = salidaDeBorradorAt is not null;
        var salida = salidaDeBorradorAt ?? now;
        var corteAlSalir = salida.AddDays(-(BiometricRules.VigenciaDias + 1));
        var candidates = await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId
                && v.Status == BiometricEstados.Aprobado
                && ((v.ExpiredManuallyAt != null && (v.ValidUntilPrevious == null || v.ValidUntilPrevious > now))
                    || (porTiempo
                        && v.ExpiredManuallyAt == null
                        && v.Provider != BiometricProviders.MigracionV1
                        && (v.ValidatedAt == null || v.ValidatedAt <= salida)
                        && ((v.ValidUntil != null && v.ValidUntil > salida)
                            || (v.ValidUntil == null && v.ValidatedAt != null && v.ValidatedAt >= corteAlSalir)))))
            .WhereDocumentoVigenteCandidato(tipoDoc, documento)
            .WhereInstanciaVigente()
            .OrderByDescending(v => v.ValidatedAt)
            .Take(10)
            .ToListAsync(ct);

        // Estado "no borrador" cualquiera: la protección solo depende de que el trámite ya no sea borrador.
        return candidates.FirstOrDefault(v =>
            BiometricRules.EsAprobadaVigenteParaTramite(v, TramiteEstado.Entregado, now, salidaDeBorradorAt));
    }

    public async Task<DateTimeOffset?> GetSalidaDeBorradorAtAsync(Guid instanceId, Guid tenantId, CancellationToken ct)
    {
        var salida = await db.ProcedureInstanceStatusHistories
            .AsNoTracking()
            .Where(h => h.ProcedureInstanceId == instanceId
                && h.TenantId == tenantId
                && h.FromStatus == TramiteEstado.Borrador)
            .OrderBy(h => h.ChangedAt)
            .Select(h => (DateTimeOffset?)h.ChangedAt)
            .FirstOrDefaultAsync(ct);
        return salida;
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ListSalidasDeBorradorAsync(
        IReadOnlyCollection<Guid> tenantIds, IReadOnlyCollection<Guid> instanceIds, CancellationToken ct)
    {
        if (instanceIds.Count == 0 || tenantIds.Count == 0)
            return new Dictionary<Guid, DateTimeOffset>();

        var filas = await db.ProcedureInstanceStatusHistories
            .AsNoTracking()
            .Where(h => tenantIds.Contains(h.TenantId)
                && instanceIds.Contains(h.ProcedureInstanceId)
                && h.FromStatus == TramiteEstado.Borrador)
            .GroupBy(h => h.ProcedureInstanceId)
            .Select(g => new { Id = g.Key, Salida = g.Min(h => h.ChangedAt) })
            .ToListAsync(ct);
        return filas.ToDictionary(f => f.Id, f => f.Salida);
    }

    public async Task<DateTimeOffset?> GetAprobacionAtAsync(Guid instanceId, Guid tenantId, CancellationToken ct) =>
        await db.ProcedureInstanceStatusHistories
            .AsNoTracking()
            .Where(h => h.ProcedureInstanceId == instanceId
                && h.TenantId == tenantId
                && h.ToStatus == TramiteEstado.Aprobado
                && h.FromStatus != TramiteEstado.Aprobado)
            .OrderBy(h => h.ChangedAt)
            .Select(h => (DateTimeOffset?)h.ChangedAt)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ListAprobacionesAsync(
        IReadOnlyCollection<Guid> tenantIds, IReadOnlyCollection<Guid> instanceIds, CancellationToken ct)
    {
        if (instanceIds.Count == 0 || tenantIds.Count == 0)
            return new Dictionary<Guid, DateTimeOffset>();

        var filas = await db.ProcedureInstanceStatusHistories
            .AsNoTracking()
            .Where(h => tenantIds.Contains(h.TenantId)
                && instanceIds.Contains(h.ProcedureInstanceId)
                && h.ToStatus == TramiteEstado.Aprobado
                && h.FromStatus != TramiteEstado.Aprobado)
            .GroupBy(h => h.ProcedureInstanceId)
            .Select(g => new { Id = g.Key, Aprobado = g.Min(h => h.ChangedAt) })
            .ToListAsync(ct);
        return filas.ToDictionary(f => f.Id, f => f.Aprobado);
    }

    public async Task<ProcedureInstanceBiometricValidation?> FindFirmaDeAprobadoAsync(
        Guid tenantId, string tipoDoc, string documento, DateTimeOffset now, DateTimeOffset? salidaDeBorradorAt,
        DateTimeOffset aprobadoAt, CancellationToken ct)
    {
        var candidates = await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId
                && v.Status == BiometricEstados.Aprobado
                && v.Provider != BiometricProviders.MigracionV1
                && (v.ValidatedAt == null || v.ValidatedAt <= aprobadoAt))
            .WhereDocumentoVigenteCandidato(tipoDoc, documento)
            .WhereInstanciaVigente()
            .OrderByDescending(v => v.ValidatedAt)
            .Take(20)
            .ToListAsync(ct);

        return candidates.FirstOrDefault(v => BiometricRules.EsAprobadaVigenteParaTramite(
            v, TramiteEstado.Aprobado, now, salidaDeBorradorAt, aprobadoAt));
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<IdentidadVencidaManual>>> ListProtegidasPorVencimientoManualKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, DateTimeOffset now, CancellationToken ct)
    {
        var keys = new Dictionary<string, IReadOnlyList<IdentidadVencidaManual>>(StringComparer.Ordinal);
        if (tenantIds.Count == 0)
            return keys;

        // Usa el índice parcial ix_biometric_validations_expired_manually (solo filas vencidas a mano).
        var candidates = await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => tenantIds.Contains(v.TenantId)
                && v.MandateSignerId == null
                && v.PortalSolicitudRef == null
                && v.Status == BiometricEstados.Aprobado
                && v.ExpiredManuallyAt != null
                && (v.ValidUntilPrevious == null || v.ValidUntilPrevious > now)
                && v.DocumentType != null
                && v.DocumentNumber != null
                && (v.ProcedureInstanceId == null
                    || (v.ProcedureInstance != null && v.ProcedureInstance.DeletedAt == null)))
            .ToListAsync(ct);

        // Por llave se devuelven TODAS las identidades vencidas a mano (aprobación + vencimiento): el listado compara contra
        // la salida de borrador de cada trámite y basta con que CUALQUIERA cumpla (misma regla que el gate).
        foreach (var v in candidates)
        {
            if (!BiometricRules.EsAprobadaVigenteParaTramite(v, TramiteEstado.Entregado, now) || v.ExpiredManuallyAt is not { } vencidaA)
                continue;
            var key = BiometricRules.IdentidadKey(v.TenantId, v.DocumentType, v.DocumentNumber);
            if (!keys.TryGetValue(key, out var lista))
                keys[key] = lista = new List<IdentidadVencidaManual>();
            ((List<IdentidadVencidaManual>)lista).Add(new IdentidadVencidaManual(v.ValidatedAt, vencidaA));
        }

        return keys;
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<IdentidadVencidaManual>>> ListVencidasPorTiempoKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, IReadOnlyCollection<string> numerosDocumento, DateTimeOffset now,
        CancellationToken ct)
    {
        var keys = new Dictionary<string, IReadOnlyList<IdentidadVencidaManual>>(StringComparer.Ordinal);
        if (tenantIds.Count == 0 || numerosDocumento.Count == 0)
            return keys;

        // Acotada a los documentos pedidos: sin ese filtro traería todo el histórico de aprobadas vencidas del tenant.
        var numeros = numerosDocumento.Select(n => n.Trim().ToUpperInvariant()).Distinct().ToList();
        var candidates = await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => tenantIds.Contains(v.TenantId)
                && v.MandateSignerId == null
                && v.PortalSolicitudRef == null
                && v.Status == BiometricEstados.Aprobado
                // Migrada de V1: vale solo para su trámite (la fila propia la resuelve el llamador).
                && v.Provider != BiometricProviders.MigracionV1
                && v.DocumentType != null
                && v.DocumentNumber != null
                && numeros.Contains(v.DocumentNumber.Trim().ToUpper())
                && ((v.ExpiredManuallyAt == null
                        && ((v.ValidUntil != null && v.ValidUntil <= now) || (v.ValidUntil == null && v.ValidatedAt != null)))
                    // Vencidas a mano cuyo fin previo ya pasó: solo las siguen honrando los trámites aprobados.
                    || (v.ExpiredManuallyAt != null && v.ValidUntilPrevious != null && v.ValidUntilPrevious <= now))
                && (v.ProcedureInstanceId == null
                    || (v.ProcedureInstance != null && v.ProcedureInstance.DeletedAt == null)))
            .ToListAsync(ct);

        foreach (var v in candidates)
        {
            if (BiometricRules.EsAprobadaVigente(v, now)
                || (v.ExpiredManuallyAt ?? BiometricRules.FinVigenciaEfectiva(v)) is not { } fin)
                continue;
            var key = BiometricRules.IdentidadKey(v.TenantId, v.DocumentType, v.DocumentNumber);
            if (!keys.TryGetValue(key, out var lista))
                keys[key] = lista = new List<IdentidadVencidaManual>();
            ((List<IdentidadVencidaManual>)lista).Add(v.ExpiredManuallyAt is null
                ? new IdentidadVencidaManual(v.ValidatedAt, fin, PorTiempo: true)
                : new IdentidadVencidaManual(v.ValidatedAt, fin, SoloAprobados: true));
        }

        return keys;
    }

    public async Task<IReadOnlyList<ProcedureInstance>> ListBorradoresConActorDocumentoAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct)
    {
        var (_, numero) = DocumentCanonicalNormalization.Normalize(tipoDoc, documento);

        // Prefiltro grueso en SQL: el actor tiene ese número de documento, o es una persona jurídica (su sujeto de
        // identidad —el representante legal— vive en actor.metadata, jsonb). El emparejamiento exacto con el
        // sujeto lo hace la capa de aplicación (IdentitySubjectResolver).
        return await db.ProcedureInstances
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.Actors)
            .Include(x => x.ProcedureType)
            .Include(x => x.BiometricValidations)
            .Where(x => x.TenantId == tenantId
                && x.DeletedAt == null
                && x.Status == TramiteEstado.Borrador
                && x.Actors.Any(a => a.DocumentNumber.Trim().ToUpper() == numero
                    || (a.PersonType != null && a.PersonType.ToLower() == ActorPersonTypes.Juridical)
                    || a.DocumentType.Trim().ToUpper() == "NIT"))
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .Take(200)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<LinkedProcedureSummary>>> ListLinkedProceduresByIdentityDocumentsAsync(
        Guid tenantId,
        IReadOnlyCollection<(string DocumentType, string DocumentNumber)> documents,
        CancellationToken ct = default)
    {
        if (documents.Count == 0)
            return new Dictionary<string, IReadOnlyList<LinkedProcedureSummary>>();

        var requestedKeys = documents
            .Select(d => BiometricRules.IdentidadKey(tenantId, d.DocumentType, d.DocumentNumber))
            .ToHashSet(StringComparer.Ordinal);

        var documentNumbers = documents
            .Select(d => d.DocumentNumber.Trim())
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => n.ToUpperInvariant())
            .ToList();

        if (documentNumbers.Count == 0)
            return new Dictionary<string, IReadOnlyList<LinkedProcedureSummary>>();

        // 1) Trámites con validación biométrica de esa identidad (histórico Feature #11066).
        var fromBio = await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId
                && v.MandateSignerId == null
                && v.ProcedureInstanceId != null
                && v.ProcedureInstance != null
                && v.ProcedureInstance.DeletedAt == null
                && documentNumbers.Contains(v.DocumentNumber.ToUpper()))
            .Select(v => new
            {
                v.DocumentType,
                v.DocumentNumber,
                InstanceId = v.ProcedureInstanceId!.Value,
                v.ProcedureInstance!.ReferenceNumber,
                v.ProcedureInstance.Consecutivo,
                v.ProcedureInstance.Status,
                // La familia se lee del TIPO dentro de la propia proyección, no vía instance.FamilyCode:
                // esa propiedad es calculada y exige la navegación cargada, así que EF no la traduce, la
                // evalúa en cliente sobre una instancia sin tipo y lanza InvalidOperationException (la
                // pantalla de Validaciones devolvía 500 al abrir el detalle). Así sale como JOIN en SQL.
                // La columna cruda equivale al código canónico: ck_procedure_types_family cierra el
                // dominio a MATRICULAS/TRASPASO/OTROS.
                Modalidad = v.ProcedureInstance!.ProcedureType!.Family,
            })
            .ToListAsync(ct);

        // 2) HU #11069 — también trámites donde la persona es actor (mismo tipo+documento).
        // Una identidad aprobada (p. ej. prevalidación) se reutiliza en varios trámites sin crear
        // otra fila biométrica por instancia; sin este join solo aparecería 1 trámite.
        var fromActors = await db.ProcedureInstanceActors
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId
                && documentNumbers.Contains(a.DocumentNumber.ToUpper())
                && a.ProcedureInstance != null
                && a.ProcedureInstance.DeletedAt == null)
            .Select(a => new
            {
                a.DocumentType,
                a.DocumentNumber,
                InstanceId = a.ProcedureInstanceId,
                a.ProcedureInstance!.ReferenceNumber,
                a.ProcedureInstance.Consecutivo,
                a.ProcedureInstance.Status,
                // Misma razón que arriba: por el tipo, para que lo traduzca EF y no el cliente.
                Modalidad = a.ProcedureInstance!.ProcedureType!.Family,
            })
            .ToListAsync(ct);

        return fromBio.Concat(fromActors)
            .Where(r => requestedKeys.Contains(BiometricRules.IdentidadKey(tenantId, r.DocumentType, r.DocumentNumber)))
            .GroupBy(r => BiometricRules.IdentidadKey(tenantId, r.DocumentType, r.DocumentNumber))
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<LinkedProcedureSummary>)g
                    .DistinctBy(r => r.InstanceId)
                    // HU #12371 — por el número: el texto FT1-…/FT2-… agruparía por familia.
                    .OrderBy(r => r.Consecutivo)
                    .Select(r => new LinkedProcedureSummary(r.InstanceId, r.ReferenceNumber, r.Status, r.Modalidad))
                    .ToList());
    }

    public Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListBiometricValidationsByTenantAsync(
        Guid tenantId,
        int skip,
        int take,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct) =>
        ListBiometricValidationsByTenantAsync(TenantScope.Single(tenantId), skip, take, filter, now, ct);

    public async Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListBiometricValidationsByTenantAsync(
        TenantScope scope,
        int skip,
        int take,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var query = BaseTenantBiometricQuery(scope);
        query = ApplyBiometricValidationFilters(query, filter, now);

        return await query
            .OrderByDescending(v => v.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);
    }

    public Task<IReadOnlyDictionary<string, int>> CountBiometricValidationsByEstadoAsync(
        Guid tenantId,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct) =>
        CountBiometricValidationsByEstadoAsync(TenantScope.Single(tenantId), filter, now, ct);

    public async Task<IReadOnlyDictionary<string, int>> CountBiometricValidationsByEstadoAsync(
        TenantScope scope,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var query = ApplyBiometricValidationFilters(BaseTenantBiometricQuery(scope), filter, now);

        var rows = await query
            .GroupBy(v => v.Status)
            .Select(g => new { Estado = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        return rows.ToDictionary(x => x.Estado, x => x.Count);
    }

    public Task<(IReadOnlyList<BiometricPersonGroupProjection> Rows, int TotalPersons)>
        ListBiometricValidationsGroupedByPersonAsync(
            Guid tenantId,
            int skip,
            int take,
            BiometricPersonGroupFilter? filter,
            DateTimeOffset now,
            CancellationToken ct) =>
        ListBiometricValidationsGroupedByPersonAsync(TenantScope.Single(tenantId), skip, take, filter, now, ct);

    public Task<(IReadOnlyList<BiometricPersonGroupProjection> Rows, int TotalPersons)>
        ListBiometricValidationsGroupedByPersonAsync(
            TenantScope scope,
            int skip,
            int take,
            BiometricPersonGroupFilter? filter,
            DateTimeOffset now,
            CancellationToken ct) =>
        // DISTINCT ON es PostgreSQL; InMemory (tests) usa el equivalente GroupBy en memoria.
        db.Database.IsNpgsql()
            ? ListGroupedByPersonNpgsqlAsync(scope, skip, take, filter, now, ct)
            : ListGroupedByPersonInMemoryAsync(scope, skip, take, filter, now, ct);

    public Task<IReadOnlyDictionary<string, int>> CountBiometricPersonsByEstadoAsync(
        Guid tenantId,
        BiometricPersonGroupFilter? filter,
        DateTimeOffset now,
        CancellationToken ct) =>
        CountBiometricPersonsByEstadoAsync(TenantScope.Single(tenantId), filter, now, ct);

    public async Task<IReadOnlyDictionary<string, int>> CountBiometricPersonsByEstadoAsync(
        TenantScope scope,
        BiometricPersonGroupFilter? filter,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
            return await CountGroupedByPersonNpgsqlAsync(scope, filter, now, ct);

        // InMemory: se reutiliza el mismo agrupador (sin paginar) para no duplicar los filtros.
        var (rows, _) = await ListGroupedByPersonInMemoryAsync(scope, 0, int.MaxValue, filter, now, ct);
        return rows
            .GroupBy(r => EstadoEfectivo(r.Status, r.ExpiresAt, now))
            .ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>
    /// Estado tal como lo ve el gestor: una validación no aprobada con el enlace vencido es "expirada"
    /// aunque en base siga como enviada o en proceso. Misma regla que el filtro por estado (AC3) y que
    /// el flag <c>Expired</c> del DTO; el conteo de KPIs debe hablar el mismo idioma que la fila.
    /// <para>
    /// HU #13286 (Épica #13202): una fila del flujo manual (<c>manual_activo</c> / <c>pendiente_revision_manual</c>) con
    /// <c>ExpiresAt &lt; now</c> también se reporta «expirada»: es CORRECTO, el enlace de captura de 24 h venció. Es solo
    /// presentación: ningún worker la mueve (el reconcile filtra <c>provider = 'kyverum'</c>) ni genera alertas. No cambia
    /// el modelo ni el estado persistido.
    /// </para>
    /// </summary>
    /// <summary>
    /// Estados pedidos en el filtro: uno o varios separados por coma («enviado,en_proceso»), en minúscula y sin
    /// repetir. <c>null</c> si no se pidió ninguno. La franja de Identidad filtra «En proceso» con dos estados.
    /// </summary>
    internal static string[]? EstadosDelFiltro(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        var estados = status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.ToLowerInvariant())
            .Distinct()
            .ToArray();
        return estados.Length == 0 ? null : estados;
    }

    private static string EstadoEfectivo(string status, DateTimeOffset expiresAt, DateTimeOffset now) =>
        status != BiometricEstados.Aprobado && expiresAt < now
            ? BiometricEstados.Expirado
            : status;

    public async Task<IReadOnlyList<ProcedureInstanceBiometricValidation>>
        ListBiometricValidationsForPersonAlertScanAsync(
            Guid tenantId,
            IReadOnlyCollection<(string DocumentTypeNorm, string DocumentNumberNorm)> documents,
            int alertWindowDays,
            DateTimeOffset now,
            CancellationToken ct)
    {
        if (documents.Count == 0)
            return [];

        var since = now.AddDays(-Math.Max(0, alertWindowDays));
        var typeSet = documents.Select(d => d.DocumentTypeNorm).ToHashSet(StringComparer.Ordinal);
        var numberSet = documents.Select(d => d.DocumentNumberNorm).ToHashSet(StringComparer.Ordinal);
        var pairSet = documents
            .Select(d => $"{d.DocumentTypeNorm}|{d.DocumentNumberNorm}")
            .ToHashSet(StringComparer.Ordinal);

        // Traemos candidatos por tipo/número normalizados y refinamos el par exacto en memoria
        // (el conjunto de la página es pequeño, ≤ pageSize).
        var candidates = await BaseTenantBiometricQuery(tenantId)
            .Where(v => typeSet.Contains(v.DocumentType.Trim().ToUpper())
                && numberSet.Contains(v.DocumentNumber.Trim().ToUpper()))
            .ToListAsync(ct);

        static bool IsTerminal(string status) =>
            status is BiometricEstados.Aprobado or BiometricEstados.Rechazado or BiometricEstados.Expirado;

        return candidates
            .Where(v =>
            {
                var key = $"{DocumentCanonicalNormalization.NormalizePart(v.DocumentType)}|{DocumentCanonicalNormalization.NormalizePart(v.DocumentNumber)}";
                if (!pairSet.Contains(key))
                    return false;
                if (!IsTerminal(v.Status))
                    return true;
                var activity = v.UpdatedAt ?? v.CreatedAt;
                return activity >= since;
            })
            .ToList();
    }

    public async Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListMandatarioValidationsAsync(
        IReadOnlyCollection<Guid> mandateSignerIds, CancellationToken ct = default)
    {
        if (mandateSignerIds.Count == 0)
            return [];

        var ids = mandateSignerIds.Distinct().ToList();
        return await db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Where(v => v.MandateSignerId != null
                && ids.Contains(v.MandateSignerId.Value)
                && v.PartyRole == BiometricRules.ParteMandatario)
            .OrderByDescending(v => v.CreatedAt)
            .ThenByDescending(v => v.Id)
            .ToListAsync(ct);
    }

    public async Task<int> SupersedeMandatarioInFlightAsync(
        Guid mandateSignerId, DateTimeOffset now, CancellationToken ct = default)
    {
        var enVuelo = await db.ProcedureInstanceBiometricValidations
            .Where(v => v.MandateSignerId == mandateSignerId
                && (v.Status == BiometricEstados.PendienteEnvio
                    || v.Status == BiometricEstados.Enviado
                    || v.Status == BiometricEstados.EnProceso))
            .ToListAsync(ct);
        foreach (var v in enVuelo)
        {
            v.Status = BiometricEstados.Expirado;
            v.UpdatedAt = now;
        }

        if (enVuelo.Count > 0)
            await db.SaveChangesAsync(ct);

        return enVuelo.Count;
    }

    public async Task<IReadOnlyList<ProcedureInstanceBiometricValidation>>
        ListLatestBiometricValidationsByPersonsAsync(
            Guid tenantId,
            IReadOnlyCollection<(string DocumentTypeNorm, string DocumentNumberNorm)> documents,
            CancellationToken ct)
    {
        if (documents.Count == 0)
            return [];

        var typeSet = documents.Select(d => d.DocumentTypeNorm).ToHashSet(StringComparer.Ordinal);
        var numberSet = documents.Select(d => d.DocumentNumberNorm).ToHashSet(StringComparer.Ordinal);
        var pairSet = documents
            .Select(d => $"{d.DocumentTypeNorm}|{d.DocumentNumberNorm}")
            .ToHashSet(StringComparer.Ordinal);

        // Una única consulta para TODAS las personas proyectadas (mismo patrón de candidatos por
        // tipo/número que ListBiometricValidationsForPersonAlertScanAsync); el par exacto y la fila
        // más reciente por persona se resuelven en memoria porque una tupla compuesta no se traduce
        // a un IN de PostgreSQL.
        var candidates = await BaseTenantBiometricQuery(tenantId)
            .Where(v => typeSet.Contains(v.DocumentType.Trim().ToUpper())
                && numberSet.Contains(v.DocumentNumber.Trim().ToUpper()))
            .ToListAsync(ct);

        return candidates
            .Where(v => pairSet.Contains(
                $"{DocumentCanonicalNormalization.NormalizePart(v.DocumentType)}"
                    + $"|{DocumentCanonicalNormalization.NormalizePart(v.DocumentNumber)}"))
            .GroupBy(v => (
                Tipo: DocumentCanonicalNormalization.NormalizePart(v.DocumentType),
                Numero: DocumentCanonicalNormalization.NormalizePart(v.DocumentNumber)))
            .Select(g => g
                .OrderByDescending(v => v.CreatedAt)
                .ThenByDescending(v => v.Id)
                .First())
            .ToList();
    }

    public async Task<(IReadOnlyList<ProcedureInstanceBiometricValidation> Rows, int Total, bool AnyNonTerminal)>
        ListBiometricValidationsByPersonAsync(
            Guid tenantId,
            string documentType,
            string documentNumber,
            int skip,
            int take,
            CancellationToken ct) =>
        await ListByPersonAsync(BaseTenantBiometricQuery(tenantId), documentType, documentNumber, skip, take, ct);

    public async Task<(IReadOnlyList<ProcedureInstanceBiometricValidation> Rows, int Total, bool AnyNonTerminal)>
        ListMandatarioValidationsByPersonAsync(
            Guid tenantId,
            string documentType,
            string documentNumber,
            int skip,
            int take,
            CancellationToken ct) =>
        await ListByPersonAsync(MandatarioTenantBiometricQuery(tenantId), documentType, documentNumber, skip, take, ct);

    private static async Task<(IReadOnlyList<ProcedureInstanceBiometricValidation> Rows, int Total, bool AnyNonTerminal)>
        ListByPersonAsync(
            IQueryable<ProcedureInstanceBiometricValidation> source,
            string documentType,
            string documentNumber,
            int skip,
            int take,
            CancellationToken ct)
    {
        var (tipo, numero) = DocumentCanonicalNormalization.Normalize(documentType, documentNumber);
        if (tipo.Length == 0 || numero.Length == 0)
            return ([], 0, false);

        var query = source
            .Where(v => v.DocumentType.Trim().ToUpper() == tipo
                && v.DocumentNumber.Trim().ToUpper() == numero);

        var total = await query.CountAsync(ct);
        var anyNonTerminal = await query.AnyAsync(
            v => v.Status != BiometricEstados.Aprobado
                && v.Status != BiometricEstados.Rechazado
                && v.Status != BiometricEstados.Expirado,
            ct);
        var rows = await query
            .OrderByDescending(v => v.CreatedAt)
            .ThenByDescending(v => v.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);
        return (rows, total, anyNonTerminal);
    }

    /// <summary>
    /// CTE compartida del listado agrupado por persona (HU #11270): normaliza el documento, cuenta el
    /// grupo, se queda con la validación más reciente de cada persona (DISTINCT ON) y aplica los filtros
    /// de estado/fecha/vigencia sobre ESA fila. El número de radicado ({15}) filtra en <c>base</c>, antes de
    /// agrupar: se muestra la validación ligada a ese trámite y el contador solo cuenta las que coinciden.
    /// La usan tanto la página de filas como el conteo por estado de los KPIs, para que ambos hablen
    /// exactamente del mismo conjunto (si divergieran, los contadores no cuadrarían con las filas que el
    /// gestor tiene delante).
    /// </summary>
    private const string GroupedByPersonCteSql = """
            WITH base AS (
                SELECT
                    v.id,
                    v.tenant_id,
                    v.document_type,
                    v.document_number,
                    upper(btrim(v.document_type)) AS document_type_norm,
                    upper(btrim(v.document_number)) AS document_number_norm,
                    v.name,
                    v.status,
                    v.created_at,
                    v.validated_at,
                    v.valid_until,
                    v.expires_at,
                    v.procedure_instance_id,
                    pi.reference_number,
                    -- ADR-0050: modalidad_entrada murió con el corte de 80-tramites-reset-fuente-unica.
                    -- La clasificación del expediente ahora la declara su TIPO. Este SQL crudo no lo
                    -- vio el barrido de consumidores porque el compilador no mira dentro de la cadena,
                    -- y la lista entera devolvía 500 (42703: no existe la columna pi.modalidad_entrada).
                    -- El alias se conserva: `modalidad` viaja hasta el DTO y el front ya lo pasa por
                    -- familiaLabel(), que rotula MATRICULAS/TRASPASO/OTROS.
                    pt.family AS modalidad,
                    v.party_role,
                    v.email,
                    v.provider,
                    v.score,
                    v.capture_url,
                    v.attempts,
                    v.max_attempts,
                    v.resend_count,
                    v.rondas_maximas_aplicables,
                    v.limite_rondas_activo,
                    -- La validación PROPIA del mandatario se lista, pero como persona aparte: nunca se mezcla con
                    -- las del trámite o la prevalidación del mismo documento (no se apalancan entre sí).
                    (v.mandate_signer_id IS NOT NULL) AS es_mandatario
                FROM tramites.procedure_instance_biometric_validations v
                LEFT JOIN tramites.procedure_instances pi
                    ON pi.id = v.procedure_instance_id
                -- LEFT y no JOIN: una validación standalone (HU de prevalidación) no cuelga de ningún
                -- expediente, y con JOIN desaparecería de su propia lista.
                LEFT JOIN tramites.procedure_types pt
                    ON pt.id = pi.procedure_type_id
                -- HU #12706 — {0} es el conjunto de compañías legibles (uuid[]): una sola para el gestor,
                -- NULL solo para el SuperAdmin sin acotar (TenantScope.All). Un arreglo vacío no
                -- devuelve filas: cerrado por defecto, nunca «sin filtro».
                WHERE ({0}::uuid[] IS NULL OR v.tenant_id = ANY({0}::uuid[]))
                  AND v.deleted_at IS NULL
                  AND (v.procedure_instance_id IS NULL OR pi.deleted_at IS NULL)
                  AND ({1}::text IS NULL OR upper(btrim(v.document_type)) = {1})
                  -- Documento por COINCIDENCIA PARCIAL, igual que el listado plano: el gestor teclea
                  -- los últimos dígitos de la cédula, no el número completo (con "=" el filtro parecía
                  -- roto salvo que se acertara el documento entero).
                  AND ({2}::text IS NULL
                       OR upper(btrim(v.document_number)) LIKE '%' || {2} || '%' ESCAPE '\')
                  AND ({3}::text IS NULL OR v.name ILIKE '%' || {3} || '%' ESCAPE '\')
                  AND ({4}::boolean IS NULL
                       OR ({4} = TRUE AND v.procedure_instance_id IS NULL)
                       OR ({4} = FALSE AND v.procedure_instance_id IS NOT NULL))
                  -- Radicado por COINCIDENCIA PARCIAL, igual que el listado plano (ILIKE + ESCAPE). Una
                  -- prevalidación standalone no tiene trámite (pi.reference_number NULL): no coincide.
                  AND ({15}::text IS NULL
                       OR pi.reference_number ILIKE '%' || {15} || '%' ESCAPE '\')
            ),
            counted AS (
                -- La persona es compañía + documento: la misma cédula en dos compañías son dos personas
                -- (HU #12706, AC3). Con una sola compañía el tenant_id no cambia la agrupación.
                SELECT tenant_id, document_type_norm, document_number_norm, es_mandatario,
                       COUNT(*)::int AS validation_count
                FROM base
                GROUP BY tenant_id, document_type_norm, document_number_norm, es_mandatario
            ),
            latest AS (
                SELECT DISTINCT ON (b.tenant_id, b.document_type_norm, b.document_number_norm, b.es_mandatario)
                    b.*,
                    c.validation_count
                FROM base b
                JOIN counted c
                  ON c.tenant_id = b.tenant_id
                 AND c.document_type_norm = b.document_type_norm
                 AND c.document_number_norm = b.document_number_norm
                 AND c.es_mandatario = b.es_mandatario
                -- Desempate por id: sin él, dos validaciones de la misma persona con idéntico
                -- created_at hacen que DISTINCT ON elija una u otra en cada ejecución, y la página de
                -- filas y el conteo de KPIs (dos sentencias distintas) pueden quedarse con estados
                -- diferentes para la misma persona.
                ORDER BY b.tenant_id, b.document_type_norm, b.document_number_norm, b.es_mandatario,
                         b.created_at DESC, b.id DESC
            ),
            filtered AS (
                SELECT *
                FROM latest
                -- Filtra por el estado EFECTIVO (el mismo que se pinta y se cuenta): una validación no
                -- aprobada con el enlace vencido es "expirada" aunque en base siga enviada o en proceso.
                -- Con el estado crudo, "Expirado" no encontraba filas que en pantalla decían Expirado.
                -- {5} es una lista: «En proceso» de la franja de Identidad pide enviado + en_proceso.
                WHERE ({5}::text[] IS NULL
                       OR (CASE
                             WHEN status <> 'aprobado' AND expires_at < {14} THEN 'expirado'
                             ELSE status
                           END) = ANY({5}::text[]))
                  AND ({6}::timestamptz IS NULL OR created_at >= {6})
                  AND ({7}::timestamptz IS NULL OR created_at <= {7})
                  AND (
                        {8}::text IS NULL
                     OR ({8} = 'vigente' AND status = 'aprobado' AND validated_at IS NOT NULL AND validated_at > {11})
                     OR ({8} = 'por_vencer' AND status = 'aprobado' AND validated_at IS NOT NULL
                         AND validated_at > {11} AND validated_at <= {12})
                     OR ({8} = 'vencida' AND status = 'aprobado' AND validated_at IS NOT NULL AND validated_at <= {11})
                  )
                  AND ({9}::timestamptz IS NULL OR (validated_at IS NOT NULL AND validated_at >= {9}))
                  AND ({10}::timestamptz IS NULL OR (validated_at IS NOT NULL AND validated_at <= {10}))
                  AND (
                        {13}::timestamptz IS NULL
                     OR (status = 'aprobado' AND validated_at IS NOT NULL
                         AND validated_at > {11} AND validated_at <= {13})
                  )
            )
        """;

    /// <summary>Página de personas ordenada por registro. Params propios: {16} skip, {17} take.</summary>
    private const string GroupedByPersonRowsSql = GroupedByPersonCteSql + "\n" + """
            -- Columnas en snake_case SIN alias PascalCase: UseSnakeCaseNamingConvention
            -- mapea CreatedAt→created_at. AS "CreatedAt" hacía que EF buscara created_at
            -- y no lo hallara → InvalidOperationException 500 en by-person.
            SELECT
                id AS latest_validation_id,
                tenant_id,
                document_type,
                document_number,
                document_type_norm,
                document_number_norm,
                name,
                status,
                created_at,
                validated_at,
                valid_until,
                expires_at,
                procedure_instance_id,
                reference_number,
                modalidad,
                party_role,
                email,
                provider,
                score,
                capture_url,
                attempts,
                max_attempts,
                resend_count,
                rondas_maximas_aplicables,
                limite_rondas_activo,
                es_mandatario,
                validation_count,
                COUNT(*) OVER() AS total_persons
            FROM filtered
            ORDER BY created_at DESC
            OFFSET {16} LIMIT {17}
        """;

    /// <summary>
    /// KPIs de la grilla agrupada: una fila por estado con su número de PERSONAS. Agrupa por el estado
    /// EFECTIVO, el mismo que se pinta en la fila: una validación no aprobada con el enlace vencido es
    /// "expirada" aunque en base siga como enviada o en proceso (misma regla que el filtro por estado
    /// y que el flag <c>Expired</c> del DTO). Si aquí se agrupara por el estado crudo, el contador diría
    /// "En proceso" de una fila que el gestor ve como "Expirado".
    /// </summary>
    private const string GroupedByPersonCountsSql = GroupedByPersonCteSql + "\n" + """
            SELECT
                CASE
                    WHEN status <> 'aprobado' AND expires_at < {14} THEN 'expirado'
                    ELSE status
                END AS status,
                COUNT(*)::int AS person_count
            FROM filtered
            GROUP BY 1
        """;

    /// <summary>
    /// Parámetros {0}..{15} compartidos por ambas colas de <see cref="GroupedByPersonCteSql"/>
    /// ({14} = <c>now</c>; {15} = radicado escapado para LIKE). La página añade {16} skip y {17} take.
    /// </summary>
    private static object[] BuildGroupedByPersonParams(
        TenantScope scope,
        BiometricPersonGroupFilter? filter,
        DateTimeOffset now)
    {
        var name = filter?.Name?.Trim();
        var docType = string.IsNullOrWhiteSpace(filter?.DocumentType)
            ? null
            : DocumentCanonicalNormalization.NormalizePart(filter!.DocumentType);
        // Va dentro de un LIKE '%…%': se escapan los comodines para tratarlos como literales.
        var docNumber = string.IsNullOrWhiteSpace(filter?.DocumentNumber)
            ? null
            : EscapeLike(DocumentCanonicalNormalization.NormalizePart(filter!.DocumentNumber));
        var status = EstadosDelFiltro(filter?.Status);
        var vigencia = string.IsNullOrWhiteSpace(filter?.VigenciaEstado)
            ? null
            : filter!.VigenciaEstado!.Trim().ToLowerInvariant();
        var createdFrom = filter?.CreatedFrom;
        var createdTo = filter?.CreatedTo;
        var expiraDesde = filter?.ExpiraDesde;
        var expiraHasta = filter?.ExpiraHasta;
        var venceEnDias = filter?.VenceEnDias;
        var standalone = filter?.Standalone;
        // Va dentro de un ILIKE '%…%': se escapan los comodines para tratarlos como literales.
        var referenceNumber = string.IsNullOrWhiteSpace(filter?.ReferenceNumber)
            ? null
            : EscapeLike(filter!.ReferenceNumber!.Trim().ToUpperInvariant());

        var corteVigente = now.AddDays(-BiometricRules.VigenciaDias);
        var cortePorVencer = now.AddDays(-(BiometricRules.VigenciaDias - BiometricRules.VigenciaPorVencerDias));
        var corteVenceEn = venceEnDias is int n
            ? now.AddDays(n - BiometricRules.VigenciaDias)
            : (DateTimeOffset?)null;


        // ExpiraDesde/Hasta en el listado plano desplazan por VigenciaDias sobre validated_at;
        // aquí aplicamos el mismo desplazamiento para no divergir el filtro de vigencia por fecha.
        DateTimeOffset? expiraDesdeShifted = expiraDesde?.AddDays(-BiometricRules.VigenciaDias);
        DateTimeOffset? expiraHastaShifted = expiraHasta?.AddDays(-BiometricRules.VigenciaDias);

        string? nameEscaped = null;
        if (!string.IsNullOrEmpty(name))
            nameEscaped = EscapeLike(name);

        // SqlQueryRaw no acepta nulls tipados en params object[] (CS8604): DBNull → NULL SQL.
        object Db(object? v) => v ?? DBNull.Value;

        return
        [
            // HU #12706 — NULL solo con TenantScope.All; si no, el conjunto legible (vacío ⇒ cero filas).
            Db(scope.IsAll ? null : scope.ReadTenantIds.ToArray()),
            Db(docType),
            Db(docNumber),
            Db(nameEscaped),
            Db(standalone),
            Db(status),
            Db(createdFrom),
            Db(createdTo),
            Db(vigencia),
            Db(expiraDesdeShifted),
            Db(expiraHastaShifted),
            Db(corteVigente),
            Db(cortePorVencer),
            Db(corteVenceEn),
            Db(now),
            Db(referenceNumber),
        ];
    }

    private async Task<(IReadOnlyList<BiometricPersonGroupProjection> Rows, int TotalPersons)>
        ListGroupedByPersonNpgsqlAsync(
            TenantScope scope,
            int skip,
            int take,
            BiometricPersonGroupFilter? filter,
            DateTimeOffset now,
            CancellationToken ct)
    {
        var shared = BuildGroupedByPersonParams(scope, filter, now);
        var args = new object[shared.Length + 2];
        shared.CopyTo(args, 0);
        args[^2] = skip;
        args[^1] = take;

        var rows = await db.Database
            .SqlQueryRaw<BiometricPersonGroupSqlRow>(GroupedByPersonRowsSql, args)
            .ToListAsync(ct);

        var total = rows.Count > 0 ? rows[0].TotalPersons : 0;
        var projections = rows.Select(r => r.ToProjection()).ToList();
        return (projections, total);
    }

    private async Task<IReadOnlyDictionary<string, int>> CountGroupedByPersonNpgsqlAsync(
        TenantScope scope,
        BiometricPersonGroupFilter? filter,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var rows = await db.Database
            .SqlQueryRaw<BiometricPersonStatusCountSqlRow>(
                GroupedByPersonCountsSql,
                BuildGroupedByPersonParams(scope, filter, now))
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.Status, r => r.PersonCount);
    }

    private async Task<(IReadOnlyList<BiometricPersonGroupProjection> Rows, int TotalPersons)>
        ListGroupedByPersonInMemoryAsync(
            TenantScope scope,
            int skip,
            int take,
            BiometricPersonGroupFilter? filter,
            DateTimeOffset now,
            CancellationToken ct)
    {
        var all = await BaseTenantBiometricQuery(scope, incluirMandatario: true).ToListAsync(ct);

        if (filter is not null)
        {
            if (!string.IsNullOrWhiteSpace(filter.DocumentType))
            {
                var tipo = DocumentCanonicalNormalization.NormalizePart(filter.DocumentType);
                all = all.Where(v => DocumentCanonicalNormalization.NormalizePart(v.DocumentType) == tipo).ToList();
            }

            if (!string.IsNullOrWhiteSpace(filter.DocumentNumber))
            {
                // Coincidencia parcial, igual que el LIKE de la consulta Npgsql.
                var numero = DocumentCanonicalNormalization.NormalizePart(filter.DocumentNumber);
                all = all
                    .Where(v => DocumentCanonicalNormalization.NormalizePart(v.DocumentNumber).Contains(numero, StringComparison.Ordinal))
                    .ToList();
            }

            if (!string.IsNullOrWhiteSpace(filter.Name))
            {
                var term = filter.Name.Trim();
                all = all.Where(v => v.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (filter.Standalone is { } standalone)
            {
                all = standalone
                    ? all.Where(v => v.ProcedureInstanceId is null).ToList()
                    : all.Where(v => v.ProcedureInstanceId is not null).ToList();
            }

            if (!string.IsNullOrWhiteSpace(filter.ReferenceNumber))
            {
                // Coincidencia parcial sin distinguir mayúsculas, igual que el ILIKE de la consulta Npgsql;
                // antes de agrupar, para que la fila y el contador hablen de las validaciones de ese trámite.
                var radicado = filter.ReferenceNumber.Trim();
                all = all
                    .Where(v => v.ProcedureInstance?.ReferenceNumber is { } rn
                        && rn.Contains(radicado, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
        }

        var groups = all
            // Misma clave que el SQL: compañía + documento normalizado (HU #12706, AC3) + si es la validación propia de un
            // mandatario (persona aparte: no se mezcla con el trámite ni la prevalidación del mismo documento).
            .GroupBy(v => (
                v.TenantId,
                DocumentCanonicalNormalization.NormalizePart(v.DocumentType),
                DocumentCanonicalNormalization.NormalizePart(v.DocumentNumber),
                EsMandatario: v.MandateSignerId != null))
            .Select(g =>
            {
                // Mismo desempate que el DISTINCT ON de Postgres (created_at, luego id).
                var latest = g.OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).First();
                return new BiometricPersonGroupProjection
                {
                    TenantId = g.Key.TenantId,
                    LatestValidationId = latest.Id,
                    DocumentType = latest.DocumentType,
                    DocumentNumber = latest.DocumentNumber,
                    DocumentTypeNorm = g.Key.Item2,
                    DocumentNumberNorm = g.Key.Item3,
                    Name = latest.Name,
                    Status = latest.Status,
                    CreatedAt = latest.CreatedAt,
                    ValidatedAt = latest.ValidatedAt,
                    ValidUntil = latest.ValidUntil,
                    ExpiresAt = latest.ExpiresAt,
                    ProcedureInstanceId = latest.ProcedureInstanceId,
                    ReferenceNumber = latest.ProcedureInstance?.ReferenceNumber,
                    Modalidad = (latest.ProcedureInstance != null && latest.ProcedureInstance.ProcedureType != null ? latest.ProcedureInstance.ProcedureType.Family : ""),
                    PartyRole = latest.PartyRole,
                    Email = latest.Email,
                    Provider = latest.Provider,
                    Score = latest.Score,
                    CaptureUrl = latest.CaptureUrl,
                    ValidationCount = g.Count(),
                    Attempts = latest.Attempts,
                    MaxAttempts = latest.MaxAttempts,
                    ResendCount = latest.ResendCount,
                    RondasMaximasAplicables = latest.RondasMaximasAplicables,
                    LimiteRondasActivo = latest.LimiteRondasActivo,
                    EsMandatario = g.Key.EsMandatario,
                };
            })
            .ToList();

        if (filter is not null)
        {
            if (EstadosDelFiltro(filter.Status) is { } estados)
            {
                // Estado EFECTIVO, igual que el CASE de la consulta Npgsql; acepta varios separados por coma.
                groups = groups
                    .Where(g => estados.Contains(EstadoEfectivo(g.Status, g.ExpiresAt, now).ToLowerInvariant()))
                    .ToList();
            }

            if (filter.CreatedFrom is { } from)
                groups = groups.Where(g => g.CreatedAt >= from).ToList();
            if (filter.CreatedTo is { } to)
                groups = groups.Where(g => g.CreatedAt <= to).ToList();

            if (!string.IsNullOrWhiteSpace(filter.VigenciaEstado))
            {
                var corteVigente = now.AddDays(-BiometricRules.VigenciaDias);
                var cortePorVencer = now.AddDays(-(BiometricRules.VigenciaDias - BiometricRules.VigenciaPorVencerDias));
                groups = filter.VigenciaEstado.Trim().ToLowerInvariant() switch
                {
                    BiometricVigenciaEstados.Vigente => groups.Where(g =>
                        g.Status == BiometricEstados.Aprobado && g.ValidatedAt is { } va && va > corteVigente).ToList(),
                    BiometricVigenciaEstados.PorVencer => groups.Where(g =>
                        g.Status == BiometricEstados.Aprobado && g.ValidatedAt is { } va
                        && va > corteVigente && va <= cortePorVencer).ToList(),
                    BiometricVigenciaEstados.Vencida => groups.Where(g =>
                        g.Status == BiometricEstados.Aprobado && g.ValidatedAt is { } va && va <= corteVigente).ToList(),
                    _ => groups,
                };
            }

            if (filter.ExpiraDesde is { } expiraDesde)
            {
                var shifted = expiraDesde.AddDays(-BiometricRules.VigenciaDias);
                groups = groups.Where(g => g.ValidatedAt is { } va && va >= shifted).ToList();
            }

            if (filter.ExpiraHasta is { } expiraHasta)
            {
                var shifted = expiraHasta.AddDays(-BiometricRules.VigenciaDias);
                groups = groups.Where(g => g.ValidatedAt is { } va && va <= shifted).ToList();
            }

            if (filter.VenceEnDias is { } venceEnDias)
            {
                var corteVigente = now.AddDays(-BiometricRules.VigenciaDias);
                var corteVenceEn = now.AddDays(venceEnDias - BiometricRules.VigenciaDias);
                groups = groups.Where(g =>
                    g.Status == BiometricEstados.Aprobado && g.ValidatedAt is { } va
                    && va > corteVigente && va <= corteVenceEn).ToList();
            }
        }

        var total = groups.Count;
        var page = groups
            .OrderByDescending(g => g.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToList();
        return (page, total);
    }

    /// <summary>Fila intermedia de SqlQueryRaw para el conteo de PERSONAS por estado (KPIs).</summary>
    private sealed class BiometricPersonStatusCountSqlRow
    {
        public string Status { get; init; } = string.Empty;

        public int PersonCount { get; init; }
    }

    /// <summary>Fila intermedia de SqlQueryRaw para el DISTINCT ON agrupado (HU #11270).</summary>
    private sealed class BiometricPersonGroupSqlRow
    {
        public Guid TenantId { get; init; }
        public Guid LatestValidationId { get; init; }
        public string DocumentType { get; init; } = string.Empty;
        public string DocumentNumber { get; init; } = string.Empty;
        public string DocumentTypeNorm { get; init; } = string.Empty;
        public string DocumentNumberNorm { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset? ValidatedAt { get; init; }
        public DateTimeOffset? ValidUntil { get; init; }
        public DateTimeOffset ExpiresAt { get; init; }
        public Guid? ProcedureInstanceId { get; init; }
        public string? ReferenceNumber { get; init; }
        public string? Modalidad { get; init; }
        public string? PartyRole { get; init; }
        public string Email { get; init; } = string.Empty;
        public string Provider { get; init; } = string.Empty;
        public int? Score { get; init; }
        public string? CaptureUrl { get; init; }
        public int Attempts { get; init; }
        public int MaxAttempts { get; init; }
        public int ResendCount { get; init; }
        public int RondasMaximasAplicables { get; init; }
        public bool LimiteRondasActivo { get; init; }
        public bool EsMandatario { get; init; }
        public int ValidationCount { get; init; }
        public int TotalPersons { get; init; }

        public BiometricPersonGroupProjection ToProjection() => new()
        {
            TenantId = TenantId,
            LatestValidationId = LatestValidationId,
            DocumentType = DocumentType,
            DocumentNumber = DocumentNumber,
            DocumentTypeNorm = DocumentTypeNorm,
            DocumentNumberNorm = DocumentNumberNorm,
            Name = Name,
            Status = Status,
            CreatedAt = CreatedAt,
            ValidatedAt = ValidatedAt,
            ValidUntil = ValidUntil,
            ExpiresAt = ExpiresAt,
            ProcedureInstanceId = ProcedureInstanceId,
            ReferenceNumber = ReferenceNumber,
            Modalidad = Modalidad,
            PartyRole = PartyRole,
            Email = Email,
            Provider = Provider,
            Score = Score,
            CaptureUrl = CaptureUrl,
            ValidationCount = ValidationCount,
            Attempts = Attempts,
            MaxAttempts = MaxAttempts,
            ResendCount = ResendCount,
            RondasMaximasAplicables = RondasMaximasAplicables,
            LimiteRondasActivo = LimiteRondasActivo,
            EsMandatario = EsMandatario,
        };
    }

    /// <summary>
    /// HU #12706 — base de las lecturas transversales de identidad acotada por <see cref="TenantScope"/>
    /// (<c>WhereTenantInScope</c>: sin filtro solo en <c>All</c>, conjunto vacío ⇒ cero filas).
    /// </summary>
    /// <param name="incluirMandatario">
    /// La vista agrupada por persona del módulo Validaciones SÍ lista la validación propia del mandatario (como persona
    /// aparte). El resto de lecturas la siguen excluyendo (HU #13246): no alimenta la identidad de nadie más.
    /// </param>
    private IQueryable<ProcedureInstanceBiometricValidation> BaseTenantBiometricQuery(
        TenantScope scope, bool incluirMandatario = false) =>
        db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Include(v => v.ProcedureInstance)
            .WhereTenantInScope(scope, v => v.TenantId)
            .Where(v => incluirMandatario || v.MandateSignerId == null)
            .Where(v => v.ProcedureInstanceId == null
                || (v.ProcedureInstance != null && v.ProcedureInstance.DeletedAt == null));

    private IQueryable<ProcedureInstanceBiometricValidation> BaseTenantBiometricQuery(Guid tenantId) =>
        db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Include(v => v.ProcedureInstance)
            // HU #10867 — incluir prevalidaciones standalone (ProcedureInstanceId IS NULL) + las ligadas a instancias no eliminadas.
            .Where(v => v.TenantId == tenantId
                && v.MandateSignerId == null
                && (v.ProcedureInstanceId == null
                    || (v.ProcedureInstance != null && v.ProcedureInstance.DeletedAt == null)));

    /// <summary>Validaciones PROPIAS de mandatario del tenant (detalle de la fila «Mandatario» del módulo Validaciones).</summary>
    private IQueryable<ProcedureInstanceBiometricValidation> MandatarioTenantBiometricQuery(Guid tenantId) =>
        db.ProcedureInstanceBiometricValidations
            .AsNoTracking()
            .Include(v => v.ProcedureInstance)
            .Where(v => v.TenantId == tenantId && v.MandateSignerId != null);

    /// <summary>Carácter de escape para los patrones LIKE/ILIKE (saneo de búsqueda).</summary>
    private const string LikeEscapeChar = "\\";

    /// <summary>
    /// Escapa los comodines LIKE (<c>\</c>, <c>%</c>, <c>_</c>) de un término de búsqueda para
    /// que se traten como literales y no como patrón. El backslash se escapa primero.
    /// </summary>
    private static string EscapeLike(string term) =>
        term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static IQueryable<ProcedureInstanceBiometricValidation> ApplyBiometricValidationFilters(
        IQueryable<ProcedureInstanceBiometricValidation> query,
        BiometricValidationListFilter? filter,
        DateTimeOffset now)
    {
        if (filter is null || !filter.HasActiveFilters)
            return query;

        if (!string.IsNullOrWhiteSpace(filter.ReferenceNumber))
        {
            var term = EscapeLike(filter.ReferenceNumber.Trim());
            query = query.Where(v => v.ProcedureInstance != null
                && EF.Functions.ILike(v.ProcedureInstance.ReferenceNumber, $"%{term}%", LikeEscapeChar));
        }

        if (!string.IsNullOrWhiteSpace(filter.Modalidad))
        {
            var term = EscapeLike(filter.Modalidad.Trim());
            query = query.Where(v => v.ProcedureInstance != null
                // Por el TIPO, no por instance.FamilyCode: es calculada y EF no puede traducirla dentro
                // de un Where, así que el filtro por familia reventaba en vez de filtrar.
                && v.ProcedureInstance.ProcedureType != null
                && EF.Functions.ILike(v.ProcedureInstance.ProcedureType.Family, $"%{term}%", LikeEscapeChar));
        }

        if (!string.IsNullOrWhiteSpace(filter.Name))
        {
            var term = EscapeLike(filter.Name.Trim().ToLower());
            query = query.Where(v => EF.Functions.ILike(v.Name.ToLower(), $"%{term}%", LikeEscapeChar));
        }

        if (!string.IsNullOrWhiteSpace(filter.PartyRole))
        {
            var parte = filter.PartyRole.Trim().ToLower();
            query = query.Where(v => v.PartyRole != null && v.PartyRole.ToLower() == parte);
        }

        if (!string.IsNullOrWhiteSpace(filter.DocumentType))
        {
            var tipoDoc = filter.DocumentType.Trim().ToLower();
            query = query.Where(v => v.DocumentType.ToLower() == tipoDoc);
        }

        if (!string.IsNullOrWhiteSpace(filter.DocumentNumber))
        {
            var term = EscapeLike(filter.DocumentNumber.Trim());
            query = query.Where(v => EF.Functions.ILike(v.DocumentNumber, $"%{term}%", LikeEscapeChar));
        }

        if (EstadosDelFiltro(filter.Status) is { } estados)
        {
            // Varios estados separados por coma (p. ej. «enviado,en_proceso»); expirado conserva su regla.
            var otros = estados.Where(e => e != BiometricEstados.Expirado).ToArray();
            if (estados.Contains(BiometricEstados.Expirado))
            {
                // AC3: expirado incluye estado persistido + flag expired calculado (no aprobada y vencida).
                // HU #13286: una fila manual no aprobada con el enlace de 24 h vencido también cuenta como expirada
                // (aceptado: es solo presentación; ningún worker la toca y no genera alertas).
                query = query.Where(v =>
                    v.Status == BiometricEstados.Expirado
                    || (v.Status != BiometricEstados.Aprobado && v.ExpiresAt < now)
                    || otros.Contains(v.Status.ToLower()));
            }
            else
            {
                query = query.Where(v => otros.Contains(v.Status.ToLower()));
            }
        }

        if (!string.IsNullOrWhiteSpace(filter.Provider))
        {
            var provider = filter.Provider.Trim().ToLower();
            query = query.Where(v => v.Provider.ToLower() == provider);
        }

        if (filter.ScoreMin is { } scoreMin)
            query = query.Where(v => v.Score != null && v.Score >= scoreMin);

        if (filter.ScoreMax is { } scoreMax)
            query = query.Where(v => v.Score != null && v.Score <= scoreMax);

        if (filter.CreatedFrom is { } createdFrom)
            query = query.Where(v => v.CreatedAt >= createdFrom);

        if (filter.CreatedTo is { } createdTo)
            query = query.Where(v => v.CreatedAt <= createdTo);

        // Vigencia (HU #10350): la identidad APROBADA vence a los VigenciaDias días de validado_at. Para
        // que el filtro sea traducible a SQL se DESPLAZA la constante en vez de sumar a la columna:
        //   expira = validado_at + VigenciaDias  ⇒  (expira ⋈ x)  ⟺  (validado_at ⋈ x - VigenciaDias).
        if (!string.IsNullOrWhiteSpace(filter.VigenciaEstado))
        {
            // validado_at > corteVigente  ⇒ aún vigente; <= ⇒ ya vencida.
            var corteVigente = now.AddDays(-BiometricRules.VigenciaDias);
            // validado_at <= cortePorVencer ⇒ le quedan ≤ VigenciaPorVencerDias días de vigencia.
            var cortePorVencer = now.AddDays(BiometricRules.VigenciaPorVencerDias - BiometricRules.VigenciaDias);
            query = filter.VigenciaEstado.Trim().ToLowerInvariant() switch
            {
                BiometricVigenciaEstados.Vigente => query.Where(v =>
                    v.Status == BiometricEstados.Aprobado && v.ValidatedAt != null && v.ValidatedAt > corteVigente),
                BiometricVigenciaEstados.PorVencer => query.Where(v =>
                    v.Status == BiometricEstados.Aprobado && v.ValidatedAt != null
                    && v.ValidatedAt > corteVigente && v.ValidatedAt <= cortePorVencer),
                BiometricVigenciaEstados.Vencida => query.Where(v =>
                    v.Status == BiometricEstados.Aprobado && v.ValidatedAt != null && v.ValidatedAt <= corteVigente),
                _ => query,
            };
        }

        // Rango por fecha de fin de vigencia (validado_at + VigenciaDias) → se desplaza el límite a validado_at.
        if (filter.ExpiraDesde is { } expiraDesde)
            query = query.Where(v => v.ValidatedAt != null
                && v.ValidatedAt >= expiraDesde.AddDays(-BiometricRules.VigenciaDias));

        if (filter.ExpiraHasta is { } expiraHasta)
            query = query.Where(v => v.ValidatedAt != null
                && v.ValidatedAt <= expiraHasta.AddDays(-BiometricRules.VigenciaDias));

        // "Vence en ≤ N días": aprobadas AÚN VIGENTES (validado_at > now - VigenciaDias) cuya expiración
        // (validado_at + VigenciaDias) cae dentro de N días ⟺ validado_at <= now + N - VigenciaDias.
        if (filter.VenceEnDias is { } venceEnDias)
        {
            var corteVigente = now.AddDays(-BiometricRules.VigenciaDias);
            var corteVenceEn = now.AddDays(venceEnDias - BiometricRules.VigenciaDias);
            query = query.Where(v =>
                v.Status == BiometricEstados.Aprobado && v.ValidatedAt != null
                && v.ValidatedAt > corteVigente && v.ValidatedAt <= corteVenceEn);
        }

        // HU #10867 — filtro standalone: true = solo prevalidaciones sin trámite; false = solo ligadas; null = todas.
        if (filter.Standalone is { } standalone)
        {
            query = standalone
                ? query.Where(v => v.ProcedureInstanceId == null)
                : query.Where(v => v.ProcedureInstanceId != null);
        }

        // NOTA: el filtro `motivoRechazo` NO se aplica aquí. Detalle/ProviderPayload son columnas `jsonb`
        // y PostgreSQL no soporta el operador ILIKE sobre jsonb (falla con 42883 like_escape(jsonb,...)).
        // Se resuelve en memoria en el handler sobre el motivo SANITIZADO (ExtractMotivoRechazo), que además
        // es el texto que ve el gestor (para Kyverum el motivo es derivado, no literal del payload).
        return query;
    }

    public Task<ProcedureInstanceBiometricValidation?> GetBiometricByTokenHashAsync(string tokenHash, CancellationToken ct) =>
        db.ProcedureInstanceBiometricValidations
            .Include(x => x.ProcedureInstance) // Bug #13055 — CongeladaPorTramite necesita el estado del trámite.
                .ThenInclude(i => i!.ProcedureType) // HU #13289 — nombre del producto en la vista de captura manual.
            .FirstOrDefaultAsync(x => x.TokenHash == tokenHash, ct);

    public Task<ProcedureInstanceBiometricValidation?> GetBiometricByIdAsync(Guid id, CancellationToken ct) =>
        db.ProcedureInstanceBiometricValidations
            .Include(x => x.ProcedureInstance)
            .Include(x => x.Person) // HU #13285 — ManualValidationOrigin distingue al representante legal por la persona jurídica.
            .FirstOrDefaultAsync(x => x.Id == id, ct);

    // HU #10943 (CF-03) — TRACKEADA (editar/reenviar la modifica) + Person incluida (ResolveSubject).
    public Task<ProcedureInstanceBiometricValidation?> GetBiometricByIdWithPersonAsync(
        Guid id, Guid tenantId, CancellationToken ct = default) =>
        db.ProcedureInstanceBiometricValidations
            .Include(x => x.Person)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, ct);

    // HU #14044 — solo filas con ancla de portal: la búsqueda por (solicitud, rol, documento) nunca alcanza a una validación
    // de otra solicitud ni a las de FLIT 2 (decisión del PO: no se reutilizan).
    public Task<ProcedureInstanceBiometricValidation?> FindPortalValidationAsync(
        Guid tenantId, string solicitudRef, string parte, string documentNumber, CancellationToken ct = default)
    {
        var documento = documentNumber.Trim().ToUpperInvariant();
        return db.ProcedureInstanceBiometricValidations
            .Where(v => v.TenantId == tenantId
                && v.PortalSolicitudRef == solicitudRef
                && v.PortalParte == parte
                && v.DocumentNumber.Trim().ToUpper() == documento)
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public Task<ProcedureInstanceBiometricValidation?> GetPortalValidationByIdAsync(
        Guid tenantId, Guid validationId, CancellationToken ct = default) =>
        db.ProcedureInstanceBiometricValidations
            .FirstOrDefaultAsync(v => v.Id == validationId && v.TenantId == tenantId && v.PortalSolicitudRef != null, ct);

    // UPDATE atómico e idempotente del conteo de intentos Kyverum. La guarda `last_attempt_at <> @key`
    // (más el row-lock del UPDATE) garantiza que dos entregas paralelas del MISMO intento cuenten una sola vez.
    public async Task<bool> TryCountKyverumAttemptAsync(
        Guid validationId, string attemptKey, DateTimeOffset now, CancellationToken ct)
    {
        var affected = await db.ProcedureInstanceBiometricValidations
            .Where(x => x.Id == validationId
                        && x.Status == BiometricEstados.EnProceso
                        && (x.LastAttemptAt == null || x.LastAttemptAt != attemptKey))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Attempts, x => x.Attempts + 1)
                .SetProperty(x => x.LastAttemptAt, attemptKey)
                .SetProperty(x => x.ReconcilePollCount, 0)
                .SetProperty(x => x.UpdatedAt, now), ct);
        return affected > 0;
    }

    // HU #13290 — UPDATE atómico de la captura manual: la guarda por proveedor/estado (más el row-lock del UPDATE) hace que, de
    // dos envíos simultáneos con el mismo token, solo uno consuma el enlace. Escribe los valores que ya dejó en memoria
    // RegistrarCapturaManual; el UPDATE no pasa por el change tracker, así que se marca la entidad como sin cambios.
    public async Task<bool> TryPersistManualCaptureAsync(ProcedureInstanceBiometricValidation validation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(validation);
        var face = validation.FacePhotoPath;
        var front = validation.IdFrontPhotoPath;
        var back = validation.IdBackPhotoPath;
        var signature = validation.SignatureImagePath;
        var signatureSha = validation.SignatureImageSha256;
        var status = validation.Status;
        var updatedAt = validation.UpdatedAt;

        var affected = await db.ProcedureInstanceBiometricValidations
            .Where(x => x.Id == validation.Id
                        && x.Provider == BiometricProviders.Manual
                        // manual_activo, o rechazado con motivo (repetición tras un rechazo, HU #13299): la misma
                        // condición que ProcedureInstanceBiometricValidation.EsperaCapturaManual.
                        && (x.Status == BiometricEstados.ManualActivo
                            || (x.Status == BiometricEstados.Rechazado && x.RejectionReasonCode != null)))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.FacePhotoPath, face)
                .SetProperty(x => x.IdFrontPhotoPath, front)
                .SetProperty(x => x.IdBackPhotoPath, back)
                .SetProperty(x => x.SignatureImagePath, signature)
                .SetProperty(x => x.SignatureImageSha256, signatureSha)
                .SetProperty(x => x.Status, status)
                // HU #14305 — el enlace se consumió: se borra el token cifrado (RegistrarCapturaManual lo dejó en null).
                .SetProperty(x => x.ManualCaptureTokenEncrypted, validation.ManualCaptureTokenEncrypted)
                // HU #13299 — la captura nueva limpia el motivo y la revisión del rechazo previo (RegistrarCapturaManual).
                .SetProperty(x => x.RejectionReasonCode, validation.RejectionReasonCode)
                // HU #14310 — resultado de la validación de fotos; sobrescribe el de la captura anterior.
                .SetProperty(x => x.FaceCheckStatus, validation.FaceCheckStatus)
                .SetProperty(x => x.FaceCheckReason, validation.FaceCheckReason)
                .SetProperty(x => x.IdFrontCheckStatus, validation.IdFrontCheckStatus)
                .SetProperty(x => x.IdFrontCheckReason, validation.IdFrontCheckReason)
                .SetProperty(x => x.IdBackCheckStatus, validation.IdBackCheckStatus)
                .SetProperty(x => x.IdBackCheckReason, validation.IdBackCheckReason)
                // Épica #14777 — prueba de vida (fotos opcionales + resultado); sobrescribe la captura anterior.
                .SetProperty(x => x.LifeRightPhotoPath, validation.LifeRightPhotoPath)
                .SetProperty(x => x.LifeLeftPhotoPath, validation.LifeLeftPhotoPath)
                .SetProperty(x => x.LifeCheckStatus, validation.LifeCheckStatus)
                .SetProperty(x => x.LifeCheckReason, validation.LifeCheckReason)
                .SetProperty(x => x.ReviewedBy, validation.ReviewedBy)
                .SetProperty(x => x.ReviewedAt, validation.ReviewedAt)
                .SetProperty(x => x.UpdatedAt, updatedAt), ct);

        if (affected > 0)
        {
            // Los valores ya están en la BD: se igualan los originales a los actuales ANTES de marcar la entidad sin
            // cambios (pasar de Modified a Unchanged a secas revertiría las propiedades al valor original).
            var entry = db.Entry(validation);
            entry.OriginalValues.SetValues(entry.CurrentValues);
            entry.State = EntityState.Unchanged;
        }

        return affected > 0;
    }

    // Bug #15020 — reencola el ÚLTIMO 'completed' si es el de la aprobación. Si el último lleva otro resultado (o no hay),
    // devuelve false y el llamador publica uno nuevo (Bug #15224: uno por ciclo).
    public async Task<bool> RequeueCompletedIdentityEventAsync(Guid validationId, DateTimeOffset now, CancellationToken ct)
    {
        var ultimo = await db.IdentityValidationOutbox
            .AsNoTracking()
            .Where(x => x.ValidationId == validationId && x.EventType == IdentityValidationEventTypes.Completed)
            .OrderByDescending(x => x.Cycle)
            .FirstOrDefaultAsync(ct);
        if (ultimo is null
            || Messaging.IdentityValidationOutboxWriter.EstadoDe(ultimo.Payload) != BiometricEstados.Aprobado)
            return false;

        var afectadas = await db.IdentityValidationOutbox
            .Where(x => x.Id == ultimo.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.PublishedAt, (DateTimeOffset?)null)
                .SetProperty(x => x.Attempts, 0)
                .SetProperty(x => x.NextAttemptAt, (DateTimeOffset?)null), ct);
        return afectadas > 0;
    }

    public Task<ProcedureInstanceBiometricValidation?> FindFlujoManualAbiertoAsync(
        Guid tenantId, string tipoDoc, string documento, Guid? mandateSignerId, Guid? exceptoValidationId,
        CancellationToken ct)
    {
        var tipo = (tipoDoc ?? string.Empty).Trim().ToUpperInvariant();
        var numero = (documento ?? string.Empty).Trim().ToUpperInvariant();
        return db.ProcedureInstanceBiometricValidations
            .Include(x => x.ProcedureInstance)
            .Where(x => x.TenantId == tenantId && x.Id != exceptoValidationId && x.MandateSignerId == mandateSignerId
                && x.DocumentType.Trim().ToUpper() == tipo && x.DocumentNumber.Trim().ToUpper() == numero
                && x.Provider == BiometricProviders.Manual
                && (x.Status == BiometricEstados.ManualActivo || x.Status == BiometricEstados.PendienteRevisionManual
                    || (x.Status == BiometricEstados.Rechazado && x.RejectionReasonCode != null))
                && (x.ProcedureInstanceId == null
                    || (x.ProcedureInstance!.DeletedAt == null
                        && x.ProcedureInstance.Status != TramiteEstado.Anulado
                        && x.ProcedureInstance.Status != TramiteEstado.Revocado)))
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public Task ReloadBiometricAsync(ProcedureInstanceBiometricValidation validation, CancellationToken ct) =>
        db.Entry(validation).ReloadAsync(ct);

    public Task<ProcedureInstance?> GetByIdWithParticipantsAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstances
            .Include(x => x.ProcedureType)
            .Include(x => x.Participants)
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);

    public Task<ProcedureInstanceParticipant?> GetParticipantByTokenHashAsync(string tokenHash, CancellationToken ct) =>
        db.ProcedureInstanceParticipants
            .Include(x => x.ProcedureInstance!).ThenInclude(i => i.Actors)
            .Include(x => x.ProcedureInstance!).ThenInclude(i => i.BiometricValidations)
            .Include(x => x.ProcedureInstance!).ThenInclude(i => i.Signatures)
            .Include(x => x.ProcedureInstance!).ThenInclude(i => i.Attachments)
            .FirstOrDefaultAsync(x => x.TokenHash == tokenHash, ct);

    public async Task AddEventAsync(ProcedureInstanceEvent evt, CancellationToken ct) =>
        await db.ProcedureInstanceEvents.AddAsync(evt, ct);

    /// <inheritdoc />
    /// <remarks>
    /// Épica #14777 — SQL parametrizado sobre <c>tramites.identity_help_requests</c> (DDL 213; sin entidad EF). Solo las cabeceras con
    /// ticket ya creado; un arreglo vacío no consulta.
    /// </remarks>
    public async Task<IReadOnlyDictionary<Guid, int>> GetIdentityHelpTicketIdsAsync(
        IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(requestIds);
        if (requestIds.Count == 0)
            return new Dictionary<Guid, int>();

        var ids = requestIds.ToArray();
        var rows = await db.Database
            .SqlQuery<IdentityHelpTicketRow>(
                $"SELECT id, ticket_id FROM tramites.identity_help_requests WHERE ticket_id IS NOT NULL AND id = ANY({ids})")
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => r.TicketId);
    }

    /// <summary>Fila de la consulta del ticket de una solicitud de ayuda (Épica #14777). Las columnas siguen la convención snake_case del contexto.</summary>
    private sealed class IdentityHelpTicketRow
    {
        public Guid Id { get; set; }

        public int TicketId { get; set; }
    }

    /// <inheritdoc />
    public async Task<bool> ReleasePlateReservationAsync(Guid procedureInstanceId, DateTimeOffset now, CancellationToken ct)
    {
        var detail = await db.PlateRangeDetails
            .FirstOrDefaultAsync(
                d => d.ProcedureInstanceId == procedureInstanceId
                    && d.State == Flit.Admin.Domain.PlatePreassign.PlateState.Preasignada,
                ct);
        if (detail is null)
        {
            return false;
        }

        detail.State = Flit.Admin.Domain.PlatePreassign.PlateState.Disponible;
        detail.ProcedureInstanceId = null;
        detail.ReservedAt = null;
        detail.UpdatedAt = now;
        return true;
    }

    /// <inheritdoc />
    public Task<DateTimeOffset?> GetUltimoCambioEstadoCreatedAtAsync(
        Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstanceEvents.AsNoTracking()
            .Where(e => e.ProcedureInstanceId == procedureInstanceId
                && e.TenantId == tenantId
                && e.Tipo == "cambio_estado")
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => (DateTimeOffset?)e.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<IReadOnlySet<string>> ListRuntConsultedDocumentKeysAsync(
        Guid id, Guid tenantId, CancellationToken ct) =>
        ListRuntDocumentKeysAsync(
            id, tenantId, [RuntPersonaConsultada.Tipo, RuntPersonaConsultada.TipoConfirmadaManual], ct);

    public async Task<IReadOnlySet<string>> ListRuntNoDataDocumentKeysAsync(
        Guid id, Guid tenantId, CancellationToken ct)
    {
        string[] tipos = [RuntPersonaConsultada.Tipo, RuntPersonaConsultada.TipoSinDatos];
        var eventos = await db.ProcedureInstanceEvents.AsNoTracking()
            .Where(e => e.ProcedureInstanceId == id
                && e.TenantId == tenantId
                && tipos.Contains(e.Tipo))
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => new { e.Tipo, e.Payload })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return RuntPersonaConsultada.ClavesSinDatosVigentes(eventos.Select(e => (e.Tipo, (string?)e.Payload)));
    }

    public async Task<IReadOnlyList<string>> ListRuntManualConfirmationPayloadsAsync(
        Guid id, Guid tenantId, CancellationToken ct)
    {
        var payloads = await db.ProcedureInstanceEvents.AsNoTracking()
            .Where(e => e.ProcedureInstanceId == id
                && e.TenantId == tenantId
                && e.Tipo == RuntPersonaConsultada.TipoConfirmadaManual)
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => e.Payload)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return [.. payloads.OfType<string>()];
    }

    private async Task<IReadOnlySet<string>> ListRuntDocumentKeysAsync(
        Guid id, Guid tenantId, string[] tipos, CancellationToken ct)
    {
        // El payload es jsonb: se traen los eventos del tipo y la clave se arma en memoria (mismo
        // motivo que GetLatestSubsanacionMetadataAsync — no se puede parsear jsonb desde LINQ).
        var payloads = await db.ProcedureInstanceEvents.AsNoTracking()
            .Where(e => e.ProcedureInstanceId == id
                && e.TenantId == tenantId
                && tipos.Contains(e.Tipo))
            .Select(e => e.Payload)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return payloads
            .Select(RuntPersonaConsultada.KeyFromPayload)
            .Where(k => k is not null)
            .Select(k => k!)
            .ToHashSet(StringComparer.Ordinal);
    }

    public Task<ProcedureInstancePreflightSnapshot?> GetLatestPreflightAsync(Guid id, Guid tenantId, CancellationToken ct) =>
        db.ProcedureInstancePreflightSnapshots
            .Where(x => x.ProcedureInstanceId == id && x.TenantId == tenantId)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public async Task AddPreflightSnapshotAsync(ProcedureInstancePreflightSnapshot snapshot, CancellationToken ct) =>
        await db.ProcedureInstancePreflightSnapshots.AddAsync(snapshot, ct);

    public Task<int> CountByTenantAndYearAsync(Guid tenantId, int year, CancellationToken ct) =>
        db.ProcedureInstances
            .CountAsync(x => x.TenantId == tenantId && x.CreatedAt.Year == year, ct);

    public async Task<AddProcedureInstanceOutcome> AddWithUniqueReferenceAsync(ProcedureInstance instance, CancellationToken ct)
    {
        // HU #12406 — el trámite conserva el padre que tenía la compañía radicadora al crearse. Se
        // lee de identity.tenants.parent_tenant_id en este mismo DbContext y viaja en el MISMO INSERT
        // que el trámite y su historial (un solo SaveChanges = una sola transacción); nunca se
        // recalcula después (AfterSaveBehavior.Throw + trigger de inmutabilidad en la base).
        instance.ParentTenantIdAtCreation = await ParentTenantIdOfAsync(db, instance.TenantId, ct);

        await db.ProcedureInstances.AddAsync(instance, ct);

        try
        {
            // HU #12151 — aquí ya no se calcula ningún número. El radicado lo asigna el DEFAULT de
            // la columna (una SEQUENCE), que es atómico: no hay carrera que perder y por tanto no
            // hay nada que reintentar. Antes esto era un MAX(seq)+1 que traía a memoria todas las
            // referencias del tenant y reintentaba hasta 5 veces ante colisión.
            await db.SaveChangesAsync(ct);
            return AddProcedureInstanceOutcome.Created;
        }
        catch (DbUpdateException ex) when (IsReferenceUniqueViolation(ex))
        {
            // Con la secuencia esto ya no debería ocurrir nunca. Se conserva el caso porque el
            // camino 409 sigue existiendo en el endpoint y porque un INSERT que fije el radicado a
            // mano (fuera de esta ruta) seguiría pudiendo chocar. Sin reintento: reintentar el mismo
            // valor daría el mismo choque.
            return AddProcedureInstanceOutcome.ReferenceConflict;
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            // tenant_id / created_by_user_id / procedure_type_id inexistente: se traduce a 422 en el
            // handler/endpoint (antes burbujeaba como 500).
            return AddProcedureInstanceOutcome.ReferencedEntityMissing;
        }
    }


    public async Task<(AddProcedureInstanceOutcome Outcome, Guid? DuplicateId)> AddIfVehicleFreeAsync(
        ProcedureInstance instance, VehiculoLlave llave, CancellationToken ct = default)
    {
        instance.ParentTenantIdAtCreation = await ParentTenantIdOfAsync(db, instance.TenantId, ct);

        try
        {
            var duplicado = await ConVehiculoLibreAsync(
                instance.TenantId, llave, instance.Id, () => db.ProcedureInstances.Add(instance), ct);
            return (AddProcedureInstanceOutcome.Created, duplicado);
        }
        catch (DbUpdateException ex) when (IsReferenceUniqueViolation(ex))
        {
            return (AddProcedureInstanceOutcome.ReferenceConflict, null);
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            return (AddProcedureInstanceOutcome.ReferencedEntityMissing, null);
        }
    }

    public async Task GuardarOrganismoDeBorradorAsync(
        ProcedureInstance instance, Guid? transitOfficeId, CancellationToken ct = default)
    {
        await db.Entry(instance).ReloadAsync(ct);
        if (!string.Equals(instance.Status, TramiteEstado.Borrador, StringComparison.Ordinal)
            || instance.TransitOfficeId == transitOfficeId)
        {
            return;
        }

        instance.TransitOfficeId = transitOfficeId;
        await db.SaveChangesAsync(ct);
        // El trigger subió row_version: sin avanzarlo, el siguiente guardado del mismo contexto falla.
        ConsolidadoVigenciaTracker.AvanzarRowVersion(db, [instance.Id]);
    }

    public async Task<Guid?> SaveChangesIfVehicleFreeAsync(
        Guid tenantId, VehiculoLlave llave, Guid instanceId, CancellationToken ct = default)
    {
        var ocupado = await ConVehiculoLibreAsync(tenantId, llave, instanceId, preparar: null, ct);
        // Los cambios rechazados no pueden quedar pendientes: otro guardado de la misma petición los escribiría.
        if (ocupado is not null)
            db.ChangeTracker.Clear();
        return ocupado;
    }

    /// <summary>
    /// Candado por (compañía, familia, vehículo) hasta el fin de la transacción → comprobación → guardado. Sin el
    /// candado, dos peticiones simultáneas leen «libre» y guardan las dos.
    /// </summary>
    private async Task<Guid?> ConVehiculoLibreAsync(
        Guid tenantId, VehiculoLlave llave, Guid instanceId, Action? preparar, CancellationToken ct,
        bool cuentanBorradores = true)
    {
        // Dentro de una transacción ambiente el candado dura lo que dure ella: no se abre otra.
        if (db.Database.CurrentTransaction is not null)
        {
            var ocupado = await BloquearYBuscarAsync(tenantId, llave, instanceId, cuentanBorradores, ct);
            if (ocupado is not null)
                return ocupado;
            preparar?.Invoke();
            await db.SaveChangesAsync(ct);
            return null;
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var ocupado = await BloquearYBuscarAsync(tenantId, llave, instanceId, cuentanBorradores, ct);
            if (ocupado is not null)
                return ocupado;

            preparar?.Invoke();
            // Los cambios se dan por aceptados después del COMMIT: si la conexión cae antes, el reintento los reenvía.
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.AcceptAllChanges();
            return (Guid?)null;
        });
    }

    private async Task<Guid?> BloquearYBuscarAsync(
        Guid tenantId, VehiculoLlave llave, Guid instanceId, bool cuentanBorradores, CancellationToken ct)
    {
        var candado = $"tramite_en_proceso|{tenantId}|{llave.Familia}|{llave.Valor}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({candado}, 0))", ct);

        var otros = llave.Familia == ProcedureFamily.Matriculas
            ? (await FindTramitesByVinAsync(tenantId, llave.Valor, instanceId, ct))
                .Select(e => (e.Id, e.Estado, e.SubsanacionActiva))
            : (await FindTramitesByPlacaAsync(tenantId, llave.Valor, instanceId, ct))
                .Select(e => (e.Id, e.Estado, e.SubsanacionActiva));
        return DuplicateActiveProcedurePolicy.FindActiveDuplicate(
            [.. otros.Where(o => cuentanBorradores || !string.Equals(o.Estado, TramiteEstado.Borrador, StringComparison.OrdinalIgnoreCase))]);
    }

    /// <summary>
    /// HU #12406 — padre actual de la compañía radicadora (<c>null</c> si no tiene o no existe; la
    /// FK de <c>tenant_id</c> se encarga del tenant inexistente). Compartido con
    /// <see cref="AdminProcedureInstanceRepository"/> para que los dos puntos de creación escriban lo mismo.
    /// </summary>
    internal static Task<Guid?> ParentTenantIdOfAsync(FlitDbContext db, Guid tenantId, CancellationToken ct) =>
        db.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.ParentTenantId)
            .FirstOrDefaultAsync(ct);

    private static bool IsReferenceUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException pg
        && pg.SqlState == PostgresErrorCodes.UniqueViolation
        && pg.ConstraintName == ReferenceUniqueConstraint;

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException pg
        && pg.SqlState == PostgresErrorCodes.ForeignKeyViolation;

    public async Task<Guid?> GetFormFieldIdByKeyAsync(Guid procedureTypeId, string fieldKey, CancellationToken ct)
    {
        var matches = await db.FormFields
            .Where(f => f.FieldKey == fieldKey
                && f.ProcedureSection!.ProcedureStep!.ProcedureTypeId == procedureTypeId)
            .Select(f => f.Id)
            .Take(1)
            .ToListAsync(ct);

        return matches.Count > 0 ? matches[0] : null;
    }

    public async Task AddAsync(ProcedureInstance instance, CancellationToken ct)
    {
        await db.ProcedureInstances.AddAsync(instance, ct);
    }

    public void Add<TEntity>(TEntity entity) where TEntity : class =>
        db.Add(entity);

    public Task UpdateAsync(ProcedureInstance instance, CancellationToken ct)
    {
        db.ProcedureInstances.Update(instance);
        return Task.CompletedTask;
    }

    public void RemoveAttachment(ProcedureInstanceAttachment attachment) =>
        db.Set<ProcedureInstanceAttachment>().Remove(attachment);

    /// <summary>HU #15249 — ver <see cref="IProcedureInstanceRepository.ListAttachmentIdsReferencedByRevocationAsync"/>.</summary>
    public async Task<IReadOnlyList<Guid>> ListAttachmentIdsReferencedByRevocationAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct = default)
    {
        var referencias = await db.ProcedureRevocationRequests
            .AsNoTracking()
            .Where(r => r.ProcedureInstanceId == instanceId && r.TenantId == tenantId)
            .Select(r => new { r.SupportDocumentId, r.DecisionDocumentId })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return referencias
            .SelectMany(r => new[] { r.SupportDocumentId, r.DecisionDocumentId })
            .OfType<Guid>()
            .Distinct()
            .ToList();
    }

    public async Task<int> RemoveOcrFieldValueAsync(
        Guid instanceId, Guid tenantId, string fieldKey, CancellationToken ct)
    {
        // Rastreado y no ExecuteDelete: el borrado tiene que confirmarse junto con el resto del caso
        // de uso (borrar el adjunto, escribir la fecha nueva) o no confirmarse. Si la instancia ya
        // cargó sus field_values, el mapa de identidad devuelve esas mismas entidades.
        var filas = await db.Set<ProcedureInstanceFieldValue>()
            .Where(f => f.ProcedureInstanceId == instanceId
                        && f.TenantId == tenantId
                        && f.FieldKey == fieldKey
                        && f.Source == "ocr")
            .ToListAsync(ct);
        db.Set<ProcedureInstanceFieldValue>().RemoveRange(filas);
        return filas.Count;
    }

    // HU #10431 — guarda FK para changed_by en status_history: evita violar la FK a identity.users
    // cuando el sujeto de la radicación no existe (proceso automático o claim sub inválido).
    public Task<bool> UserExistsAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(u => u.Id == userId, ct);

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsBiometricInFlightUniqueViolation(ex))
        {
            // HU #11266 — índice uq_biometric_validations_inflight_doc_norm: a lo sumo una validación
            // en vuelo por (tenant, documento Trim+Upper). Se traduce el 23505 a excepción de dominio
            // (checklist §B12); el handler responde 409 informativo.
            throw new IdentityInFlightConflictException();
        }
    }

    private const string BiometricInFlightUniqueIndex = "uq_biometric_validations_inflight_doc_norm";

    /// <summary>HU #13246 — a lo sumo una validación en vuelo por mandatario (DDL 129).</summary>
    private const string BiometricInFlightMandatarioIndex = "uq_biometric_validations_inflight_mandate_signer";

    /// <summary>HU #14044 — a lo sumo una validación en vuelo por (solicitud, rol, documento) del portal (DDL 160).</summary>
    private const string BiometricInFlightPortalIndex = "uq_biometric_validations_inflight_portal";

    private static bool IsBiometricInFlightUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException pg
        && pg.SqlState == PostgresErrorCodes.UniqueViolation
        && (string.Equals(pg.ConstraintName, BiometricInFlightUniqueIndex, StringComparison.Ordinal)
            || string.Equals(pg.ConstraintName, BiometricInFlightMandatarioIndex, StringComparison.Ordinal)
            || string.Equals(pg.ConstraintName, BiometricInFlightPortalIndex, StringComparison.Ordinal));

    /// <summary>HU #11029 — ver <see cref="IProcedureInstanceRepository.ResetTracking"/>.</summary>
    public void ResetTracking() => db.ChangeTracker.Clear();

    /// <summary>HU #12797 — ver <see cref="IProcedureInstanceRepository.IsConcurrencyConflict"/>.</summary>
    public bool IsConcurrencyConflict(Exception ex) => ex is DbUpdateConcurrencyException;

    /// <summary>HU #13265 — ver <see cref="IProcedureInstanceRepository.IsFlitoFirstWinsConflict"/>.</summary>
    public bool IsFlitoFirstWinsConflict(Exception ex) => ExternalAttachmentFirstWins.Is(ex);

    /// <summary>HU #15249 — ver <see cref="IProcedureInstanceRepository.IsConcurrentWriteConflict"/>.</summary>
    public bool IsConcurrentWriteConflict(Exception ex) =>
        ex is DbUpdateConcurrencyException
        || ex is DbUpdateException
        {
            InnerException: PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation,
            },
        };

    /// <summary>HU #12797 (F2) — ver <see cref="IProcedureInstanceRepository.TryDeferUntilTransactionEnds"/>.</summary>
    public bool TryDeferUntilTransactionEnds(Action alConfirmar, Action? alRevertir = null)
    {
        ArgumentNullException.ThrowIfNull(alConfirmar);
        return db.AccionesPostTransaccion.TryDiferir(
            db.Database.CurrentTransaction?.TransactionId,
            () =>
            {
                alConfirmar();
                return Task.CompletedTask;
            },
            alRevertir is null
                ? null
                : () =>
                {
                    alRevertir();
                    return Task.CompletedTask;
                });
    }

    // N 03 (RNF01) — commit con guarda de concurrencia optimista: row_version es concurrency
    // token (lo incrementa el trigger tr_procedure_instances_row_version); si otro proceso
    // transicionó la instancia entre carga y commit, EF lanza DbUpdateConcurrencyException y
    // aquí se traduce a false SIN efectos parciales (Application no referencia EF).
    public async Task<bool> SaveChangesWithConcurrencyGuardAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            RegistrarConflicto(ex);
            return false;
        }
    }

    public async Task<(Guid? Ocupado, bool Conflicto)> SaveChangesWithConcurrencyGuardIfVehicleFreeAsync(
        Guid tenantId, VehiculoLlave llave, Guid instanceId, bool cuentanBorradores, CancellationToken ct = default)
    {
        try
        {
            var ocupado = await ConVehiculoLibreAsync(tenantId, llave, instanceId, preparar: null, ct, cuentanBorradores);
            if (ocupado is not null)
                db.ChangeTracker.Clear();
            return (ocupado, false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            RegistrarConflicto(ex);
            return (null, true);
        }
    }

    // Bug #13194 — antes se tragaba sin rastro y un 409 «conflicto_concurrencia» persistente no era
    // diagnosticable. Solo tipo de entidad e id (sin valores: pueden llevar PII).
    private void RegistrarConflicto(DbUpdateConcurrencyException ex)
    {
        foreach (var entry in ex.Entries)
        {
            var id = entry.Metadata.FindPrimaryKey()?.Properties
                .Select(p => entry.Property(p.Name).CurrentValue?.ToString())
                .FirstOrDefault() ?? "?";
            LogConflictoConcurrencia(_logger, entry.Metadata.ClrType.Name, id);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Conflicto de concurrencia optimista al guardar {Entidad} {EntidadId}: el guardado se descartó (row_version desactualizado u otro escritor).")]
    private static partial void LogConflictoConcurrencia(ILogger logger, string entidad, string entidadId);

    public async Task<(IReadOnlyList<ProcedureInstanceStatusHistoryEntry> Items, int Total)?> GetStatusHistoryPageAsync(
        Guid id, Guid tenantId, int skip, int take, CancellationToken ct)
    {
        var exists = await db.ProcedureInstances.AsNoTracking()
            .AnyAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);
        if (!exists)
            return null;

        var query = db.ProcedureInstanceStatusHistories.AsNoTracking()
            .Where(h => h.ProcedureInstanceId == id && h.TenantId == tenantId);

        var total = await query.CountAsync(ct);

        // Left join a identity.users vía subconsulta (se traduce a LEFT JOIN LATERAL y funciona
        // igual con el provider InMemory de los tests). Desempate por Id para orden determinista
        // cuando dos transiciones comparten changed_at (p. ej. borrador→preparado→entregado del submit).
        var items = await query
            .OrderByDescending(h => h.ChangedAt)
            .ThenByDescending(h => h.Id)
            .Skip(skip)
            .Take(take)
            .Select(h => new ProcedureInstanceStatusHistoryEntry(
                h.Id,
                h.FromStatus,
                h.ToStatus,
                h.ChangedAt,
                h.ChangedBy,
                db.Users.Where(u => u.Id == h.ChangedBy).Select(u => u.DisplayName).FirstOrDefault(),
                h.Reason)
            {
                Metadata = h.Metadata,
            })
            .ToListAsync(ct);

        // HU #12184 — la compañía de quien movió cada estado, en DOS consultas para toda la página
        // (no una por fila). Va después de materializar y no dentro de la proyección: resolver el
        // tenant efectivo exige un fallback (`home_tenant_id` y, si falta, la asignación de rol más
        // antigua) que anidado en el SELECT dependería de cómo cada provider traduzca el `??`.
        var companias = await ResolveCompaniasDeUsuariosAsync(
            items.Where(i => i.ChangedByUserId is not null).Select(i => i.ChangedByUserId!.Value).ToList(), ct);

        var conCompania = items
            .Select(i => i.ChangedByUserId is { } uid && companias.TryGetValue(uid, out var compania)
                ? i with { ChangedByCompania = compania }
                : i)
            .ToList();

        // Bug #14820 — correo de quien movió cada estado, en una consulta para toda la página.
        var idsConUsuario = items.Where(i => i.ChangedByUserId is not null).Select(i => i.ChangedByUserId!.Value).Distinct().ToList();
        var correos = idsConUsuario.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(u => idsConUsuario.Contains(u.Id) && u.Email != null && u.Email != "")
                .ToDictionaryAsync(u => u.Id, u => u.Email, ct);
        var conCorreo = conCompania
            .Select(i => i.ChangedByUserId is { } uid && correos.TryGetValue(uid, out var correo)
                ? i with { ChangedByEmail = correo }
                : i)
            .ToList();

        return (conCorreo, total);
    }

    /// <summary>
    /// HU #12184 — razón social de la compañía de cada usuario indicado.
    ///
    /// <para>El tenant EFECTIVO de un usuario es su <c>HomeTenantId</c> y, si falta, el de su
    /// asignación de rol activa más antigua: mismo criterio que <c>UserRoleAssignmentRepository</c>
    /// y que el emisor del JWT. Mirar solo <c>home_tenant_id</c> dejaría sin compañía a usuarios
    /// legítimos que no lo tienen.</para>
    ///
    /// <para>Los usuarios sin compañía resoluble se omiten del mapa; el historial los muestra sin
    /// ella en vez de inventarle una.</para>
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, string>> ResolveCompaniasDeUsuariosAsync(
        List<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();

        var distinct = userIds.Distinct().ToList();

        var homes = await db.Users.AsNoTracking()
            .Where(u => distinct.Contains(u.Id))
            .Select(u => new { u.Id, u.HomeTenantId })
            .ToListAsync(ct);

        var sinHome = homes.Where(h => h.HomeTenantId is null).Select(h => h.Id).ToList();

        var asignaciones = sinHome.Count == 0
            ? []
            : await db.UserRoleAssignments.AsNoTracking()
                .Where(a => sinHome.Contains(a.UserId) && a.DeletedAt == null)
                .OrderBy(a => a.AssignedAt)
                .Select(a => new { a.UserId, a.TenantId })
                .ToListAsync(ct);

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
        var razones = await db.Tenants.AsNoTracking()
            .Where(t => tenantIds.Contains(t.Id))
            .Select(t => new { t.Id, t.LegalName })
            .ToListAsync(ct);

        var razonPorTenant = razones.ToDictionary(r => r.Id, r => r.LegalName);

        var resultado = new Dictionary<Guid, string>();
        foreach (var (userId, tenantId) in tenantPorUsuario)
        {
            if (razonPorTenant.TryGetValue(tenantId, out var razon) && !string.IsNullOrWhiteSpace(razon))
                resultado[userId] = razon;
        }

        return resultado;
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
    /// HU #14173 — eventos dato_modificado de la instancia, más reciente primero, con nombre y
    /// compañía del actor resueltos igual que GetStatusHistoryPageAsync. Incluye filas de borrador.
    /// HU #14180 — proyecta además, una sola vez, los actos ya guardados (reasignación, reenvío,
    /// revocatoria). No escribe otro evento. Devuelve null si la instancia no existe en el tenant
    /// (mismo criterio que GetStatusHistoryPageAsync). Si el payload de un dato_modificado está roto,
    /// omite esa fila sin lanzar ni loguear el payload (puede traer nombre, documento, placa).
    /// El tiempo se conserva en UTC; no se convierte a hora Colombia.
    /// </summary>
    public async Task<(IReadOnlyList<ProcedureInstanceModificacionEntry> Items, int Total)?> GetModificacionesPageAsync(
        Guid id, Guid tenantId, int skip, int take, CancellationToken ct)
    {
        // Mismo predicado de existencia que GetStatusHistoryPageAsync.
        var exists = await db.ProcedureInstances.AsNoTracking()
            .AnyAsync(x => x.Id == id && x.TenantId == tenantId && x.DeletedAt == null, ct);
        if (!exists)
            return null;

        // Se leen todos los tipos de la línea y se deduplica antes de paginar: un acto y su
        // dato_modificado espejo no pueden caer en páginas distintas y contarse dos veces.
        var tipos = StatusHistoryModificacionLectura.Tipos();
        var raw = await db.ProcedureInstanceEvents.AsNoTracking()
            .Where(e => e.ProcedureInstanceId == id && e.TenantId == tenantId && tipos.Contains(e.Tipo))
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => new { e.Id, e.Tipo, e.CreatedAt, e.CreatedBy, e.Payload })
            .ToListAsync(ct);

        // HU #15252 — solo el Super Admin ve el id y el nombre de una versión anterior.
        var ocultacion = new OcultacionDocumentos(
            acceso?.Permitido == true, await LeerVersionesAnterioresAsync(db, id, tenantId, ct).ConfigureAwait(false));

        var projected = new List<StatusHistoryModificacionLectura.Fila>(raw.Count);
        foreach (var row in raw)
        {
            if (StatusHistoryModificacionLectura.TryProject(
                    row.Tipo, row.Id, row.CreatedAt, row.CreatedBy, row.Payload, out var fila, ocultacion))
                projected.Add(fila);
        }

        await CompletarNotasDeLaSolicitudAsync(db, id, projected, ct).ConfigureAwait(false);

        var deduped = StatusHistoryModificacionLectura.Dedup(projected);
        var total = deduped.Count;
        var page = deduped.Skip(skip).Take(take).ToList();
        if (page.Count == 0)
            return ([], total);

        // Resolver nombre y compañía en batch — mismo criterio que GetStatusHistoryPageAsync.
        var userIds = page
            .Where(p => p.CreatedBy is not null)
            .Select(p => p.CreatedBy!.Value)
            .Distinct()
            .ToList();

        var names = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.DisplayName })
                .ToListAsync(ct))
                .Where(r => !string.IsNullOrWhiteSpace(r.DisplayName))
                .ToDictionary(r => r.Id, r => r.DisplayName);

        var companias = await ResolveCompaniasDeUsuariosAsync(userIds, ct);

        // Bug #14820 — correo de quien hizo cada cambio de dato, en una consulta para la página.
        var correos = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id) && u.Email != null && u.Email != "")
                .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

        var items = page
            .Select(p =>
            {
                var nombre = p.CreatedBy is { } uid1 && names.TryGetValue(uid1, out var n) ? n : null;
                var compania = p.CreatedBy is { } uid2 && companias.TryGetValue(uid2, out var co) ? co : null;
                return new ProcedureInstanceModificacionEntry(
                    p.Id,
                    p.Etiqueta,
                    p.Campo,
                    p.Anterior,
                    p.Nuevo,
                    p.ChangedAt,
                    p.CreatedBy,
                    StatusHistoryModificacionLectura.NombreActor(p.Campo, p.CreatedBy, nombre),
                    StatusHistoryModificacionLectura.CompaniaActor(p.Campo, p.CreatedBy, compania),
                    p.Documento,
                    Motivo: p.Motivo,
                    ChangedByEmail: p.CreatedBy is { } uid3 && correos.TryGetValue(uid3, out var correo) ? correo : null,
                    ActorRol: p.ActorRol);
            })
            .ToList();

        return (items, total);
    }

    public Task<VersionesAnterioresDelTramite> GetVersionesAnterioresAsync(
        Guid id, Guid tenantId, CancellationToken ct = default) =>
        LeerVersionesAnterioresAsync(db, id, tenantId, ct);

    /// <summary>
    /// HU #15252 — compartida con el detalle del organismo (<c>OtClientProcedureRepository</c>), que ya acotó el trámite
    /// por su concesión y no filtra por tenant.
    /// </summary>
    internal static async Task<VersionesAnterioresDelTramite> LeerVersionesAnterioresAsync(
        FlitDbContext db, Guid id, Guid? tenantId, CancellationToken ct)
    {
        var enAlmacen = await db.ProcedureInstanceAttachmentVersions.AsNoTracking()
            .Where(v => v.ProcedureInstanceId == id && (tenantId == null || v.TenantId == tenantId))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var adjuntos = await db.ProcedureInstanceAttachments.AsNoTracking()
            .Where(a => a.ProcedureInstanceId == id && (tenantId == null || a.TenantId == tenantId))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        IReadOnlyList<ProcedureInstanceAttachmentVersion> historicos = [];
        if (adjuntos.Any(a => a.IsHistorico))
        {
            var eventos = await db.ProcedureInstanceEvents.AsNoTracking()
                .Where(e => e.ProcedureInstanceId == id && (tenantId == null || e.TenantId == tenantId)
                    && e.Tipo == AdminCargarDocumentoHandler.EventoTipo)
                .Select(e => new { e.Payload, e.CreatedAt, e.CreatedBy })
                .ToListAsync(ct)
                .ConfigureAwait(false);
            historicos = VersionesDeHistoricos.Derivar(
                adjuntos, enAlmacen, eventos.Select(e => ((string?)e.Payload, e.CreatedAt, e.CreatedBy)));
        }

        var reservados = historicos.Select(v => v.Id).ToHashSet();
        return new VersionesAnterioresDelTramite(
            [.. enAlmacen, .. historicos],
            adjuntos.Where(a => !reservados.Contains(a.Id)).Select(a => a.Filename).ToList());
    }

    public async Task<IReadOnlyList<ProcedureStateChangeEmailDispatch>?> ListEmailDispatchesAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct = default)
    {
        var exists = await db.ProcedureInstances.AsNoTracking()
            .AnyAsync(x => x.Id == instanceId && x.TenantId == tenantId && x.DeletedAt == null, ct);
        if (!exists)
            return null;

        return await db.ProcedureStateChangeEmailDispatches.AsNoTracking()
            .Where(d => d.ProcedureInstanceId == instanceId && d.TenantId == tenantId)
            .OrderByDescending(d => d.QueuedAt)
            .ThenBy(d => d.RecipientRole)
            .ThenBy(d => d.RecipientKind)
            .ToListAsync(ct);
    }

    public Task<string?> GetUserDisplayNameAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct);

    // HU #10872 (AC1) — field values lean para callers que transicionan a subsanación sin cargar el
    // grafo completo del wizard (p. ej. ConsultarEstadoQuipuxHandler).
    public async Task<IReadOnlyList<ProcedureInstanceFieldValue>> GetFieldValuesAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct) =>
        await db.ProcedureInstanceFieldValues.AsNoTracking()
            .Where(f => f.ProcedureInstanceId == instanceId && f.TenantId == tenantId)
            .ToListAsync(ct);

    // Baseline del diff de re-radicación: metadata MÁS RECIENTE que trae fieldSnapshot
    // (activación de subsanación, observación OT, o legado to_status='subsanacion').
    // Metadata es jsonb: NO usar string.Contains en LINQ (EF emite LIKE/`~~` sobre jsonb →
    // Postgres 42883). Se traen candidatos recientes y el filtro "fieldSnapshot" es en memoria.
    public async Task<string?> GetLatestSubsanacionMetadataAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct)
    {
        // Fuente primaria: la columna de la instancia, que es donde escribe la activación de la
        // subsanación desde que dejó de fabricar una transición rechazado → rechazado.
        var baseline = await db.ProcedureInstances.AsNoTracking()
            .Where(i => i.Id == instanceId && i.TenantId == tenantId)
            .Select(i => i.SubsanacionBaseline)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(baseline))
            return baseline;

        // Respaldo: expedientes anteriores a la columna y observaciones de rechazo del OT/Quipux,
        // que siguen trayendo el snapshot en el metadata de su transición real.
        var candidates = await db.ProcedureInstanceStatusHistories.AsNoTracking()
            .Where(h => h.ProcedureInstanceId == instanceId
                && h.TenantId == tenantId
                && h.Metadata != null
                && (h.ToStatus == TramiteEstado.Subsanacion
                    || h.ToStatus == TramiteEstado.Rechazado))
            .OrderByDescending(h => h.ChangedAt)
            .ThenByDescending(h => h.Id)
            .Select(h => h.Metadata)
            .Take(30)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return candidates.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(m)
            && (m.Contains("fieldSnapshot", StringComparison.Ordinal)
                || SubsanacionObservation.FromJson(m)?.FieldSnapshot is not null));
    }

    // HU #10955 (AC2/AC3/AC5) — lookup de datos de contacto ya conocidos de una persona, a través de
    // TODOS sus trámites (no eliminados) del tenant. Tenant explícito en el WHERE (AC5); el actor de
    // la instancia más reciente por CreatedAt (mismo criterio de "recencia" que FindTramitesByVinAsync).
    public Task<ProcedureInstanceActor?> FindLatestActorContactAsync(
        Guid tenantId, string documentType, string documentNumber, CancellationToken ct) =>
        db.ProcedureInstanceActors.AsNoTracking()
            .Where(a => a.TenantId == tenantId
                && a.DocumentType == documentType
                && a.DocumentNumber == documentNumber
                && a.ProcedureInstance!.DeletedAt == null)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(ct);

    // HU filtrado/ordenamiento server-side del listado — ver IProcedureInstanceRepository. El WHERE y
    // el ORDER BY se resuelven ACÁ, en SQL, sobre columnas propias o denormalizadas; el grafo completo
    // (Include) se carga solo para las filas de la página ya resuelta por el motor (mismo patrón de
    // ListWithSummaryGraphAsync: AsSplitQuery + Include + Where + OrderBy + Take, con Skip agregado).
    public async Task<(IReadOnlyList<ProcedureInstance> Items, int Total)> ListWithSummaryGraphFilteredAsync(
        Guid? tenantId,
        int skip,
        int take,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        CancellationToken ct)
    {
        // AsNoTracking: lectura pura para un listado, sin intención de modificar las entidades cargadas
        // (checklist B6).
        var baseQuery = db.ProcedureInstances.AsNoTracking().Where(x => x.DeletedAt == null);
        if (tenantId is { } tid)
            baseQuery = baseQuery.Where(x => x.TenantId == tid);

        return await ListPageWithSummaryGraphAsync(baseQuery, skip, take, filter, sortBy, direction, ct);
    }

    /// <summary>
    /// Núcleo compartido de las dos sobrecargas de <c>ListWithSummaryGraphFilteredAsync</c>: recibe la
    /// consulta ya acotada por tenant y aplica filtros, conteo total, orden, grafo y página.
    /// </summary>
    private async Task<(IReadOnlyList<ProcedureInstance> Items, int Total)> ListPageWithSummaryGraphAsync(
        IQueryable<ProcedureInstance> baseQuery,
        int skip,
        int take,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        CancellationToken ct)
    {
        baseQuery = ApplyListFilters(baseQuery, filter);

        var total = await baseQuery.CountAsync(ct);

        var ordered = ApplyListSort(baseQuery, sortBy, direction);

        var items = await ordered
            .AsSplitQuery()
            // ADR-0050 — la clasificación del expediente (familia, código y nombre del trámite) se
            // deriva del tipo, así que el listado no puede proyectarse sin él: `ToSummary` lee
            // `e.Family` y sin esta carga revienta con «navegación no cargada».
            //
            // Y sus PASOS, porque desde ADR-0050 el progreso de la fila (`pasoActual/totalPasos`) y
            // `canSubmit` los computa `GetWizardStateHandler.ComputeState`, que conforma el recorrido
            // desde el catálogo del tipo. Sin los pasos, `FromCatalog` devuelve null, el estado sale
            // vacío y TODA fila del listado —de cualquier familia— reportaba `0/0` y `canSubmit:false`
            // sin que nada fallara: el listado se veía bien, solo mentía sobre el avance.
            .Include(x => x.ProcedureType).ThenInclude(t => t!.Steps).ThenInclude(s => s.Sections)
            .Include(x => x.FieldValues)
            .Include(x => x.Actors)
            .Include(x => x.Attachments)
            .Include(x => x.Commercial)
            .Include(x => x.PreflightSnapshots)
            .Include(x => x.BiometricValidations)
            .Include(x => x.Signatures)
            .Include(x => x.StatusHistory)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return (items, total);
    }

    // HU #12358 — listado consolidado de la red. Único cambio frente a la sobrecarga Guid?: el alcance
    // entra por WhereTenantInScope (conjunto vacío ⇒ cero filas, nunca «sin filtro»). Filtros, orden,
    // paginación y grafo son EXACTAMENTE los mismos (núcleo compartido arriba).
    public async Task<(IReadOnlyList<ProcedureInstance> Items, int Total)> ListWithSummaryGraphFilteredAsync(
        TenantScope scope,
        int skip,
        int take,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        CancellationToken ct)
    {
        var baseQuery = db.ProcedureInstances.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .WhereTenantInScope(scope, x => x.TenantId);

        return await ListPageWithSummaryGraphAsync(baseQuery, skip, take, filter, sortBy, direction, ct);
    }

    /// <summary>
    /// Aplica los filtros de <see cref="ProcedureInstanceListFilter"/>. VIN/placa comparan por IGUALDAD
    /// case-insensitive (<c>ToUpper() == ...</c>, mismo criterio de <see cref="FindTramitesByVinAsync"/>);
    /// vendedor/comprador/gestor por SUBCADENA con <c>ToLower().Contains(...)</c> en vez de
    /// <c>EF.Functions.ILike</c> (el patrón usado en <see cref="ApplyBiometricValidationFilters"/>) a
    /// propósito: <c>Contains</c> es traducible tanto por Npgsql (a <c>LIKE</c>, escapando comodines del
    /// término automáticamente) como por el proveedor InMemory usado en los tests de este repositorio —
    /// <c>EF.Functions.ILike</c> es específico de Npgsql y no se puede ejercitar con InMemory.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> CountByStatusFilteredAsync(
        Guid? tenantId,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        var query = db.ProcedureInstances.AsNoTracking().Where(x => x.DeletedAt == null);
        if (tenantId is { } tid)
            query = query.Where(x => x.TenantId == tid);

        return await CountByStatusAsync(query, filter, ct);
    }

    // HU #12358 — conteo por estado del universo consolidado de la red (alcance por WhereTenantInScope).
    public async Task<IReadOnlyDictionary<string, int>> CountByStatusFilteredAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        var query = db.ProcedureInstances.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .WhereTenantInScope(scope, x => x.TenantId);

        return await CountByStatusAsync(query, filter, ct);
    }

    // Pestañas del listado — conteo por familia (un GROUP BY sobre el mismo ApplyListFilters del conteo por estado).
    public async Task<IReadOnlyDictionary<string, int>> CountByFamilyFilteredAsync(
        Guid? tenantId,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        var query = db.ProcedureInstances.AsNoTracking().Where(x => x.DeletedAt == null);
        if (tenantId is { } tid)
            query = query.Where(x => x.TenantId == tid);

        return await CountByFamilyAsync(query, filter, ct);
    }

    public async Task<IReadOnlyDictionary<string, int>> CountByFamilyFilteredAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        var query = db.ProcedureInstances.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .WhereTenantInScope(scope, x => x.TenantId);

        return await CountByFamilyAsync(query, filter, ct);
    }

    private async Task<IReadOnlyDictionary<string, int>> CountByFamilyAsync(
        IQueryable<ProcedureInstance> query,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        query = ApplyListFilters(query, filter);

        // La familia vive en el tipo (ADR-0050). Un trámite sin tipo no entra a ninguna pestaña (igual que
        // AllowedFamilies en ApplyListFilters), por eso el Where evita una clave vacía.
        var conteos = await query
            .Where(x => x.ProcedureType != null)
            .GroupBy(x => x.ProcedureType!.Family.ToUpper())
            .Select(g => new { Familia = g.Key, Total = g.Count() })
            .ToListAsync(ct);

        var resultado = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in conteos)
        {
            var clave = (c.Familia ?? string.Empty).Trim().ToUpperInvariant();
            resultado[clave] = resultado.GetValueOrDefault(clave) + c.Total;
        }

        return resultado;
    }

    // HU #12361 — hijos alcanzados por las estadísticas de la red (DISTINCT tenant_id bajo el filtro).
    public async Task<IReadOnlyList<Guid>> ListTenantIdsWithMatchesAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        var query = db.ProcedureInstances.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .WhereTenantInScope(scope, x => x.TenantId);

        return await ApplyListFilters(query, filter)
            .Select(x => x.TenantId)
            .Distinct()
            .ToListAsync(ct);
    }

    // Épica #13216 (HU #13370) — selección del lote de consolidados. Reutiliza ApplyListFilters y
    // ApplyListSort tal cual (ADR-0070 D3: cero lógica de visibilidad copiada); sin Skip ni grafo.
    // Code review #13216 (Obs2): `limite` es un LIMIT en SQL después del mismo orden; null = sin límite.
    public Task<IReadOnlyList<ProcedureInstanceRef>> ListIdsFilteredAsync(
        Guid? tenantId,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        int? limite,
        CancellationToken ct) =>
        ListIdsAsync(IdsFilteredQuery(tenantId, filter), sortBy, direction, limite, ct);

    // Code review #13216 (Obs2) — el mismo predicado que ListIdsFilteredAsync, contado en SQL.
    public Task<int> CountIdsFilteredAsync(Guid? tenantId, ProcedureInstanceListFilter filter, CancellationToken ct) =>
        IdsFilteredQuery(tenantId, filter).CountAsync(ct);

    // HU #13417 — selección del lote de red: único cambio frente a la sobrecarga Guid? es el alcance, por
    // WhereTenantInScope (el mismo del listado de red de HU #12358). Filtros, orden y LIMIT idénticos.
    public Task<IReadOnlyList<ProcedureInstanceRef>> ListIdsFilteredInScopeAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        int? limite,
        CancellationToken ct) =>
        ListIdsAsync(IdsFilteredQuery(scope, filter), sortBy, direction, limite, ct);

    // HU #13417 — el mismo predicado que ListIdsFilteredInScopeAsync, contado en SQL (total del 422 de la red).
    public Task<int> CountIdsFilteredInScopeAsync(TenantScope scope, ProcedureInstanceListFilter filter, CancellationToken ct) =>
        IdsFilteredQuery(scope, filter).CountAsync(ct);

    /// <summary>Proyección, orden y <c>LIMIT</c> compartidos por las dos selecciones del lote (propia y de red).</summary>
    private async Task<IReadOnlyList<ProcedureInstanceRef>> ListIdsAsync(
        IQueryable<ProcedureInstance> query,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        int? limite,
        CancellationToken ct)
    {
        var refs = ApplyListSort(query, sortBy, direction)
            .Select(x => new ProcedureInstanceRef(x.Id, x.TenantId, x.ReferenceNumber, x.Plate));
        if (limite is { } max)
            refs = refs.Take(Math.Max(0, max));

        return await refs.ToListAsync(ct);
    }

    /// <summary>Base y filtros compartidos por <see cref="ListIdsFilteredAsync"/> y <see cref="CountIdsFilteredAsync"/>.</summary>
    private IQueryable<ProcedureInstance> IdsFilteredQuery(Guid? tenantId, ProcedureInstanceListFilter filter)
    {
        var query = db.ProcedureInstances.AsNoTracking().Where(x => x.DeletedAt == null);
        if (tenantId is { } tid)
            query = query.Where(x => x.TenantId == tid);

        return ApplyListFilters(query, filter);
    }

    /// <summary>Base y filtros de la selección de red: alcance por <c>WhereTenantInScope</c> (vacío ⇒ cero filas).</summary>
    private IQueryable<ProcedureInstance> IdsFilteredQuery(TenantScope scope, ProcedureInstanceListFilter filter)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var query = db.ProcedureInstances.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .WhereTenantInScope(scope, x => x.TenantId);

        return ApplyListFilters(query, filter);
    }

    /// <summary>Núcleo compartido de las dos sobrecargas de <c>CountByStatusFilteredAsync</c>.</summary>
    private async Task<IReadOnlyDictionary<string, int>> CountByStatusAsync(
        IQueryable<ProcedureInstance> query,
        ProcedureInstanceListFilter filter,
        CancellationToken ct)
    {
        query = ApplyListFilters(query, filter);

        // GROUP BY en SQL: se traen tantas filas como estados existan, no los expedientes. El origen
        // del rechazo entra en la clave para poder sumar aparte «rechazado desde preasignación»
        // (ADR-0059) sin una segunda consulta.
        var conteos = await query
            .GroupBy(x => new { x.Status, x.RejectedFrom })
            .Select(g => new { Estado = g.Key.Status, g.Key.RejectedFrom, Total = g.Count() })
            .ToListAsync(ct);

        // Clave normalizada a minúsculas: el vocabulario persistido lo es, pero un dato histórico con
        // otra caja no debe abrir una segunda entrada para el mismo estado.
        var resultado = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in conteos)
        {
            var clave = (c.Estado ?? string.Empty).ToLowerInvariant();
            resultado[clave] = resultado.GetValueOrDefault(clave) + c.Total;

            if (clave == TramiteEstado.Rechazado
                && string.Equals(c.RejectedFrom, TramiteEstado.Preasignacion, StringComparison.OrdinalIgnoreCase))
            {
                resultado[TramiteEstado.FiltroRechazadoPreasignacion] =
                    resultado.GetValueOrDefault(TramiteEstado.FiltroRechazadoPreasignacion) + c.Total;
            }
        }

        return resultado;
    }

    /// <summary>
    /// Opciones de filtro que salen de los datos del tenant (HU #12106).
    ///
    /// <para>Dos consultas DISTINCT sobre lo que la empresa realmente tiene, no sobre el catálogo de
    /// la plataforma: un organismo con el que nunca ha tramitado es un filtro que solo puede devolver
    /// cero. Se excluyen los borrados lógicos por el mismo motivo.</para>
    /// </summary>
    public async Task<TramitesFilterOptions> GetFilterOptionsAsync(Guid? tenantId, CancellationToken ct = default)
    {
        var baseQuery = db.ProcedureInstances.AsNoTracking().Where(x => x.DeletedAt == null);
        if (tenantId is { } tid)
            baseQuery = baseQuery.Where(x => x.TenantId == tid);

        var organismos = await baseQuery
            .SelectMany(x => x.FieldValues)
            .Where(fv => fv.FieldKey == TransitOfficeNameFieldKey
                && fv.ValueText != null && fv.ValueText != "")
            .Select(fv => fv.ValueText!)
            .Distinct()
            .OrderBy(nombre => nombre)
            .ToListAsync(ct);

        // El DISTINCT va sobre un tipo anonimo, no sobre el record: EF no sabe traducir
        // `Distinct()` de una proyeccion a un tipo con constructor y revienta en tiempo de
        // ejecucion (InMemory si lo traga, por eso no lo vieron las pruebas). El orden se hace
        // en memoria porque la lista es del tamano del catalogo de tipos, no del universo.
        var tiposCrudos = await baseQuery
            .Where(x => x.ProcedureType != null)
            .Select(x => new
            {
                x.ProcedureType!.Code,
                x.ProcedureType.Name,
                x.ProcedureType.Family,
            })
            .Distinct()
            .ToListAsync(ct);

        var tipos = tiposCrudos
            .OrderBy(t => t.Family, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t => new TramitesFilterTipoOption(t.Code, t.Name, t.Family))
            .ToList();

        var metodosPago = await baseQuery
            .Where(x => x.Commercial != null && x.Commercial.MetodoPago != null
                && x.Commercial.MetodoPago != "")
            .Select(x => x.Commercial!.MetodoPago!)
            .Distinct()
            .OrderBy(m => m)
            .ToListAsync(ct);

        // Solo para quien mira mas de una compañia. Acotado a un tenant, el filtro tendria una
        // unica opcion que no puede acotar nada.
        var companias = tenantId is null
            ? await (from x in baseQuery
                     join t in db.Tenants on x.TenantId equals t.Id
                     select new { t.Id, t.LegalName })
                .Distinct()
                .ToListAsync(ct)
            : [];

        return new TramitesFilterOptions(
            organismos,
            tipos,
            metodosPago,
            companias
                .OrderBy(c => c.LegalName, StringComparer.OrdinalIgnoreCase)
                .Select(c => new TramitesFilterCompaniaOption(c.Id, c.LegalName))
                .ToList());
    }

    // HU #12162 — reasignación de gestor. Ambos métodos consultan directamente `identity.users` /
    // `security.user_role_assignments` / `security.user_temp_suspensions` con el MISMO criterio que
    // `Flit.Modules.Security.Domain.UserRoles.IUserRoleAssignmentRepository.UserBelongsToTenantAsync`
    // (pertenencia) y que la bandera de suspensión de `GET /api/v1/security/users` (disponibilidad):
    // se ejecuta la misma consulta desde este repositorio, en vez de añadir una referencia de proyecto
    // Tramites.Application → Modules.Security.Domain solo para esto (este repositorio YA hace lecturas
    // ad hoc de identity.users — ver GetUserDisplayNamesAsync/UserExistsAsync/GetUserDisplayNameAsync).
    public async Task<GestorCandidate?> FindGestorCandidateAsync(
        Guid userId, Guid tenantId, DateTimeOffset now, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.DisplayName, u.Status, u.DeletedAt, u.HomeTenantId })
            .FirstOrDefaultAsync(ct);

        if (user is null)
            return null;

        var belongsToTenant = user.DeletedAt is null
            && (user.HomeTenantId == tenantId
                || await db.UserRoleAssignments.AsNoTracking().AnyAsync(
                    a => a.UserId == userId && a.TenantId == tenantId && a.DeletedAt == null, ct));

        var isActive = user.DeletedAt is null
            && string.Equals(user.Status, "active", StringComparison.OrdinalIgnoreCase);

        var isSuspended = await db.UserTempSuspensions.AsNoTracking().AnyAsync(
            s => s.UserId == userId && s.TenantId == tenantId && s.DeletedAt == null
                && s.StartsAt <= now && (s.EndsAt == null || s.EndsAt >= now), ct);

        return new GestorCandidate(user.Id, user.DisplayName, belongsToTenant, isActive, isSuspended);
    }

    public async Task<IReadOnlyList<GestorOption>> ListAvailableGestoresAsync(
        Guid tenantId, DateTimeOffset now, CancellationToken ct = default)
    {
        var rows = await db.Users.AsNoTracking()
            .Where(u => u.DeletedAt == null
                && u.Status == "active"
                && (u.HomeTenantId == tenantId
                    || db.UserRoleAssignments.Any(
                        a => a.UserId == u.Id && a.TenantId == tenantId && a.DeletedAt == null))
                && !db.UserTempSuspensions.Any(
                    s => s.UserId == u.Id && s.TenantId == tenantId && s.DeletedAt == null
                        && s.StartsAt <= now && (s.EndsAt == null || s.EndsAt >= now)))
            .OrderBy(u => u.DisplayName)
            .Select(u => new { u.Id, u.DisplayName, u.Email })
            .ToListAsync(ct);

        return rows.Select(r => new GestorOption(r.Id, r.DisplayName, r.Email)).ToList();
    }

    /// <summary>Clave del `field_value` con el nombre del organismo de tránsito elegido — la misma que
    /// proyecta <c>ListProcedureInstancesQuery</c> en <c>OrganismoTransito</c>.</summary>
    private const string TransitOfficeNameFieldKey = "transit_office_name";

    private IQueryable<ProcedureInstance> ApplyListFilters(
        IQueryable<ProcedureInstance> query, ProcedureInstanceListFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.Vin))
        {
            var vin = filter.Vin.Trim().ToUpperInvariant();
            query = query.Where(x => x.Vin != null && x.Vin.ToUpper() == vin);
        }

        if (!string.IsNullOrWhiteSpace(filter.Placa))
        {
            var placa = filter.Placa.Trim().ToUpperInvariant();
            query = query.Where(x => x.Plate != null && x.Plate.ToUpper() == placa);
        }

        if (!string.IsNullOrWhiteSpace(filter.Vendedor))
        {
            var term = filter.Vendedor.Trim().ToLowerInvariant();
            query = query.Where(x => x.VendedorNombre != null && x.VendedorNombre.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(filter.Comprador))
        {
            var term = filter.Comprador.Trim().ToLowerInvariant();
            query = query.Where(x => x.CompradorNombre != null && x.CompradorNombre.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(filter.Gestor))
        {
            // Gestor EFECTIVO, como la columna, la gramática y el orden (HU #12162).
            var term = filter.Gestor.Trim().ToLowerInvariant();
            query = query.Where(x => db.Users.Any(u =>
                u.Id == (x.AssignedToUserId ?? x.CreatedByUserId)
                && u.DisplayName.ToLower().Contains(term)));
        }

        if (filter.Firmado is { } firmadoCompleto)
        {
            // "Completa" = firma de compraventa FIRMADA del comprador y, si aplica (traspaso), también
            // del vendedor (la matrícula inicial no lleva compraventa, así que el vendedor no cuenta).
            // Espejo del cálculo de ListProcedureInstancesHandler.DeriveSignaturePending, pero comparado
            // contra el booleano pedido (positivo = completa) en vez de negado.
            query = query.Where(x =>
                (x.Signatures.Any(s => s.Parte == SignatureRules.ParteComprador
                        && s.DocTipo == SignatureDocTipos.Compraventa && s.Estado == SignatureEstados.Firmada)
                    && ((x.ProcedureType != null ? x.ProcedureType.Family : "") != ProcedureFamilyCodes.Traspaso
                        || x.Signatures.Any(s => s.Parte == SignatureRules.ParteVendedor
                            && s.DocTipo == SignatureDocTipos.Compraventa && s.Estado == SignatureEstados.Firmada)))
                == firmadoCompleto);
        }

        if (filter.Estados is { Count: > 0 } estados)
        {
            // OR entre estados: "todo lo que no está cerrado" es la consulta natural del gestor y son
            // varios a la vez. Se normaliza a minúsculas porque el vocabulario persistido es minúscula
            // (TramiteEstado.*) pero el query string lo teclea el cliente.
            var normalizados = estados
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim().ToLowerInvariant())
                .Distinct()
                .ToList();

            // ADR-0059 — «Rechazado preasignación» no es un status: es rechazado con rejected_from =
            // preasignacion. Se traduce aquí, en OR con los estados reales pedidos, para que la tarjeta
            // del listado se pueda pulsar como cualquier otra.
            var rechazadoPreasignacion = normalizados.Remove(TramiteEstado.FiltroRechazadoPreasignacion);
            if (rechazadoPreasignacion && normalizados.Count > 0)
            {
                query = query.Where(x =>
                    normalizados.Contains(x.Status.ToLower())
                    || (x.Status == TramiteEstado.Rechazado && x.RejectedFrom == TramiteEstado.Preasignacion));
            }
            else if (rechazadoPreasignacion)
            {
                query = query.Where(x =>
                    x.Status == TramiteEstado.Rechazado && x.RejectedFrom == TramiteEstado.Preasignacion);
            }
            else if (normalizados.Count > 0)
            {
                query = query.Where(x => normalizados.Contains(x.Status.ToLower()));
            }
        }

        if (filter.AllowedFamilies is { } familiasPermitidas)
        {
            // HU #13664 — la familia vive en el tipo (ADR-0050); vacío = ninguna familia visible.
            var familias = familiasPermitidas.Select(f => f.Trim().ToUpperInvariant()).ToList();
            query = query.Where(x => x.ProcedureType != null && familias.Contains(x.ProcedureType.Family.ToUpper()));
        }

        if (!string.IsNullOrWhiteSpace(filter.Modalidad))
        {
            // La familia vive en el TIPO (ADR-0050), no en la instancia: se compara contra la
            // navegación, igual que hace el filtro de `Firmado` para distinguir el traspaso.
            var familia = filter.Modalidad.Trim().ToUpperInvariant();
            query = query.Where(x => x.ProcedureType != null && x.ProcedureType.Family.ToUpper() == familia);
        }

        if (!string.IsNullOrWhiteSpace(filter.TipoCodigo))
        {
            var codigo = filter.TipoCodigo.Trim().ToUpperInvariant();
            query = query.Where(x => x.ProcedureType != null && x.ProcedureType.Code.ToUpper() == codigo);
        }

        if (!string.IsNullOrWhiteSpace(filter.OrganismoTransito))
        {
            // El nombre del OT no es columna de la instancia: es el `field_value` que proyecta el
            // listado. Subcadena en minúsculas, mismo criterio que vendedor/comprador/gestor.
            var ot = filter.OrganismoTransito.Trim().ToLowerInvariant();
            query = query.Where(x => x.FieldValues.Any(fv =>
                fv.FieldKey == TransitOfficeNameFieldKey
                && fv.ValueText != null
                && fv.ValueText.ToLower().Contains(ot)));
        }

        if (filter.Prioritario is { } prioritario)
            query = query.Where(x => x.Prioritario == prioritario);

        if (!string.IsNullOrWhiteSpace(filter.Busqueda))
        {
            // HU #12187 — el mismo alcance que tenía la búsqueda cuando se resolvía en el navegador,
            // más el documento de las partes: radicado, placa, VIN, nombre y documento de comprador y
            // vendedor, organismo de tránsito y razón social de la compañía.
            //
            // El RADICADO casa exacto y no por subcadena: buscar «1» por subcadena traería el 1, el
            // 10, el 11 y el 100. Desde la HU #12371 el radicado es FT1-0000012 y el término se LEE
            // como radicado (12, 0000012, FT1-0000012, ft1 12): sin prefijo casa el consecutivo, con
            // prefijo el texto canónico. Si no es un radicado, las dos variables salen nulas y ese
            // OR se apaga. La lectura es compartida con la bandeja del organismo.
            //
            // Nombre y organismo van en minúsculas y placa/VIN en mayúsculas porque así se comparan
            // ya en el resto de este método; el criterio no cambia por venir de la barra de búsqueda.
            var termino = filter.Busqueda.Trim();

            // HU #14747 — con coma el texto es una lista de IDs / placas / VIN (OR entre tramos) y
            // NO se busca por nombre, documento, organismo ni compañía. Sin coma, igual que siempre.
            if (ProcedureInstanceFiltroSql.LeerBusquedaMultivalor(termino) is { } tramos)
                query = ProcedureInstanceFiltroSql.AplicarBusquedaMultivalor(query, tramos);
            else
            {
                var enMinusculas = termino.ToLowerInvariant();
                var enMayusculas = termino.ToUpperInvariant();
                var (consecutivoBuscado, radicadoCanonico) = ProcedureInstanceFiltroSql.LeerBusquedaRadicado(termino);

                query = query.Where(x =>
                    (consecutivoBuscado != null && x.Consecutivo == consecutivoBuscado)
                    || (radicadoCanonico != null && x.ReferenceNumber.ToUpper().Replace("-", "") == radicadoCanonico)
                    || (x.Plate != null && x.Plate.ToUpper().Contains(enMayusculas))
                    || (x.Vin != null && x.Vin.ToUpper().Contains(enMayusculas))
                    || (x.CompradorNombre != null && x.CompradorNombre.ToLower().Contains(enMinusculas))
                    || (x.VendedorNombre != null && x.VendedorNombre.ToLower().Contains(enMinusculas))
                    || x.Actors.Any(a => a.DocumentNumber != null
                        && a.DocumentNumber.ToLower().Contains(enMinusculas))
                    || x.FieldValues.Any(fv => fv.FieldKey == TransitOfficeNameFieldKey
                        && fv.ValueText != null
                        && fv.ValueText.ToLower().Contains(enMinusculas))
                    || db.Tenants.Any(t => t.Id == x.TenantId
                        && t.LegalName.ToLower().Contains(enMinusculas)));
            }
        }

        if (filter.Condiciones is { Count: > 0 } condiciones)
        {
            foreach (var condicion in condiciones)
                query = ApplyCondition(query, condicion);
        }

        if (filter.CreatedFrom is { } createdFrom)
            query = query.Where(x => x.CreatedAt >= createdFrom);
        if (filter.CreatedTo is { } createdTo)
            query = query.Where(x => x.CreatedAt <= createdTo);
        if (filter.UpdatedFrom is { } updatedFrom)
            query = query.Where(x => x.UpdatedAt != null && x.UpdatedAt >= updatedFrom);
        if (filter.UpdatedTo is { } updatedTo)
            query = query.Where(x => x.UpdatedAt != null && x.UpdatedAt <= updatedTo);

        // Epic #12686 — atajo evaluado en memoria (sin firmas / sin documento / pausados).
        if (filter.IdsIncluidos is { } idsIncluidos)
        {
            var ids = idsIncluidos.ToList();
            query = query.Where(x => ids.Contains(x.Id));
        }

        // Epic #12686 — «Mis trámites»: el gestor efectivo, igual que `GestorEfectivoUserId` (COALESCE).
        if (filter.ResponsableId is { } responsable)
            query = query.Where(x => (x.AssignedToUserId ?? x.CreatedByUserId) == responsable);

        // Epic #12686 — «más de N días en gestión»: la ÚLTIMA entrada a Entregado, porque un trámite
        // rechazado y vuelto a radicar empieza a contar de nuevo. Sin historial, la radicación.
        if (filter.EntregadoAntesDe is { } corte)
        {
            query = query.Where(x => x.Status == TramiteEstado.Entregado
                && (x.StatusHistory
                        .Where(h => h.ToStatus == TramiteEstado.Entregado)
                        .Max(h => (DateTimeOffset?)h.ChangedAt)
                    ?? x.SubmittedAt) < corte);
        }

        return query;
    }


    // ── Condiciones de la gramática de Consultas (HU #12106) ──────────────────────────────────

    /// <summary>
    /// Traduce UNA condición del catálogo a <c>WHERE</c>.
    ///
    /// <para>Cada campo se escribe entero —sus cinco operadores— en vez de componer expresiones
    /// genéricas: EF necesita ver el acceso a la columna dentro del lambda, y un combinador de
    /// expresiones haría este código mucho más difícil de leer que las pocas líneas repetidas que
    /// ahorra. Lo que NUNCA se hace es construir el SQL con el texto del cliente: el identificador de
    /// campo viene de una lista cerrada y los valores viajan como parámetros.</para>
    ///
    /// <para>Un campo desconocido devuelve la consulta INTACTA en vez de lanzar: el endpoint ya
    /// rechaza con 400 lo que no está en el catálogo (HU #12106 AC5), así que llegar aquí con uno
    /// significaría que el catálogo y el traductor se desincronizaron. Silenciarlo es preferible a
    /// tumbar el listado, y la validación de arriba es la que impide que pase inadvertido.</para>
    /// </summary>
    private IQueryable<ProcedureInstance> ApplyCondition(
        IQueryable<ProcedureInstance> query, QueryCondition condicion)
    {
        var op = condicion.Operator;
        var esIdentificador = TramitesQueryFieldCatalog.IsIdentifier(condicion.FieldId);
        var valores = ProcedureInstanceFiltroSql.Normalizar(condicion, esIdentificador);

        if (ProcedureInstanceFiltroSql.EsInerte(op, valores))
            return query;

        return condicion.FieldId switch
        {
            TramitesQueryFieldCatalog.Radicado =>
                ProcedureInstanceFiltroSql.PorRadicado(query, op, valores),

            TramitesQueryFieldCatalog.Placa =>
                ProcedureInstanceFiltroSql.PorPlaca(query, op, valores),

            TramitesQueryFieldCatalog.Vin =>
                ProcedureInstanceFiltroSql.PorVin(query, op, valores),

            // Comprador y vendedor buscan por NOMBRE y por DOCUMENTO, como anuncia el catálogo. El
            // nombre está denormalizado en la instancia (lo mantiene un trigger) pero el documento no:
            // vive en los actores, así que esa mitad va por EXISTS sobre `Actors`.
            TramitesQueryFieldCatalog.Comprador => ProcedureInstanceFiltroSql.PorActor(
                query, op, valores, ProcedureInstanceFiltroSql.ActorTipoComprador),

            TramitesQueryFieldCatalog.Vendedor => ProcedureInstanceFiltroSql.PorActor(
                query, op, valores, ProcedureInstanceFiltroSql.ActorTipoVendedor),

            // El nombre del organismo no es columna de la instancia: es el `field_value` que proyecta
            // el listado. Mismo EXISTS que ya usa el filtro suelto de organismo.
            TramitesQueryFieldCatalog.Organismo => op switch
            {
                QueryOperator.EsAlguno => query.Where(x => x.FieldValues.Any(fv =>
                    fv.FieldKey == TransitOfficeNameFieldKey && fv.ValueText != null
                    && valores.Contains(fv.ValueText.ToUpper()))),
                QueryOperator.NoEsNinguno => query.Where(x => !x.FieldValues.Any(fv =>
                    fv.FieldKey == TransitOfficeNameFieldKey && fv.ValueText != null
                    && valores.Contains(fv.ValueText.ToUpper()))),
                QueryOperator.Contiene => ProcedureInstanceFiltroSql.ContieneAlguno(query, valores, v => x =>
                    x.FieldValues.Any(fv =>
                        fv.FieldKey == TransitOfficeNameFieldKey && fv.ValueText != null
                        && fv.ValueText.ToUpper().Contains(v))),
                QueryOperator.EstaVacio => query.Where(x => !x.FieldValues.Any(fv =>
                    fv.FieldKey == TransitOfficeNameFieldKey && fv.ValueText != null && fv.ValueText != "")),
                QueryOperator.NoEstaVacio => query.Where(x => x.FieldValues.Any(fv =>
                    fv.FieldKey == TransitOfficeNameFieldKey && fv.ValueText != null && fv.ValueText != "")),
                _ => query,
            },

            TramitesQueryFieldCatalog.TipoTramite =>
                ProcedureInstanceFiltroSql.PorTipoTramite(query, op, valores),

            TramitesQueryFieldCatalog.Estado => op switch
            {
                QueryOperator.EsAlguno => query.Where(x => valores.Contains(x.Status.ToUpper())),
                QueryOperator.NoEsNinguno => query.Where(x => !valores.Contains(x.Status.ToUpper())),
                _ => query,
            },

            // Gestor = quien creó el trámite. El nombre vive en `identity.users` y NO se denormaliza
            // (ver Ddl/47-tramites-campos-busqueda.sql), así que va por subconsulta correlacionada.
            // Gestor EFECTIVO, no quien radicó: `AssignedToUserId ?? CreatedByUserId`, la misma regla
            // que muestra la columna desde la HU #12162 (ver `ProcedureInstance.GestorEfectivoUserId`).
            // Escrita aquí con el `??` porque una propiedad calculada no se traduce a SQL; Npgsql lo
            // resuelve con COALESCE. Mientras esto miró solo a `CreatedByUserId`, filtrar por el
            // nombre del nuevo responsable no encontraba el trámite, y filtrar por el anterior
            // devolvía una fila que en pantalla mostraba a otra persona.
            TramitesQueryFieldCatalog.Gestor => op switch
            {
                QueryOperator.EsAlguno => query.Where(x => db.Users.Any(u =>
                    u.Id == (x.AssignedToUserId ?? x.CreatedByUserId)
                    && valores.Contains(u.DisplayName.ToUpper()))),
                QueryOperator.NoEsNinguno => query.Where(x => !db.Users.Any(u =>
                    u.Id == (x.AssignedToUserId ?? x.CreatedByUserId)
                    && valores.Contains(u.DisplayName.ToUpper()))),
                QueryOperator.Contiene => ProcedureInstanceFiltroSql.ContieneAlguno(query, valores, v => x =>
                    db.Users.Any(u =>
                        u.Id == (x.AssignedToUserId ?? x.CreatedByUserId)
                        && u.DisplayName.ToUpper().Contains(v))),
                // "Sin gestor" no es una columna nula —el id efectivo siempre trae valor, porque cae
                // a `CreatedByUserId`— sino un usuario que ya no se puede resolver, que es justo
                // cuando la fila muestra "—".
                QueryOperator.EstaVacio => query.Where(x =>
                    !db.Users.Any(u => u.Id == (x.AssignedToUserId ?? x.CreatedByUserId))),
                QueryOperator.NoEstaVacio => query.Where(x =>
                    db.Users.Any(u => u.Id == (x.AssignedToUserId ?? x.CreatedByUserId))),
                _ => query,
            },

            TramitesQueryFieldCatalog.Fuente => ApplyFuente(query, op, valores),

            // Feature #12276 (HU #12312) — resuelve en SQL sobre el universo completo, no sobre la
            // página, y solo con las columnas runt_* del trámite (sin join a los intentos).
            TramitesQueryFieldCatalog.ConfirmadoRunt => op == QueryOperator.EsAlguno
                ? ApplyConfirmadoRunt(query, valores)
                : query,

            // Firma ELECTRÓNICA de la compraventa completa. Mismo cálculo que el filtro suelto
            // `Firmado`, del que este campo es el sucesor con nombre honesto.
            TramitesQueryFieldCatalog.FirmaCompraventa => op == QueryOperator.EsAlguno
                ? ApplyFirmaCompraventa(query, valores)
                : query,

            // Booleanos de columna: el catalogo solo les da `es alguno`, y con las dos opciones
            // marcadas la condicion no acota nada (es la lista entera), asi que se deja pasar.
            TramitesQueryFieldCatalog.Prioritario => ProcedureInstanceFiltroSql.Booleano(
                query, op, valores,
                verdadero: q => q.Where(x => x.Prioritario),
                falso: q => q.Where(x => !x.Prioritario)),
            TramitesQueryFieldCatalog.EnSubsanacion => ProcedureInstanceFiltroSql.Booleano(
                query, op, valores,
                verdadero: q => q.Where(x => x.SubsanacionActiva),
                falso: q => q.Where(x => !x.SubsanacionActiva)),

            // Las dos marcas del listado (HU #12199). No son columna: cada una es la disyunción de
            // sus DOS disparadores, así que el «No» se construye negando la misma expresión y no con
            // una condición propia — dos expresiones separadas se irían apartando.
            TramitesQueryFieldCatalog.Prenda => ProcedureInstanceFiltroSql.Booleano(
                query, op, valores,
                verdadero: q => q.Where(ProcedureInstanceFiltroSql.TienePrenda(db)),
                falso: q => q.Where(ProcedureInstanceFiltroSql.Negar(
                    ProcedureInstanceFiltroSql.TienePrenda(db)))),
            TramitesQueryFieldCatalog.Transformacion => ProcedureInstanceFiltroSql.Booleano(
                query, op, valores,
                verdadero: q => q.Where(ProcedureInstanceFiltroSql.TieneTransformacion),
                falso: q => q.Where(ProcedureInstanceFiltroSql.Negar(
                    ProcedureInstanceFiltroSql.TieneTransformacion))),

            // El metodo de pago vive en la fila comercial, que es opcional: un tramite sin datos
            // comerciales no tiene metodo, y por eso "no es ninguno" tiene que dejarlo pasar.
            TramitesQueryFieldCatalog.MetodoPago => op switch
            {
                QueryOperator.EsAlguno => query.Where(x =>
                    x.Commercial != null && x.Commercial.MetodoPago != null
                    && valores.Contains(x.Commercial.MetodoPago.ToUpper())),
                QueryOperator.NoEsNinguno => query.Where(x =>
                    x.Commercial == null || x.Commercial.MetodoPago == null
                    || !valores.Contains(x.Commercial.MetodoPago.ToUpper())),
                _ => query,
            },

            // La compañía se compara por identificador, no por razón social: dos empresas pueden
            // renombrarse y el nombre no es clave de nada.
            TramitesQueryFieldCatalog.Compania =>
                ProcedureInstanceFiltroSql.PorTenant(query, op, valores),

            _ => query,
        };
    }

    /// <summary>
    /// Fuente: no es una columna, se deriva de <c>Origin</c> e <c>IsMigrated</c> con la MISMA
    /// precedencia que <c>TramiteFuente.Desde</c> —la migración gana sobre el origen operativo—. Si
    /// esa precedencia cambia allí, esta traducción deja de coincidir con lo que muestra la columna.
    /// </summary>
    /// <summary>
    /// Espejo en SQL de <c>RuntConfirmedColumn.Derive</c>: SÍ = aprobado con <c>runt_confirmed_at</c>;
    /// NO = aprobado sin confirmar y con intentos o marca; No consultado = aprobado sin nada. Con las
    /// tres opciones marcadas equivale a «aprobados», que es el universo donde la columna existe.
    /// </summary>
    private static IQueryable<ProcedureInstance> ApplyConfirmadoRunt(
        IQueryable<ProcedureInstance> query, List<string> valores)
    {
        var yes = valores.Contains(RuntConfirmedColumn.Yes.ToUpperInvariant());
        var no = valores.Contains(RuntConfirmedColumn.No.ToUpperInvariant());
        var notConsulted = valores.Contains(RuntConfirmedColumn.NotConsulted.ToUpperInvariant());
        if (!yes && !no && !notConsulted)
            return query;

        return query.Where(x => x.Status == TramiteEstado.Aprobado && (
            (yes && x.RuntConfirmedAt != null)
            || (no && x.RuntConfirmedAt == null && (x.RuntAttempts > 0 || x.RuntFlag != null))
            || (notConsulted && x.RuntConfirmedAt == null && x.RuntAttempts == 0 && x.RuntFlag == null)));
    }

    private static IQueryable<ProcedureInstance> ApplyFuente(
        IQueryable<ProcedureInstance> query, string op, List<string> valores)
    {
        var migrado = valores.Contains(TramiteFuente.Migrado.ToUpperInvariant());
        var integracion = valores.Contains(TramiteFuente.Integracion.ToUpperInvariant());
        var dashboard = valores.Contains(TramiteFuente.Dashboard.ToUpperInvariant());
        var ict = TramiteFuente.OriginIct.ToUpperInvariant();

        return op switch
        {
            QueryOperator.EsAlguno => query.Where(x =>
                (migrado && x.IsMigrated)
                || (integracion && !x.IsMigrated && x.Origin != null && x.Origin.ToUpper() == ict)
                || (dashboard && !x.IsMigrated && (x.Origin == null || x.Origin.ToUpper() != ict))),
            QueryOperator.NoEsNinguno => query.Where(x => !(
                (migrado && x.IsMigrated)
                || (integracion && !x.IsMigrated && x.Origin != null && x.Origin.ToUpper() == ict)
                || (dashboard && !x.IsMigrated && (x.Origin == null || x.Origin.ToUpper() != ict)))),
            _ => query,
        };
    }

    /// <summary>
    /// «Completa» = firma de compraventa FIRMADA del comprador y, si es traspaso, también del
    /// vendedor (la matrícula inicial no lleva compraventa). Espejo de
    /// <c>ListProcedureInstancesHandler.DeriveSignaturePending</c>.
    /// </summary>
    private static IQueryable<ProcedureInstance> ApplyFirmaCompraventa(
        IQueryable<ProcedureInstance> query, List<string> valores)
    {
        // Booleano de un solo valor: pedir "sí" y "no" a la vez no acota nada.
        if (valores.Count != 1)
            return query;

        var completa = valores[0] == "TRUE";
        return query.Where(x =>
            (x.Signatures.Any(s => s.Parte == SignatureRules.ParteComprador
                    && s.DocTipo == SignatureDocTipos.Compraventa && s.Estado == SignatureEstados.Firmada)
                && ((x.ProcedureType != null ? x.ProcedureType.Family : "") != ProcedureFamilyCodes.Traspaso
                    || x.Signatures.Any(s => s.Parte == SignatureRules.ParteVendedor
                        && s.DocTipo == SignatureDocTipos.Compraventa && s.Estado == SignatureEstados.Firmada)))
            == completa);
    }

    /// <summary>
    /// Aplica el <c>ORDER BY</c> ya resuelto contra la lista blanca (<see cref="ProcedureInstanceSortBy"/>).
    /// Todas las ramas desempatan por <c>Id</c> para que la paginación sea DETERMINISTA (sin esto, filas
    /// con el mismo valor de orden —p. ej. muchos VIN nulos— podrían repetirse o saltarse entre páginas).
    /// "Gestor" ordena por el <c>DisplayName</c> resuelto vía subconsulta correlacionada a
    /// <c>identity.users</c> (no se denormaliza — ver justificación en Ddl/47-tramites-campos-busqueda.sql).
    /// </summary>
    private IOrderedQueryable<ProcedureInstance> ApplyListSort(
        IQueryable<ProcedureInstance> query, ProcedureInstanceSortBy sortBy, SortDirection direction)
    {
        var descending = direction == SortDirection.Descending;
        return sortBy switch
        {
            ProcedureInstanceSortBy.Vin => descending
                ? query.OrderByDescending(x => x.Vin).ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.Vin).ThenBy(x => x.Id),
            ProcedureInstanceSortBy.Placa => descending
                ? query.OrderByDescending(x => x.Plate).ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.Plate).ThenBy(x => x.Id),
            ProcedureInstanceSortBy.Vendedor => descending
                ? query.OrderByDescending(x => x.VendedorNombre).ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.VendedorNombre).ThenBy(x => x.Id),
            // Mismo patron que Gestor: subconsulta correlacionada. El nombre del organismo no es
            // columna de la instancia, vive en `field_values` bajo `transit_office_name`.
            ProcedureInstanceSortBy.Organismo => descending
                ? query.OrderByDescending(x => x.FieldValues
                        .Where(fv => fv.FieldKey == TransitOfficeNameFieldKey)
                        .Select(fv => fv.ValueText).FirstOrDefault())
                    .ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.FieldValues
                        .Where(fv => fv.FieldKey == TransitOfficeNameFieldKey)
                        .Select(fv => fv.ValueText).FirstOrDefault())
                    .ThenBy(x => x.Id),
            // La celda de "Gestor" apila la razon social y la persona: son dos datos distintos y
            // cada uno necesita su opcion de orden.
            ProcedureInstanceSortBy.Compania => descending
                ? query.OrderByDescending(x => db.Tenants.Where(t => t.Id == x.TenantId)
                        .Select(t => t.LegalName).FirstOrDefault())
                    .ThenByDescending(x => x.Id)
                : query.OrderBy(x => db.Tenants.Where(t => t.Id == x.TenantId)
                        .Select(t => t.LegalName).FirstOrDefault())
                    .ThenBy(x => x.Id),
            ProcedureInstanceSortBy.Comprador => descending
                ? query.OrderByDescending(x => x.CompradorNombre).ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.CompradorNombre).ThenBy(x => x.Id),
            ProcedureInstanceSortBy.UpdatedAt => descending
                ? query.OrderByDescending(x => x.UpdatedAt).ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.UpdatedAt).ThenBy(x => x.Id),
            ProcedureInstanceSortBy.CreatedAt => descending
                ? query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            // Por el gestor EFECTIVO, igual que la columna y el filtro (HU #12162): ordenar por quien
            // radicó dejaba la lista ordenada por un nombre que la pantalla ya no muestra.
            ProcedureInstanceSortBy.Gestor => descending
                ? query.OrderByDescending(x => db.Users
                        .Where(u => u.Id == (x.AssignedToUserId ?? x.CreatedByUserId))
                        .Select(u => u.DisplayName).FirstOrDefault())
                    .ThenByDescending(x => x.Id)
                : query.OrderBy(x => db.Users
                        .Where(u => u.Id == (x.AssignedToUserId ?? x.CreatedByUserId))
                        .Select(u => u.DisplayName).FirstOrDefault())
                    .ThenBy(x => x.Id),
            // HU #12153 / HU #12371 — el radicado se ordena por su parte NUMÉRICA (consecutivo), no
            // por el texto: FT1-0000005 va antes que FT2-0000010 porque 5 < 10, y ordenar el texto
            // agruparía por familia (todos los FT1 antes que cualquier FT2), que no es lo pedido.
            // El consecutivo es un contador global, así que el orden por antigüedad de radicación
            // es exactamente el orden numérico. Lo apoya uq_procedure_instances_consecutivo.
            ProcedureInstanceSortBy.Radicado => descending
                ? query.OrderByDescending(x => x.Consecutivo)
                       .ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.Consecutivo)
                       .ThenBy(x => x.Id),
            ProcedureInstanceSortBy.Estado => descending
                ? query.OrderByDescending(x => x.Status).ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.Status).ThenBy(x => x.Id),
            // Por el NOMBRE del tipo, no por su código: el usuario ordena por lo que lee en la celda,
            // y los códigos no siguen el mismo orden alfabético que las etiquetas.
            ProcedureInstanceSortBy.TipoTramite => descending
                ? query.OrderByDescending(x => x.ProcedureType != null ? x.ProcedureType.Name : "")
                    .ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.ProcedureType != null ? x.ProcedureType.Name : "")
                    .ThenBy(x => x.Id),
            // Fuente no es columna: se ordena por la MISMA derivación que la pinta (migrado gana sobre
            // el origen operativo), proyectada a un entero para que el orden sea estable y legible.
            ProcedureInstanceSortBy.Fuente => descending
                ? query.OrderByDescending(x => x.IsMigrated ? 2 : (x.Origin != null && x.Origin.ToUpper() == "ICT" ? 1 : 0))
                    .ThenByDescending(x => x.Id)
                : query.OrderBy(x => x.IsMigrated ? 2 : (x.Origin != null && x.Origin.ToUpper() == "ICT" ? 1 : 0))
                    .ThenBy(x => x.Id),
            // Default: mismo orden histórico de ListWithSummaryGraphAsync (prioritarios primero, luego
            // recencia), con el desempate determinista añadido.
            _ => query.OrderByDescending(x => x.Prioritario).ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
        };
    }
}

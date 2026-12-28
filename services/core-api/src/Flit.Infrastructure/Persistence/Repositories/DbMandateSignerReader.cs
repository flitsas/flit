using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.Identity;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Lecturas EF Core de mandatarios y compañías de un organismo de tránsito (ADR-0023).
/// <c>admin.mandate_signers</c> y <c>admin.mandate_signer_companies</c> se acotan en la capa
/// de aplicación por <c>transit_office_id</c>; <c>admin.tenant_transit_office_grants</c> e
/// <c>identity.tenants</c> tienen RLS por tenant y aquí se leen cross-tenant (gestión OT del
/// SuperAdmin / ot_admin) con <c>SET LOCAL row_security = off</c>, igual que
/// <see cref="DbTransitOfficeOperationalStatusReader"/>. Las fuentes se materializan por
/// separado y se combinan en memoria para comportarse igual en PostgreSQL e InMemory.
/// </summary>
internal sealed class DbMandateSignerReader : IMandateSignerReader
{
    private readonly FlitDbContext _context;
    private readonly ITransitOfficeOperationalStatusReader _otStatus;
    private readonly IdentityVigenciaPorDocumentoResolver _identityResolver;
    private readonly IEffectiveTransitOfficeListResolver? _effectiveOffices;
    private readonly IOtUserClientScopeResolver? _clientScope;
    private readonly TimeProvider _clock;

    public DbMandateSignerReader(
        FlitDbContext context,
        ITransitOfficeOperationalStatusReader? otStatus = null,
        IdentityVigenciaPorDocumentoResolver? identityResolver = null,
        IEffectiveTransitOfficeListResolver? effectiveOffices = null,
        IOtUserClientScopeResolver? clientScope = null,
        TimeProvider? clock = null)
    {
        // HU #14788 — el «hoy de Colombia» con el que vence la identidad por rango sale de un reloj inyectable.
        _clock = clock ?? TimeProvider.System;
        _context = context ?? throw new ArgumentNullException(nameof(context));

        // HU #11765 (ADR-0050) — igual patrón que DbLegalRepresentativeReader: opcionales para no romper
        // los sitios que construyen el reader directamente (tests, ~5 archivos que ni siquiera aseveran
        // IdentityStatus). Por DI llegan las implementaciones reales (ambas ya registradas).
        _otStatus = otStatus ?? new DbTransitOfficeOperationalStatusReader(context);
        _identityResolver = identityResolver
            ?? new IdentityVigenciaPorDocumentoResolver(new ProcedureInstanceRepository(context));

        // Bug #12912 — lista efectiva de OT por red (Concesión / Marca Blanca). Opcional por el mismo
        // motivo que PlateRangeRepository: los sitios que construyen el reader a mano (tests) conservan
        // el criterio previo de grant propio; por DI llega siempre la implementación real.
        _effectiveOffices = effectiveOffices;
        // Alcance de compañías del usuario OT en curso (null = todas). Solo afecta la vista del organismo.
        _clientScope = clientScope;
    }

    public Task<IReadOnlyList<MandateSignerItem>> ListByOtAsync(
        Guid transitOfficeId,
        OtCompanyVisibility visibility,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(
            async () =>
            {
                // HU #11201 — quién aplica en este organismo lo dice el puente, no la columna del
                // mandatario. Activos e inactivos (baja lógica): los inactivados siguen visibles para
                // poder reactivarlos. Se muestran primero los activos, luego por nombre.
                var idsDelOrganismo = await IdsPorOrganismoAsync(transitOfficeId, cancellationToken)
                    .ConfigureAwait(false);

                var candidatos = await _context.MandateSigners
                    .AsNoTracking()
                    .Where(s => idsDelOrganismo.Keys.Contains(s.Id) && s.DeletedAt == null)
                    .OrderByDescending(s => s.IsActive)
                    .ThenBy(s => s.FullName)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                // Un vínculo inactivo puede significar dos cosas distintas: que se retiró el organismo
                // (AC3 ⇒ ya no aplica ahí) o que se inactivó la persona (⇒ sigue visible para poder
                // reactivarla). Se distinguen por el estado del propio mandatario.
                var signers = candidatos
                    .Where(s => idsDelOrganismo[s.Id] || !s.IsActive)
                    .ToList();

                var companiesBySigner = await LoadActiveCompanyIdsBySignerAsync(
                    transitOfficeId, cancellationToken).ConfigureAwait(false);

                var officesBySigner = await LoadOfficeIdsBySignerAsync(
                    [.. signers.Select(s => s.Id)], cancellationToken).ConfigureAwait(false);

                var vigenciaBySigner = await LoadIdentityVigenciaAsync(
                    signers, cancellationToken).ConfigureAwait(false);

                var physicalBySigner = await LoadPhysicalOfficeIdsBySignerAsync(
                    [.. signers.Select(s => s.Id)], cancellationToken).ConfigureAwait(false);

                var originBySigner = await LoadOriginsAsync(
                    [.. signers.Select(s => s.Id)], transitOfficeId, null, cancellationToken).ConfigureAwait(false);
                // HU #13179b — el OT necesita las compañías asociadas (por organismo) para precargar el formulario.
                var companiesByOffice = await LoadOfficeCompaniesAsync(
                    [.. signers.Select(s => s.Id)], cancellationToken).ConfigureAwait(false);

                IReadOnlyList<MandateSignerItem> items =
                [
                    .. signers.Select(s =>
                        Project(
                            s, companiesBySigner, officesBySigner, vigenciaBySigner, physicalBySigner,
                            companiesByOffice, originBySigner)),
                ];

                if (visibility != OtCompanyVisibility.DirectOrWithReceivedProcedures)
                {
                    return items;
                }

                // Bug #12912 (Habeas Data) — vista del organismo: fuera los mandatarios cuyas compañías en
                // ESTE organismo no le son visibles (los que aplican a todas, sin compañías, se quedan), y a
                // los demás se les recortan compañías y organismos a lo que le compete.
                var visibles = (await ListOtCompaniesAsync(transitOfficeId, visibility, cancellationToken)
                        .ConfigureAwait(false))
                    .Select(c => c.CompanyTenantId)
                    .ToHashSet();

                // Alcance por usuario: las compañías ASOCIADAS fuera del alcance del usuario no se le muestran (se conservan al
                // editar; ver UpdateMandateSignerHandler). Sin restricción, todas como siempre.
                var restriccion = _clientScope is null
                    ? null
                    : await _clientScope.GetRestrictionAsync(transitOfficeId, cancellationToken).ConfigureAwait(false);
                var asociablesVisibles = restriccion;

                IReadOnlyList<MandateSignerItem> recortados =
                [
                    .. items
                        .Where(s => s.CompanyTenantIds.Count == 0 || s.CompanyTenantIds.Any(visibles.Contains))
                        .Select(s => RecortarAlOrganismo(s, transitOfficeId, visibles, asociablesVisibles)),
                ];
                return recortados;
            },
            cancellationToken);

    /// <summary>Copia del mandatario con compañías y organismos acotados a lo que ve el organismo.</summary>
    private static MandateSignerItem RecortarAlOrganismo(
        MandateSignerItem s,
        Guid transitOfficeId,
        HashSet<Guid> visibles,
        Flit.Admin.Domain.Companies.TransitOffices.OtClientRestriction? asociablesVisibles = null) =>
        new()
        {
            Id = s.Id,
            TransitOfficeId = s.TransitOfficeId,
            FullName = s.FullName,
            DocumentType = s.DocumentType,
            DocumentNumber = s.DocumentNumber,
            IntegrityHash = s.IntegrityHash,
            Email = s.Email,
            SignatureVaultId = s.SignatureVaultId,
            IdentityStatus = s.IdentityStatus,
            IdentityValidUntil = s.IdentityValidUntil,
            UserId = s.UserId,
            RegisteredAt = s.RegisteredAt,
            IsActive = s.IsActive,
            Origin = s.Origin,
            SignerModel = s.SignerModel,
            SignatureMethod = s.SignatureMethod,
            ValidityKind = s.ValidityKind,
            ValidFrom = s.ValidFrom,
            ValidTo = s.ValidTo,
            CompanyTenantIds = [.. s.CompanyTenantIds.Where(visibles.Contains)],
            TransitOfficeIds = [.. s.TransitOfficeIds.Where(id => id == transitOfficeId)],
            PhysicalSignatureOfficeIds = [.. s.PhysicalSignatureOfficeIds.Where(id => id == transitOfficeId)],
            OfficeCompanies =
            [
                .. s.OfficeCompanies
                    .Where(o => o.TransitOfficeId == transitOfficeId)
                    // HU #13179 — las asociadas son compañías de FLIT que el OT ya ve por nombre y NIT en la sección de
                    // mandatarios; no se recortan por la visibilidad de la bandeja, SÍ por el alcance de compañías del usuario.
                    .Select(o => asociablesVisibles is null
                        ? o
                        : new MandateSignerOfficeCompanies(
                            o.TransitOfficeId, [.. o.AssociatedCompanyTenantIds.Where(asociablesVisibles.Allows)])),
            ],
        };

    public Task<MandateSignerItem?> GetByIdAsync(
        Guid mandateSignerId,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(
            async () =>
            {
                var signer = await _context.MandateSigners
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.Id == mandateSignerId && s.DeletedAt == null, cancellationToken)
                    .ConfigureAwait(false);

                if (signer is null)
                {
                    return null;
                }

                var companyIds = await _context.MandateSignerCompanies
                    .AsNoTracking()
                    .Where(c => c.MandateSignerId == mandateSignerId && c.IsActive)
                    .Select(c => c.CompanyTenantId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                var officesBySigner = await LoadOfficeIdsBySignerAsync(
                    [signer.Id], cancellationToken).ConfigureAwait(false);

                var vigenciaBySigner = await LoadIdentityVigenciaAsync(
                    [signer], cancellationToken).ConfigureAwait(false);

                var physicalBySigner = await LoadPhysicalOfficeIdsBySignerAsync(
                    [signer.Id], cancellationToken).ConfigureAwait(false);

                var originBySigner = await LoadOriginsAsync([signer.Id], null, null, cancellationToken)
                    .ConfigureAwait(false);

                // Compañías asociadas vigentes por organismo: la edición con alcance por usuario las necesita para conservar
                // las que el actor no ve.
                var associatedBySigner = await LoadOfficeCompaniesAsync([signer.Id], cancellationToken)
                    .ConfigureAwait(false);

                return new MandateSignerItem
                {
                    Origin = originBySigner.GetValueOrDefault(signer.Id, MandateSignerOriginRules.Organismo),
                    Id = signer.Id,
                    TransitOfficeId = signer.TransitOfficeId ?? Guid.Empty,
                    IsFlit = signer.IsFlit,
                    OfficeCompanies = associatedBySigner.GetValueOrDefault(signer.Id, []),
                    TransitOfficeIds = officesBySigner.GetValueOrDefault(signer.Id, []),
                    PhysicalSignatureOfficeIds = physicalBySigner.GetValueOrDefault(signer.Id, []),
                    FullName = signer.FullName,
                    DocumentType = signer.DocumentType,
                    DocumentNumber = signer.DocumentNumber,
                    IntegrityHash = signer.IntegrityHash,
                    Email = signer.Email,
                    SignatureVaultId = signer.SignatureVaultId,
                    IdentityStatus = vigenciaBySigner
                        .GetValueOrDefault(signer.Id, new AdminIdentityVigencia.Resultado(
                            AdminIdentityVigencia.None, null)).Status,
                    IdentityValidUntil = vigenciaBySigner
                        .GetValueOrDefault(signer.Id, new AdminIdentityVigencia.Resultado(
                            AdminIdentityVigencia.None, null)).ValidUntil,
                    UserId = signer.UserId,
                    RegisteredAt = signer.RegisteredAt,
                    IsActive = signer.IsActive,
                    SignerModel = signer.SignerModel,
                    SignatureMethod = signer.SignatureMethod,
                    ValidityKind = signer.ValidityKind,
                    ValidFrom = signer.ValidFrom,
                    ValidTo = signer.ValidTo,
                    CompanyTenantIds = companyIds,
                };
            },
            cancellationToken);

    public Task<IReadOnlyList<MandateSignerItem>> ListByCompanyAsync(
        Guid companyTenantId,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(
            async () =>
            {
                // HU #11202 — la vista inversa: los mandatarios que esta compañía registró, en todos
                // sus organismos. Se toman los ids de las asignaciones activas; el estado de la persona
                // se decide con su propia bandera (los inactivos siguen a la vista para reactivarlos).
                var signerIds = await _context.MandateSignerCompanies
                    .AsNoTracking()
                    .Where(c => c.CompanyTenantId == companyTenantId)
                    .Select(c => c.MandateSignerId)
                    .Distinct()
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (signerIds.Count == 0)
                {
                    return [];
                }

                var signers = await _context.MandateSigners
                    .AsNoTracking()
                    .Where(s => signerIds.Contains(s.Id) && s.DeletedAt == null)
                    .OrderByDescending(s => s.IsActive)
                    .ThenBy(s => s.FullName)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                var companiesBySigner = await LoadCompanyIdsBySignerAsync(signerIds, cancellationToken)
                    .ConfigureAwait(false);
                var officesBySigner = await LoadOfficeIdsBySignerAsync(signerIds, cancellationToken)
                    .ConfigureAwait(false);
                var vigenciaBySigner = await LoadIdentityVigenciaAsync(signers, cancellationToken)
                    .ConfigureAwait(false);
                var physicalBySigner = await LoadPhysicalOfficeIdsBySignerAsync(signerIds, cancellationToken)
                    .ConfigureAwait(false);
                var companiesByOffice = await LoadOfficeCompaniesAsync(signerIds, cancellationToken)
                    .ConfigureAwait(false);

                var originBySigner = await LoadOriginsAsync(signerIds, null, companyTenantId, cancellationToken)
                    .ConfigureAwait(false);

                IReadOnlyList<MandateSignerItem> items =
                [
                    .. signers.Select(s => Project(
                        s, companiesBySigner, officesBySigner, vigenciaBySigner, physicalBySigner,
                        companiesByOffice, originBySigner)),
                ];
                return items;
            },
            cancellationToken);

    public Task<IReadOnlyList<CompanyTransitOfficeOption>> ListCompanyTransitOfficesAsync(
        Guid companyTenantId,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(
            async () =>
            {
                // Bug #12912 — la lista EFECTIVA (HU #12347): la hija de una Concesión elige entre los OT
                // de su cabeza y la red Marca Blanca entre los operables no bloqueados. Mismo criterio que
                // radicación, para no ofrecer (o negar) un organismo distinto al que luego se radica.
                var officeIds = _effectiveOffices is not null
                    ? await _effectiveOffices
                        .ListEffectiveOfficeIdsAsync(companyTenantId, cancellationToken)
                        .ConfigureAwait(false)
                    : await _context.TenantTransitOfficeGrants
                        .AsNoTracking()
                        .Where(g => g.TenantId == companyTenantId && g.IsEnabled)
                        .Select(g => g.TransitOfficeId)
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);

                if (officeIds.Count == 0)
                {
                    return [];
                }

                // Solo organismos ACTIVOS del catálogo: uno desactivado no sirve para radicar, así que
                // ofrecerlo como destino de un mandatario sería ofrecer algo inservible.
                var offices = await _context.TransitOffices
                    .AsNoTracking()
                    .Where(o => officeIds.Contains(o.Id) && o.IsActive)
                    .OrderBy(o => o.Name)
                    .Select(o => new { o.Id, o.Code, o.Name })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                var officeIdList = offices.Select(o => o.Id).ToList();
                var configs = await _context.TransitOfficeMandateConfigs
                    .AsNoTracking()
                    .Where(c => officeIdList.Contains(c.TransitOfficeId))
                    .Select(c => new { c.TransitOfficeId, c.TemplateCode, c.CustomTemplateKind })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                var renamed = await _context.MandateFormatSettings
                    .AsNoTracking()
                    .Select(s => new { s.FormatCode, s.DisplayName })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                var nameByCode = renamed.ToDictionary(
                    s => s.FormatCode,
                    s => s.DisplayName,
                    StringComparer.OrdinalIgnoreCase);

                IReadOnlyList<CompanyTransitOfficeOption> options =
                [
                    .. offices.Select(o =>
                    {
                        var cfg = configs.FirstOrDefault(c => c.TransitOfficeId == o.Id);
                        var code = MandatoSystemOfficeTemplates.ResolveTemplateCode(
                            o.Code, cfg?.TemplateCode, cfg?.CustomTemplateKind);
                        var formatName = nameByCode.TryGetValue(code, out var custom) && !string.IsNullOrWhiteSpace(custom)
                            ? custom
                            : MandatoFormatCatalog.Find(code)?.DefaultName ?? code;
                        return new CompanyTransitOfficeOption
                        {
                            TransitOfficeId = o.Id,
                            Code = o.Code,
                            Name = o.Name,
                            FormatName = formatName,
                        };
                    }),
                ];
                return options;
            },
            cancellationToken);

    public Task<IReadOnlyList<OtCompanyOption>> ListOtCompaniesAsync(
        Guid transitOfficeId,
        OtCompanyVisibility visibility,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(
            async () =>
            {
                var directGrants = await _context.TenantTransitOfficeGrants
                    .AsNoTracking()
                    .Where(g => g.TransitOfficeId == transitOfficeId)
                    .Select(g => new { g.TenantId, g.IsEnabled })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                // Bug #12912 — con el resolver, «habilitada» es pertenecer a la lista efectiva del OT
                // (HU #12347): entran las hijas de la Concesión y la red Marca Blanca aunque no tengan
                // fila de grant, y un grant propio que la red no respalda deja de contar. Los grants
                // directos inhabilitados se siguen listando (con IsEnabled = false) como antes.
                var grants = directGrants;
                if (_effectiveOffices is not null)
                {
                    var effective = (await _effectiveOffices
                        .ListEffectiveTenantIdsForOfficeAsync(transitOfficeId, cancellationToken)
                        .ConfigureAwait(false)).ToHashSet();

                    grants =
                    [
                        .. directGrants
                            .Select(g => g.TenantId)
                            .Concat(effective)
                            .Distinct()
                            .Select(id => new { TenantId = id, IsEnabled = effective.Contains(id) }),
                    ];
                }

                // Bug #12912 (Ley 1581) — vista del organismo: solo las compañías que puede ver por nombre
                // (OtVisibleCompanies) y los grants directos inhabilitados que ya listaba para mostrar su
                // estado. SuperAdmin y la propia compañía usan toda la red.
                if (visibility == OtCompanyVisibility.DirectOrWithReceivedProcedures)
                {
                    var visible = (await OtVisibleCompanies
                        .FilterAsync(
                            _context,
                            transitOfficeId,
                            [.. grants.Where(g => g.IsEnabled).Select(g => g.TenantId)],
                            cancellationToken)
                        .ConfigureAwait(false)).ToHashSet();
                    var efectivas = grants.Where(g => g.IsEnabled).Select(g => g.TenantId).ToHashSet();

                    // Alcance por usuario: el usuario del OT solo ve las compañías que se le asignaron.
                    var restriction = _clientScope is null
                        ? null
                        : await _clientScope.GetRestrictionAsync(transitOfficeId, cancellationToken).ConfigureAwait(false);
                    if (restriction is not null)
                    {
                        visible.RemoveWhere(id => !restriction.Allows(id));
                        directGrants = [.. directGrants.Where(g => restriction.Allows(g.TenantId))];
                    }

                    // Un grant directo inhabilitado solo se lista (como no habilitado) si la compañía NO
                    // puede radicar por otra vía: si está en la lista efectiva, decide la regla única
                    // (review PR #442, obs. 4a), igual que company-rules y CompanyCanUseOfficeAsync.
                    var directosInhabilitados = directGrants
                        .Where(g => !g.IsEnabled && !efectivas.Contains(g.TenantId))
                        .Select(g => g.TenantId)
                        .ToHashSet();

                    grants =
                    [
                        .. grants
                            .Where(g => visible.Contains(g.TenantId) || directosInhabilitados.Contains(g.TenantId))
                            .Select(g => new { g.TenantId, IsEnabled = visible.Contains(g.TenantId) }),
                    ];
                }

                var tenantIds = grants.Select(g => g.TenantId).Distinct().ToList();
                var tenants = await _context.Tenants
                    .AsNoTracking()
                    .Where(t => tenantIds.Contains(t.Id))
                    .Select(t => new { t.Id, t.LegalName, t.IsActive })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                var tenantById = tenants.ToDictionary(t => t.Id);

                IReadOnlyList<OtCompanyOption> options =
                [
                    .. grants
                        .Where(g => tenantById.ContainsKey(g.TenantId))
                        .Select(g =>
                        {
                            var tenant = tenantById[g.TenantId];
                            return new OtCompanyOption
                            {
                                CompanyTenantId = tenant.Id,
                                LegalName = tenant.LegalName,
                                IsActive = tenant.IsActive,
                                IsEnabled = g.IsEnabled,
                            };
                        })
                        .OrderBy(o => o.LegalName),
                ];
                return options;
            },
            cancellationToken);

    public Task<IReadOnlyList<MandateSignerCompanyResolution>> ListActiveCompanyResolutionsAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(
            async () =>
            {
                // HU #11201 — el organismo sale del puente; aquí solo cuentan los vínculos activos,
                // porque esta lectura es "quién firma hoy por cada compañía en este organismo".
                var idsDelOrganismo = await IdsPorOrganismoAsync(transitOfficeId, cancellationToken)
                    .ConfigureAwait(false);
                var activosEnElOrganismo = idsDelOrganismo
                    .Where(p => p.Value)
                    .Select(p => p.Key)
                    .ToList();

                var signers = await _context.MandateSigners
                    .AsNoTracking()
                    .Where(s => activosEnElOrganismo.Contains(s.Id) && s.IsActive && s.DeletedAt == null)
                    .Select(s => new { s.Id, s.FullName, s.IntegrityHash })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                var signerById = signers.ToDictionary(s => s.Id);

                var assignments = await _context.MandateSignerCompanies
                    .AsNoTracking()
                    .Where(c => c.TransitOfficeId == transitOfficeId && c.IsActive)
                    .Select(c => new { c.CompanyTenantId, c.MandateSignerId, c.ConfiguredByScope })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                IReadOnlyList<MandateSignerCompanyResolution> resolutions =
                [
                    .. assignments
                        .Where(a => signerById.ContainsKey(a.MandateSignerId))
                        .Select(a =>
                        {
                            var signer = signerById[a.MandateSignerId];
                            return new MandateSignerCompanyResolution
                            {
                                CompanyTenantId = a.CompanyTenantId,
                                MandateSignerId = signer.Id,
                                FullName = signer.FullName,
                                IntegrityHash = signer.IntegrityHash,
                                OriginGroup = a.ConfiguredByScope == "compania" ? "compania" : "organismo",
                            };
                        }),
                ];
                return resolutions;
            },
            cancellationToken);

    public Task<string?> GetOriginForCompanyAsync(
        Guid mandateSignerId,
        Guid companyTenantId,
        CancellationToken cancellationToken = default) =>
        ExecuteCrossTenantReadAsync(
            async () =>
            {
                var vivo = await _context.MandateSigners
                    .AsNoTracking()
                    .AnyAsync(s => s.Id == mandateSignerId && s.DeletedAt == null, cancellationToken)
                    .ConfigureAwait(false);
                if (!vivo)
                {
                    return null;
                }

                // Vínculos activos o no: el origen lo fijó quien configuró el vínculo, y una baja no lo cambia.
                var scopes = await _context.MandateSignerCompanies
                    .AsNoTracking()
                    .Where(c => c.MandateSignerId == mandateSignerId && c.CompanyTenantId == companyTenantId)
                    .Select(c => c.ConfiguredByScope)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                return scopes.Count == 0 ? null : MandateSignerOriginRules.OriginOf(scopes);
            },
            cancellationToken);

    /// <summary>
    /// HU #13134 — origen por mandatario a partir de los vínculos (activos o no) dentro del alcance de la lista:
    /// un organismo, una compañía o ninguno (todos los vínculos).
    /// </summary>
    private async Task<Dictionary<Guid, string>> LoadOriginsAsync(
        List<Guid> signerIds,
        Guid? transitOfficeId,
        Guid? companyTenantId,
        CancellationToken cancellationToken)
    {
        if (signerIds.Count == 0)
        {
            return [];
        }

        var query = _context.MandateSignerCompanies
            .AsNoTracking()
            .Where(c => signerIds.Contains(c.MandateSignerId));
        if (transitOfficeId is { } officeId)
        {
            query = query.Where(c => c.TransitOfficeId == officeId);
        }

        if (companyTenantId is { } companyId)
        {
            query = query.Where(c => c.CompanyTenantId == companyId);
        }

        var rows = await query
            .Select(c => new { c.MandateSignerId, c.ConfiguredByScope })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.MandateSignerId)
            .ToDictionary(g => g.Key, g => MandateSignerOriginRules.OriginOf(g.Select(r => r.ConfiguredByScope)));
    }

    private async Task<Dictionary<Guid, List<Guid>>> LoadActiveCompanyIdsBySignerAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken)
    {
        var rows = await _context.MandateSignerCompanies
            .AsNoTracking()
            .Where(c => c.TransitOfficeId == transitOfficeId && c.IsActive)
            .Select(c => new { c.MandateSignerId, c.CompanyTenantId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.MandateSignerId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.CompanyTenantId).ToList());
    }

    /// <summary>
    /// HU #11201 — mandatarios vinculados a un organismo, con el estado del vínculo. Se devuelven
    /// también los inactivos: el llamador decide si un vínculo inactivo significa "se retiró el
    /// organismo" o "se inactivó la persona".
    /// </summary>
    private async Task<Dictionary<Guid, bool>> IdsPorOrganismoAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken)
    {
        var rows = await _context.MandateSignerTransitOffices
            .AsNoTracking()
            .Where(o => o.TransitOfficeId == transitOfficeId)
            .Select(o => new { o.MandateSignerId, o.IsActive })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.MandateSignerId)
            .ToDictionary(g => g.Key, g => g.Any(r => r.IsActive));
    }

    /// <summary>Compañías activas de cada mandatario, sin acotar por organismo (vista de la empresa).</summary>
    private async Task<Dictionary<Guid, List<Guid>>> LoadCompanyIdsBySignerAsync(
        List<Guid> signerIds,
        CancellationToken cancellationToken)
    {
        var rows = await _context.MandateSignerCompanies
            .AsNoTracking()
            .Where(c => signerIds.Contains(c.MandateSignerId) && c.IsActive)
            .Select(c => new { c.MandateSignerId, c.CompanyTenantId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.MandateSignerId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.CompanyTenantId).Distinct().ToList());
    }

    /// <summary>Organismos ACTIVOS de cada mandatario, para pintarlos en la consola de gestión.</summary>
    /// <summary>HU #13179 — compañías asociadas (por tenant) por (mandatario, organismo).</summary>
    private async Task<Dictionary<Guid, List<MandateSignerOfficeCompanies>>> LoadOfficeCompaniesAsync(
        List<Guid> signerIds,
        CancellationToken cancellationToken)
    {
        if (signerIds.Count == 0)
        {
            return [];
        }

        var rows = await _context.MandateSignerAssociatedCompanies
            .AsNoTracking()
            .Where(x => signerIds.Contains(x.MandateSignerId) && x.IsActive)
            .Select(x => new { x.MandateSignerId, x.TransitOfficeId, x.AssociatedCompanyTenantId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.MandateSignerId)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(r => r.TransitOfficeId)
                    .Select(o => new MandateSignerOfficeCompanies(
                        o.Key, [.. o.Select(r => r.AssociatedCompanyTenantId).Distinct()]))
                    .ToList());
    }

    /// <summary>Organismos donde el mandatario firma a mano, por mandatario.</summary>
    private async Task<Dictionary<Guid, List<Guid>>> LoadPhysicalOfficeIdsBySignerAsync(
        List<Guid> signerIds,
        CancellationToken cancellationToken)
    {
        if (signerIds.Count == 0)
        {
            return [];
        }

        var rows = await _context.MandateSignerTransitOffices
            .AsNoTracking()
            .Where(o => signerIds.Contains(o.MandateSignerId) && o.IsActive && o.SignsPhysically)
            .Select(o => new { o.MandateSignerId, o.TransitOfficeId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.MandateSignerId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.TransitOfficeId).ToList());
    }

    private async Task<Dictionary<Guid, List<Guid>>> LoadOfficeIdsBySignerAsync(
        List<Guid> signerIds,
        CancellationToken cancellationToken)
    {
        if (signerIds.Count == 0)
        {
            return [];
        }

        var rows = await _context.MandateSignerTransitOffices
            .AsNoTracking()
            .Where(o => signerIds.Contains(o.MandateSignerId) && o.IsActive)
            .Select(o => new { o.MandateSignerId, o.TransitOfficeId, o.SignsPhysically })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(r => r.MandateSignerId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.TransitOfficeId).ToList());
    }

    private static MandateSignerItem Project(
        Entities.Admin.MandateSigner signer,
        Dictionary<Guid, List<Guid>> companiesBySigner,
        Dictionary<Guid, List<Guid>> officesBySigner,
        Dictionary<Guid, AdminIdentityVigencia.Resultado> vigenciaBySigner,
        Dictionary<Guid, List<Guid>>? physicalBySigner = null,
        Dictionary<Guid, List<MandateSignerOfficeCompanies>>? companiesByOffice = null,
        Dictionary<Guid, string>? origins = null)
    {
        var vigencia = vigenciaBySigner.GetValueOrDefault(
            signer.Id, new AdminIdentityVigencia.Resultado(AdminIdentityVigencia.None, null));

        return new MandateSignerItem
        {
            Id = signer.Id,
            TransitOfficeId = signer.TransitOfficeId ?? Guid.Empty,
            IsFlit = signer.IsFlit,
            FullName = signer.FullName,
            DocumentType = signer.DocumentType,
            DocumentNumber = signer.DocumentNumber,
            IntegrityHash = signer.IntegrityHash,
            Email = signer.Email,
            SignatureVaultId = signer.SignatureVaultId,
            IdentityStatus = vigencia.Status,
            IdentityValidUntil = vigencia.ValidUntil,
            UserId = signer.UserId,
            RegisteredAt = signer.RegisteredAt,
            IsActive = signer.IsActive,
            Origin = origins?.GetValueOrDefault(signer.Id) ?? MandateSignerOriginRules.Organismo,
            SignerModel = signer.SignerModel,
            SignatureMethod = signer.SignatureMethod,
            ValidityKind = signer.ValidityKind,
            ValidFrom = signer.ValidFrom,
            ValidTo = signer.ValidTo,
            CompanyTenantIds = companiesBySigner.GetValueOrDefault(signer.Id, []),
            TransitOfficeIds = officesBySigner.GetValueOrDefault(signer.Id, []),
            PhysicalSignatureOfficeIds = physicalBySigner?.GetValueOrDefault(signer.Id, []) ?? [],
            OfficeCompanies = companiesByOffice?.GetValueOrDefault(signer.Id, []) ?? [],
        };
    }

    /// <summary>
    /// HU #11765 (ADR-0050) — vigencia de identidad por mandatario, leída EXCLUSIVAMENTE del módulo
    /// Identidad (<c>tramites.procedure_instance_biometric_validations</c>) a través de
    /// <see cref="IdentityVigenciaPorDocumentoResolver"/>. Ya NO consulta
    /// <c>admin.admin_identity_validations</c> (tabla abandonada, ADR-0034 superada): era la otra mitad
    /// del defecto raíz de esta HU — <c>MandateSignerDirectory</c> (HU #11752, ruta de RADICACIÓN) ya
    /// había migrado, pero la ficha admin (esta clase) seguía leyendo la tabla vieja y su rótulo no se
    /// movía al prevalidar desde Identidad.
    /// <para>
    /// <b>Validación propia (HU #13247).</b> Solo cuenta la validación lanzada PARA el mandatario (party_role
    /// <c>mandatario</c> + su ficha; se registra en el tenant de la compañía, HU #13121/#13246), la más reciente con su
    /// documento actual: <see cref="IdentityVigenciaPorDocumentoResolver.ResolveMandatariosAsync"/>. La lectura no
    /// depende del tenant ni de las aprobaciones de otros roles con el mismo documento.
    /// </para>
    /// <para>
    /// <b>Lote.</b> UNA sola lectura de las validaciones propias de todos los mandatarios pedidos (sin N+1).
    /// </para>
    /// <para>
    /// El estado ADR-0050 se traduce al vocabulario histórico del contrato con
    /// <see cref="IdentityVigenciaLegacyMapper"/> (compartido con <c>DbLegalRepresentativeReader</c>).
    /// </para>
    /// <para>
    /// Se lee dentro del scope cross-tenant (row_security off) que abre <c>ExecuteCrossTenantReadAsync</c>;
    /// la tabla de Identidad no lo necesita (aislamiento por <c>WHERE tenant_id</c> explícito, igual que
    /// el endpoint de la HU #11751), pero tampoco estorba correr ahí dentro.
    /// </para>
    /// </summary>
    private async Task<Dictionary<Guid, AdminIdentityVigencia.Resultado>> LoadIdentityVigenciaAsync(
        List<Entities.Admin.MandateSigner> signers,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, AdminIdentityVigencia.Resultado>();

        // HU #13129 — solo la Persona natural tiene identidad que resolver: a Persona jurídica (NIT) y a
        // Formato en blanco (sin documento) no se les consulta ni asocia validación de identidad.
        signers = [.. signers.Where(s =>
            s.SignerModel == Flit.Admin.Domain.Companies.MandateSigners.MandateSignerModels.Natural
            && !string.IsNullOrWhiteSpace(s.DocumentNumber))];
        if (signers.Count == 0)
        {
            return result;
        }

        var now = _clock.GetUtcNow();

        // HU #13247 — la identidad del mandatario es SOLO la de su validación propia (party_role mandatario + su ficha),
        // la más reciente con su documento actual; el tenant y el documento de otros roles no cuentan.
        var resueltos = await _identityResolver.ResolveMandatariosAsync(
            [.. signers.Select(s => new IdentityVigenciaPorDocumentoResolver.MandatarioIdentityRef(
                s.Id, s.DocumentType, s.DocumentNumber,
                // HU #14788 — la identidad aprobada llega hasta el fin del rango ACTUAL del mandatario (no se congela al aprobar).
                MandatarioIdentidadRango.FinDeIdentidad(
                    s.SignerModel, s.SignatureMethod, s.SignatureVaultId is not null, s.ValidityKind, s.ValidTo)))],
            now,
            cancellationToken).ConfigureAwait(false);

        foreach (var (signerId, resultado) in resueltos)
        {
            result[signerId] = IdentityVigenciaLegacyMapper.ToLegacyResultado(resultado);
        }

        return result;
    }

    private async Task<T> ExecuteCrossTenantReadAsync<T>(
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            return await action().ConfigureAwait(false);
        }

        // HU #11000 — misma guarda que MandateSignerDirectory (HU #10992) y PlateRangeRepository: dentro de
        // una transacción ya abierta NO se puede anidar otra ("The connection is already in a transaction").
        // Se aplica el SET LOCAL sobre la transacción en curso; muere con su commit.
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
                    "SET LOCAL row_security = off",
                    cancellationToken).ConfigureAwait(false);

                var result = await action().ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }).ConfigureAwait(false);
    }
}

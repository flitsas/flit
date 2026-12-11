using Flit.Admin.Application.Companies.MandateSigners.AssociableCompanies;
using Flit.Admin.Application.Companies.MandateSigners.CreateMandateSigner;
using Flit.Admin.Application.Companies.MandateSigners.UpdateMandateSigner;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Tests.OtClientProcedures;
using Flit.Infrastructure.OtRules;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Admin.Application.Plataforma.Mandatos;
using Flit.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Flit.Tramites.Application.Ocr;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.MandateSigners;

/// <summary>
/// HU #14964 (A3, Épica #14724) — mandatarios con alcance «Todos excepto reservados»: el guard rechaza crear o editar un
/// mandatario de una compañía reservada por otro usuario (403 <see cref="OtClientScopeExceedsActorException"/>), el
/// listado y el directorio de asociables la ocultan, y lo que ya tenía fuera de alcance se conserva en la edición.
///
/// <para>Uso de ejemplo: con <c>Excepto(Hija2)</c> crear un mandatario con asociada <c>Hija2</c> lanza
/// <see cref="OtClientScopeExceedsActorException"/>; con asociada <c>Hija1</c> se guarda.</para>
/// </summary>
public sealed class MandatarioAlcanceExceptoReservadosTests
{
    private static readonly Guid Ot = Guid.Parse("eeeeeeee-0000-4000-8000-000000000201");
    private static readonly Guid OtTenant = Guid.Parse("ffffffff-0000-4000-8000-000000000201");
    private static readonly Guid Gestora = Guid.Parse("dddddddd-0000-4000-8000-000000000201");
    private static readonly Guid Hija1 = Guid.Parse("dddddddd-0000-4000-8000-000000000211");
    private static readonly Guid Hija2 = Guid.Parse("dddddddd-0000-4000-8000-000000000212");
    private static readonly Guid Ajena = Guid.Parse("dddddddd-0000-4000-8000-000000000221");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FixedRestrictionResolver Excepto(params Guid[] reservados) =>
        new FixedRestrictionResolver(OtClientRestriction.ExceptReserved(reservados));

    [Fact]
    public async Task Alta_PropietariaReservada_Es403_YNoSeGuardaNada()
    {
        await using var ctx = await SeedAsync();

        var act = () => Create(ctx, Excepto(Ajena)).HandleAsync(Alta(owners: [Ajena]), Ct);

        await act.Should().ThrowAsync<OtClientScopeExceedsActorException>();
        (await ctx.MandateSigners.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Alta_AsociadaReservada_Es403_YNoSeGuardaNada()
    {
        await using var ctx = await SeedAsync();

        var act = () => Create(ctx, Excepto(Hija2)).HandleAsync(Alta(owners: [Gestora], associated: [Hija1, Hija2]), Ct);

        await act.Should().ThrowAsync<OtClientScopeExceedsActorException>();
        (await ctx.MandateSignerAssociatedCompanies.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Alta_SoloClientesNoReservados_SeGuarda()
    {
        await using var ctx = await SeedAsync();

        var result = await Create(ctx, Excepto(Hija2)).HandleAsync(Alta(owners: [Gestora], associated: [Hija1]), Ct);

        result.IsValid.Should().BeTrue(string.Join("; ", result.Errors.Select(e => e.Message)));
        (await ActiveAssociatedAsync(ctx)).Should().BeEquivalentTo([Hija1]);
    }

    [Fact]
    public async Task Alta_ExceptReservedSinReservados_NoEsSinRestriccion_PeroPermiteTodo()
    {
        await using var ctx = await SeedAsync();

        var result = await Create(ctx, Excepto()).HandleAsync(Alta(owners: [Gestora], associated: [Hija1, Hija2]), Ct);

        result.IsValid.Should().BeTrue(string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public async Task Edicion_AgregarAsociadaReservada_Es403_YNoSeTocaNada()
    {
        await using var ctx = await SeedAsync();
        var id = await SeedSignerAsync(ctx, owners: [Gestora], associated: [Hija1]);

        var act = () => Update(ctx, Excepto(Hija2))
            .HandleAsync(Editar(id, owners: [Gestora], associated: [Hija1, Hija2]), Ct);

        await act.Should().ThrowAsync<OtClientScopeExceedsActorException>();
        (await ActiveAssociatedAsync(ctx)).Should().BeEquivalentTo([Hija1]);
    }

    [Fact]
    public async Task Edicion_ConservaLasAsociadasReservadasQueNoVe()
    {
        await using var ctx = await SeedAsync();
        var id = await SeedSignerAsync(ctx, owners: [Gestora], associated: [Hija1, Hija2]);

        var result = await Update(ctx, Excepto(Hija2))
            .HandleAsync(Editar(id, owners: [Gestora], associated: [Hija1]), Ct);

        result.Outcome.Should().Be(UpdateMandateSignerOutcome.Updated, string.Join("; ", result.Errors.Select(e => e.Message)));
        (await ActiveAssociatedAsync(ctx)).Should().BeEquivalentTo([Hija1, Hija2], "la reservada no se borra por no verla");
    }

    [Fact]
    public async Task Edicion_ConservaLasPropietariasReservadas_YNoLasRevalida()
    {
        await using var ctx = await SeedAsync();
        var id = await SeedSignerAsync(ctx, owners: [Gestora, Ajena], associated: []);

        var result = await Update(ctx, Excepto(Ajena))
            .HandleAsync(Editar(id, owners: [Gestora], associated: null), Ct);

        result.Outcome.Should().Be(UpdateMandateSignerOutcome.Updated, string.Join("; ", result.Errors.Select(e => e.Message)));
        (await ctx.MandateSignerCompanies.AsNoTracking().Where(c => c.IsActive).Select(c => c.CompanyTenantId).ToListAsync(Ct))
            .Should().BeEquivalentTo([Gestora, Ajena]);
    }

    [Fact]
    public async Task Listado_OcultaLasAsociadasReservadas()
    {
        await using var ctx = await SeedAsync();
        await SeedSignerAsync(ctx, owners: [], associated: [Hija1, Hija2]);

        var reader = new DbMandateSignerReader(ctx, clientScope: Excepto(Hija2));
        var items = await reader.ListByOtAsync(Ot, OtCompanyVisibility.DirectOrWithReceivedProcedures, Ct);

        items.Should().ContainSingle();
        items[0].OfficeCompanies.SelectMany(o => o.AssociatedCompanyTenantIds).Should().BeEquivalentTo([Hija1]);
    }

    [Fact]
    public async Task DirectorioAsociables_ExcluyeLasReservadas_YVacioNoExcluyeNada()
    {
        await using var ctx = await SeedAsync();
        var associable = Associable(ctx);

        var conReservadas = await associable.ListForOtAsync(null, 1, 100, OtClientRestriction.ExceptReserved([Hija2, Ajena]), Ct);
        var sinReservadas = await associable.ListForOtAsync(null, 1, 100, OtClientRestriction.ExceptReserved([]), Ct);

        conReservadas.Page!.Items.Select(i => i.Id).Should().BeEquivalentTo([Gestora, Hija1]);
        sinReservadas.Page!.Items.Select(i => i.Id).Should().Contain([Gestora, Hija1, Hija2, Ajena]);
    }

    [Fact]
    public async Task ConfigDeMandatarios_ListaDeCompaniasDelOrganismo_ExcluyeLasReservadas()
    {
        await using var ctx = await SeedAsync();

        var catalog = Substitute.For<ITransitOfficeCatalog>();
        catalog.GetById(Ot).Returns(new TransitOfficeEntry(Ot, "05001000", "OT de prueba", "05", "05001"));
        var service = new MandateConfigAdminService(
            ctx, catalog, OtOperable(), Substitute.For<IDocumentOcrAnalyzer>(),
            Substitute.For<IMandateTemplateStorage>(), clientScope: Excepto(Hija2));

        var rules = await service.ListCompanyRulesAsync(Ot, OtCompanyVisibility.DirectOrWithReceivedProcedures, Ct);

        rules.Select(r => r.CompanyTenantId).Should().NotContain(Hija2).And.Contain([Gestora, Hija1]);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────────

    private static MandatarioAssociableCompanies Associable(FlitDbContext ctx) =>
        new(new ManagingCompanyDirectory(ctx), new CompanyHierarchyRepository(ctx));

    private static CreateMandateSignerHandler Create(FlitDbContext ctx, IOtUserClientScopeResolver? scope) =>
        new(OtOperable(), new DbMandateSignerReader(ctx), new MandateSignerRepository(ctx), null, null, Associable(ctx), scope);

    private static UpdateMandateSignerHandler Update(FlitDbContext ctx, IOtUserClientScopeResolver? scope) =>
        new(OtOperable(), new DbMandateSignerReader(ctx), new MandateSignerRepository(ctx), Associable(ctx), null, null, scope);

    private static CreateMandateSignerCommand Alta(IReadOnlyList<Guid> owners, IReadOnlyList<Guid>? associated = null) =>
        new()
        {
            TransitOfficeId = Ot,
            FullName = "Ana Restrepo",
            DocumentNumber = "1020304050",
            CompanyTenantIds = owners,
            Email = "ana@x.com",
            SignatureMethod = "biometria",
            OfficeCompanies = associated is null ? null : [new MandateSignerOfficeCompanies(Ot, associated)],
            ConfiguredByScope = "organismo",
            CompanyVisibility = OtCompanyVisibility.WholeNetwork,
        };

    private static UpdateMandateSignerCommand Editar(Guid id, IReadOnlyList<Guid> owners, IReadOnlyList<Guid>? associated) =>
        new()
        {
            TransitOfficeId = Ot,
            MandateSignerId = id,
            FullName = "Ana Restrepo",
            DocumentNumber = "1020304050",
            CompanyTenantIds = owners,
            Email = "ana@x.com",
            SignatureMethod = "biometria",
            OfficeCompanies = associated is null ? null : [new MandateSignerOfficeCompanies(Ot, associated)],
            ConfiguredByScope = "organismo",
            CompanyVisibility = OtCompanyVisibility.WholeNetwork,
        };

    /// <summary>Mandatario preexistente creado SIN restricción (como lo haría un Admin OT sin alcance).</summary>
    private static async Task<Guid> SeedSignerAsync(
        FlitDbContext ctx, IReadOnlyList<Guid> owners, IReadOnlyList<Guid> associated)
    {
        var result = await Create(ctx, null).HandleAsync(Alta(owners, associated), Ct);
        result.IsValid.Should().BeTrue(string.Join("; ", result.Errors.Select(e => e.Message)));
        return result.MandateSignerId!.Value;
    }

    private static async Task<List<Guid>> ActiveAssociatedAsync(FlitDbContext ctx) =>
        await ctx.MandateSignerAssociatedCompanies.AsNoTracking()
            .Where(a => a.IsActive).Select(a => a.AssociatedCompanyTenantId).ToListAsync(Ct);

    private static ITransitOfficeOperationalStatusReader OtOperable()
    {
        var reader = Substitute.For<ITransitOfficeOperationalStatusReader>();
        reader.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new TransitOfficeOperationalStatusItem
            {
                Id = Ot, Code = "05001000", Name = "OT de prueba", HasTenant = true, TenantId = OtTenant, EstadoActivo = true,
            });
        return reader;
    }

    private static Tenant NewTenant(Guid id, string nit, Guid? parent = null) => new()
    {
        Id = id,
        Code = "T-" + id.ToString("N")[^8..],
        LegalName = "Compañía " + id.ToString("N")[^4..],
        TaxId = nit,
        TenantType = "CONCESIONARIO",
        IsActive = true,
        ParentTenantId = parent,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static async Task<FlitDbContext> SeedAsync()
    {
        var ctx = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"flit-alcance-mandatarios-exc-{Guid.NewGuid()}")
            .Options);
        ctx.TransitOffices.Add(new TransitOffice
        {
            Id = Ot, Code = "05001000", Name = "OT de prueba", DepartmentCode = "05", CityCode = "05001", IsActive = true,
        });
        ctx.Tenants.AddRange(
            NewTenant(Gestora, "900000201-1"),
            NewTenant(Hija1, "900000211-1", Gestora),
            NewTenant(Hija2, "900000212-1", Gestora),
            NewTenant(Ajena, "900000221-1"));
        foreach (var tenant in new[] { Gestora, Hija1, Hija2, Ajena })
        {
            ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = tenant, TransitOfficeId = Ot, IsEnabled = true, CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await ctx.SaveChangesAsync(Ct);
        return ctx;
    }
}

using System.Security.Claims;
using System.Text.Json;
using Flit.Admin.Application.Companies.MandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.CompanyMandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.CreateMandateSigner;
using Flit.Admin.Application.Companies.MandateSigners.ListCompanyMandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.UpdateMandateSigner;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Api.Authorization;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.MandateSigners;

/// <summary>HU #15268 — la compañía ve el mandatario que el organismo creó para ella y no puede duplicarlo.</summary>
public sealed class MandatarioDelOrganismoVisibleTests
{
    private static readonly Guid Flota = Guid.Parse("15268000-0000-4000-8000-000000000001");
    private static readonly Guid Otra = Guid.Parse("15268000-0000-4000-8000-000000000002");
    private static readonly Guid Alba = Guid.Parse("15268000-0000-4000-8000-00000000000a");
    private static readonly Guid Rio = Guid.Parse("15268000-0000-4000-8000-00000000000b");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<FlitDbContext> NewContextAsync()
    {
        var ctx = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"flit-mandatario-organismo-{Guid.NewGuid()}")
            .Options);
        foreach (var (id, code, name) in new[] { (Alba, "05001000", "Tránsito del Alba"), (Rio, "05266000", "Tránsito del Río") })
        {
            ctx.TransitOffices.Add(new TransitOffice
            {
                Id = id, Code = code, Name = name, DepartmentCode = "05", CityCode = "05001", IsActive = true,
            });
            ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = Flota, TransitOfficeId = id, IsEnabled = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        ctx.Tenants.Add(new Tenant
        {
            Id = Flota, Code = "CIA-F", LegalName = "Flota del Alba", TaxId = "900000001", TenantType = "company",
            IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
        return ctx;
    }

    private static Guid AddSigner(
        FlitDbContext ctx, string name, Guid office, bool active = true, bool deleted = false, Guid? owner = null)
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        ctx.MandateSigners.Add(new MandateSigner
        {
            Id = id, TransitOfficeId = office, FullName = name, DocumentType = "CC", DocumentNumber = "1020304050",
            Email = "ana@alba.test", IntegrityHash = new string('a', 64), RegisteredAt = now, IsActive = active,
            DeletedAt = deleted ? now : null, SignerModel = "natural", CreatedAt = now,
        });
        ctx.MandateSignerTransitOffices.Add(new MandateSignerTransitOffice
        {
            Id = Guid.NewGuid(), MandateSignerId = id, TransitOfficeId = office, IsActive = true, CreatedAt = now,
        });
        if (owner is { } company)
        {
            ctx.MandateSignerCompanies.Add(new MandateSignerCompany
            {
                Id = Guid.NewGuid(), MandateSignerId = id, TransitOfficeId = office, CompanyTenantId = company,
                IsActive = true, ConfiguredByScope = "compania", CreatedAt = now,
            });
        }

        ctx.SaveChanges();
        return id;
    }

    private static void Assign(FlitDbContext ctx, Guid signer, Guid office, Guid company)
    {
        ctx.CompanyOtMandateRules.Add(new CompanyOtMandateRuleEntity
        {
            Id = Guid.NewGuid(), CompanyTenantId = company, TransitOfficeId = office, DefaultMandateSignerId = signer,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.SaveChanges();
    }

    private static void Associate(FlitDbContext ctx, Guid signer, Guid office, Guid company)
    {
        ctx.MandateSignerAssociatedCompanies.Add(new MandateSignerAssociatedCompany
        {
            Id = Guid.NewGuid(), MandateSignerId = signer, TransitOfficeId = office, AssociatedCompanyTenantId = company,
            IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.SaveChanges();
    }

    private static ITransitOfficeOperationalStatusReader OtOperable()
    {
        var reader = Substitute.For<ITransitOfficeOperationalStatusReader>();
        reader.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(c => new TransitOfficeOperationalStatusItem
            {
                Id = c.Arg<Guid>(), Code = "05001000", Name = "OT", HasTenant = true, TenantId = Guid.NewGuid(),
                EstadoActivo = true,
            });
        return reader;
    }

    private static CreateCompanyMandateSignerHandler Creator(FlitDbContext ctx)
    {
        var reader = new DbMandateSignerReader(ctx);
        return new CreateCompanyMandateSignerHandler(
            reader,
            new CreateMandateSignerHandler(OtOperable(), reader, new MandateSignerRepository(ctx)),
            organismReader: new DbOrganismMandateSignerReader(ctx));
    }

    private static UpdateCompanyMandateSignerHandler Editor(FlitDbContext ctx)
    {
        var reader = new DbMandateSignerReader(ctx);
        return new UpdateCompanyMandateSignerHandler(
            reader,
            new UpdateMandateSignerHandler(OtOperable(), reader, new MandateSignerRepository(ctx)),
            organismReader: new DbOrganismMandateSignerReader(ctx));
    }

    private static CompanyMandateSignerRequest Alta(params Guid[] offices) =>
        new("Pedro Propio", "7788990011", offices, "CC", "pedro@x.test", SignatureMethod: "biometria");

    private static ListCompanyMandateSignersHandler Lister(FlitDbContext ctx) =>
        new(new DbMandateSignerReader(ctx), organismReader: new DbOrganismMandateSignerReader(ctx));

    // ── AC1 ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AC1_AsignadoOAsociado_SaleEnLaListaDeSoloLecturaSinDatosPersonales(bool asignado)
    {
        await using var ctx = await NewContextAsync();
        var ana = AddSigner(ctx, "Ana Alba", Alba);
        if (asignado)
        {
            Assign(ctx, ana, Alba, Flota);
        }
        else
        {
            Associate(ctx, ana, Alba, Flota);
        }

        var rows = await Lister(ctx).ListOrganismSignersAsync(Flota, Ct);

        rows.Should().ContainSingle().Which.Should().Be(
            new OrganismMandateSignerResponse(ana, Alba, "Tránsito del Alba", "Ana Alba", "organismo", true));
        var json = JsonSerializer.Serialize(rows, JsonSerializerOptions.Web);
        json.Should().NotContain("1020304050").And.NotContain("ana@alba.test").And.NotContain(Flota.ToString());
        // La lista propia (la que autoriza escrituras) no se amplía.
        (await new DbMandateSignerReader(ctx).ListByCompanyAsync(Flota, Ct)).Should().BeEmpty();
    }

    // ── AC2 ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_GeneralInactivoEliminadoOAjeno_NoAparecenNiBloquean()
    {
        await using var ctx = await NewContextAsync();
        var general = AddSigner(ctx, "General", Alba);
        ctx.TransitOfficeMandateConfigs.Add(new TransitOfficeMandateConfigEntity
        {
            Id = Guid.NewGuid(), TransitOfficeId = Alba, DefaultMandateSignerId = general,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        Assign(ctx, AddSigner(ctx, "Inactivo", Alba, active: false), Alba, Flota);
        Associate(ctx, AddSigner(ctx, "Eliminado", Alba, deleted: true), Alba, Flota);
        Associate(ctx, AddSigner(ctx, "De otra compañía", Alba, owner: Otra), Alba, Flota);
        Assign(ctx, AddSigner(ctx, "Asignado a otra", Alba), Alba, Otra);

        (await Lister(ctx).ListOrganismSignersAsync(Flota, Ct)).Should().BeEmpty();
        (await Creator(ctx).HandleAsync(Flota, Alta(Alba), null, Ct)).IsValid.Should().BeTrue();
    }

    // ── AC3 ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("compania")]
    [InlineData("super_admin")]
    public async Task AC3_CrearEnElOrganismoBloqueado_LanzaYNoGuardaNada(string origen)
    {
        await using var ctx = await NewContextAsync();
        Assign(ctx, AddSigner(ctx, "Ana Alba", Alba), Alba, Flota);

        var act = async () => await Creator(ctx).HandleAsync(Flota, Alta(Rio, Alba), null, origen, Ct);

        (await act.Should().ThrowAsync<OrganismMandateSignerExistsException>())
            .Which.TransitOffices.Should().Equal((Alba, "Tránsito del Alba"));
        (await ctx.MandateSigners.CountAsync(Ct)).Should().Be(1);
        (await ctx.MandateSignerCompanies.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task AC3_OtroOrganismoSigueLibre_AsociarElBloqueadoAlPropioNo()
    {
        await using var ctx = await NewContextAsync();
        Associate(ctx, AddSigner(ctx, "Ana Alba", Alba), Alba, Flota);
        var created = await Creator(ctx).HandleAsync(Flota, Alta(Rio), null, Ct);
        created.IsValid.Should().BeTrue();

        var act = async () => await Editor(ctx).HandleAsync(
            Flota, created.MandateSignerId!.Value, Alta(Rio, Alba), null, Ct);

        await act.Should().ThrowAsync<OrganismMandateSignerExistsException>();
        (await ctx.MandateSignerCompanies.AsNoTracking().Select(c => c.TransitOfficeId).ToListAsync(Ct))
            .Should().Equal(Rio);
    }

    [Fact]
    public async Task AC3_ElPropioQueYaEstabaEnElOrganismo_SeSiguePudiendoEditar()
    {
        await using var ctx = await NewContextAsync();
        var created = await Creator(ctx).HandleAsync(Flota, Alta(Alba), null, Ct);
        Assign(ctx, AddSigner(ctx, "Ana Alba", Alba), Alba, Flota);

        var result = await Editor(ctx).HandleAsync(Flota, created.MandateSignerId!.Value, Alta(Alba), null, Ct);

        result.Outcome.Should().Be(UpdateMandateSignerOutcome.Updated);
    }

    [Fact]
    public async Task AC3_LaApiRespondeConflictConCodigoEspecifico()
    {
        var (status, body) = await ExecuteAsync(http => new MandateSignerLinkConflictFilter()
            .InvokeAsync(
                new DefaultEndpointFilterInvocationContext(http),
                _ => throw new OrganismMandateSignerExistsException([(Alba, "Tránsito del Alba")])));

        status.Should().Be(StatusCodes.Status409Conflict);
        body.Should().Contain("mandatario_del_organismo_existente").And.Contain(Alba.ToString());
    }

    // ── AC4 ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC4_LaCompaniaNoEditaNiElimina_403_YConsultarSigueEn404()
    {
        await using var ctx = await NewContextAsync();
        var ana = AddSigner(ctx, "Ana Alba", Alba);
        Assign(ctx, ana, Alba, Flota);
        var guard = new MandateSignerAccessGuard(new DbMandateSignerReader(ctx), new DbOrganismMandateSignerReader(ctx));
        var admin = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("role", AdminAuthorization.AdminCompanyRole)], "test"));

        var write = await ExecuteAsync(async _ =>
            await MandateSignerActors.CheckCompanyWriteAsync(guard, admin, Flota, ana, Ct));
        var consult = await ExecuteAsync(async _ =>
            await MandateSignerActors.CheckCompanyConsultAsync(guard, admin, Flota, ana, Ct));

        write.Status.Should().Be(StatusCodes.Status403Forbidden);
        write.Body.Should().Contain("mandatario_configurado_por_organismo");
        consult.Status.Should().Be(StatusCodes.Status404NotFound);
        (await guard.CheckCompanyWriteAsync(MandateSignerActorKind.CompanyAdmin, Otra, ana, Ct))
            .Should().Be(MandateSignerAccess.NotFound);
    }

    private static async Task<(int Status, string Body)> ExecuteAsync(Func<HttpContext, ValueTask<object?>> run)
    {
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        http.Response.Body = new MemoryStream();
        var result = await run(http);
        await ((IResult)result!).ExecuteAsync(http);
        http.Response.Body.Position = 0;
        return (http.Response.StatusCode, await new StreamReader(http.Response.Body).ReadToEndAsync(Ct));
    }
}

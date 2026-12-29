using Flit.Admin.Application.Companies.MandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.CreateMandateSigner;
using Flit.Admin.Application.Companies.MandateSigners.UpdateMandateSigner;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Infrastructure.OtRules;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.MandateSigners;

/// <summary>
/// HU #15269 (ADR-0080) — el mandatario del organismo asignado o asociado prevalece sobre el propio, y el propio no
/// vuelve ni se asocia donde ya hay uno del organismo (HU #15268, AC3).
/// </summary>
public sealed class MandatarioDelOrganismoPrevaleceTests
{
    private static readonly Guid Flota = Guid.Parse("15269000-0000-4000-8000-000000000001");
    private static readonly Guid Otra = Guid.Parse("15269000-0000-4000-8000-000000000002");
    private static readonly Guid Alba = Guid.Parse("15269000-0000-4000-8000-00000000000a");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FlitDbContext NewContext()
    {
        var ctx = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"flit-15269-{Guid.NewGuid()}")
            .Options);
        ctx.TransitOffices.Add(new TransitOffice
        {
            Id = Alba, Code = "05001000", Name = "Tránsito del Alba", DepartmentCode = "05", CityCode = "05001",
            IsActive = true,
        });
        foreach (var (company, code) in new[] { (Flota, "CIA-F"), (Otra, "CIA-O") })
        {
            ctx.Tenants.Add(new Tenant
            {
                Id = company, Code = code, LegalName = code, TaxId = code, TenantType = "company", IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            ctx.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = company, TransitOfficeId = Alba, IsEnabled = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        ctx.SaveChanges();
        return ctx;
    }

    // Jurídica: no exige firma personal, así que es válida sin montar identidad ni baúl.
    private static Guid AddSigner(
        FlitDbContext ctx, string name, Guid? owner = null, bool active = true, string model = "juridica",
        DateOnly? validTo = null, string scope = "compania")
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        ctx.MandateSigners.Add(new MandateSigner
        {
            Id = id, TransitOfficeId = Alba, FullName = name, DocumentType = "CC", DocumentNumber = "1020304050",
            IntegrityHash = new string('a', 64), RegisteredAt = now, IsActive = active, SignerModel = model,
            SignatureMethod = model == "natural" ? "biometria" : null,
            ValidityKind = validTo is null ? "fixed" : "range",
            ValidFrom = validTo?.AddDays(-10), ValidTo = validTo, CreatedAt = now,
        });
        ctx.MandateSignerTransitOffices.Add(new MandateSignerTransitOffice
        {
            Id = Guid.NewGuid(), MandateSignerId = id, TransitOfficeId = Alba, IsActive = true, CreatedAt = now,
        });
        if (owner is { } company)
        {
            ctx.MandateSignerCompanies.Add(new MandateSignerCompany
            {
                Id = Guid.NewGuid(), MandateSignerId = id, TransitOfficeId = Alba, CompanyTenantId = company,
                IsActive = true, ConfiguredByScope = scope, CreatedAt = now,
            });
        }

        ctx.SaveChanges();
        return id;
    }

    private static void Associate(FlitDbContext ctx, Guid signer, Guid company)
    {
        ctx.MandateSignerAssociatedCompanies.Add(new MandateSignerAssociatedCompany
        {
            Id = Guid.NewGuid(), MandateSignerId = signer, TransitOfficeId = Alba, AssociatedCompanyTenantId = company,
            IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
        });
        ctx.SaveChanges();
    }

    private static MandateSignerDirectory Directorio(FlitDbContext ctx)
    {
        var identityRepo = Substitute.For<IProcedureInstanceRepository>();
        identityRepo.ListBiometricValidationsByPersonAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns((Array.Empty<Flit.Tramites.Domain.Entities.ProcedureInstanceBiometricValidation>(), 0, false));
        return new MandateSignerDirectory(
            ctx, Substitute.For<ITransitOfficeOperationalStatusReader>(),
            new IdentityVigenciaPorDocumentoResolver(identityRepo));
    }

    private static async Task<MandateSignerPrelacion> ResolverAsync(FlitDbContext ctx, Guid? asignado = null)
    {
        var directory = Directorio(ctx);
        var candidatos = await directory.GetCandidatesAsync(Alba, Flota, null, Ct);
        var porRegla = asignado is { } id ? await directory.GetByIdAsync(id, Ct) : null;
        return MandateSignerDefaultResolver.Resolve(candidatos, null, null, null, asignado, porRegla);
    }

    // ── AC1 ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("compania")]
    [InlineData("super_admin")]
    public async Task AC1_ElAsociadoDelOrganismo_PrevaleceSobreElPropio_SinBorrarlo(string origenDelPropio)
    {
        await using var ctx = NewContext();
        var propio = AddSigner(ctx, "Pedro Propio", Flota, scope: origenDelPropio);
        var ana = AddSigner(ctx, "Ana Alba");
        Associate(ctx, ana, Flota);

        var r = await ResolverAsync(ctx);

        r.Signer!.Id.Should().Be(ana);
        r.Level.Should().Be(MandateSignerLevel.OtParaCompania);
        r.Validos.Select(v => v.Id).Should().BeEquivalentTo([ana, propio]);
        (await ctx.MandateSignerCompanies.CountAsync(c => c.MandateSignerId == propio && c.IsActive, Ct))
            .Should().Be(1);
    }

    [Fact]
    public async Task AC1_ElAsignadoPorLaRegla_PrevaleceSobreElPropio()
    {
        await using var ctx = NewContext();
        AddSigner(ctx, "Pedro Propio", Flota);
        var ana = AddSigner(ctx, "Ana Alba");

        (await ResolverAsync(ctx, ana)).Signer!.Id.Should().Be(ana);
    }

    [Fact]
    public async Task AC1_ElGeneralSinAsignarNiAsociar_NoEsCandidato()
    {
        await using var ctx = NewContext();
        var propio = AddSigner(ctx, "Pedro Propio", Flota);
        AddSigner(ctx, "General del organismo");
        Associate(ctx, AddSigner(ctx, "Asociado a otra"), Otra);

        (await ResolverAsync(ctx)).Signer!.Id.Should().Be(propio);
    }

    // ── AC2 ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("inactivo")]
    [InlineData("vencido")]
    [InlineData("sin_firma")]
    public async Task AC2_SinEstarActivoVigenteYConFirma_SigueElPropio(string caso)
    {
        await using var ctx = NewContext();
        var propio = AddSigner(ctx, "Pedro Propio", Flota);
        var ana = AddSigner(
            ctx, "Ana Alba", active: caso != "inactivo", model: caso == "sin_firma" ? "natural" : "juridica",
            validTo: caso == "vencido" ? new DateOnly(2020, 1, 1) : null);
        if (caso == "vencido")
        {
            // La vigencia por rango solo se evalúa en persona natural.
            var fila = await ctx.MandateSigners.FirstAsync(s => s.Id == ana, Ct);
            fila.SignerModel = "natural";
            await ctx.SaveChangesAsync(Ct);
        }

        Associate(ctx, ana, Flota);

        var r = await ResolverAsync(ctx);

        r.Signer!.Id.Should().Be(propio);
        r.Level.Should().Be(MandateSignerLevel.PropioDeCompania);
    }

    // ── HU #15268 AC3 — reactivación y asociación ────────────────────────────

    [Fact]
    public async Task Reactivar_UnPropioDondeYaHayDelOrganismo_409_YNoCambiaNada()
    {
        await using var ctx = NewContext();
        var propio = AddSigner(ctx, "Pedro Propio", Flota);
        var repo = new MandateSignerRepository(ctx);
        await repo.InactivateAsync(new InactivateMandateSignerData(propio, Guid.NewGuid(), null, null), Ct);
        Associate(ctx, AddSigner(ctx, "Ana Alba"), Flota);

        var act = async () => await repo.ReactivateAsync(
            new ReactivateMandateSignerData(propio, Guid.NewGuid(), null, null), Ct);

        (await act.Should().ThrowAsync<OrganismMandateSignerExistsException>())
            .Which.TransitOffices.Should().Equal((Alba, "Tránsito del Alba"));
        (await ctx.MandateSigners.AsNoTracking().SingleAsync(s => s.Id == propio, Ct)).IsActive.Should().BeFalse();
    }

    private static ITransitOfficeOperationalStatusReader OtOperable()
    {
        var reader = Substitute.For<ITransitOfficeOperationalStatusReader>();
        reader.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new TransitOfficeOperationalStatusItem
            {
                Id = Alba, Code = "05001000", Name = "OT", HasTenant = true, TenantId = Guid.NewGuid(),
                EstadoActivo = true,
            });
        return reader;
    }

    private static CreateMandateSignerCommand Alta(Guid[] owners, params Guid[] asociadas) => new()
    {
        TransitOfficeId = Alba,
        FullName = "Persona Nueva",
        DocumentNumber = "7788990011",
        CompanyTenantIds = owners,
        SignerModel = "juridica",
        ConfiguredByScope = "super_admin",
        CompanyVisibility = OtCompanyVisibility.WholeNetwork,
        OfficeCompanies = [new MandateSignerOfficeCompanies(Alba, asociadas)],
    };

    [Fact]
    public async Task Asociar_UnPropio_ACompaniaConDelOrganismo_Lanza_YNoGuarda()
    {
        await using var ctx = NewContext();
        Associate(ctx, AddSigner(ctx, "Ana Alba"), Flota);
        var reader = new DbMandateSignerReader(ctx);
        var organism = new DbOrganismMandateSignerReader(ctx);
        var repo = new MandateSignerRepository(ctx);
        var create = new CreateMandateSignerHandler(OtOperable(), reader, repo, organismReader: organism);

        var alta = async () => await create.HandleAsync(Alta([Otra], Flota), Ct);

        await alta.Should().ThrowAsync<OrganismMandateSignerExistsException>();
        (await ctx.MandateSigners.CountAsync(Ct)).Should().Be(1);

        var propio = AddSigner(ctx, "Propio de otra", Otra, scope: "super_admin");
        var update = new UpdateMandateSignerHandler(OtOperable(), reader, repo, organismReader: organism);
        var edicion = async () => await update.HandleAsync(
            new UpdateMandateSignerCommand
            {
                TransitOfficeId = Alba,
                MandateSignerId = propio,
                FullName = "Propio de otra",
                DocumentNumber = "1020304050",
                CompanyTenantIds = [Otra],
                SignerModel = "juridica",
                ConfiguredByScope = "super_admin",
                CompanyVisibility = OtCompanyVisibility.WholeNetwork,
                OfficeCompanies = [new MandateSignerOfficeCompanies(Alba, [Flota])],
            },
            Ct);

        await edicion.Should().ThrowAsync<OrganismMandateSignerExistsException>();
        (await ctx.MandateSignerAssociatedCompanies.CountAsync(a => a.MandateSignerId == propio, Ct))
            .Should().Be(0);
    }

    [Fact]
    public async Task Asociar_UnoDelOrganismo_NoSeBloquea()
    {
        await using var ctx = NewContext();
        Associate(ctx, AddSigner(ctx, "Ana Alba"), Flota);

        var act = async () => await MandateSignerAssociationRules.EnsureNoOrganismSignerAsync(
            new DbOrganismMandateSignerReader(ctx), [], [new MandateSignerOfficeCompanies(Alba, [Flota])], [], Ct);

        await act.Should().NotThrowAsync();
    }
}

using Flit.Admin.Application.Companies.MandateSigners.FlitSigners;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.Identity;
using Flit.Infrastructure.OtRules;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.MandateSigners;

/// <summary>HU #15258 — Mandatario de FLIT: reglas de alta, edición e inactivación (sin base de datos real).</summary>
public sealed class FlitMandateSignerHandlerTests : IDisposable
{
    private static readonly Guid Platform = Guid.NewGuid();
    private static readonly Guid Actor = Guid.NewGuid();

    private readonly FlitDbContext _context = new(new DbContextOptionsBuilder<FlitDbContext>()
        .UseInMemoryDatabase($"flit-mandatario-flit-{Guid.NewGuid()}")
        .Options);

    private readonly List<ProcedureInstanceBiometricValidation> _validations = [];
    private readonly IdentityVigenciaPorDocumentoResolver _identity;
    private readonly IFlitMandatoRefresh _refresh = Substitute.For<IFlitMandatoRefresh>();

    public FlitMandateSignerHandlerTests()
    {
        var repo = Substitute.For<IProcedureInstanceRepository>();
        repo.ListMandatarioValidationsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<ProcedureInstanceBiometricValidation>)_validations);
        _identity = new IdentityVigenciaPorDocumentoResolver(repo);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FlitMandateSignerRequest Ana() => new("Ana Alba", "CC", "1000000001", "ana.alba@ejemplo.test");

    private FlitMandateSignerHandler Handler() =>
        new(
            new DbMandateSignerReader(_context, identityResolver: _identity),
            new FlitMandateSignerStore(_context),
            _refresh);

    private async Task SeedPlatformAsync()
    {
        _context.Tenants.Add(new Tenant
        {
            Id = Platform, Code = "FLIT", LegalName = "FLIT Plataforma", TaxId = "900000000-0",
            TenantType = "FLIT", IsActive = true, CreatedAt = DateTimeOffset.UtcNow,
        });
        await _context.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Activar_devuelve_la_ficha_inactiva_a_activa_y_pide_actualizar_los_mandatos()
    {
        await SeedPlatformAsync();
        var id = (await Handler().CreateAsync(Ana(), Actor, Ct)).Signer!.Id;
        await Handler().InactivateAsync(id, Actor, Ct);
        _refresh.ClearReceivedCalls();

        var result = await Handler().ReactivateAsync(id, Actor, Ct);

        result.Outcome.Should().Be(FlitMandateSignerOutcome.Ok);
        (await _context.MandateSigners.AsNoTracking().SingleAsync(Ct)).IsActive.Should().BeTrue();
        _refresh.Received(1).Request(Arg.Any<IReadOnlyCollection<Guid>>(), Actor);
    }

    [Fact]
    public async Task Activar_una_ficha_que_ya_esta_activa_no_hace_nada()
    {
        await SeedPlatformAsync();
        var id = (await Handler().CreateAsync(Ana(), Actor, Ct)).Signer!.Id;

        var result = await Handler().ReactivateAsync(id, Actor, Ct);

        result.Outcome.Should().Be(FlitMandateSignerOutcome.NotFound);
        _refresh.DidNotReceive().Request(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<Guid?>());
    }

    [Fact]
    public async Task Alta_crea_una_ficha_de_FLIT_sin_organismo_pendiente_y_auditada()
    {
        await SeedPlatformAsync();

        var result = await Handler().CreateAsync(Ana(), Actor, Ct);

        result.Outcome.Should().Be(FlitMandateSignerOutcome.Ok);
        result.Signer!.IsFlit.Should().BeTrue();
        result.Signer.IdentityStatus.Should().Be(AdminIdentityVigencia.None);
        var row = await _context.MandateSigners.AsNoTracking().SingleAsync(Ct);
        row.TransitOfficeId.Should().BeNull();
        row.SignerModel.Should().Be("natural");
        row.SignatureMethod.Should().Be("biometria");
        (await _context.MandateSignerTransitOffices.CountAsync(Ct)).Should().Be(0);
        (await _context.MandateSignerCompanies.CountAsync(Ct)).Should().Be(0);
        var audit = await _context.TenantConfigAuditLogs.AsNoTracking().SingleAsync(Ct);
        audit.TenantId.Should().Be(Platform);
        audit.FieldName.Should().Be("created");
        audit.ChangedBy.Should().Be(Actor);
        audit.ChangedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        audit.NewValue.Should().NotContain("1000000001").And.NotContain("ejemplo.test");
    }

    [Theory]
    [InlineData("juridica", null, false, "signerModel")]
    [InlineData("formato_blanco", null, false, "signerModel")]
    [InlineData(null, "baul", false, "signatureMethod")]
    [InlineData(null, null, true, "signatureVaultId")]
    public async Task Alta_fuera_del_tipo_es_invalida_con_motivo_y_no_crea(
        string? model, string? method, bool conBaul, string field)
    {
        await SeedPlatformAsync();

        var result = await Handler().CreateAsync(
            Ana() with { SignerModel = model, SignatureMethod = method, SignatureVaultId = conBaul ? Guid.NewGuid() : null },
            Actor,
            Ct);

        result.Outcome.Should().Be(FlitMandateSignerOutcome.Invalid);
        result.Errors.Should().Contain(e => e.Field == field && e.Message.Contains("Mandatario de FLIT"));
        (await _context.MandateSigners.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Alta_sin_datos_obligatorios_es_invalida()
    {
        await SeedPlatformAsync();

        var result = await Handler().CreateAsync(new(" ", "CC", null, null), Actor, Ct);

        result.Errors!.Select(e => e.Field).Should().Contain(["fullName", "documentNumber", "email"]);
    }

    [Fact]
    public async Task Segunda_ficha_con_la_misma_identificacion_es_duplicada_y_conserva_la_primera()
    {
        await SeedPlatformAsync();
        await Handler().CreateAsync(Ana(), Actor, Ct);

        var result = await Handler().CreateAsync(
            Ana() with { FullName = "Otra Persona", DocumentType = "cc", DocumentNumber = " 1000000001 " }, Actor, Ct);

        result.Outcome.Should().Be(FlitMandateSignerOutcome.Duplicate);
        (await _context.MandateSigners.AsNoTracking().SingleAsync(Ct)).FullName.Should().Be("Ana Alba");
    }

    [Fact]
    public async Task Sin_compania_Plataforma_no_se_crea()
    {
        var result = await Handler().CreateAsync(Ana(), Actor, Ct);

        result.Outcome.Should().Be(FlitMandateSignerOutcome.SinPlataforma);
        (await _context.MandateSigners.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Editar_e_inactivar_actualizan_la_ficha_y_auditan()
    {
        await SeedPlatformAsync();
        var id = (await Handler().CreateAsync(Ana(), Actor, Ct)).Signer!.Id;

        var updated = await Handler().UpdateAsync(id, Ana() with { FullName = "Ana Alba Ruiz" }, Actor, Ct);
        var inactivated = await Handler().InactivateAsync(id, Actor, Ct);
        var editedAfter = await Handler().UpdateAsync(id, Ana(), Actor, Ct);

        updated.Signer!.FullName.Should().Be("Ana Alba Ruiz");
        inactivated.Outcome.Should().Be(FlitMandateSignerOutcome.Ok);
        editedAfter.Outcome.Should().Be(FlitMandateSignerOutcome.NotFound);
        (await _context.MandateSigners.AsNoTracking().SingleAsync(Ct)).IsActive.Should().BeFalse();
        (await _context.TenantConfigAuditLogs.Select(a => a.FieldName).ToListAsync(Ct))
            .Should().BeEquivalentTo("created", "updated", "is_active");
        (await Handler().ListAsync(Ct)).Should().ContainSingle(s => s.Id == id);
    }

    [Fact]
    public async Task El_directorio_resuelve_la_identidad_del_mandatario_de_FLIT_sin_organismo()
    {
        await SeedPlatformAsync();
        var id = (await Handler().CreateAsync(Ana(), Actor, Ct)).Signer!.Id;
        _validations.Add(new ProcedureInstanceBiometricValidation
        {
            Status = BiometricEstados.Aprobado,
            PartyRole = BiometricRules.ParteMandatario,
            MandateSignerId = id,
            TenantId = Platform,
            DocumentType = "CC",
            DocumentNumber = "1000000001",
            ValidatedAt = DateTimeOffset.UtcNow.AddDays(-1),
            ValidUntil = DateTimeOffset.UtcNow.AddDays(29),
            CertificateHash = "hash-flit",
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        });
        var directory = new MandateSignerDirectory(
            _context, Substitute.For<ITransitOfficeOperationalStatusReader>(), _identity);

        var candidate = await directory.GetByIdAsync(id, Ct);

        candidate!.IdentityVigente.Should().BeTrue();
        candidate.CertificadoIdentidad.Should().Be("hash-flit");
    }

    public void Dispose() => _context.Dispose();
}

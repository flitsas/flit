using Flit.Admin.Application.Companies.MandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.IdentityValidation;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.Identity;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.MandateSigners;

/// <summary>
/// HU #14788 (Feature #14787) — la identidad aprobada del mandatario Persona natural con validación de identidad vence con la
/// fecha fin de su rango de vigencia (día incluido, hora de Colombia): lectura de la ficha, reenvío, firma y guardado.
/// </summary>
public sealed class MandatarioIdentidadVenceConElRangoTests
{
    private static readonly Guid Ot = Guid.NewGuid();
    private static readonly Guid Signer = Guid.NewGuid();
    private static readonly Guid Compania = Guid.NewGuid();
    private const string Documento = "1020304050";
    private static readonly DateOnly FinRango = new(2026, 12, 15);
    private static readonly DateTimeOffset Aprobacion = new(2026, 11, 1, 9, 0, 0, TimeSpan.FromHours(-5));

    private sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora.ToUniversalTime();
    }

    // Instantes en hora de Colombia (-05:00).
    private static TimeProvider Col(int mes, int dia, int hora = 10) =>
        new RelojFijo(new DateTimeOffset(2026, mes, dia, hora, 0, 0, TimeSpan.FromHours(-5)));

    private static FlitDbContext NewContext() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"flit-mandatario-identidad-rango-{Guid.NewGuid()}")
            .Options);

    private static async Task<FlitDbContext> SeedAsync(
        string model = MandateSignerModels.Natural,
        string? method = MandateSignatureMethods.Biometria,
        string kind = MandateValidityKinds.Range,
        DateOnly? from = null,
        DateOnly? to = null,
        Guid? vault = null,
        bool aprobada = true,
        string? email = "ana@flit.test")
    {
        var ctx = NewContext();
        ctx.MandateSigners.Add(new MandateSigner
        {
            Id = Signer,
            TransitOfficeId = Ot,
            FullName = "Ana Restrepo",
            DocumentType = "CC",
            DocumentNumber = Documento,
            Email = email,
            IntegrityHash = new string('a', 64),
            RegisteredAt = Aprobacion,
            IsActive = true,
            CreatedAt = Aprobacion,
            SignerModel = model,
            SignatureMethod = method,
            SignatureVaultId = vault,
            ValidityKind = kind,
            ValidFrom = from,
            ValidTo = kind == MandateValidityKinds.Range ? to ?? FinRango : null,
        });
        ctx.MandateSignerCompanies.Add(new MandateSignerCompany
        {
            Id = Guid.NewGuid(), MandateSignerId = Signer, TransitOfficeId = Ot, CompanyTenantId = Compania, IsActive = true,
        });
        if (aprobada)
        {
            ctx.ProcedureInstanceBiometricValidations.Add(new ProcedureInstanceBiometricValidation
            {
                Id = Guid.NewGuid(),
                TenantId = Compania,
                PartyRole = BiometricRules.ParteMandatario,
                MandateSignerId = Signer,
                DocumentType = "CC",
                DocumentNumber = Documento,
                Status = BiometricEstados.Aprobado,
                Provider = BiometricProviders.Kyverum,
                TokenHash = Guid.NewGuid().ToString("N"),
                ExpiresAt = Aprobacion.AddHours(1),
                ValidatedAt = Aprobacion.AddMinutes(5),
                CreatedAt = Aprobacion,
            });
        }

        await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        return ctx;
    }

    private static DbMandateSignerReader NewReader(FlitDbContext ctx, TimeProvider clock)
    {
        var otStatus = Substitute.For<ITransitOfficeOperationalStatusReader>();
        otStatus.GetByIdAsync(Ot, Arg.Any<CancellationToken>())
            .Returns(new TransitOfficeOperationalStatusItem { Id = Ot, HasTenant = true, TenantId = Guid.NewGuid() });
        return new DbMandateSignerReader(ctx, otStatus, clock: clock);
    }

    private static readonly DateTimeOffset FinDelDia = new(2026, 12, 15, 23, 59, 59, TimeSpan.FromHours(-5));

    // ── AC1 / AC2 / AC3 ────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_AprobadaConRangoHasta15_ConsultadaElDia15_Valid_ConValidUntilElDia15()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();

        var item = await NewReader(ctx, Col(12, 15, 23)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.Valid);
        item.IdentityValidUntil.Should().Be(FinDelDia);
    }

    [Fact]
    public async Task AC2_ConsultadaElDia16_IdentityExpired_ConValidUntilElDia15()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();

        var item = await NewReader(ctx, Col(12, 16, 0)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.IdentityExpired);
        item.IdentityStatus.Should().Be("identity_expired");
        item.IdentityValidUntil.Should().Be(FinDelDia);
        item.IdentityValidUntil!.Value.Offset.Should().Be(TimeSpan.FromHours(-5));
    }

    [Fact]
    public async Task AC3_AprobadaConVigenciaFija_Valid_SinValidUntil()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(kind: MandateValidityKinds.Fixed);

        var item = await NewReader(ctx, Col(12, 30)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.Valid);
        item.IdentityValidUntil.Should().BeNull();
    }

    [Fact]
    public async Task AC4_RangoQueAunNoEmpieza_ConAprobada_IdentidadValid_ConValidUntilElFinDelRango()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(from: new DateOnly(2026, 12, 10));

        var item = await NewReader(ctx, Col(12, 5)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.Valid);
        item.IdentityValidUntil.Should().Be(FinDelDia);
        item.ValidityStatusOn(new DateOnly(2026, 12, 5)).Should().Be(MandateValidityStatus.NoVigente);
        item.FirmaValidezOn(new DateOnly(2026, 12, 5))!.Value.Motivo.Should().Be(MandateSignerFirmaValidez.MotivoFueraDeVigencia);
    }

    [Fact]
    public async Task AC4_AlargarElRangoEnLaFicha_LaIdentidadVuelveAValer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();
        var clock = Col(12, 20);

        (await NewReader(ctx, clock).GetByIdAsync(Signer, ct))!.IdentityStatus.Should().Be(AdminIdentityVigencia.IdentityExpired);

        var ficha = await ctx.MandateSigners.SingleAsync(ct);
        ficha.ValidTo = new DateOnly(2026, 12, 31);
        await ctx.SaveChangesAsync(ct);

        var item = await NewReader(ctx, clock).GetByIdAsync(Signer, ct);
        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.Valid);
        item.IdentityValidUntil.Should().Be(new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.FromHours(-5)));
    }

    [Fact]
    public async Task AC4_PasarDeRangoAFija_LaIdentidadVencidaVuelveAValerSinFin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();
        var clock = Col(12, 20);
        var ficha = await ctx.MandateSigners.SingleAsync(ct);
        ficha.ValidityKind = MandateValidityKinds.Fixed;
        ficha.ValidFrom = null;
        ficha.ValidTo = null;
        await ctx.SaveChangesAsync(ct);

        var item = await NewReader(ctx, clock).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.Valid);
        item.IdentityValidUntil.Should().BeNull();
    }

    [Fact]
    public async Task AC4_PasarDeFijaARango_LaIdentidadVenceConElNuevoFin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(kind: MandateValidityKinds.Fixed);
        var clock = Col(12, 20);
        (await NewReader(ctx, clock).GetByIdAsync(Signer, ct))!.IdentityStatus.Should().Be(AdminIdentityVigencia.Valid);

        var ficha = await ctx.MandateSigners.SingleAsync(ct);
        ficha.ValidityKind = MandateValidityKinds.Range;
        ficha.ValidTo = FinRango;
        await ctx.SaveChangesAsync(ct);

        (await NewReader(ctx, clock).GetByIdAsync(Signer, ct))!.IdentityStatus
            .Should().Be(AdminIdentityVigencia.IdentityExpired);
    }

    // ── AC5 ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC5_EnlaceVencido_SigueSiendoExpired_NoIdentityExpired()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(aprobada: false);
        ctx.ProcedureInstanceBiometricValidations.Add(new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = Compania, PartyRole = BiometricRules.ParteMandatario, MandateSignerId = Signer,
            DocumentType = "CC", DocumentNumber = Documento, Status = BiometricEstados.Expirado,
            Provider = BiometricProviders.Kyverum, TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = Aprobacion, CreatedAt = Aprobacion,
        });
        await ctx.SaveChangesAsync(ct);

        var item = await NewReader(ctx, Col(12, 20)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.Expired);
        item.IdentityValidUntil.Should().BeNull();
    }

    // ── AC6: reenvío ───────────────────────────────────────────────────────

    private static ResendMandateSignerIdentityHandler Resender(
        FlitDbContext ctx, TimeProvider clock, StubMandateSignerIdentityLauncher launcher) =>
        new(NewReader(ctx, clock), new DbTransitOfficeOperationalStatusReader(ctx), launcher);

    [Theory]
    [InlineData(12, 10)] // identidad vigente
    [InlineData(12, 20)] // identidad vencida por el rango
    public async Task AC6_ReenvioConIdentidadAprobada_IdentidadYaAprobada_SinLanzarValidacion(int mes, int dia)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();
        var launcher = new StubMandateSignerIdentityLauncher();

        var result = await Resender(ctx, Col(mes, dia), launcher).HandleAsync(Signer, Ot, null, ct);

        result.Outcome.Should().Be(ResendMandateSignerIdentityOutcome.IdentidadYaAprobada);
        launcher.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task AC6_ReenvioSinValidacionAprobada_SigueLanzandoLaValidacion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(aprobada: false);
        var launcher = new StubMandateSignerIdentityLauncher();

        var result = await Resender(ctx, Col(12, 10), launcher).HandleAsync(Signer, Ot, null, ct);

        result.Outcome.Should().Be(ResendMandateSignerIdentityOutcome.Sent);
        launcher.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task AC6_ReenvioDeJuridica_SigueSiendoNoRequiereValidacion_YElCodigoEsDistinto()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(model: MandateSignerModels.Juridica, method: null);

        var result = await Resender(ctx, Col(12, 20), new StubMandateSignerIdentityLauncher())
            .HandleAsync(Signer, Ot, null, ct);

        result.Outcome.Should().Be(ResendMandateSignerIdentityOutcome.NoRequiereValidacion);
        result.Outcome.Should().NotBe(ResendMandateSignerIdentityOutcome.IdentidadYaAprobada);
    }

    // ── Bug #15279: reenvío desde la fila de Identidad ─────────────────────

    [Fact]
    public async Task ReenvioDesdeIdentidad_EnUnaCompaniaQueYaNoEsDelMandatario_NoLanzaNada()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(aprobada: false);
        var launcher = new StubMandateSignerIdentityLauncher();

        var result = await Resender(ctx, Col(12, 10), launcher).HandleEnCompaniaAsync(Signer, Guid.NewGuid(), ct);

        result.Outcome.Should().Be(ResendMandateSignerIdentityOutcome.NotFound);
        launcher.Calls.Should().BeEmpty();
    }

    // ── AC7: firma ─────────────────────────────────────────────────────────

    [Fact]
    public void AC7_RangoTerminado_ConIdentidadVencida_LaFirmaSaleFueraDeVigencia_NuncaSinValidacionAprobada()
    {
        var vigencia = MandateValidityStatus.Compute(
            true, MandateValidityKinds.Range, new DateOnly(2026, 12, 1), FinRango, new DateOnly(2026, 12, 16));

        var firma = MandateSignerFirmaValidez.Evaluar(
            MandateSignerModels.Natural, MandateSignatureMethods.Biometria, vigencia,
            AdminIdentityVigencia.IdentityExpired, hasVaultSignature: false);

        firma!.Value.Valida.Should().BeFalse();
        firma.Value.Motivo.Should().Be(MandateSignerFirmaValidez.MotivoFueraDeVigencia);
    }

    [Fact]
    public async Task AC7_FichaConRangoTerminado_FirmaValidezOn_EsFueraDeVigencia()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();

        var item = await NewReader(ctx, Col(12, 16, 0)).GetByIdAsync(Signer, ct);

        item!.FirmaValidezOn(new DateOnly(2026, 12, 16))!.Value.Motivo
            .Should().Be(MandateSignerFirmaValidez.MotivoFueraDeVigencia);
    }

    [Fact]
    public void AC7_IdentidadVencida_ConVigenciaAlDia_NoEsFirmaValida_PeroTampocoDisparaOtroBloqueoQueElDeIdentidad()
    {
        // Defensa: identity_expired solo aparece con rango terminado; si la vigencia estuviera al día, la firma no es válida
        // por falta de identidad aprobada vigente (no por un bloqueo nuevo ni por relanzar validación).
        var firma = MandateSignerFirmaValidez.Evaluar(
            MandateSignerModels.Natural, MandateSignatureMethods.Biometria, MandateValidityStatus.Vigente,
            AdminIdentityVigencia.IdentityExpired, hasVaultSignature: false);

        firma!.Value.Valida.Should().BeFalse();
    }

    // ── AC4 (guardado): identity_expired cuenta como resuelta ─────────────

    [Fact]
    public void Guardado_IdentityExpired_CuentaComoResuelta_NoExigeNiLanzaOtraValidacion()
    {
        var existente = new MandateSignerItem { Id = Signer, IdentityStatus = AdminIdentityVigencia.IdentityExpired };

        MandateSignerSigningCapability
            .OrganismosSinMedioDeFirma([Ot], null, existente, signatureMethod: null)
            .Should().BeEmpty();
    }

    [Fact]
    public void Guardado_Expired_SigueSinContarComoResuelta()
    {
        var existente = new MandateSignerItem { Id = Signer, IdentityStatus = AdminIdentityVigencia.Expired };

        MandateSignerSigningCapability
            .OrganismosSinMedioDeFirma([Ot], null, existente, signatureMethod: null)
            .Should().ContainSingle();
    }

    // ── AC8: lo que NO vence ───────────────────────────────────────────────

    [Fact]
    public async Task AC8_PersonaJuridica_NoVenceIdentidad()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(model: MandateSignerModels.Juridica, method: null);

        (await NewReader(ctx, Col(12, 20)).GetByIdAsync(Signer, ct))!.IdentityStatus
            .Should().NotBe(AdminIdentityVigencia.IdentityExpired);
    }

    [Fact]
    public async Task AC8_FormatoEnBlanco_NoVenceIdentidad()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(model: MandateSignerModels.FormatoBlanco, method: null);

        (await NewReader(ctx, Col(12, 20)).GetByIdAsync(Signer, ct))!.IdentityStatus
            .Should().NotBe(AdminIdentityVigencia.IdentityExpired);
    }

    [Fact]
    public async Task AC8_FirmaDelBaul_NoVenceIdentidadConElRango()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(method: MandateSignatureMethods.Baul, vault: Guid.NewGuid());

        var item = await NewReader(ctx, Col(12, 20)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.Valid);
        item.IdentityValidUntil.Should().BeNull();
    }

    [Fact]
    public async Task AC8_LegadoSinFormaYSinBaul_ContaComoBiometria_YVenceConElRango()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(method: null);

        (await NewReader(ctx, Col(12, 20)).GetByIdAsync(Signer, ct))!.IdentityStatus
            .Should().Be(AdminIdentityVigencia.IdentityExpired);
    }

    [Fact]
    public async Task AC8_LegadoSinFormaConBaul_NoVence()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(method: null, vault: Guid.NewGuid());

        (await NewReader(ctx, Col(12, 20)).GetByIdAsync(Signer, ct))!.IdentityStatus
            .Should().Be(AdminIdentityVigencia.Valid);
    }

    [Theory]
    [InlineData(MandateSignerModels.Natural, MandateSignatureMethods.Biometria, false, MandateValidityKinds.Range, true)]
    [InlineData(MandateSignerModels.Natural, null, false, MandateValidityKinds.Range, true)]
    [InlineData(MandateSignerModels.Natural, null, true, MandateValidityKinds.Range, false)]
    [InlineData(MandateSignerModels.Natural, MandateSignatureMethods.Baul, false, MandateValidityKinds.Range, false)]
    [InlineData(MandateSignerModels.Natural, MandateSignatureMethods.Biometria, false, MandateValidityKinds.Fixed, false)]
    [InlineData(MandateSignerModels.Juridica, null, false, MandateValidityKinds.Range, false)]
    [InlineData(MandateSignerModels.FormatoBlanco, null, false, MandateValidityKinds.Range, false)]
    public void AC8_FinDeIdentidad_SoloAplicaALaNaturalConBiometriaYRango(
        string modelo, string? metodo, bool tieneBaul, string vigencia, bool aplica)
    {
        var fin = MandatarioIdentidadRango.FinDeIdentidad(modelo, metodo, tieneBaul, vigencia, FinRango);

        fin.Should().Be(aplica ? FinRango : null);
    }

    // ── AC9 / AC10 ─────────────────────────────────────────────────────────

    [Fact]
    public async Task AC9_CambioDeDocumento_ConRangoTerminado_LaValidacionAnteriorNoCuenta_NiComoVencida()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();
        var ficha = await ctx.MandateSigners.SingleAsync(ct);
        ficha.DocumentNumber = "999000111";
        await ctx.SaveChangesAsync(ct);

        var item = await NewReader(ctx, Col(12, 20)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.None);
        item.IdentityValidUntil.Should().BeNull();
    }

    [Fact]
    public async Task AC10_MandatarioExistente_AprobadaAntiguaYRangoYaTerminado_IdentityExpired_SinMigracion()
    {
        // La aprobación es de hace meses y el mandatario ya tenía su rango: el estado se calcula al leer, sin tocar datos.
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync(from: new DateOnly(2026, 1, 1), to: new DateOnly(2026, 6, 30));

        var item = await NewReader(ctx, Col(11, 30)).GetByIdAsync(Signer, ct);

        item!.IdentityStatus.Should().Be(AdminIdentityVigencia.IdentityExpired);
        item.IdentityValidUntil.Should().Be(new DateTimeOffset(2026, 6, 30, 23, 59, 59, TimeSpan.FromHours(-5)));
    }

    [Fact]
    public async Task ListByCompanyAsync_VeLoMismoQueLaFicha()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = await SeedAsync();

        var items = await NewReader(ctx, Col(12, 20)).ListByCompanyAsync(Compania, ct);

        items.Should().ContainSingle().Which.IdentityStatus.Should().Be(AdminIdentityVigencia.IdentityExpired);
        items[0].IdentityValidUntil.Should().Be(FinDelDia);
    }
}

using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Persons;

/// <summary>
/// HU #14788 (Feature #14787) — la identidad aprobada del mandatario vence con la fecha fin de su rango de vigencia (hora de
/// Colombia, día incluido). Vigencia fija: sin fin. Siempre se evalúa contra el rango ACTUAL, nunca el de cuando se aprobó.
/// El comprador, el vendedor y la prevalidación NO cambian (siguen en <see cref="BiometricRules.VigenciaDias"/>).
/// </summary>
public sealed class MandatarioIdentidadVenceConElRangoTests
{
    private static readonly Guid Signer = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateOnly FinRango = new(2026, 12, 15);

    // Reloj inyectado: instantes en hora de Colombia (-05:00) para no depender del huso de la máquina.
    private static DateTimeOffset Col(int dia, int hora, int minuto = 0, int mes = 12) =>
        new(2026, mes, dia, hora, minuto, 0, TimeSpan.FromHours(-5));

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();

    private static ProcedureInstanceBiometricValidation Propia(
        string status, DateTimeOffset createdAt, string numero = "123") =>
        new()
        {
            Id = Guid.NewGuid(),
            Status = status,
            PartyRole = BiometricRules.ParteMandatario,
            MandateSignerId = Signer,
            DocumentType = "CC",
            DocumentNumber = numero,
            ValidatedAt = status == BiometricEstados.Aprobado ? createdAt.AddMinutes(5) : null,
            CreatedAt = createdAt,
            CertificateHash = status == BiometricEstados.Aprobado ? "hash-abc" : null,
        };

    private void SeedPropias(params ProcedureInstanceBiometricValidation[] rowsNewestFirst) =>
        _repo.ListMandatarioValidationsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<ProcedureInstanceBiometricValidation>)rowsNewestFirst);

    private Task<IdentityVigenciaResult> Resolver(DateTimeOffset now, DateOnly? finRango, string numero = "123") =>
        new IdentityVigenciaPorDocumentoResolver(_repo)
            .ResolveMandatarioAsync(Signer, "CC", numero, now, finRango, TestContext.Current.CancellationToken);

    // 15/12 a las 23:59:59 hora de Colombia: el último instante en que la identidad aún cuenta.
    private static readonly DateTimeOffset FinDelDia = new(2026, 12, 15, 23, 59, 59, TimeSpan.FromHours(-5));

    [Fact]
    public async Task AC1_AprobadaConRangoHasta15_ConsultadaElDia15_EsValidaConValidUntilElDia15()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));

        var result = await Resolver(Col(15, 15), FinRango);

        result.Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
        result.ValidUntil.Should().Be(FinDelDia);
        result.ValidUntil!.Value.Offset.Should().Be(TimeSpan.FromHours(-5));
    }

    [Fact]
    public async Task AC1_AprobadaConRangoHasta15_ConsultadaElDia15_A_Las2359_SigueValida()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));

        (await Resolver(Col(15, 23, 59), FinRango)).Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
    }

    [Fact]
    public async Task AC2_AprobadaConRangoHasta15_ConsultadaElDia16_EsIdentidadVencida_ConValidUntilElDia15()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));

        var result = await Resolver(Col(16, 0), FinRango);

        result.Status.Should().Be(IdentityVigenciaEstados.IdentidadVencida);
        result.ValidUntil.Should().Be(FinDelDia);
        result.CertificateHash.Should().Be("hash-abc", "la validación sigue existiendo: solo dejó de contar por el rango");
    }

    [Fact]
    public async Task AC2_ElDiaCalendarioEsElDeColombia_NoElDeUtc()
    {
        // 15/12 a las 21:00 en Colombia = 16/12 02:00 UTC: en UTC ya es el día 16, en Colombia todavía es el 15.
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));

        var result = await Resolver(new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero), FinRango);

        result.Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
    }

    [Fact]
    public async Task AC3_AprobadaConVigenciaFija_EsValidaSinFechaDeFin_AunqueHayanPasadoMeses()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 1)));

        var result = await Resolver(Col(15, 10), finRango: null);

        result.Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
        result.ValidUntil.Should().BeNull();
    }

    [Fact]
    public async Task AC4_AlargarElRango_LaIdentidadVuelveAValer_SinNuevaValidacion()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));
        var hoy = Col(20, 10);

        (await Resolver(hoy, FinRango)).Status.Should().Be(IdentityVigenciaEstados.IdentidadVencida);

        var alargado = await Resolver(hoy, new DateOnly(2026, 12, 31));

        alargado.Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
        alargado.ValidUntil.Should().Be(new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.FromHours(-5)));
    }

    [Fact]
    public async Task AC4_AcortarElRangoAUnaFechaPasada_LaIdentidadVence()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));
        var hoy = Col(10, 10);

        (await Resolver(hoy, FinRango)).Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);

        (await Resolver(hoy, new DateOnly(2026, 12, 9))).Status.Should().Be(IdentityVigenciaEstados.IdentidadVencida);
    }

    [Fact]
    public async Task AC4_PasarDeRangoAFija_LaIdentidadVencidaVuelveAValerSinFin()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));
        var hoy = Col(20, 10);

        (await Resolver(hoy, FinRango)).Status.Should().Be(IdentityVigenciaEstados.IdentidadVencida);

        var fija = await Resolver(hoy, finRango: null);

        fija.Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
        fija.ValidUntil.Should().BeNull();
    }

    [Fact]
    public async Task AC4_PasarDeFijaARango_LaIdentidadVenceConElNuevoFin()
    {
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 1)));
        var hoy = Col(20, 10);

        (await Resolver(hoy, finRango: null)).Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);

        var conRango = await Resolver(hoy, FinRango);

        conRango.Status.Should().Be(IdentityVigenciaEstados.IdentidadVencida);
        conRango.ValidUntil.Should().Be(FinDelDia);
    }

    [Fact]
    public async Task AC4_RangoQueAunNoEmpieza_ConAprobada_IdentidadValidaConValidUntilElFinDelRango()
    {
        // La firma igual se bloquea por vigencia NoVigente (MandateValidityStatus); la identidad no se toca.
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));

        var result = await Resolver(Col(2, 10, mes: 12), new DateOnly(2027, 3, 31));

        result.Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
        result.ValidUntil.Should().Be(new DateTimeOffset(2027, 3, 31, 23, 59, 59, TimeSpan.FromHours(-5)));
    }

    [Theory]
    [InlineData(BiometricEstados.Expirado, IdentityVigenciaEstados.Vencida)]
    [InlineData(BiometricEstados.Rechazado, IdentityVigenciaEstados.SinValidacion)]
    [InlineData(BiometricEstados.EnProceso, IdentityVigenciaEstados.EnCurso)]
    public async Task AC5_EnlaceVencidoRechazadaOEnCurso_NoSeConfundenConIdentidadVencida(string estado, string esperado)
    {
        // «Vencida» (enlace expirado) sigue significando renovar; «identidad_vencida» es solo aprobada con el rango terminado.
        SeedPropias(Propia(estado, Col(14, 9)));

        var result = await Resolver(Col(20, 10), FinRango);

        result.Status.Should().Be(esperado);
        result.Status.Should().NotBe(IdentityVigenciaEstados.IdentidadVencida);
    }

    [Fact]
    public async Task AC5_UnaNuevaValidacionEnCurso_ConRangoTerminado_ManejaLaMasReciente()
    {
        SeedPropias(
            Propia(BiometricEstados.EnProceso, Col(19, 9)),
            Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11)));

        (await Resolver(Col(20, 10), FinRango)).Status.Should().Be(IdentityVigenciaEstados.EnCurso);
    }

    [Fact]
    public async Task AC9_CambioDeDocumento_LaAprobadaDelDocumentoAnteriorNoCuenta_NiSiquieraComoVencida()
    {
        // La validación anterior es del documento 999: con el rango terminado no debe verse como «identidad vencida».
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11), numero: "999"));

        var result = await Resolver(Col(20, 10), FinRango, numero: "123");

        result.Status.Should().Be(IdentityVigenciaEstados.SinValidacion);
        result.ValidUntil.Should().BeNull();
    }

    [Fact]
    public async Task AC9_CambioDeDocumento_LaNuevaValidacionAprobadaVenceConElRangoActual()
    {
        SeedPropias(
            Propia(BiometricEstados.Aprobado, Col(5, 9)),
            Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 11), numero: "999"));

        (await Resolver(Col(10, 10), FinRango)).Status.Should().Be(IdentityVigenciaEstados.AprobadaVigente);
        (await Resolver(Col(16, 10), FinRango)).Status.Should().Be(IdentityVigenciaEstados.IdentidadVencida);
    }

    [Fact]
    public async Task AC10_MandatarioExistente_AprobadaAntiguaConRangoYaTerminado_EsIdentidadVencida_SinMigracion()
    {
        // Aprobada hace meses, cuando el mandatario no tenía fin de identidad: al leer se calcula con su rango actual.
        SeedPropias(Propia(BiometricEstados.Aprobado, Col(1, 9, mes: 3)));

        var result = await Resolver(Col(30, 10), new DateOnly(2026, 6, 30));

        result.Status.Should().Be(IdentityVigenciaEstados.IdentidadVencida);
        result.ValidUntil.Should().Be(new DateTimeOffset(2026, 6, 30, 23, 59, 59, TimeSpan.FromHours(-5)));
    }

    [Fact]
    public async Task AC8_Comprador_VendedorOPrevalidacion_SiguenConLaVentanaDe30Dias()
    {
        // Regresión: ResolveAsync (comprador/vendedor/prevalidación) no cambia; su vigencia sigue siendo la de BiometricRules.
        var ct = TestContext.Current.CancellationToken;
        var tenantId = Guid.NewGuid();
        var hoy = Col(20, 10);
        var aprobada = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            Status = BiometricEstados.Aprobado,
            DocumentType = "CC",
            DocumentNumber = "123",
            ValidatedAt = hoy.AddDays(-40),
            ValidUntil = hoy.AddDays(-10),
            CreatedAt = hoy.AddDays(-40),
        };
        _repo.ListBiometricValidationsByPersonAsync(tenantId, "CC", "123", 0, 1, Arg.Any<CancellationToken>())
            .Returns(((IReadOnlyList<ProcedureInstanceBiometricValidation>)[aprobada], 1, false));

        var result = await new IdentityVigenciaPorDocumentoResolver(_repo).ResolveAsync(tenantId, "CC", "123", hoy, ct);

        result.Status.Should().Be(IdentityVigenciaEstados.Vencida);
    }
}

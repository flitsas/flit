using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Un trámite que salió de borrador con la identidad vigente la conserva aunque venza por tiempo (30 días). En borrador,
/// sin salida registrada o si la identidad se aprobó después de salir, no.
/// </summary>
/// <remarks>Datos ficticios (documento 9000000xxx).</remarks>
public sealed class IdentidadVencidaPorTiempoTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ValidadaA = new(2026, 10, 8, 14, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FinVigencia = new(2026, 11, 7, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SalioVigente = new(2026, 10, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SalioAntesDeAprobar = new(2026, 10, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SalioYaVencida = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Tenant = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Documento = "9000000916";

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();

    private static ProcedureInstanceBiometricValidation Identidad(
        Guid? tramiteId = null, string? parte = null, string status = BiometricEstados.Aprobado, bool sinValidUntil = false) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Tenant,
        ProcedureInstanceId = tramiteId,
        PartyRole = parte,
        Status = status,
        Name = "Persona de prueba",
        DocumentType = "CC",
        DocumentNumber = Documento,
        Email = "persona@example.test",
        TokenHash = Guid.NewGuid().ToString("N"),
        ExpiresAt = ValidadaA.AddDays(1),
        CreatedAt = ValidadaA.AddHours(-1),
        ValidatedAt = ValidadaA,
        ValidUntil = sinValidUntil ? null : FinVigencia,
    };

    private static ProcedureInstance Tramite(string status)
    {
        var i = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.Matricula,
            Id = Guid.NewGuid(),
            TenantId = Tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT9-0000916",
            Status = status,
            CreatedAt = SalioAntesDeAprobar.AddDays(-1),
        };
        i.Actors.Add(new ProcedureInstanceActor
        {
            Id = Guid.NewGuid(),
            TenantId = Tenant,
            ProcedureInstanceId = i.Id,
            ActorType = "comprador",
            DocumentType = "CC",
            DocumentNumber = Documento,
            FullName = "Persona de prueba",
            PersonType = "natural",
        });
        return i;
    }

    public static TheoryData<string, DateTimeOffset?, bool> Casos => new()
    {
        { TramiteEstado.Aprobado, SalioVigente, true },
        { TramiteEstado.Entregado, SalioVigente, true },
        { TramiteEstado.Borrador, SalioVigente, false },
        { TramiteEstado.Aprobado, SalioAntesDeAprobar, false },
        { TramiteEstado.Aprobado, SalioYaVencida, false }, // sin fecha de aprobacion rige la salida de borrador
        { TramiteEstado.Aprobado, FinVigencia, false },
        { TramiteEstado.Aprobado, null, false },
    };

    [Theory]
    [MemberData(nameof(Casos))]
    public void Regla_ConValidUntilOCalculado(string status, DateTimeOffset? salida, bool conserva)
    {
        BiometricRules.EsAprobadaVigenteParaTramite(Identidad(), status, Now, salida).Should().Be(conserva);
        BiometricRules.EsAprobadaVigenteParaTramite(Identidad(sinValidUntil: true), status, Now, salida).Should().Be(conserva);
    }

    [Theory]
    [InlineData(BiometricEstados.Expirado)]
    [InlineData(BiometricEstados.Rechazado)]
    public void Regla_SoloAplicaAAprobadas(string estado) =>
        BiometricRules.EsAprobadaVigenteParaTramite(Identidad(status: estado), TramiteEstado.Aprobado, Now, SalioVigente)
            .Should().BeFalse();

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task Gate_FilaPropiaVencidaPorTiempo(string status, DateTimeOffset? salida, bool conserva)
    {
        var i = Tramite(status);
        i.BiometricValidations.Add(Identidad(i.Id, BiometricRules.ParteComprador));
        _repo.GetSalidaDeBorradorAtAsync(i.Id, Tenant, Arg.Any<CancellationToken>()).Returns(salida);
        _repo.FindProtegidaPorVencimientoManualAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(),
                Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns((ProcedureInstanceBiometricValidation?)null);

        var aprobadas = await IdentityApprovalResolver.ResolveApprovedPartiesAsync(_repo, i, Now, Ct);

        aprobadas.Contains(BiometricRules.ParteComprador).Should().Be(conserva);
    }

    [Fact]
    public async Task Gate_FilaPropiaVencida_DeOtroDocumento_NoAcredita()
    {
        var i = Tramite(TramiteEstado.Aprobado);
        var ajena = Identidad(i.Id, BiometricRules.ParteComprador);
        ajena.DocumentNumber = "9000000999";
        i.BiometricValidations.Add(ajena);
        _repo.GetSalidaDeBorradorAtAsync(i.Id, Tenant, Arg.Any<CancellationToken>()).Returns(SalioVigente);
        _repo.FindProtegidaPorVencimientoManualAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(),
                Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns((ProcedureInstanceBiometricValidation?)null);

        var aprobadas = await IdentityApprovalResolver.ResolveApprovedPartiesAsync(_repo, i, Now, Ct);

        aprobadas.Should().BeEmpty();
    }

    // ── Aprobado: conserva la firma con la que se aprobó ──

    private static readonly DateTimeOffset AprobadoVigente = new(2026, 10, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset AprobadoYaVencida = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, DateTimeOffset, DateTimeOffset?, bool> CasosAprobado => new()
    {
        // Validada DESPUÉS de salir de borrador (sin placa exenta / cambio de actor) y aprobado con ella.
        { TramiteEstado.Aprobado, SalioAntesDeAprobar, AprobadoVigente, true },
        { TramiteEstado.Revocado, SalioAntesDeAprobar, AprobadoVigente, true },
        // Igual, pero vencida antes de que el OT aprobara.
        { TramiteEstado.Aprobado, SalioAntesDeAprobar, AprobadoYaVencida, true },
        // Validada después de aprobar: no cuenta.
        { TramiteEstado.Aprobado, SalioAntesDeAprobar, ValidadaA.AddHours(-1), false },
        // Venció antes de que el trámite saliera de borrador: no estaba vigente en curso.
        { TramiteEstado.Aprobado, SalioYaVencida, AprobadoYaVencida, false },
        // En curso (sin aprobar) la regla de aprobado no aplica.
        { TramiteEstado.Entregado, SalioAntesDeAprobar, AprobadoVigente, false },
    };

    [Theory]
    [MemberData(nameof(CasosAprobado))]
    public async Task Gate_Aprobado_FilaPropiaYReferenciada(
        string status, DateTimeOffset salida, DateTimeOffset? aprobacion, bool conserva)
    {
        foreach (var propia in new[] { true, false })
        {
            var i = Tramite(status);
            var bio = Identidad(propia ? i.Id : null, propia ? BiometricRules.ParteComprador : null);
            if (propia)
                i.BiometricValidations.Add(bio);
            _repo.GetSalidaDeBorradorAtAsync(i.Id, Tenant, Arg.Any<CancellationToken>()).Returns(salida);
            _repo.GetAprobacionAtAsync(i.Id, Tenant, Arg.Any<CancellationToken>()).Returns(aprobacion);
            _repo.FindProtegidaPorVencimientoManualAsync(
                    Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(),
                    Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
                .Returns((ProcedureInstanceBiometricValidation?)null);
            _repo.FindFirmaDeAprobadoAsync(
                    Tenant, "CC", Documento, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset?>(),
                    Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(c => !propia && BiometricRules.EsAprobadaVigenteParaTramite(
                    bio, TramiteEstado.Aprobado, Now, c.ArgAt<DateTimeOffset?>(4), c.ArgAt<DateTimeOffset>(5))
                    ? bio
                    : null);

            var aprobadas = await IdentityApprovalResolver.ResolveApprovedPartiesAsync(_repo, i, Now, Ct);

            aprobadas.Contains(BiometricRules.ParteComprador).Should().Be(conserva, propia ? "fila propia" : "referenciada");
        }
    }

    [Theory]
    [InlineData(10, 25, true)]   // vencida a mano DESPUÉS de aprobar: conserva aunque pase el fin previo
    [InlineData(10, 15, false)]  // vencida a mano ANTES de aprobar y el trámite no salió con ella
    public void Aprobado_VencidaAMano_SegunCuandoSeVencio(int mes, int dia, bool conserva)
    {
        var bio = Identidad();
        bio.VencerManualmente(new DateTimeOffset(2026, mes, dia, 9, 0, 0, TimeSpan.Zero));

        BiometricRules.EsAprobadaVigenteParaTramite(bio, TramiteEstado.Aprobado, Now, SalioAntesDeAprobar, AprobadoVigente)
            .Should().Be(conserva);
    }

    [Fact]
    public async Task ListadoYEvaluador_Aprobado_ValidadaDespuesDeSalirDeBorrador_Firmado_EnLote()
    {
        var aprobado = Tramite(TramiteEstado.Aprobado);
        var entregado = Tramite(TramiteEstado.Entregado);
        PrepararLote(aprobado, entregado);
        _repo.ListSalidasDeBorradorAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, DateTimeOffset>
            {
                [aprobado.Id] = SalioAntesDeAprobar, [entregado.Id] = SalioAntesDeAprobar,
            });
        _repo.ListAprobacionesAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, DateTimeOffset> { [aprobado.Id] = AprobadoVigente });

        var filas = await new ListProcedureInstancesHandler(_repo).HandleAsync(Tenant, Ct);
        var evaluador = new TramiteFirmaEvaluator(_repo);
        var contexto = await evaluador.CargarContextoAsync([aprobado, entregado], Now, Ct);

        filas.Single(f => f.Id == aprobado.Id).FirmaCompradorEstado.Should().Be(FirmaParteEstados.Firmado);
        filas.Single(f => f.Id == entregado.Id).FirmaCompradorEstado.Should().Be(FirmaParteEstados.Pendiente);
        evaluador.Evaluar(aprobado, contexto, Now).FirmadoPorTodas.Should().BeTrue();
        evaluador.Evaluar(entregado, contexto, Now).FirmadoPorTodas.Should().BeFalse();
        await _repo.Received(2).ListAprobacionesAsync(
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(aprobado.Id)),
            Arg.Any<CancellationToken>());
        await _repo.DidNotReceive().GetAprobacionAtAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    private void PrepararLote(params ProcedureInstance[] instancias)
    {
        _repo.ListWithSummaryGraphAsync(Tenant, ListProcedureInstancesHandler.MaxItems, Arg.Any<CancellationToken>())
            .Returns(instancias);
        _repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        _repo.GetUserDisplayNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string>());
        _repo.ListVigenteApprovedIdentityKeysAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<string>());
        _repo.ListProtegidasPorVencimientoManualKeysAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, IReadOnlyList<IdentidadVencidaManual>>());
        _repo.ListVencidasPorTiempoKeysAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, IReadOnlyList<IdentidadVencidaManual>>
            {
                [BiometricRules.IdentidadKey(Tenant, "CC", Documento)] = [new(ValidadaA, FinVigencia, PorTiempo: true)],
            });
        _repo.ListFirmaBaulVigenciaKeysAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, bool>(StringComparer.Ordinal));
        _repo.ListSalidasDeBorradorAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(instancias.ToDictionary(i => i.Id, _ => SalioVigente));
    }

    [Fact]
    public async Task Listado_AprobadoConIdentidadReferenciadaVencida_SigueFirmado_EnLote()
    {
        var a = Tramite(TramiteEstado.Aprobado);
        var b = Tramite(TramiteEstado.Entregado);
        var borrador = Tramite(TramiteEstado.Borrador);
        PrepararLote(a, b, borrador);

        var filas = await new ListProcedureInstancesHandler(_repo).HandleAsync(Tenant, Ct);

        filas.Where(f => f.Id != borrador.Id).Should()
            .OnlyContain(f => f.FirmaCompradorEstado == FirmaParteEstados.Firmado);
        filas.Single(f => f.Id == borrador.Id).FirmaCompradorEstado.Should().Be(FirmaParteEstados.Pendiente);
        await _repo.Received(1).ListVencidasPorTiempoKeysAsync(
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Is<IReadOnlyCollection<string>>(d => d.Count == 1 && d.Contains(Documento)),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await _repo.DidNotReceive().GetSalidaDeBorradorAtAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Listado_SoloBorradores_NoConsultaVencidasPorTiempo()
    {
        PrepararLote(Tramite(TramiteEstado.Borrador));

        await new ListProcedureInstancesHandler(_repo).HandleAsync(Tenant, Ct);

        await _repo.DidNotReceive().ListVencidasPorTiempoKeysAsync(
            Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EvaluadorDeFirmas_AprobadoConIdentidadReferenciadaVencida_LaDaPorFirmada()
    {
        var i = Tramite(TramiteEstado.Aprobado);
        PrepararLote(i);
        var evaluador = new TramiteFirmaEvaluator(_repo);

        var contexto = await evaluador.CargarContextoAsync([i], Now, Ct);

        evaluador.Evaluar(i, contexto, Now).FirmadoPorTodas.Should().BeTrue();
    }
}

using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Tests.Identity;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15279 — identidad APROBADA cuya vigencia de 30 días ya pasó. En borrador, subsanación, preparado,
/// preasignación y asignado (sin firma conservada) el gestor puede generar una validación NUEVA; nada se envía solo; la
/// fila aprobada queda intacta. En los demás estados, con identidad vigente, conservada o vencida a mano no cambia nada.
/// </summary>
public sealed class AprobadaVencidaRevalidacionTests
{
    private const string Documento = "1020304050";
    private const string Subsanacion = "rechazado+subsanacion";

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IKyverumVerifyClient _kyverum = Substitute.For<IKyverumVerifyClient>();
    private readonly ISignatureVaultPolicy _vault = Substitute.For<ISignatureVaultPolicy>();

    public static TheoryData<string> CincoEstados => new()
    {
        TramiteEstado.Borrador,
        Subsanacion,
        TramiteEstado.Preparado,
        TramiteEstado.Preasignacion,
        TramiteEstado.Asignado,
    };

    public static TheoryData<string> OtrosEstados => new()
    {
        TramiteEstado.Entregado,
        TramiteEstado.Rechazado,
    };

    public AprobadaVencidaRevalidacionTests()
    {
        _repo.ListInFlightByDocumentAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<ProcedureInstanceBiometricValidation>());
        _repo.ListInFlightBlockersByDocumentAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<ProcedureInstanceBiometricValidation>());
        _repo.FindVigenteApprovedByDocumentAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((ProcedureInstanceBiometricValidation?)null);
        _repo.FindProtegidaPorVencimientoManualAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset?>(),
                Arg.Any<CancellationToken>())
            .Returns((ProcedureInstanceBiometricValidation?)null);
        _vault.ResolveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((SignatureVaultMatch?)null);
        _kyverum.StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>())
            .Returns(new KyverumVerifyStartResult("kyv_new", "https://capture/kyv_new", "whsec", "pending", "{}", null));
    }

    /// <summary>Matrícula con el comprador y, si <paramref name="haceDias"/> no es nulo, su validación aprobada.</summary>
    private (ProcedureInstance Instance, ProcedureInstanceBiometricValidation Aprobada) Tramite(
        string status, int? haceDias = 40)
    {
        var now = DateTimeOffset.UtcNow;
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For("matricula_inicial"),
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000040",
            Status = status == Subsanacion ? TramiteEstado.Rechazado : status,
            SubsanacionActiva = status == Subsanacion,
            CreatedAt = now.AddDays(-45),
        };
        instance.Actors.Add(new ProcedureInstanceActor
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureInstanceId = instance.Id,
            ActorType = BiometricRules.ParteComprador,
            FullName = "Ana Ríos",
            DocumentType = "CC",
            DocumentNumber = Documento,
            PersonType = "natural",
            Email = "ana@prueba.test",
            Ordinal = 1,
        });

        var validadaEl = now.AddDays(-(haceDias ?? 40));
        var aprobada = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureInstanceId = instance.Id,
            PartyRole = BiometricRules.ParteComprador,
            Name = "Ana Ríos",
            DocumentType = "CC",
            DocumentNumber = Documento,
            Email = "ana@prueba.test",
            RegisteredEmail = "ana@prueba.test",
            Status = BiometricEstados.Aprobado,
            Provider = BiometricProviders.Kyverum,
            KyverumVerificationId = "kyv_old",
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = validadaEl.AddHours(24),
            CreatedAt = validadaEl.AddMinutes(-10),
            ValidatedAt = validadaEl,
            ValidUntil = BiometricRules.FechaFinVigencia(validadaEl),
            ApprovalOrigin = BiometricApprovalOrigins.Automatica,
        };
        if (haceDias is not null)
            instance.BiometricValidations.Add(aprobada);

        _repo.GetByIdWithBiometricsAndActorsAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _repo.GetByIdAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _repo.GetBiometricByIdWithPersonAsync(aprobada.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(aprobada);
        return (instance, aprobada);
    }

    /// <summary>La identidad vencida de la persona está en OTRO trámite o en una prevalidación.</summary>
    private void VencidaEnOtroLado(bool porTiempo = true)
    {
        var fin = DateTimeOffset.UtcNow.AddDays(-10);
        _repo.ListVencidasPorTiempoKeysAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, IReadOnlyList<IdentidadVencidaManual>>
            {
                [BiometricRules.IdentidadKey(_tenantId, "CC", Documento)] =
                    [new IdentidadVencidaManual(fin.AddDays(-30), fin, PorTiempo: porTiempo, SoloAprobados: !porTiempo)],
            });
    }

    private IniciarKyverumVerifyHandler IniciarHandler() =>
        new(_repo, _kyverum, new FakeWebhookSecretProtector(),
            Substitute.For<IIdentityValidationEventPublisher>(), Substitute.For<IIdentityValidationAuditLog>(), _vault);

    private AdminReenviarValidacionIdentidadHandler AdminHandler() =>
        new(_repo, _kyverum, new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum },
            new FakeWebhookSecretProtector(), Substitute.For<IIdentityValidationEventPublisher>(),
            Substitute.For<IIdentityValidationAuditLog>(), IniciarHandler(), vaultPolicy: _vault);

    private EnsureIdentityAndNotifyHandler Notifier() =>
        new(new EnsureIdentityHandler(_repo, _vault), IniciarHandler(), new SimularBiometriaHandler(_repo),
            new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum });

    private async Task SinEnvioAsync() =>
        await _kyverum.DidNotReceive().StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());

    private static void AprobadaIntactaYUnaNueva(ProcedureInstance instance, ProcedureInstanceBiometricValidation vieja)
    {
        vieja.Status.Should().Be(BiometricEstados.Aprobado);
        instance.BiometricValidations.Should().HaveCount(2)
            .And.Contain(v => v.Id != vieja.Id && v.Status == BiometricEstados.EnProceso);
    }

    // ── El gestor decide: los cinco estados ────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task Reenviables_ListaALaPersonaComoVencida(string status)
    {
        var (instance, _) = Tramite(status);

        var (result, _) = await new ListValidacionesReenviablesHandler(_repo, _vault)
            .HandleAsync(instance.Id, _tenantId, TestContext.Current.CancellationToken);

        var persona = result!.Personas.Should().ContainSingle().Subject;
        persona.IdentidadVencida.Should().BeTrue();
        persona.ValidationId.Should().BeNull();
        persona.Status.Should().Be(ValidacionReenviableEstados.Vencida);
    }

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task ReenvioPorIdDeLaAprobada_CreaUnaNuevaYConservaElHistorial(string status)
    {
        var (instance, vieja) = Tramite(status);

        var (result, error, _, _) = await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(instance.Id, vieja.Id, null, null, _tenantId, null, Guid.NewGuid()),
            TestContext.Current.CancellationToken);

        error.Should().BeNull();
        result!.Validation.Id.Should().NotBe(vieja.Id);
        AprobadaIntactaYUnaNueva(instance, vieja);
    }

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task ReenvioPorPersona_CreaUnaNueva(string status)
    {
        var (instance, vieja) = Tramite(status);

        var (_, error, _, _) = await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(
                instance.Id, null, BiometricRules.ParteComprador, 1, _tenantId, null, Guid.NewGuid()),
            TestContext.Current.CancellationToken);

        error.Should().BeNull();
        AprobadaIntactaYUnaNueva(instance, vieja);
    }

    [Theory]
    [InlineData(TramiteEstado.Borrador)]
    [InlineData(Subsanacion)]
    public async Task Asistente_IniciaUnaNueva(string status)
    {
        var (instance, vieja) = Tramite(status);

        var (_, error, _) = await IniciarHandler().HandleAsync(
            instance.Id, _tenantId, new IniciarBiometriaInput(BiometricRules.ParteComprador, "", "", "", ""),
            TestContext.Current.CancellationToken);

        error.Should().BeNull();
        AprobadaIntactaYUnaNueva(instance, vieja);
    }

    [Fact]
    public async Task AsistenteSimulado_IniciaUnaNueva()
    {
        var (instance, vieja) = Tramite(TramiteEstado.Borrador);

        var (_, error, _) = await new IniciarBiometriaHandler(_repo, _vault).HandleAsync(
            instance.Id, _tenantId,
            new IniciarBiometriaInput(BiometricRules.ParteComprador, "Ana Ríos", "CC", Documento, "ana@prueba.test"),
            TestContext.Current.CancellationToken);

        error.Should().BeNull();
        instance.BiometricValidations.Should().HaveCount(2);
        vieja.Status.Should().Be(BiometricEstados.Aprobado);
    }

    // ── Lo que no cambia ───────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(OtrosEstados))]
    public async Task OtrosEstados_NoSeListaNiSeRevalida(string status)
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, vieja) = Tramite(status);

        var (listado, _) = await new ListValidacionesReenviablesHandler(_repo, _vault).HandleAsync(instance.Id, _tenantId, ct);
        var (_, error, _, _) = await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(instance.Id, vieja.Id, null, null, _tenantId, null, Guid.NewGuid()), ct);

        listado!.Personas.Should().BeEmpty();
        error.Should().Be(AdminReenviarValidacionIdentidadHandler.IdentidadAprobada);
        await SinEnvioAsync();
    }

    [Fact]
    public async Task TramiteAprobado_RechazaElReenvio()
    {
        var (instance, vieja) = Tramite(TramiteEstado.Aprobado);

        var (_, error, _, _) = await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(instance.Id, vieja.Id, null, null, _tenantId, null, Guid.NewGuid()),
            TestContext.Current.CancellationToken);

        error.Should().Be(TramiteEstadoErrores.IdentidadReenvioNoDisponible);
        await SinEnvioAsync();
    }

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task Vigente_SigueBloqueando(string status)
    {
        var (instance, vigente) = Tramite(status, haceDias: 5);

        var (_, error, _, _) = await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(instance.Id, vigente.Id, null, null, _tenantId, null, Guid.NewGuid()),
            TestContext.Current.CancellationToken);

        error.Should().Be(AdminReenviarValidacionIdentidadHandler.IdentidadAprobada);
        await SinEnvioAsync();
    }

    [Theory]
    [InlineData(Subsanacion)]
    [InlineData(TramiteEstado.Preparado)]
    [InlineData(TramiteEstado.Preasignacion)]
    [InlineData(TramiteEstado.Asignado)]
    [InlineData(TramiteEstado.Entregado)]
    public async Task FirmaConservada_SigueFirmadoYNoSeRevalida(string status)
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, vieja) = Tramite(status);
        Lote(instance);
        _repo.ListSalidasDeBorradorAsync(
                Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, DateTimeOffset> { [instance.Id] = vieja.ValidatedAt!.Value.AddDays(1) });
        _repo.GetByIdWithWizardGraphAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        // Salió de borrador con la identidad vigente: el trámite conserva la firma.
        _repo.GetSalidaDeBorradorAtAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>())
            .Returns(vieja.ValidatedAt!.Value.AddDays(1));

        var (listado, _) = await new ListValidacionesReenviablesHandler(_repo, _vault).HandleAsync(instance.Id, _tenantId, ct);
        var (_, error, _, _) = await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(instance.Id, vieja.Id, null, null, _tenantId, null, Guid.NewGuid()), ct);
        var (asegurada, _) = await Notifier().HandleAsync(instance.Id, _tenantId, BiometricRules.ParteComprador, ct: ct);

        (await new TramiteFirmaGate(_repo, _vault).PartesSinFirmaAsync(instance.Id, _tenantId, ct)).Should().BeEmpty();
        (await new ListProcedureInstancesHandler(_repo).HandleAsync(_tenantId, ct))
            .Should().ContainSingle().Which.IdentidadVencida.Should().BeFalse();
        listado!.Personas.Should().BeEmpty();
        error.Should().Be(AdminReenviarValidacionIdentidadHandler.IdentidadAprobada);
        // En entregado el disparo automático nunca aplica (sin cambios): responde not_draft y no envía.
        if (status != TramiteEstado.Entregado)
            asegurada!.Notificacion.Should().Be(IdentityNotificationOutcomes.NoRequerida);
        await SinEnvioAsync();
    }

    // ── Columnas y marcas para la pantalla ─────────────────────────────────────────────────

    private void Lote(ProcedureInstance instance)
    {
        // Con placa: sin ella la matrícula está exenta de firma y no se marca.
        instance.FieldValues.Add(new ProcedureInstanceFieldValue { FieldKey = "plate", ValueText = "ABC123" });
        _repo.ListWithSummaryGraphAsync(_tenantId, ListProcedureInstancesHandler.MaxItems, Arg.Any<CancellationToken>())
            .Returns([instance]);
        _repo.ListByIdsConActoresYValidacionesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([instance]);
    }

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task ListadoYModuloValidaciones_MarcanLaVencida(string status)
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, vieja) = Tramite(status);
        Lote(instance);

        var filas = await new ListProcedureInstancesHandler(_repo).HandleAsync(_tenantId, ct);
        var revalidables = await ListTenantBiometricValidationsHandler.RevalidablesAsync(
            _repo, [vieja], DateTimeOffset.UtcNow, ct);

        filas.Should().ContainSingle().Which.IdentidadVencida.Should().BeTrue();
        ListTenantBiometricValidationsHandler.PuedeRevalidar(vieja, revalidables, DateTimeOffset.UtcNow).Should().BeTrue();
    }

    [Theory]
    [InlineData(TramiteEstado.Entregado, 40)]
    [InlineData(TramiteEstado.Asignado, 5)]
    public async Task ListadoYModuloValidaciones_NoMarcanOtrosCasos(string status, int haceDias)
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, vieja) = Tramite(status, haceDias);
        Lote(instance);

        var filas = await new ListProcedureInstancesHandler(_repo).HandleAsync(_tenantId, ct);
        var revalidables = await ListTenantBiometricValidationsHandler.RevalidablesAsync(
            _repo, [vieja], DateTimeOffset.UtcNow, ct);

        filas.Should().ContainSingle().Which.IdentidadVencida.Should().BeFalse();
        revalidables.Should().BeEmpty();
    }

    // ── Hallazgos de revisión ──────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task Asistente_ElListadoDeValidacionesMarcaLaVencida(string status)
    {
        var (instance, _) = Tramite(status);

        var (result, _) = await new ListBiometriaHandler(_repo, new BiometricsProviderOptions(), _vault)
            .HandleAsync(instance.Id, _tenantId, TestContext.Current.CancellationToken);

        result!.Validations.Should().ContainSingle().Which.IdentidadVencida.Should().BeTrue();
        result.IdentidadVencidaActores.Should().ContainSingle()
            .Which.Should().Be(new IdentidadVencidaActorDto(BiometricRules.ParteComprador, Documento, 1));
    }

    [Theory]
    [InlineData(TramiteEstado.Entregado, 40)]
    [InlineData(TramiteEstado.Borrador, 5)]
    public async Task Asistente_NoMarcaOtrosCasos(string status, int haceDias)
    {
        var (instance, _) = Tramite(status, haceDias);

        var (result, _) = await new ListBiometriaHandler(_repo, new BiometricsProviderOptions(), _vault)
            .HandleAsync(instance.Id, _tenantId, TestContext.Current.CancellationToken);

        result!.IdentidadVencidaActores.Should().BeNull();
        result.Validations.Should().OnlyContain(v => !v.IdentidadVencida);
    }

    [Fact]
    public async Task Listado_DiceQuePartesVencieron()
    {
        var (instance, _) = Tramite(TramiteEstado.Asignado);
        Lote(instance);

        var filas = await new ListProcedureInstancesHandler(_repo).HandleAsync(_tenantId, TestContext.Current.CancellationToken);

        filas.Should().ContainSingle().Which.PartesIdentidadVencida.Should().Equal(BiometricRules.ParteComprador);
    }

    [Fact]
    public void TramiteExentoDeFirma_NoSeMarca()
    {
        var (instance, _) = Tramite(TramiteEstado.Borrador);

        var fila = ListProcedureInstancesHandler.ToSummary(
            instance, new HashSet<string>(), firmaExenta: true, partesVencidas: [BiometricRules.ParteComprador]);

        fila.IdentidadVencida.Should().BeFalse();
        fila.PartesIdentidadVencida.Should().BeEmpty();
    }

    [Fact]
    public async Task FirmaGateNotificar_CopropietarioVencido_LoInforma()
    {
        var (instance, vencida) = Tramite(TramiteEstado.Asignado);
        var principal = instance.Actors.Single();
        principal.Ordinal = 2;
        instance.Actors.Add(new ProcedureInstanceActor
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureInstanceId = instance.Id,
            ActorType = BiometricRules.ParteComprador,
            FullName = "Beto Gil",
            DocumentType = "CC",
            DocumentNumber = "900800700",
            PersonType = "natural",
            Email = "beto@prueba.test",
            Ordinal = 1,
        });
        var vigente = DateTimeOffset.UtcNow.AddDays(-2);
        instance.BiometricValidations.Add(new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureInstanceId = instance.Id,
            PartyRole = BiometricRules.ParteComprador,
            DocumentType = "CC",
            DocumentNumber = "900800700",
            Status = BiometricEstados.Aprobado,
            CreatedAt = vigente,
            ValidatedAt = vigente,
            ValidUntil = BiometricRules.FechaFinVigencia(vigente),
        });
        _repo.GetByIdWithWizardGraphAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(instance);

        var partes = await FirmaGate.NotificarAsync(
            new EnsureIdentityFirmaPendienteNotifier(Notifier()), instance.Id, _tenantId,
            [BiometricRules.ParteComprador], null, TestContext.Current.CancellationToken);

        vencida.DocumentNumber.Should().Be(Documento);
        partes.Should().ContainSingle().Which.Notificacion.Should().Be(FirmaNotificacionEstados.IdentidadVencida);
        await SinEnvioAsync();
    }

    [Fact]
    public async Task ModuloValidaciones_ConValidacionEnVueloEnOtroLado_NoOfreceRevalidar()
    {
        var (instance, vieja) = Tramite(TramiteEstado.Asignado);
        Lote(instance);
        _repo.ListInFlightBlockersByDocumentAsync(
                Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns([new ProcedureInstanceBiometricValidation { Status = BiometricEstados.EnProceso }]);

        var revalidables = await ListTenantBiometricValidationsHandler.RevalidablesAsync(
            _repo, [vieja], DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);

        revalidables.Should().BeEmpty();
    }

    // ── Tracking del vencimiento (derivado al leer) ────────────────────────────────────────

    [Fact]
    public async Task Bitacora_SinEventos_MuestraAprobacionYVencimiento()
    {
        var (instance, vieja) = Tramite(TramiteEstado.Asignado);
        vieja.Provider = BiometricProviders.Mock;
        Lote(instance);
        _repo.GetBiometricByIdAsync(vieja.Id, Arg.Any<CancellationToken>()).Returns(vieja);
        _repo.ListIdentityAuditByValidationAsync(vieja.Id, Arg.Any<CancellationToken>()).Returns([]);

        var (result, _) = await new GetIdentityAuditByValidationHandler(_repo)
            .HandleAsync(_tenantId, vieja.Id, TestContext.Current.CancellationToken);

        result!.Events.Select(e => e.Stage).Should().Equal(
            IdentidadVencidaHitos.EtapaAprobada, IdentidadVencidaHitos.EtapaVencida);
        result.Events[1].OccurredAt.Should().Be(vieja.ValidUntil!.Value);
        result.Events[1].ConservaFirma.Should().BeFalse();
        IdentityAuditParaCliente.Aplicar(result.Events).Should().HaveCount(2);
    }

    [Fact]
    public async Task Bitacora_DeLaValidacionPosterior_TraeLaAprobacionAnteriorYSuVencimiento()
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, vieja) = Tramite(TramiteEstado.Asignado);
        Lote(instance);
        await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(instance.Id, vieja.Id, null, null, _tenantId, null, Guid.NewGuid()), ct);
        var nueva = instance.BiometricValidations.Single(v => v.Id != vieja.Id);
        _repo.GetBiometricByIdAsync(nueva.Id, Arg.Any<CancellationToken>()).Returns(nueva);
        _repo.ListIdentityAuditByValidationAsync(nueva.Id, Arg.Any<CancellationToken>()).Returns([]);

        var (result, _) = await new GetIdentityAuditByValidationHandler(_repo).HandleAsync(_tenantId, nueva.Id, ct);

        result!.Events.Select(e => e.Stage).Should().Equal(
            IdentidadVencidaHitos.EtapaAprobada, IdentidadVencidaHitos.EtapaVencida);
        result.Events.Should().OnlyContain(e => e.ValidacionAnteriorId == vieja.Id);
        IdentityAuditParaCliente.Aplicar(result.Events).Should().OnlyContain(e => e.ValidacionAnteriorId == vieja.Id);
    }

    [Fact]
    public async Task Bitacora_DeOtraPersonaEnElTramite_NoTraeElVencimientoAjeno()
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, _) = Tramite(TramiteEstado.Asignado);
        Lote(instance);
        var otra = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureInstanceId = instance.Id,
            PartyRole = BiometricRules.ParteComprador,
            DocumentType = "CC",
            DocumentNumber = "900800700",
            Status = BiometricEstados.EnProceso,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _repo.GetBiometricByIdAsync(otra.Id, Arg.Any<CancellationToken>()).Returns(otra);
        _repo.ListIdentityAuditByValidationAsync(otra.Id, Arg.Any<CancellationToken>()).Returns([]);

        var (result, _) = await new GetIdentityAuditByValidationHandler(_repo).HandleAsync(_tenantId, otra.Id, ct);

        result!.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task HistorialDelTramite_DespuesDeReenviar_SigueElVencimiento()
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, vieja) = Tramite(TramiteEstado.Asignado);
        Lote(instance);
        await AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(instance.Id, vieja.Id, null, null, _tenantId, null, Guid.NewGuid()), ct);
        _repo.GetStatusHistoryPageAsync(instance.Id, _tenantId, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns((Array.Empty<ProcedureInstanceStatusHistoryEntry>(), 0));

        var (rows, _) = await new GetStatusHistoryHandler(_repo).HandleAllAsync(instance.Id, _tenantId, ct);

        var fila = rows.Should().ContainSingle().Subject;
        fila.Etiqueta.Should().Be("Identidad vencida");
        fila.ChangedAt.Should().Be(vieja.ValidUntil!.Value);
        fila.Nuevo.Should().Contain("Comprador · Ana Ríos").And.NotContain("conserva la firma");
    }

    [Fact]
    public async Task Vencimiento_ConFirmaConservadaLoDice_YElManualNoSeDuplica()
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, vieja) = Tramite(TramiteEstado.Entregado);
        Lote(instance);
        _repo.GetSalidaDeBorradorAtAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>())
            .Returns(vieja.ValidatedAt!.Value.AddDays(1));

        var conservada = await IdentidadVencidaHitos.DelTramiteAsync(_repo, instance.Id, DateTimeOffset.UtcNow, ct);
        vieja.VencerManualmente(DateTimeOffset.UtcNow.AddMinutes(-1));
        var manual = await IdentidadVencidaHitos.DelTramiteAsync(_repo, instance.Id, DateTimeOffset.UtcNow, ct);

        conservada.Should().ContainSingle().Which.ConservaFirma.Should().BeTrue();
        manual.Should().BeEmpty();
    }

    [Fact]
    public async Task DetalleDelTramite_TraeElEventoDeVencimiento()
    {
        var (instance, vieja) = Tramite(TramiteEstado.Asignado);
        Lote(instance);

        var detalle = await GetProcedureInstanceHandler.BuildDetailAsync(_repo, instance, TestContext.Current.CancellationToken);

        var evento = detalle.Events.Should().ContainSingle(e => e.Tipo == IdentidadVencidaHitos.EtapaVencida).Subject;
        evento.CreatedAt.Should().Be(vieja.ValidUntil!.Value);
        evento.Persona.Should().Be("Ana Ríos");
        evento.ConservaFirma.Should().BeFalse();
    }

    // ── «Enviar al OT» ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EnviarAlOt_IdentidadVencida_RespondeSuCodigoYNoEnvia()
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, _) = Tramite(TramiteEstado.Asignado);
        _repo.GetByIdWithDetailsAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _repo.GetByIdWithWizardGraphAsync(instance.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        var lifecycle = Substitute.For<ITramiteLifecycleService>();
        var handler = new EnviarAlOtHandler(
            _repo, lifecycle, firmaGate: new TramiteFirmaGate(_repo, _vault),
            firmaNotifier: new EnsureIdentityFirmaPendienteNotifier(Notifier()));

        var (_, error, _) = await handler.HandleAsync(instance.Id, _tenantId, null, new EnviarAlOtRequest(), ct);

        error.Should().Be(TramiteEstadoErrores.IdentidadVencida);
        await lifecycle.DidNotReceiveWithAnyArgs().TransitionAsync(default!, ct);
        await SinEnvioAsync();
    }

    // ── Sin envío automático por vencimiento ───────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task DisparoAutomatico_VencidaPropia_NoEnviaYNoDiceEnCurso(string status)
    {
        var (instance, _) = Tramite(status);

        var (result, _) = await Notifier().HandleAsync(
            instance.Id, _tenantId, BiometricRules.ParteComprador, ct: TestContext.Current.CancellationToken);

        result!.Outcome.Should().Be(EnsureIdentityOutcomes.IdentidadVencida);
        result.Notificacion.Should().Be(IdentityNotificationOutcomes.IdentidadVencida);
        await SinEnvioAsync();
    }

    [Theory]
    [MemberData(nameof(CincoEstados))]
    public async Task FirmaGateNotificar_VencidaPropia_NoEnviaYLoDice(string status)
    {
        var (instance, _) = Tramite(status);

        var partes = await FirmaGate.NotificarAsync(
            new EnsureIdentityFirmaPendienteNotifier(Notifier()), instance.Id, _tenantId,
            [BiometricRules.ParteComprador], null, TestContext.Current.CancellationToken);

        partes.Should().ContainSingle().Which.Notificacion.Should().Be(FirmaNotificacionEstados.IdentidadVencida);
        FirmaGate.Detalle(partes).Should().Contain("está vencida").And.Contain("Reenviar validación");
        await SinEnvioAsync();
    }

    [Theory]
    [InlineData(TramiteEstado.Borrador)]
    [InlineData(Subsanacion)]
    public async Task VencidaSoloEnOtroTramite_EnviaComoSiempreYNoMarca(string status)
    {
        var ct = TestContext.Current.CancellationToken;
        var (instance, _) = Tramite(status, haceDias: null);
        VencidaEnOtroLado();
        Lote(instance);

        var filas = await new ListProcedureInstancesHandler(_repo).HandleAsync(_tenantId, ct);
        var partes = await FirmaGate.NotificarAsync(
            new EnsureIdentityFirmaPendienteNotifier(Notifier()), instance.Id, _tenantId,
            [BiometricRules.ParteComprador], null, ct);

        filas.Should().ContainSingle().Which.IdentidadVencida.Should().BeFalse();
        partes.Should().ContainSingle().Which.Notificacion.Should().Be(IdentityNotificationOutcomes.Enviada);
    }

    // ── Controles del envío por persona y de la revalidación ───────────────────────────────

    private Task<(AdminReenviarValidacionIdentidadResult? Result, string? Error, string? ErrorDetail, int? CooldownMinutos)>
        PorPersonaAsync(ProcedureInstance instance, string parte = BiometricRules.ParteComprador) =>
        AdminHandler().HandleAsync(
            new AdminReenviarValidacionIdentidadCommand(
                instance.Id, null, parte, 1, _tenantId, null, Guid.NewGuid()),
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task IntentoPosteriorRechazado_SeReenviaEsaFilaSinCrearOtra()
    {
        var (instance, vieja) = Tramite(TramiteEstado.Asignado);
        var intento = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureInstanceId = instance.Id,
            PartyRole = BiometricRules.ParteComprador,
            Name = "Ana Ríos",
            DocumentType = "CC",
            DocumentNumber = Documento,
            Email = "ana@prueba.test",
            Status = BiometricEstados.Rechazado,
            Provider = BiometricProviders.Kyverum,
            TokenHash = Guid.NewGuid().ToString("N"),
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };
        instance.BiometricValidations.Add(intento);
        _repo.GetBiometricByIdWithPersonAsync(intento.Id, _tenantId, Arg.Any<CancellationToken>()).Returns(intento);
        ProcedureInstanceEvent? evento = null;
        await _repo.AddEventAsync(Arg.Do<ProcedureInstanceEvent>(e => evento = e), Arg.Any<CancellationToken>());

        var (result, error, _, _) = await PorPersonaAsync(instance);

        error.Should().BeNull();
        result!.Validation.Id.Should().Be(intento.Id);
        instance.BiometricValidations.Should().HaveCount(2);
        evento!.Payload.Should().Contain("\"revalidacion\":true").And.Contain(vieja.Id.ToString())
            .And.NotContain("primera_vez");
    }

    [Fact]
    public async Task Revalidacion_ElEventoNoDicePrimeraVezYGuardaElAnterior()
    {
        var (instance, vieja) = Tramite(TramiteEstado.Asignado);
        ProcedureInstanceEvent? evento = null;
        await _repo.AddEventAsync(Arg.Do<ProcedureInstanceEvent>(e => evento = e), Arg.Any<CancellationToken>());

        await PorPersonaAsync(instance);

        evento!.Payload.Should().Contain("\"primera_vez\":false").And.Contain("\"revalidacion\":true")
            .And.Contain($"\"validation_id_anterior\":\"{vieja.Id}\"");
    }

    [Fact]
    public async Task PorPersona_CubiertaPorBaul_NoEnvia()
    {
        var (instance, _) = Tramite(TramiteEstado.Asignado, haceDias: null);
        var actor = instance.Actors.Single();
        actor.PersonType = "juridical";
        actor.DocumentType = "NIT";
        actor.Metadata = ActorMetadataReader.Serialize(
            null, null, new ActorRepresentanteLegal("CC", "79000111", "Luis Paz", "luis@prueba.test", null), null);
        _vault.ResolveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SignatureVaultMatch(Guid.NewGuid(), "Luis Paz", "hash", "ruta", "sha", new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 1), "79000111"));

        var (_, error, _, _) = await PorPersonaAsync(instance);

        error.Should().Be(AdminReenviarValidacionIdentidadHandler.IdentidadAprobada);
        await SinEnvioAsync();
    }

    [Fact]
    public async Task PorPersona_ParteQueNoFirma_NoEnvia()
    {
        var (instance, _) = Tramite(TramiteEstado.Asignado, haceDias: null);
        instance.Actors.Single().ActorType = BiometricRules.ParteVendedor;

        var (_, error, _, _) = await PorPersonaAsync(instance, BiometricRules.ParteVendedor);

        error.Should().Be("parte_no_valida_identidad");
        await SinEnvioAsync();
    }

    [Fact]
    public async Task DisparoAutomatico_SinValidacionPrevia_EnviaComoSiempre()
    {
        var (instance, _) = Tramite(TramiteEstado.Borrador, haceDias: null);

        var (result, _) = await Notifier().HandleAsync(
            instance.Id, _tenantId, BiometricRules.ParteComprador, ct: TestContext.Current.CancellationToken);

        result!.Notificacion.Should().Be(IdentityNotificationOutcomes.Enviada);
    }

    [Fact]
    public async Task DisparoAutomatico_VencidaAMano_SinCambios()
    {
        var (instance, aprobada) = Tramite(TramiteEstado.Borrador, haceDias: 5);
        aprobada.VencerManualmente(DateTimeOffset.UtcNow.AddMinutes(-1));

        var (result, _) = await Notifier().HandleAsync(
            instance.Id, _tenantId, BiometricRules.ParteComprador, ct: TestContext.Current.CancellationToken);

        result!.Notificacion.Should().Be(IdentityNotificationOutcomes.Enviada);
    }
}

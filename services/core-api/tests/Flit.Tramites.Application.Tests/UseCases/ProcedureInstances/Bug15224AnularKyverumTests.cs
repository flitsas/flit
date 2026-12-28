using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15224 (regla del PO 22/12/2026) — al activar el flujo manual no pueden quedar dos validaciones vivas: el enlace de Kyverum
/// se anula allá; si Kyverum ya aprobó, o no confirma la anulación, el flujo manual NO se activa.
/// </summary>
public sealed class Bug15224AnularKyverumTests
{
    private const string KyvId = "kyv_en_curso_15224";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IKyverumVerifyClient _kyverum = Substitute.For<IKyverumVerifyClient>();
    private readonly IManualCaptureLinkNotifier _notifier = Substitute.For<IManualCaptureLinkNotifier>();

    private readonly IIdentityValidationAuditLog _log = Substitute.For<IIdentityValidationAuditLog>();

    private ActivarIdentidadManualHandler Handler() => new(
        _repo, _log, _notifier, Substitute.For<IManualCaptureTokenProtector>(),
        kyverum: _kyverum, applier: new IdentityValidationResultApplier(Substitute.For<IIdentityValidationEventPublisher>()));

    private ProcedureInstanceBiometricValidation EnCurso()
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), PartyRole = "comprador", Name = "Persona", DocumentType = "CC",
            DocumentNumber = "123", Email = "p@example.test", Status = BiometricEstados.EnProceso,
            Provider = BiometricProviders.Kyverum, KyverumVerificationId = KyvId, TokenHash = new string('a', 64),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1), CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        _repo.GetBiometricByIdAsync(v.Id, Arg.Any<CancellationToken>()).Returns(v);
        return v;
    }

    private Task<(ActivarIdentidadManualResult? Result, string? Error)> Activar(Guid id) =>
        Handler().HandleAsync(new ActivarIdentidadManualCommand(id, Guid.NewGuid()), Ct);

    [Fact]
    public async Task AnuladoEnKyverum_ActivaLaManual()
    {
        var v = EnCurso();
        _kyverum.AnularEnlaceAsync(KyvId, Arg.Any<CancellationToken>()).Returns(KyverumReissueResult.Reemitido("x"));

        var (_, error) = await Activar(v.Id);

        error.Should().BeNull();
        (v.Provider, v.Status).Should().Be((BiometricProviders.Manual, BiometricEstados.ManualActivo));
        await _kyverum.Received(1).AnularEnlaceAsync(KyvId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ActivadaConLaReglaNueva_NoSeRecuperaDesdeKyverum()
    {
        var v = EnCurso();
        _repo.ListIdentityAuditByValidationAsync(v.Id, Arg.Any<CancellationToken>()).Returns([
            new IdentityValidationAuditEvent
            {
                Stage = IdentityValidationAuditStages.KyverumCanceladoPorManual,
                Detail = "estado_previo=en_proceso; " + KyverumIdPrevioResolver.MarcaSoloManual,
            }]);

        (await KyverumIdPrevioResolver.EsSoloManualAsync(_repo, v, Ct)).Should().BeTrue();
    }

    [Fact]
    public async Task KyverumYaAprobo_AplicaLaAprobacion_YNoActiva()
    {
        var v = EnCurso();
        _kyverum.AnularEnlaceAsync(KyvId, Arg.Any<CancellationToken>()).Returns(KyverumReissueResult.Aprobada());
        _kyverum.GetStatusAsync(KyvId, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new KyverumVerifyStatus("aprobado", 91, "{}", FirmaSerie: "SERIE-1"));

        var (result, error) = await Activar(v.Id);

        (result, error).Should().Be(((ActivarIdentidadManualResult?)null, ActivarIdentidadManualHandler.KyverumYaAprobada));
        (v.Provider, v.Status).Should().Be((BiometricProviders.Kyverum, BiometricEstados.Aprobado));
        _notifier.ReceivedCalls().Should().BeEmpty("no se envía el enlace manual");
        await _log.Received(1).LogAsync(
            Arg.Is<IdentityValidationAuditEntry>(e => e.Stage == IdentityValidationAuditStages.Reconcile && e.Outcome == BiometricEstados.Aprobado),
            Arg.Any<CancellationToken>());
    }

    /// <summary>Simula que otro proceso confirmó su cambio mientras se esperaba el bloqueo.</summary>
    private sealed class BloqueoConCarrera(Action mientrasEspera) : IBiometricRowLock
    {
        public Task<T> RunLockedAsync<T>(Guid validationId, Func<CancellationToken, Task<T>> action, CancellationToken ct = default)
        {
            mientrasEspera();
            return action(ct);
        }
    }

    [Fact]
    public async Task ElAvisoQueEsperaElBloqueo_YEncuentraLaFilaYaManual_NoLaAprueba()
    {
        var v = EnCurso();
        var webhook = new KyverumWebhookHandler(
            _repo, Substitute.For<IWebhookSecretProtector>(), _kyverum,
            new IdentityValidationResultApplier(Substitute.For<IIdentityValidationEventPublisher>()), _log,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<KyverumWebhookHandler>.Instance,
            rowLock: new BloqueoConCarrera(() => { v.Provider = BiometricProviders.Manual; v.Status = BiometricEstados.ManualActivo; }));
        var cuerpo = System.Text.Encoding.UTF8.GetBytes("{\"evento\":\"validation.approved\",\"requestId\":\"" + KyvId + "\",\"data\":{\"aprobado\":true}}");

        await webhook.HandleVerifiedAsync(v.Id, cuerpo, Ct);

        (v.Provider, v.Status).Should().Be((BiometricProviders.Manual, BiometricEstados.ManualActivo));
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SiElAvisoAproboMientrasSeActivaba_NoSeVuelveAEscribir()
    {
        var v = EnCurso();
        _kyverum.AnularEnlaceAsync(KyvId, Arg.Any<CancellationToken>()).Returns(KyverumReissueResult.Aprobada());
        _kyverum.GetStatusAsync(KyvId, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new KyverumVerifyStatus("aprobado", 91, "{}", FirmaSerie: "SERIE-1"));
        var handler = new ActivarIdentidadManualHandler(
            _repo, _log, _notifier, Substitute.For<IManualCaptureTokenProtector>(),
            rowLock: new BloqueoConCarrera(() => v.Status = BiometricEstados.Aprobado),
            kyverum: _kyverum, applier: new IdentityValidationResultApplier(Substitute.For<IIdentityValidationEventPublisher>()));

        var (_, error) = await handler.HandleAsync(new ActivarIdentidadManualCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().Be(ActivarIdentidadManualHandler.KyverumYaAprobada);
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ElAvisoDeEnlaceVencido_NoCuentaUnIntento_YLaMarcaExpirada()
    {
        var v = EnCurso();
        _kyverum.GetStatusAsync(KyvId, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new KyverumVerifyStatus("expirado", null, "{}"));
        var webhook = new KyverumWebhookHandler(
            _repo, Substitute.For<IWebhookSecretProtector>(), _kyverum,
            new IdentityValidationResultApplier(Substitute.For<IIdentityValidationEventPublisher>()), _log,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<KyverumWebhookHandler>.Instance);
        var cuerpo = System.Text.Encoding.UTF8.GetBytes("{\"evento\":\"validation.expired\",\"requestId\":\"" + KyvId + "\",\"data\":{\"aprobado\":false,\"expirado\":true}}");

        await webhook.HandleVerifiedAsync(v.Id, cuerpo, Ct);

        (v.Status, v.Attempts).Should().Be((BiometricEstados.Expirado, 0));
    }

    [Theory]
    [InlineData(IdentityValidationAuditStages.WebhookReceived, IdentityValidationAuditOutcomes.Pending, "validation.expired")]
    [InlineData(IdentityValidationAuditStages.Reconcile, BiometricEstados.Expirado, null)]
    public void ElHistorialNarraElVencimiento_NoUnIntentoRechazado(string etapa, string outcome, string? proveedor)
    {
        var evento = new IdentityValidationAuditEvent
        {
            Stage = etapa, Outcome = outcome, ProviderStatus = proveedor, Detail = "conteo=1/3", OccurredAt = DateTimeOffset.UtcNow,
        };

        IdentityAuditEventMapper.ToDtos([evento]).Single().Resultado.Should().Be(IdentityAuditResultado.Expirado);
    }

    [Fact]
    public async Task KyverumNoConfirma_NoActiva_NiCambiaNada()
    {
        var v = EnCurso();
        _kyverum.AnularEnlaceAsync(KyvId, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<KyverumReissueResult>(new KyverumVerifyException("caído", transient: true)));

        var (_, error) = await Activar(v.Id);

        error.Should().Be(ActivarIdentidadManualHandler.KyverumNoDisponible);
        (v.Provider, v.Status, v.KyverumVerificationId).Should().Be((BiometricProviders.Kyverum, BiometricEstados.EnProceso, KyvId));
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}

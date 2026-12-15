using System.Text;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Tests.Identity;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15020 — el aviso «aprobado» de una verificación Kyverum cancelada por el flujo manual aprobaba la fila manual sin firma,
/// certificado ni carta. Ahora: se conserva el id, el aviso (bus o webhook directo) recupera la aprobación consultando a Kyverum,
/// el aplicador rechaza resultados de Kyverum sobre una fila manual y «Actualizar desde Kyverum» repara incluso la fila mezclada.
/// </summary>
public sealed class Bug15020RecuperarKyverumTests
{
    private const string KyvId = "kyv_cancelado_15020";
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IKyverumVerifyClient _kyverum = Substitute.For<IKyverumVerifyClient>();
    private readonly IIdentityValidationEventPublisher _events = Substitute.For<IIdentityValidationEventPublisher>();
    private readonly IIdentityValidationAuditLog _audit = Substitute.For<IIdentityValidationAuditLog>();

    private IdentityValidationResultApplier Applier() => new(_events);

    private RecuperarAprobacionKyverumHandler Recuperacion(IBiometricRowLock? rowLock = null) =>
        new(_repo, _kyverum, Applier(), _events, _audit, rowLock, new FixedTime(Now));

    private KyverumWebhookHandler Webhook(bool conRecuperacion = true) =>
        new(_repo, new FakeWebhookSecretProtector(), _kyverum, Applier(), _audit, NullLogger<KyverumWebhookHandler>.Instance,
            rondas: null, recuperacion: conRecuperacion ? Recuperacion() : null);

    private ProcedureInstanceBiometricValidation Manual(
        string status = BiometricEstados.ManualActivo, string? previo = KyvId, string? tramite = null)
    {
        var instanceId = Guid.NewGuid();
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            ProcedureInstanceId = instanceId,
            ProcedureInstance = tramite is null ? null : new ProcedureInstance { Id = instanceId, Status = tramite },
            PartyRole = "vendedor",
            Name = "Persona",
            DocumentType = "CC",
            DocumentNumber = "123",
            Email = "p@x.com",
            Status = status,
            Provider = BiometricProviders.Manual,
            KyverumVerificationId = null,
            KyverumVerificationIdPrevious = previo,
            TokenHash = new string('a', 64),
            ManualCaptureTokenEncrypted = "cifrado",
            ManualActivatedBy = Guid.NewGuid(),
            ManualActivatedAt = Now.AddSeconds(-22),
            ExpiresAt = Now.AddDays(30),
            CreatedAt = Now.AddHours(-1),
        };
        _repo.GetBiometricByIdAsync(v.Id, Arg.Any<CancellationToken>()).Returns(v);
        return v;
    }

    private void KyverumResponde(string status, string? firma = "SERIE-1") =>
        _kyverum.GetStatusAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new KyverumVerifyStatus(status, 91, "{\"aprobado\":true}", FirmaSerie: firma));

    private static byte[] AvisoAprobado() => Encoding.UTF8.GetBytes(
        "{\"evento\":\"validation.completed\",\"requestId\":\"" + KyvId + "\",\"data\":{\"aprobado\":true,"
        + "\"closedAt\":\"2026-12-12T15:56:44.000Z\",\"subjects\":[{\"rol\":\"vendedor\",\"status\":\"aprobado\",\"score\":90}]},"
        + "\"deliveryId\":\"d1\",\"ts\":\"2026-12-12T15:56:45.000Z\"}");

    // ── Dominio ───────────────────────────────────────────────────────────────────

    [Fact]
    public void Bug15020_ActivarFlujoManual_ConservaElIdDeKyverumAntesDeLimpiarlo()
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Provider = BiometricProviders.Kyverum,
            Status = BiometricEstados.EnProceso,
            KyverumVerificationId = KyvId,
            CaptureUrl = "https://captura.example.test/x",
            WebhookSecretEncrypted = "secreto",
            ExpiresAt = Now.AddHours(1),
        };

        v.ActivarFlujoManual(Guid.NewGuid(), Now, new string('b', 64));

        v.KyverumVerificationId.Should().BeNull();
        v.CaptureUrl.Should().BeNull();
        v.WebhookSecretEncrypted.Should().BeNull();
        v.KyverumVerificationIdPrevious.Should().Be(KyvId);
    }

    [Fact]
    public void Bug15020_ActivarFlujoManual_SinIdDeKyverum_NoPisaElPrevioExistente()
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Provider = BiometricProviders.Manual,
            Status = BiometricEstados.Rechazado,
            RejectionReasonCode = "foto_borrosa",
            KyverumVerificationId = null,
            KyverumVerificationIdPrevious = KyvId,
            ExpiresAt = Now.AddHours(1),
        };

        v.ActivarFlujoManual(Guid.NewGuid(), Now, new string('b', 64));

        v.KyverumVerificationIdPrevious.Should().Be(KyvId);
    }

    // ── Barrera del aplicador ─────────────────────────────────────────────────────

    [Fact]
    public async Task Bug15020_Applier_RechazaUnResultadoDeKyverumSobreUnaFilaManual()
    {
        var v = Manual();

        var aplicado = await Applier().ApplyAsync(
            v, new IdentityValidationTerminalResult(true, "validation.completed", "{}", 90), Now, Ct);

        aplicado.Should().BeFalse();
        v.Status.Should().Be(BiometricEstados.ManualActivo);
        v.Provider.Should().Be(BiometricProviders.Manual);
        v.ValidatedAt.Should().BeNull();
        await _events.DidNotReceiveWithAnyArgs().PublishAsync(default!, Ct);
    }

    [Fact]
    public async Task Bug15020_Applier_ConDesdeRevisionManual_SiAprueba()
    {
        var v = Manual(BiometricEstados.PendienteRevisionManual);

        var aplicado = await Applier().ApplyAsync(
            v, new IdentityValidationTerminalResult(true, "manual_approved", "{}", null), Now, desdeRevisionManual: true, Ct);

        aplicado.Should().BeTrue();
        v.Status.Should().Be(BiometricEstados.Aprobado);
        await _events.ReceivedWithAnyArgs(1).PublishAsync(default!, Ct);
    }

    // ── La carrera del incidente (bus) ────────────────────────────────────────────

    [Fact]
    public async Task Bug15020_Bus_ManualActivo_ConAvisoAprobado_RecuperaConGetAprobado()
    {
        var v = Manual();
        KyverumResponde("aprobado");

        var (result, error) = await Webhook().HandleVerifiedAsync(v.Id, AvisoAprobado(), Ct);

        error.Should().BeNull();
        result.Should().Be("ok");
        v.Provider.Should().Be(BiometricProviders.Kyverum);
        v.KyverumVerificationId.Should().Be(KyvId);
        v.Status.Should().Be(BiometricEstados.Aprobado);
        v.ApprovalOrigin.Should().Be(BiometricApprovalOrigins.Automatica);
        v.ManualCaptureTokenEncrypted.Should().BeNull();
        v.TokenHash.Should().NotBe(new string('a', 64));
        v.CertificateHash.Should().Be("SERIE-1");
        await _kyverum.Received(1).GetStatusAsync(KyvId, "vendedor", Ct);
        await _events.Received(1).PublishAsync(
            Arg.Is<IdentityValidationEvent>(e => e is IdentityValidationCompleted && e.Provider == BiometricProviders.Kyverum), Ct);
        await _repo.Received().SaveChangesAsync(Ct);
        await _audit.Received(1).LogAsync(
            Arg.Is<IdentityValidationAuditEntry>(e =>
                e.Stage == IdentityValidationAuditStages.KyverumRecuperado && e.KyverumVerificationId == KyvId
                && e.Detail!.Contains("origen=automatico")), Ct);
    }

    [Fact]
    public async Task Bug15020_Bus_ManualActivo_GetNoAprobado_NoCambiaNada()
    {
        var v = Manual();
        KyverumResponde("en_proceso");

        var (result, error) = await Webhook().HandleVerifiedAsync(v.Id, AvisoAprobado(), Ct);

        (result, error).Should().Be(("ok", (string?)null));
        v.Provider.Should().Be(BiometricProviders.Manual);
        v.Status.Should().Be(BiometricEstados.ManualActivo);
        v.KyverumVerificationId.Should().BeNull();
        await _events.DidNotReceiveWithAnyArgs().PublishAsync(default!, Ct);
        await _repo.DidNotReceiveWithAnyArgs().SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Bug15020_Bus_KyverumCaido_DevuelveReintentar()
    {
        var v = Manual();
        _kyverum.GetStatusAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns<Task<KyverumVerifyStatus?>>(_ => throw new KyverumVerifyException("caído", transient: true));

        var (result, error) = await Webhook().HandleVerifiedAsync(v.Id, AvisoAprobado(), Ct);

        result.Should().BeNull();
        error.Should().Be("reintentar");
        v.Provider.Should().Be(BiometricProviders.Manual);
    }

    [Fact]
    public async Task Bug15020_Bus_PendienteRevisionManual_IgnoraSinConsultarAKyverum()
    {
        var v = Manual(BiometricEstados.PendienteRevisionManual);
        KyverumResponde("aprobado");

        var (result, error) = await Webhook().HandleVerifiedAsync(v.Id, AvisoAprobado(), Ct);

        (result, error).Should().Be(("ok", (string?)null));
        v.Provider.Should().Be(BiometricProviders.Manual);
        v.Status.Should().Be(BiometricEstados.PendienteRevisionManual);
        await _kyverum.DidNotReceiveWithAnyArgs().GetStatusAsync(default!, default, Ct);
        await _events.DidNotReceiveWithAnyArgs().PublishAsync(default!, Ct);
        await _audit.Received(1).LogAsync(
            Arg.Is<IdentityValidationAuditEntry>(e => e.Stage == IdentityValidationAuditStages.WebhookIgnoradoManual), Ct);
    }

    [Fact]
    public async Task Bug15020_Bus_SinRecuperacionRegistrada_IgnoraElAvisoSobreLaFilaManual()
    {
        var v = Manual();

        var (result, _) = await Webhook(conRecuperacion: false).HandleVerifiedAsync(v.Id, AvisoAprobado(), Ct);

        result.Should().Be("ok");
        v.Provider.Should().Be(BiometricProviders.Manual);
        v.Status.Should().Be(BiometricEstados.ManualActivo);
        await _events.DidNotReceiveWithAnyArgs().PublishAsync(default!, Ct);
    }

    [Fact]
    public async Task Bug15020_WebhookDirecto_ManualActivo_TambienRecupera()
    {
        var v = Manual();
        KyverumResponde("aprobado");

        var (result, error) = await Webhook().HandleAsync(new KyverumWebhookInput(v.Id, AvisoAprobado(), "sha256=x"), Ct);

        (result, error).Should().Be(("ok", (string?)null));
        v.Provider.Should().Be(BiometricProviders.Kyverum);
        v.Status.Should().Be(BiometricEstados.Aprobado);
    }

    [Fact]
    public async Task Bug15020_WebhookDirecto_PendienteRevisionManual_Ignora()
    {
        var v = Manual(BiometricEstados.PendienteRevisionManual);

        var (result, _) = await Webhook().HandleAsync(new KyverumWebhookInput(v.Id, AvisoAprobado(), "sha256=x"), Ct);

        result.Should().Be("ok");
        v.Provider.Should().Be(BiometricProviders.Manual);
        await _kyverum.DidNotReceiveWithAnyArgs().GetStatusAsync(default!, default, Ct);
    }

    // ── «Actualizar desde Kyverum» (handler) ──────────────────────────────────────

    [Fact]
    public async Task Bug15020_Handler_FilaMezclada_QuedaKyverumAprobadaYReencolaElEvento()
    {
        // Lo que dejó el incidente: proveedor manual, aprobada, origen automático, sin id, sin revisión.
        var v = Manual(BiometricEstados.Aprobado);
        v.ApprovalOrigin = BiometricApprovalOrigins.Automatica;
        v.ValidatedAt = Now.AddMinutes(-5);
        v.ValidUntil = Now.AddDays(30);
        KyverumResponde("aprobado");
        _repo.RequeueCompletedIdentityEventAsync(v.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(true);

        var (result, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().BeNull();
        result!.Resultado.Should().Be("aprobada");
        result.Provider.Should().Be(BiometricProviders.Kyverum);
        v.Provider.Should().Be(BiometricProviders.Kyverum);
        v.KyverumVerificationId.Should().Be(KyvId);
        v.ApprovalOrigin.Should().Be(BiometricApprovalOrigins.Automatica);
        v.ManualCaptureTokenEncrypted.Should().BeNull();
        await _repo.Received(1).RequeueCompletedIdentityEventAsync(v.Id, Arg.Any<DateTimeOffset>(), Ct);
        await _events.DidNotReceiveWithAnyArgs().PublishAsync(default!, Ct);
        await _audit.Received(1).LogAsync(
            Arg.Is<IdentityValidationAuditEntry>(e =>
                e.Stage == IdentityValidationAuditStages.KyverumRecuperado && e.Detail!.Contains("origen=usuario")
                && e.Detail.Contains("mezclada=True")), Ct);
    }

    [Fact]
    public async Task Bug15020_Handler_FilaMezclada_SinEventoEnLaOutbox_PublicaUnoNuevo()
    {
        var v = Manual(BiometricEstados.Aprobado);
        v.ApprovalOrigin = BiometricApprovalOrigins.Automatica;
        KyverumResponde("aprobado");
        _repo.RequeueCompletedIdentityEventAsync(v.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(false);

        var (result, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().BeNull();
        result!.Resultado.Should().Be("aprobada");
        await _events.Received(1).PublishAsync(
            Arg.Is<IdentityValidationEvent>(e => e is IdentityValidationCompleted && e.ValidationId == v.Id), Ct);
    }

    [Fact]
    public async Task Bug15020_Handler_FilaLegada_SinColumna_TomaElIdDeLaAuditoria()
    {
        var v = Manual(previo: null);
        _repo.ListIdentityAuditByValidationAsync(v.Id, Arg.Any<CancellationToken>()).Returns(
        [
            new IdentityValidationAuditEvent
            {
                Stage = IdentityValidationAuditStages.KyverumCanceladoPorManual, KyverumVerificationId = KyvId,
                OccurredAt = Now.AddSeconds(-22),
            },
            new IdentityValidationAuditEvent { Stage = IdentityValidationAuditStages.ManualActivado, OccurredAt = Now.AddSeconds(-21) },
        ]);
        KyverumResponde("aprobado");

        var (result, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().BeNull();
        result!.Resultado.Should().Be("aprobada");
        await _kyverum.Received(1).GetStatusAsync(KyvId, "vendedor", Ct);
        v.KyverumVerificationId.Should().Be(KyvId);
    }

    [Fact]
    public async Task Bug15020_Handler_GetNoAprobado_DevuelveSinCambiosConElEstadoDeKyverum()
    {
        var v = Manual();
        KyverumResponde("rechazado_intento");

        var (result, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().BeNull();
        result!.Resultado.Should().Be("sin_cambios");
        result.KyverumStatus.Should().Be("rechazado_intento");
        result.Status.Should().Be(BiometricEstados.ManualActivo);
        result.Provider.Should().Be(BiometricProviders.Manual);
        v.Provider.Should().Be(BiometricProviders.Manual);
    }

    [Theory]
    [InlineData(BiometricEstados.PendienteRevisionManual, null, "captura_manual_en_revision")]
    [InlineData(BiometricEstados.Aprobado, BiometricApprovalOrigins.Manual, "aprobada_manual")]
    [InlineData(BiometricEstados.Rechazado, null, "no_aplica")]
    [InlineData(BiometricEstados.Expirado, null, "no_aplica")]
    public async Task Bug15020_Handler_EstadosQueNoProceden_Devuelven409ConElCodigo(string estado, string? origen, string codigo)
    {
        var v = Manual(estado);
        v.ApprovalOrigin = origen;
        if (origen == BiometricApprovalOrigins.Manual)
            v.ReviewedBy = Guid.NewGuid();
        KyverumResponde("aprobado");

        var (result, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        result.Should().BeNull();
        error.Should().Be(codigo);
        await _kyverum.DidNotReceiveWithAnyArgs().GetStatusAsync(default!, default, Ct);
        v.Provider.Should().Be(BiometricProviders.Manual);
    }

    [Fact]
    public async Task Bug15020_Handler_ProveedorKyverum_NoAplica()
    {
        var v = Manual();
        v.Provider = BiometricProviders.Kyverum;

        var (_, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().Be("no_aplica");
    }

    [Fact]
    public async Task Bug15020_Handler_TramiteAnulado_TramiteInactivo()
    {
        var v = Manual(tramite: TramiteEstado.Anulado);
        KyverumResponde("aprobado");

        var (_, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().Be("tramite_inactivo");
        v.Provider.Should().Be(BiometricProviders.Manual);
    }

    [Fact]
    public async Task Bug15020_Handler_SinIdQueConsultar_SinVerificacionKyverum()
    {
        var v = Manual(previo: null);
        _repo.ListIdentityAuditByValidationAsync(v.Id, Arg.Any<CancellationToken>()).Returns(Array.Empty<IdentityValidationAuditEvent>());

        var (_, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().Be("sin_verificacion_kyverum");
        await _kyverum.DidNotReceiveWithAnyArgs().GetStatusAsync(default!, default, Ct);
    }

    [Fact]
    public async Task Bug15020_Handler_KyverumFalla_KyverumNoDisponible()
    {
        var v = Manual();
        _kyverum.GetStatusAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns<Task<KyverumVerifyStatus?>>(_ => throw new KyverumVerifyException("5xx", transient: true));

        var (_, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().Be("kyverum_no_disponible");
    }

    [Fact]
    public async Task Bug15020_Handler_NoExiste_NotFound()
    {
        var (_, error) = await Recuperacion().HandleAsync(new RecuperarAprobacionKyverumCommand(Guid.NewGuid()), Ct);

        error.Should().Be("not_found");
    }

    // ── Concurrencia: el bloqueo de la fila y la re-verificación ──────────────────

    [Fact]
    public async Task Bug15020_Handler_ConBloqueo_ElEstadoQueCambioEntreLaConsultaYElBloqueo_NoSeAplica()
    {
        // La captura manual llegó mientras se consultaba a Kyverum: bajo el bloqueo la fila ya está en revisión.
        var v = Manual();
        KyverumResponde("aprobado");
        var bloqueo = new BloqueoQueCambiaLaFila(() => v.Status = BiometricEstados.PendienteRevisionManual);

        var (result, error) = await Recuperacion(bloqueo).HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        result.Should().BeNull();
        error.Should().Be("captura_manual_en_revision");
        bloqueo.Llamadas.Should().Be(1);
        v.Provider.Should().Be(BiometricProviders.Manual);
        await _events.DidNotReceiveWithAnyArgs().PublishAsync(default!, Ct);
        await _repo.DidNotReceiveWithAnyArgs().SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Bug15020_Activacion_ConBloqueo_CopiaElIdPrevioYUsaElBloqueo()
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            PersonId = Guid.NewGuid(),
            Status = BiometricEstados.EnProceso,
            Provider = BiometricProviders.Kyverum,
            Name = "P",
            Email = "p@x.com",
            TokenHash = new string('0', 64),
            ExpiresAt = Now.AddHours(1),
            KyverumVerificationId = KyvId,
        };
        _repo.GetBiometricByIdAsync(v.Id, Arg.Any<CancellationToken>()).Returns(v);
        var notifier = Substitute.For<IManualCaptureLinkNotifier>();
        notifier.NotifyAsync(Arg.Any<ManualCaptureLink>(), Arg.Any<CancellationToken>()).Returns(true);
        var bloqueo = new BloqueoQueCambiaLaFila(() => { });
        var handler = new ActivarIdentidadManualHandler(
            _repo, _audit, notifier, new FakeManualCaptureTokenProtector(), new FixedTime(Now), bloqueo);

        var (result, error) = await handler.HandleAsync(new ActivarIdentidadManualCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().BeNull();
        result!.Provider.Should().Be(BiometricProviders.Manual);
        v.KyverumVerificationIdPrevious.Should().Be(KyvId);
        v.KyverumVerificationId.Should().BeNull();
        bloqueo.Llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Bug15020_Activacion_ConBloqueo_FilaYaAprobadaVigente_Devuelve409SinGuardar()
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            PersonId = Guid.NewGuid(),
            Status = BiometricEstados.EnProceso,
            Provider = BiometricProviders.Kyverum,
            Name = "P",
            Email = "p@x.com",
            TokenHash = new string('0', 64),
            ExpiresAt = Now.AddHours(1),
            KyverumVerificationId = KyvId,
        };
        _repo.GetBiometricByIdAsync(v.Id, Arg.Any<CancellationToken>()).Returns(v);
        // Una recuperación concurrente la dejó aprobada y vigente justo antes de que la activación obtuviera el bloqueo.
        var bloqueo = new BloqueoQueCambiaLaFila(() => v.Approve(Now));
        var handler = new ActivarIdentidadManualHandler(
            _repo, _audit, Substitute.For<IManualCaptureLinkNotifier>(), new FakeManualCaptureTokenProtector(), new FixedTime(Now), bloqueo);

        var (result, error) = await handler.HandleAsync(new ActivarIdentidadManualCommand(v.Id, Guid.NewGuid()), Ct);

        result.Should().BeNull();
        error.Should().Be(ActivarIdentidadManualHandler.AprobadaVigente);
        v.Provider.Should().Be(BiometricProviders.Kyverum);
        await _repo.DidNotReceiveWithAnyArgs().SaveChangesAsync(Ct);
    }

    // ── Detalle: el DTO ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(BiometricEstados.ManualActivo, true)]
    [InlineData(BiometricEstados.PendienteRevisionManual, false)]
    public void Bug15020_EstadoPermite_SoloManualActivoOMezclada(string estado, bool esperado)
    {
        KyverumIdPrevioResolver.EstadoPermite(Manual(estado)).Should().Be(esperado);
    }

    private sealed class BloqueoQueCambiaLaFila(Action antes) : IBiometricRowLock
    {
        public int Llamadas { get; private set; }

        public async Task<T> RunLockedAsync<T>(Guid validationId, Func<CancellationToken, Task<T>> action, CancellationToken ct = default)
        {
            Llamadas++;
            antes();
            return await action(ct);
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

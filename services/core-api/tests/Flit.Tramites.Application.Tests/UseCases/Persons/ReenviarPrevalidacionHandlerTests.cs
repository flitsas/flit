using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Tests.Identity;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Persons;

/// <summary>
/// Tests unitarios de <see cref="ReenviarPrevalidacionHandler"/> — HU #10943 (CF-03, Feature #10864).
/// Cobertura de AC2 (reenvío manual sin editar), AC5, AC7, AC9, AC10, AC11, AC13 (auditoría del reenvío
/// manual, correo enmascarado — hallazgo de review post-cierre).
/// </summary>
public sealed class ReenviarPrevalidacionHandlerTests
{
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IKyverumVerifyClient _kyverum = Substitute.For<IKyverumVerifyClient>();
    private readonly FakeWebhookSecretProtector _protector = new();
    private readonly IIdentityValidationEventPublisher _events = Substitute.For<IIdentityValidationEventPublisher>();
    private readonly IIdentityValidationAuditLog _audit = Substitute.For<IIdentityValidationAuditLog>();

    private readonly Guid _tenantId = Guid.NewGuid();

    private ReenviarPrevalidacionHandler BuildHandler(bool isKyverum = false)
    {
        var opts = new BiometricsProviderOptions
        {
            Provider = isKyverum ? BiometricProviders.Kyverum : BiometricProviders.Mock,
        };
        return new ReenviarPrevalidacionHandler(_repo, _kyverum, opts, _protector, _events, _audit);
    }

    private (Person Person, ProcedureInstanceBiometricValidation Validation) SeedStandalone(
        string status = BiometricEstados.Enviado,
        string provider = BiometricProviders.Mock,
        int resendCount = 0,
        DateTimeOffset? lastResentAt = null,
        int attempts = 2,
        int reconcilePollCount = 2)
    {
        var person = new Person
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            DocumentType = "CC",
            DocumentNumber = "1020304050",
            FullName = "Ana Ríos",
            Email = "ana.rios@old.com",
            PersonType = PersonTypes.Natural,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };
        var validation = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            PersonId = person.Id,
            Person = person,
            ProcedureInstanceId = null,
            Name = person.FullName,
            DocumentType = person.DocumentType,
            DocumentNumber = person.DocumentNumber,
            Email = person.Email,
            Status = status,
            Provider = provider,
            TokenHash = "old-hash",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(-1), // vencido, escenario típico de reenvío
            Attempts = attempts,
            ReconcilePollCount = reconcilePollCount,
            ResendCount = resendCount,
            LastResentAt = lastResentAt,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };
        _repo.GetBiometricByIdWithPersonAsync(validation.Id, _tenantId, Arg.Any<CancellationToken>())
            .Returns(validation);
        return (person, validation);
    }

    private void StubKyverumOk(string verificationId = "kyv_new", string captureUrl = "https://capture.example.com/new")
    {
        _kyverum.StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>())
            .Returns(new KyverumVerifyStartResult(
                verificationId, captureUrl, "whsec_new", "pending",
                $"{{\"id\":\"{verificationId}\"}}", DateTimeOffset.UtcNow.AddHours(24)));
    }

    // ── Bug #15279 — validación propia del mandatario ───────────────────────────

    [Fact]
    public async Task MandatarioDe_ValidacionPropia_DevuelveElMandatario_YLaPrevalidacionNo()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, prevalidacion) = SeedStandalone();
        var (_, propia) = SeedStandalone(status: BiometricEstados.Expirado);
        propia.PersonId = null;
        propia.Person = null;
        propia.MandateSignerId = Guid.NewGuid();
        var handler = BuildHandler();

        (await handler.MandatarioDeAsync(_tenantId, propia.Id, ct)).Should().Be(propia.MandateSignerId);
        (await handler.MandatarioDeAsync(_tenantId, prevalidacion.Id, ct)).Should().BeNull();
        (await handler.MandatarioDeAsync(Guid.NewGuid(), propia.Id, ct)).Should().BeNull("es de otra compañía");
    }

    // ── Reenvío Kyverum con reissue sobre la MISMA validación ───────────────────

    private static void SeedKyverumExistente(ProcedureInstanceBiometricValidation validation)
    {
        validation.Provider = BiometricProviders.Kyverum;
        validation.KyverumVerificationId = "kyv_old";
        validation.WebhookSecretEncrypted = "enc_secret_old";
        validation.CaptureUrl = "https://capture.example.com/old";
    }

    [Fact]
    public async Task Reissue_SinEnvioConfirmado_NoConsumeRonda_PeroDejaElEnlaceVigente()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado, provider: BiometricProviders.Kyverum);
        SeedKyverumExistente(validation);
        _kyverum.ReissueAsync("kyv_old", Arg.Any<CancellationToken>())
            .Returns(KyverumReissueResult.Reemitido("https://capture.example.com/reissue", enviado: false));
        var handler = BuildHandler(isKyverum: true);

        var (_, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        validation.CaptureUrl.Should().Be("https://capture.example.com/reissue");
        validation.Status.Should().Be(BiometricEstados.EnProceso);
        validation.ResendCount.Should().Be(0, "Kyverum no confirmó el correo: la ronda no se consume");
    }

    [Fact]
    public async Task Reissue_MismoCorreo_ReemiteEnlaceSinCrearOtraValidacion()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado, provider: BiometricProviders.Kyverum);
        SeedKyverumExistente(validation);
        _kyverum.ReissueAsync("kyv_old", Arg.Any<CancellationToken>())
            .Returns(KyverumReissueResult.Reemitido("https://capture.example.com/reissue", enviado: true));
        var handler = BuildHandler(isKyverum: true);

        var (_, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        // Mismo registro en el proveedor: no se crea una validación nueva ni se cambia la verificación ni el secreto.
        await _kyverum.DidNotReceive().StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());
        validation.KyverumVerificationId.Should().Be("kyv_old");
        validation.WebhookSecretEncrypted.Should().Be("enc_secret_old");
        validation.CaptureUrl.Should().Be("https://capture.example.com/reissue");
        validation.Status.Should().Be(BiometricEstados.EnProceso);
        validation.Attempts.Should().Be(0);
        validation.ReconcilePollCount.Should().Be(0);
        validation.ResendCount.Should().Be(1);
        validation.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddHours(BiometricRules.TokenTtlHoras), TimeSpan.FromMinutes(1));
        await _events.Received(1).PublishAsync(
            Arg.Is<IdentityValidationRequested>(e => e.ProviderVerificationId == "kyv_old"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reissue_NoExisteEnProveedor_CaeALaCreacion()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado, provider: BiometricProviders.Kyverum);
        SeedKyverumExistente(validation);
        _kyverum.ReissueAsync("kyv_old", Arg.Any<CancellationToken>()).Returns(KyverumReissueResult.NoExiste());
        StubKyverumOk("kyv_new", "https://capture.example.com/new");
        var handler = BuildHandler(isKyverum: true);

        var (_, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        await _kyverum.Received(1).StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());
        validation.KyverumVerificationId.Should().Be("kyv_new");
    }

    [Fact]
    public async Task Reissue_ConsultasSinElRpc_CaeALaCreacion()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado, provider: BiometricProviders.Kyverum);
        SeedKyverumExistente(validation);
        _kyverum.ReissueAsync("kyv_old", Arg.Any<CancellationToken>()).Returns(KyverumReissueResult.NoSoportado());
        StubKyverumOk("kyv_new", "https://capture.example.com/new");
        var handler = BuildHandler(isKyverum: true);

        await handler.HandleAsync(_tenantId, validation.Id, ct);

        await _kyverum.Received(1).StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reissue_YaAprobadaEnProveedor_NoReenviaYDevuelveIdentidadAprobada()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.EnProceso, provider: BiometricProviders.Kyverum);
        SeedKyverumExistente(validation);
        _kyverum.ReissueAsync("kyv_old", Arg.Any<CancellationToken>()).Returns(KyverumReissueResult.Aprobada());
        var handler = BuildHandler(isKyverum: true);

        var (_, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().Be("identidad_aprobada");
        await _kyverum.DidNotReceive().StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());
        validation.ResendCount.Should().Be(0);
        validation.KyverumVerificationId.Should().Be("kyv_old");
    }

    [Fact]
    public async Task Reissue_FalloTransitorio_EncolaYNoCreaValidacion()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado, provider: BiometricProviders.Kyverum);
        SeedKyverumExistente(validation);
        _kyverum.ReissueAsync("kyv_old", Arg.Any<CancellationToken>())
            .ThrowsAsync(new KyverumVerifyException("caído", transient: true));
        var handler = BuildHandler(isKyverum: true);

        var (_, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        validation.Status.Should().Be(BiometricEstados.PendienteEnvio);
        validation.ResendCount.Should().Be(0, "la ronda no se cuenta hasta crear el enlace");
        await _kyverum.DidNotReceive().StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());
    }

    // ── AC2 — reenvío manual sin editar ──────────────────────────────────────────

    [Fact]
    public async Task AC2_ManualResend_SendsNewLinkToSameEmail()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone();
        var handler = BuildHandler();

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        result.Should().NotBeNull();
        validation.Email.Should().Be("ana.rios@old.com");
    }

    [Fact]
    public async Task AC2_ManualResend_ResetsAttemptsAndReconcilePollCountToZero()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(attempts: 3, reconcilePollCount: 2);
        var handler = BuildHandler();

        await handler.HandleAsync(_tenantId, validation.Id, ct);

        validation.Attempts.Should().Be(0);
        validation.ReconcilePollCount.Should().Be(0);
    }

    [Fact]
    public async Task AC2_ManualResend_ResendCountGoesFromZeroToOne()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone();
        var handler = BuildHandler();

        await handler.HandleAsync(_tenantId, validation.Id, ct);

        validation.ResendCount.Should().Be(1);
    }

    [Fact]
    public async Task AC2_ManualResend_Mock_StatusBecomesEnviado()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado);
        var handler = BuildHandler(isKyverum: false);

        await handler.HandleAsync(_tenantId, validation.Id, ct);

        validation.Status.Should().Be(BiometricEstados.Enviado);
    }

    [Fact]
    public async Task AC2_ManualResend_Kyverum_StatusBecomesEnProceso()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado, provider: BiometricProviders.Kyverum);
        StubKyverumOk();
        var handler = BuildHandler(isKyverum: true);

        await handler.HandleAsync(_tenantId, validation.Id, ct);

        validation.Status.Should().Be(BiometricEstados.EnProceso);
    }

    // ── AC5 — validación de un trámite no es editable ────────────────────────────

    [Fact]
    public async Task AC5_ValidationBoundToProcedure_Returns403()
    {
        var ct = TestContext.Current.CancellationToken;
        var validation = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ProcedureInstanceId = Guid.NewGuid(),
            Status = BiometricEstados.Enviado,
        };
        _repo.GetBiometricByIdWithPersonAsync(validation.Id, _tenantId, Arg.Any<CancellationToken>())
            .Returns(validation);
        var handler = BuildHandler();

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().Be("no_editable");
        result.Should().BeNull();
    }

    // ── AC7 — identidad aprobada bloquea el reenvío ──────────────────────────────

    [Fact]
    public async Task AC7_ApprovedIdentity_Blocks()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Aprobado);
        var handler = BuildHandler();

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().Be("identidad_aprobada");
        result.Should().BeNull();
    }

    // ── AC9 — ya NO hay cooldown entre reenvíos (D10 eliminado a pedido del producto) ────

    [Fact]
    public async Task AC9_Resend_NoTieneCooldown_AunReenviandoDosMinutosDespues()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(lastResentAt: DateTimeOffset.UtcNow.AddMinutes(-2));
        var handler = BuildHandler();

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        result.Should().NotBeNull();
    }

    [Fact]
    public async Task Cooldown_DoesNotBlock_WhenElapsedMoreThanFiveMinutes()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(lastResentAt: DateTimeOffset.UtcNow.AddMinutes(-30));
        var handler = BuildHandler();

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        result.Should().NotBeNull();
    }

    // ── AC10 — ya NO hay tope de reenvíos (D10 eliminado a pedido del producto) ──────────

    [Fact]
    public async Task AC10_Resend_NoTieneTope_AunConMuchosReenviosPrevios()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(resendCount: 50, provider: BiometricProviders.Kyverum);
        StubKyverumOk();
        var handler = BuildHandler(isKyverum: true);

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        result.Should().NotBeNull();
        await _kyverum.Received(1).StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());
    }

    // ── AC11 — falla transitoria del proveedor al reenviar ───────────────────────

    [Fact]
    public async Task AC11_KyverumTransientFailure_Returns202_LeavesPendienteEnvio_SinConsumirRonda()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.Expirado, provider: BiometricProviders.Kyverum);
        _kyverum.StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new KyverumVerifyException("caído", transient: true));
        var handler = BuildHandler(isKyverum: true);

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().BeNull();
        result!.Queued.Should().BeTrue();
        validation.Status.Should().Be(BiometricEstados.PendienteEnvio);
        validation.ResendCount.Should().Be(0, "un envío que no se completó no consume cupo");
    }

    [Fact]
    public async Task Kyverum_DefinitiveFailure_ReturnsProveedorError_WithoutConsumingQuota()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(provider: BiometricProviders.Kyverum);
        _kyverum.StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new KyverumVerifyException("rechazado", transient: false));
        var handler = BuildHandler(isKyverum: true);

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        error.Should().Be("proveedor_error");
        result.Should().BeNull();
        validation.ResendCount.Should().Be(0);
    }

    // ── AC13 (Habeas Data) — auditoría del reenvío manual, correo enmascarado ───

    [Fact]
    public async Task AC13_ManualResend_AuditsWithMaskedEmail_NeverInClear()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone();
        var handler = BuildHandler();

        await handler.HandleAsync(_tenantId, validation.Id, ct);

        await _audit.Received(1).LogAsync(
            Arg.Is<IdentityValidationAuditEntry>(e =>
                e.Stage == IdentityValidationAuditStages.Resend
                && e.ValidationId == validation.Id
                && e.Message != null && !e.Message.Contains("ana.rios@old.com")
                && (e.Detail == null || !e.Detail.Contains("ana.rios@old.com"))),
            ct);
    }

    [Fact]
    public async Task NotFound_WhenValidationDoesNotExist()
    {
        var ct = TestContext.Current.CancellationToken;
        _repo.GetBiometricByIdWithPersonAsync(Arg.Any<Guid>(), _tenantId, Arg.Any<CancellationToken>())
            .Returns((ProcedureInstanceBiometricValidation?)null);
        var handler = BuildHandler();

        var (result, error, _) = await handler.HandleAsync(_tenantId, Guid.NewGuid(), ct);

        error.Should().Be("not_found");
        result.Should().BeNull();
    }

    [Fact]
    public async Task SaveChangesCalledOnce_AfterSuccessfulResend()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone();
        var handler = BuildHandler();

        await handler.HandleAsync(_tenantId, validation.Id, ct);

        await _repo.Received(1).SaveChangesAsync(ct);
    }

    // ── HU #13286 (Épica #13202): reenviar una prevalidación manual NO la devuelve a Kyverum ────────────

    [Fact]
    public async Task FilaManual_NoSeReenviaAKyverum_Devuelve_identidad_manual()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, validation) = SeedStandalone(status: BiometricEstados.ManualActivo, provider: BiometricProviders.Manual);
        StubKyverumOk();
        var handler = BuildHandler(isKyverum: true);

        var (result, error, _) = await handler.HandleAsync(_tenantId, validation.Id, ct);

        result.Should().BeNull();
        error.Should().Be("identidad_manual"); // el endpoint responde 409 Conflict
        validation.Provider.Should().Be(BiometricProviders.Manual);
        validation.Status.Should().Be(BiometricEstados.ManualActivo);
        await _kyverum.DidNotReceive().StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().SaveChangesAsync(ct);
    }
}

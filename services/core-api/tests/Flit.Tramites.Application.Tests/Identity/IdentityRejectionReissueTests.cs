using Flit.Modules.Consultas.KyverumVerify;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Flit.Tramites.Application.Tests.Identity;

/// <summary>
/// Bug #14720 — la reemisión automática tras el rechazo terminal también aplica a validaciones ligadas a un trámite,
/// conservando el trámite y la parte; no reemite si el trámite está congelado o borrado, ni sin rondas.
/// </summary>
public sealed class IdentityRejectionReissueTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);

    private sealed class CapturingLogger : ILogger<IdentityRejectionReissueService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class Env
    {
        public IKyverumVerifyClient Kyverum { get; } = Substitute.For<IKyverumVerifyClient>();
        public IIdentityValidationEventPublisher Events { get; } = Substitute.For<IIdentityValidationEventPublisher>();
        public IIdentityValidationAuditLog Audit { get; } = Substitute.For<IIdentityValidationAuditLog>();
        public IIdentityRoundsPolicy Rounds { get; } = Substitute.For<IIdentityRoundsPolicy>();
        public IIdentityActorNotifier Actor { get; } = Substitute.For<IIdentityActorNotifier>();
        public CapturingLogger Logger { get; } = new();

        public Env()
        {
            Kyverum.ReissueAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(KyverumReissueResult.Reemitido("https://captura/nuevo", enviado: true));
        }

        public IdentityRejectionReissueService Service() => new(
            Kyverum, new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum },
            new FakeWebhookSecretProtector(), Events, Audit, Rounds, Logger);

        public IdentityRejectionReissueService ServiceConCorreo() => new(
            Kyverum, new BiometricsProviderOptions { Provider = BiometricProviders.Kyverum },
            new FakeWebhookSecretProtector(), Events, Audit, Rounds, Logger, Actor);

        public static ProcedureInstanceBiometricValidation Rechazada(Guid? instanceId, string? parte, string? tramiteStatus = null, bool borrado = false)
        {
            var v = new ProcedureInstanceBiometricValidation
            {
                Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), ProcedureInstanceId = instanceId, PartyRole = parte,
                Name = "Ana Ríos", DocumentType = "CC", DocumentNumber = "1020304050", Email = "ana@x.com",
                Status = BiometricEstados.Rechazado, Provider = BiometricProviders.Kyverum, KyverumVerificationId = "ver-1",
                Attempts = 3, MaxAttempts = 3, ResendCount = 0, CreatedAt = Now,
            };
            if (tramiteStatus is not null)
                v.ProcedureInstance = new ProcedureInstance
                {
                    Id = instanceId!.Value, TenantId = v.TenantId, Status = tramiteStatus, DeletedAt = borrado ? Now : null,
                };
            return v;
        }
    }

    [Fact]
    public async Task ValidacionDeTramite_Reemite_ConservandoTramiteYParte()
    {
        var env = new Env();
        var instanceId = Guid.NewGuid();
        var v = Env.Rechazada(instanceId, BiometricRules.ParteComprador, TramiteEstado.Borrador);

        await env.Service().TryReissueAsync(v, Now, CancellationToken.None);

        v.Status.Should().Be(BiometricEstados.EnProceso);
        v.Attempts.Should().Be(0);
        v.ResendCount.Should().Be(1);
        v.CaptureUrl.Should().Be("https://captura/nuevo");
        await env.Events.Received(1).PublishAsync(
            Arg.Is<IdentityValidationRequested>(e => e.ProcedureInstanceId == instanceId
                && e.Parte == BiometricRules.ParteComprador && e.ValidationId == v.Id),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ValidacionDeTramite_ConVerificacionInexistente_CreaNuevaConTramiteYParte()
    {
        var env = new Env();
        var instanceId = Guid.NewGuid();
        var v = Env.Rechazada(instanceId, BiometricRules.ParteVendedor, TramiteEstado.Borrador);
        env.Kyverum.ReissueAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(KyverumReissueResult.NoExiste());
        env.Kyverum.StartVerificationAsync(Arg.Any<KyverumVerifyStartRequest>(), Arg.Any<CancellationToken>())
            .Returns(new KyverumVerifyStartResult("ver-2", "https://captura/2", "sec", "pending", "{}"));

        await env.Service().TryReissueAsync(v, Now, CancellationToken.None);

        await env.Kyverum.Received(1).StartVerificationAsync(
            Arg.Is<KyverumVerifyStartRequest>(r => r.ProcedureInstanceId == instanceId
                && r.Parte == BiometricRules.ParteVendedor && r.CorrelationId == v.Id),
            Arg.Any<CancellationToken>());
        v.KyverumVerificationId.Should().Be("ver-2");
        v.ResendCount.Should().Be(1);
        await env.Events.Received(1).PublishAsync(
            Arg.Is<IdentityValidationRequested>(e => e.ProcedureInstanceId == instanceId && e.Parte == BiometricRules.ParteVendedor),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(TramiteEstado.Anulado, false)]
    [InlineData(TramiteEstado.Borrador, true)]
    public async Task TramiteAnuladoOBorrado_NoReemite(string estado, bool borrado)
    {
        var env = new Env();
        var v = Env.Rechazada(Guid.NewGuid(), BiometricRules.ParteComprador, estado, borrado);

        await env.Service().TryReissueAsync(v, Now, CancellationToken.None);

        v.Status.Should().Be(BiometricEstados.Rechazado);
        v.ResendCount.Should().Be(0);
        await env.Kyverum.DidNotReceive().ReissueAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await env.Events.DidNotReceive().PublishAsync(Arg.Any<IdentityValidationRequested>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SinRondas_NoReemite_ElRechazoQuedaFinal()
    {
        var env = new Env();
        env.Rounds.IsResendBlockedAsync(Arg.Any<ProcedureInstanceBiometricValidation>(), Arg.Any<CancellationToken>()).Returns(true);
        var v = Env.Rechazada(Guid.NewGuid(), BiometricRules.ParteComprador, TramiteEstado.Borrador);

        await env.Service().TryReissueAsync(v, Now, CancellationToken.None);

        v.Status.Should().Be(BiometricEstados.Rechazado);
        v.ResendCount.Should().Be(0);
        await env.Kyverum.DidNotReceive().ReissueAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Standalone_SigueIgual_SinTramiteNiParte()
    {
        var env = new Env();
        var v = Env.Rechazada(null, BiometricRules.ParteComprador);

        await env.Service().TryReissueAsync(v, Now, CancellationToken.None);

        v.Status.Should().Be(BiometricEstados.EnProceso);
        await env.Events.Received(1).PublishAsync(
            Arg.Is<IdentityValidationRequested>(e => e.ProcedureInstanceId == null && e.Parte == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FallaDelProveedor_NoLanza_YDejaLogSinDatosPersonales()
    {
        var env = new Env();
        env.Kyverum.ReissueAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("ana@x.com 1020304050"));
        var v = Env.Rechazada(Guid.NewGuid(), BiometricRules.ParteComprador, TramiteEstado.Borrador);

        var act = () => env.Service().TryReissueAsync(v, Now, CancellationToken.None);

        await act.Should().NotThrowAsync();
        v.Status.Should().Be(BiometricEstados.Rechazado);
        env.Logger.Entries.Should().ContainSingle();
        env.Logger.Entries[0].Level.Should().Be(LogLevel.Warning);
        env.Logger.Entries[0].Message.Should().Contain("InvalidOperationException")
            .And.NotContain("ana@x.com").And.NotContain("1020304050");
    }

    [Fact]
    public async Task Rechazo_EnviaElEnlaceAlTitular_YCuentaLaRondaSiKyverumNoConfirmoElCorreo()
    {
        var env = new Env();
        env.Kyverum.ReissueAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(KyverumReissueResult.Reemitido("https://captura/nuevo", enviado: false));
        env.Actor.NotifyAsync(Arg.Any<IdentityActorNotice>(), Arg.Any<CancellationToken>()).Returns(true);
        var v = Env.Rechazada(Guid.NewGuid(), BiometricRules.ParteComprador, TramiteEstado.Borrador);

        await env.ServiceConCorreo().TryReissueAsync(v, Now, CancellationToken.None);

        v.ResendCount.Should().Be(1);
        await env.Actor.Received(1).NotifyAsync(
            Arg.Is<IdentityActorNotice>(n => n.RecipientEmail == v.Email && n.CaptureUrl == "https://captura/nuevo"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SinRondas_AvisaAlTitular_SinEnlaceNuevo()
    {
        var env = new Env();
        env.Rounds.IsResendBlockedAsync(Arg.Any<ProcedureInstanceBiometricValidation>(), Arg.Any<CancellationToken>()).Returns(true);
        env.Actor.NotifyAsync(Arg.Any<IdentityActorNotice>(), Arg.Any<CancellationToken>()).Returns(true);
        var v = Env.Rechazada(Guid.NewGuid(), BiometricRules.ParteComprador, TramiteEstado.Borrador);

        await env.ServiceConCorreo().TryReissueAsync(v, Now, CancellationToken.None);

        v.ResendCount.Should().Be(0);
        await env.Actor.Received(1).NotifyAsync(
            Arg.Is<IdentityActorNotice>(n => n.RecipientEmail == v.Email && n.CaptureUrl == null),
            Arg.Any<CancellationToken>());
    }
}

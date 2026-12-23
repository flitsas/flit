using System.Text;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Tests.Identity;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>Bug #15224 — <c>validation.review_requested</c> no es un intento ni un veredicto: solo queda en el historial.</summary>
public sealed class Bug15224SolicitudRevisionTests
{
    private const string KyvId = "kyv_revision_15224";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(BiometricEstados.EnProceso)]
    [InlineData(BiometricEstados.Rechazado)]
    public async Task ElAvisoQuedaEnElHistorial_SinCambiarEstadoNiIntentos(string estado)
    {
        var repo = Substitute.For<IProcedureInstanceRepository>();
        var audit = Substitute.For<IIdentityValidationAuditLog>();
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), PartyRole = "comprador", Name = "Persona", DocumentType = "CC",
            DocumentNumber = "123", Email = "p@example.test", Status = estado, Attempts = 3, MaxAttempts = 3,
            Provider = BiometricProviders.Kyverum, KyverumVerificationId = KyvId, TokenHash = new string('a', 64),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1), CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        repo.GetBiometricByIdAsync(v.Id, Arg.Any<CancellationToken>()).Returns(v);
        var handler = new KyverumWebhookHandler(repo, new FakeWebhookSecretProtector(), Substitute.For<IKyverumVerifyClient>(),
            new IdentityValidationResultApplier(Substitute.For<IIdentityValidationEventPublisher>()), audit,
            NullLogger<KyverumWebhookHandler>.Instance, rondas: null);
        var cuerpo = Encoding.UTF8.GetBytes(
            "{\"evento\":\"validation.review_requested\",\"requestId\":\"" + KyvId + "\",\"data\":{\"subject\":"
            + "{\"intentos\":3,\"maxIntentos\":3,\"motivo\":\"Coincidencia facial insuficiente\",\"scoreFacial\":0}},"
            + "\"ts\":\"2026-12-22T17:20:11Z\"}");

        var (result, error) = await handler.HandleVerifiedAsync(v.Id, cuerpo, Ct);

        (result, error).Should().Be(("ok", (string?)null));
        (v.Status, v.Attempts).Should().Be((estado, 3));
        await repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await audit.Received(1).LogAsync(
            Arg.Is<IdentityValidationAuditEntry>(e => e.ProviderStatus == KyverumWebhookHandler.EventoSolicitudRevision),
            Arg.Any<CancellationToken>());
    }
}

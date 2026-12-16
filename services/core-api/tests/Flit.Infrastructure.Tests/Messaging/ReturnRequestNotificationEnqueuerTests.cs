using Flit.Infrastructure.Messaging;
using Flit.Modules.Notificaciones;
using Flit.Platform.Sdk.Messaging;
using Flit.Tramites.Domain.Integration;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Flit.Infrastructure.Tests.Messaging;

/// <summary>
/// HU #15122 — «Avisar al buzón con correo FLIT».
/// Cubre AC1 (encola correo cuando hay solicitud pendiente) y
/// AC2 (no se encola si falta configuración del destinatario).
/// </summary>
public sealed class ReturnRequestNotificationEnqueuerTests
{
    private readonly IPlatformOutbox _outbox = Substitute.For<IPlatformOutbox>();

    private ReturnRequestNotificationEnqueuer Enqueuer(string operacionesEmail) =>
        new(_outbox,
            Options.Create(new TramitesNotificacionesSettings { OperacionesEmail = operacionesEmail }),
            NullLogger<ReturnRequestNotificationEnqueuer>.Instance);

    private static ReturnRequestCreatedEvent ValidEvent(Guid? tenantId = null) =>
        new(
            ProcedureInstanceId: Guid.NewGuid(),
            TenantId: tenantId ?? Guid.NewGuid(),
            ReturnRequestId: Guid.NewGuid(),
            RequestedByName: "Org. Bogotá",
            Placa: "ABC123",
            ReferenceNumber: "FT1-0000099",
            OriginState: "aprobado",
            RequesterObservations: "Datos incorrectos en el vehículo.");

    // ── AC1 — Se encola la plantilla FLIT ─────────────────────────────────────────

    [Fact]
    public async Task AC1_SolicitudPendiente_EncolarCorreoHaciaOperaciones()
    {
        var enqueuer = Enqueuer("operaciones@flitsas.com");

        await enqueuer.NotifyCreatedAsync(ValidEvent());

        _outbox.Received(1).EnqueueJob(
            TrabajoCorreo.Tipo,
            1,
            Arg.Any<Guid>(),
            Arg.Is<TrabajoCorreo>(t =>
                t.Destinatario.Email == "operaciones@flitsas.com" &&
                t.Plantilla == ReturnRequestNotificationEnqueuer.TemplateKey));
    }

    [Fact]
    public async Task AC1_HtmlContieneRadicado_Placa_Y_Observaciones()
    {
        var enqueuer = Enqueuer("operaciones@flitsas.com");
        TrabajoCorreo? captured = null;

        _outbox.EnqueueJob(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<Guid>(),
            Arg.Do<TrabajoCorreo>(t => captured = t))
            .Returns(default(EventEnvelope));

        var evt = ValidEvent();
        await enqueuer.NotifyCreatedAsync(evt);

        captured.Should().NotBeNull();
        captured!.Html.Should().Contain(evt.ReferenceNumber);
        captured.Html.Should().Contain(evt.Placa.ToUpperInvariant());
        captured.Html.Should().Contain(evt.RequesterObservations);
        captured.Asunto.Should().Contain(evt.ReferenceNumber);
    }

    [Fact]
    public async Task AC1_TenantIdDelEventoSeUsaEnElEncolado()
    {
        var tenantId = Guid.NewGuid();
        var enqueuer = Enqueuer("operaciones@flitsas.com");

        await enqueuer.NotifyCreatedAsync(ValidEvent(tenantId));

        _outbox.Received(1).EnqueueJob(
            Arg.Any<string>(), Arg.Any<int>(), tenantId, Arg.Any<TrabajoCorreo>());
    }

    // ── AC2 — No se encola si no hay configuración ────────────────────────────────

    [Fact]
    public async Task AC2_OperacionesEmailVacio_NoEncola()
    {
        var enqueuer = Enqueuer(string.Empty);

        await enqueuer.NotifyCreatedAsync(ValidEvent());

        _outbox.DidNotReceive().EnqueueJob(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<TrabajoCorreo>());
    }

    [Fact]
    public async Task AC2_OperacionesEmailNull_NoEncola()
    {
        var enqueuer = Enqueuer(null!);

        await enqueuer.NotifyCreatedAsync(ValidEvent());

        _outbox.DidNotReceive().EnqueueJob(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<TrabajoCorreo>());
    }
}

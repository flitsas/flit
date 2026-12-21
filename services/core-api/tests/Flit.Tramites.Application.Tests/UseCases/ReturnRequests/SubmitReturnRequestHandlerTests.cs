using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ReturnRequests;

/// <summary>
/// HU #15121 — «Pedir la devolución del estado» (backend).
/// Cubre AC1 (RUNT no lo tiene), AC2 (RUNT ya lo tiene), AC3 (consulta RUNT falla), AC4 (sin observaciones).
/// </summary>
public sealed class SubmitReturnRequestHandlerTests
{
    private readonly IProcedureInstanceRepository _instanceRepo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IProcedureReturnRequestRepository _returnRepo = Substitute.For<IProcedureReturnRequestRepository>();
    private readonly IRuntReturnRequestChecker _runtChecker = Substitute.For<IRuntReturnRequestChecker>();
    private readonly IReturnRequestNotifier _notifier = Substitute.For<IReturnRequestNotifier>();
    private readonly ILogger<SubmitReturnRequestHandler> _logger = Substitute.For<ILogger<SubmitReturnRequestHandler>>();

    private static ProcedureInstance Aprobado(Guid id, Guid tenantId) => new()
    {
        Id = id,
        TenantId = tenantId,
        Status = TramiteEstado.Aprobado,
        ReferenceNumber = "FT1-0000042",
        Plate = "ABC123",
        CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
    };

    private static ProcedureInstance Asignado(Guid id, Guid tenantId) => new()
    {
        Id = id,
        TenantId = tenantId,
        Status = TramiteEstado.Asignado,
        ReferenceNumber = "FT1-0000043",
        Plate = "XYZ999",
        CreatedAt = DateTimeOffset.UtcNow.AddDays(-3),
    };

    private static SubmitReturnRequestCommand ValidCommand(Guid instanceId, Guid tenantId) =>
        new(instanceId, tenantId, "El trámite se aprobó con datos incorrectos.", Guid.NewGuid(), "Juan Gestor");

    private SubmitReturnRequestHandler Handler() =>
        new(_instanceRepo, _returnRepo, _runtChecker, _notifier, _logger);

    // ── AC1 — El RUNT todavía no lo tiene ─────────────────────────────────────────

    [Fact]
    public async Task AC1_RuntNoLoTiene_CreaFila_EstadoNoCombia()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>())
            .Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>())
            .Returns(RuntCheckOutcome.NotRegistered);

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().BeNull();
        result.Should().NotBeNull();
        result!.Status.Should().Be(ProcedureReturnRequestStatus.Pendiente);
        result.OriginState.Should().Be(TramiteEstado.Aprobado);

        _returnRepo.Received(1).Add(Arg.Is<ProcedureReturnRequest>(r =>
            r.ProcedureInstanceId == instanceId
            && r.Status == ProcedureReturnRequestStatus.Pendiente
            && r.OriginState == TramiteEstado.Aprobado));
        await _returnRepo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());

        // El estado del trámite NO cambia en este handler
        instance.Status.Should().Be(TramiteEstado.Aprobado);
    }

    [Fact]
    public async Task AC1_TramiteAsignado_RuntNoLoTiene_CreaFilaConOrigenAsignado()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Asignado(instanceId, tenantId);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>())
            .Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>())
            .Returns(RuntCheckOutcome.NotRegistered);

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().BeNull();
        result!.OriginState.Should().Be(TramiteEstado.Asignado);
    }

    [Fact]
    public async Task AC1_NotificacionEncolada_CuandoSolicitudQuedaPendiente()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>())
            .Returns(RuntCheckOutcome.NotRegistered);

        await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        await _notifier.Received(1).NotifyCreatedAsync(
            Arg.Is<ReturnRequestCreatedEvent>(e => e.ProcedureInstanceId == instanceId),
            Arg.Any<CancellationToken>());
    }

    // ── AC2 — El RUNT ya lo tiene ─────────────────────────────────────────────────

    [Fact]
    public async Task AC2_RuntYaLoTiene_Retorna409_SinCrearFila()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>())
            .Returns(RuntCheckOutcome.AlreadyRegistered);

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().Be(SubmitReturnRequestHandler.RuntYaConfirmado);
        result.Should().BeNull();
        _returnRepo.DidNotReceive().Add(Arg.Any<ProcedureReturnRequest>());
        await _notifier.DidNotReceive().NotifyCreatedAsync(
            Arg.Any<ReturnRequestCreatedEvent>(), Arg.Any<CancellationToken>());
    }

    // ── AC3 — La consulta falla ───────────────────────────────────────────────────

    [Fact]
    public async Task AC3_ConsultaRuntFalla_Retorna503_SinCrearFila()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>())
            .Returns(RuntCheckOutcome.Error);

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().Be(SubmitReturnRequestHandler.ConsultaRuntFallida);
        result.Should().BeNull();
        _returnRepo.DidNotReceive().Add(Arg.Any<ProcedureReturnRequest>());
    }

    [Fact]
    public async Task DatosIncompletos_NoPideReintentar_DiceQueFalta_SinCrearFila()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);
        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>())
            .Returns(new RuntCheckResult(RuntCheckOutcome.IncompleteData, "el documento del vendedor"));

        var (result, error, detail) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().Be(SubmitReturnRequestHandler.RuntDatosIncompletos);
        detail.Should().Contain("el documento del vendedor").And.NotContain("de nuevo");
        result.Should().BeNull();
        _returnRepo.DidNotReceive().Add(Arg.Any<ProcedureReturnRequest>());
    }

    [Fact]
    public async Task OtroGuardoPrimero_DevuelveSolicitudExistente()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);
        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>()).Returns(RuntCheckOutcome.NotRegistered);
        _returnRepo.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ReturnRequestAlreadyExistsException()));

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().Be(SubmitReturnRequestHandler.SolicitudYaExiste);
        result.Should().BeNull();
    }

    // ── AC4 — Sin observaciones ───────────────────────────────────────────────────

    [Fact]
    public async Task AC4_ObservacionesVacias_Retorna422_SinConsultarRunt()
    {
        var command = new SubmitReturnRequestCommand(Guid.NewGuid(), Guid.NewGuid(), "   ", null, "");

        var (result, error, detail) = await Handler().HandleAsync(command, CancellationToken.None);

        error.Should().Be(SubmitReturnRequestHandler.ObservacionesRequeridas);
        detail.Should().Contain("observaciones son obligatorias");
        result.Should().BeNull();
        await _runtChecker.DidNotReceive().CheckAsync(Arg.Any<ProcedureInstance>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC4_ObservacionesNull_Retorna422_SinConsultarRunt()
    {
        var command = new SubmitReturnRequestCommand(Guid.NewGuid(), Guid.NewGuid(), null, null, "");
        var (_, error, _) = await Handler().HandleAsync(command, CancellationToken.None);
        error.Should().Be(SubmitReturnRequestHandler.ObservacionesRequeridas);
    }

    // ── Regla de unicidad ─────────────────────────────────────────────────────────

    [Fact]
    public async Task SolicitudYaExiste_Retorna409()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);
        var existing = new ProcedureReturnRequest { Id = Guid.NewGuid(), Status = ProcedureReturnRequestStatus.Pendiente };

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>()).Returns(existing);

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().Be(SubmitReturnRequestHandler.SolicitudYaExiste);
        result.Should().BeNull();
    }

    // ── Estado no permitido ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(TramiteEstado.Borrador)]
    [InlineData(TramiteEstado.Preparado)]
    [InlineData(TramiteEstado.Entregado)]
    [InlineData(TramiteEstado.Rechazado)]
    [InlineData(TramiteEstado.Revocado)]
    [InlineData(TramiteEstado.Anulado)]
    public async Task EstadoNoPermitido_Retorna422(string estado)
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = new ProcedureInstance
        {
            Id = instanceId, TenantId = tenantId, Status = estado,
            ReferenceNumber = "FT1-0001", CreatedAt = DateTimeOffset.UtcNow,
        };

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().Be(SubmitReturnRequestHandler.EstadoNoPermitido);
        result.Should().BeNull();
    }

    // ── 404 ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TramiteNoExiste_Retorna404()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>())
            .Returns((ProcedureInstance?)null);

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        error.Should().Be(TramiteEstadoErrores.NoEncontrado);
        result.Should().BeNull();
    }

    // ── Notificación best-effort ──────────────────────────────────────────────────

    [Fact]
    public async Task FalloNotificacion_NoRevierte_SolicitudCreada()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Aprobado(instanceId, tenantId);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>())
            .Returns(RuntCheckOutcome.NotRegistered);
        _notifier.NotifyCreatedAsync(Arg.Any<ReturnRequestCreatedEvent>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("bus caído")));

        var (result, error, _) = await Handler().HandleAsync(ValidCommand(instanceId, tenantId), CancellationToken.None);

        // La solicitud se creó correctamente pese al fallo de notificación
        error.Should().BeNull();
        result.Should().NotBeNull();
        await _returnRepo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}

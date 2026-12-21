using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ReturnRequests;

/// <summary>
/// HU #15123 — «Decidir la devolución» (super admin).
/// Cubre AC1 (aprobar Aprobado→Entregado), AC2 (aprobar Asignado→Preasignacion),
/// AC3 (rechazar), AC4 (sin observaciones).
/// </summary>
public sealed class DecideReturnRequestHandlerTests
{
    private readonly IProcedureInstanceRepository _instanceRepo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IProcedureReturnRequestRepository _returnRepo = Substitute.For<IProcedureReturnRequestRepository>();
    private readonly ITramiteTransitionRecorder _transitionRecorder = Substitute.For<ITramiteTransitionRecorder>();
    private readonly ITramiteLifecycleService _lifecycleService = Substitute.For<ITramiteLifecycleService>();

    private readonly IRuntReturnRequestChecker _runtChecker = Substitute.For<IRuntReturnRequestChecker>();

    public DecideReturnRequestHandlerTests() =>
        _runtChecker.CheckAsync(Arg.Any<ProcedureInstance>(), Arg.Any<CancellationToken>())
            .Returns(RuntCheckOutcome.NotRegistered);

    private static ProcedureInstance MakeInstance(Guid id, Guid tenantId, string status) => new()
    {
        Id = id,
        TenantId = tenantId,
        Status = status,
        ReferenceNumber = "FT1-0000055",
        Plate = "DEF456",
        CreatedAt = DateTimeOffset.UtcNow.AddDays(-5),
    };

    private static ProcedureReturnRequest PendingRequest(Guid instanceId, string originState) => new()
    {
        Id = Guid.NewGuid(),
        ProcedureInstanceId = instanceId,
        Status = ProcedureReturnRequestStatus.Pendiente,
        OriginState = originState,
        RequesterObservations = "Datos incorrectos en la aprobación.",
        RequestedByName = "Org. Tránsito",
        RequestedAt = DateTimeOffset.UtcNow.AddHours(-2),
    };

    private static DecideReturnRequestCommand Command(
        Guid instanceId, Guid tenantId, string decision, string? observaciones = "Todo correcto") =>
        new(instanceId, tenantId, decision, observaciones, Guid.NewGuid(), "Super Admin Test");

    private DecideReturnRequestHandler Handler() =>
        new(_instanceRepo, _returnRepo, _transitionRecorder, _lifecycleService, _runtChecker);

    // ── AC1 — Aprobar un trámite Aprobado → Entregado ─────────────────────────────

    [Fact]
    public async Task AC1_ApruebaTramiteAprobado_PasaAEntregado_PlacaReservada_FurInvalidado()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = MakeInstance(instanceId, tenantId, TramiteEstado.Aprobado);
        instance.ConsolidadoMaestroVigente = true; // debe quedar false
        var request = PendingRequest(instanceId, TramiteEstado.Aprobado);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>()).Returns(request);
        _instanceRepo.SaveChangesWithConcurrencyGuardAsync(Arg.Any<CancellationToken>()).Returns(true);

        var (result, error, _) = await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Aprobar), CancellationToken.None);

        error.Should().BeNull();
        result.Should().NotBeNull();
        result!.FinalStatus.Should().Be(ProcedureReturnRequestStatus.Aprobada);
        result.NewTramiteStatus.Should().Be(TramiteEstado.Entregado);

        // La instancia cambió a Entregado y el consolidado se invalidó
        instance.Status.Should().Be(TramiteEstado.Entregado);
        instance.ConsolidadoMaestroVigente.Should().BeFalse();

        // La solicitud quedó aprobada
        request.Status.Should().Be(ProcedureReturnRequestStatus.Aprobada);
        request.DecidedByName.Should().Be("Super Admin Test");

        // Se registró la transición en el historial (bypass de la máquina de estados)
        await _transitionRecorder.Received(1).RecordAsync(
            Arg.Is<TramiteTransitionRecord>(r =>
                r.ToStatus == TramiteEstado.Entregado &&
                r.FromStatus == TramiteEstado.Aprobado),
            Arg.Any<CancellationToken>());

        // El lifecycle service NO se invocó (no es el camino para Aprobado→Entregado)
        await _lifecycleService.DidNotReceive().TransitionAsync(
            Arg.Any<TramiteTransitionCommand>(), Arg.Any<CancellationToken>());
    }

    // ── AC2 — Aprobar un trámite Asignado → Preasignacion ────────────────────────

    [Fact]
    public async Task AC2_ApruebaTramiteAsignado_PasaAPreasignacion_PlacaLiberada()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = MakeInstance(instanceId, tenantId, TramiteEstado.Asignado);
        var request = PendingRequest(instanceId, TramiteEstado.Asignado);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>()).Returns(request);
        _lifecycleService.TransitionAsync(Arg.Any<TramiteTransitionCommand>(), Arg.Any<CancellationToken>())
            .Returns(TramiteTransitionOutcome.Ok(instance));

        var (result, error, _) = await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Aprobar), CancellationToken.None);

        error.Should().BeNull();
        result!.NewTramiteStatus.Should().Be(TramiteEstado.Preasignacion);

        // El lifecycle service sí se invocó para liberar la placa (Asignado→Preasignacion)
        await _lifecycleService.Received(1).TransitionAsync(
            Arg.Is<TramiteTransitionCommand>(cmd =>
                cmd.ToStatus == TramiteEstado.Preasignacion &&
                cmd.Actor == TramiteActor.Ot),
            Arg.Any<CancellationToken>());

        // El recorder directo NO se invocó (el lifecycle lo hace internamente)
        await _transitionRecorder.DidNotReceive().RecordAsync(
            Arg.Any<TramiteTransitionRecord>(), Arg.Any<CancellationToken>());

        request.Status.Should().Be(ProcedureReturnRequestStatus.Aprobada);
        instance.Plate.Should().BeNull();
        await _instanceRepo.Received(1).ReleasePlateReservationAsync(
            instanceId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    // ── AC3 — Rechazar ────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC3_Rechaza_EstadoYPlacaIguales_FilaRechazada()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = MakeInstance(instanceId, tenantId, TramiteEstado.Aprobado);
        var request = PendingRequest(instanceId, TramiteEstado.Aprobado);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>()).Returns(request);

        var (result, error, _) = await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Rechazar, "No procede la devolución."),
            CancellationToken.None);

        error.Should().BeNull();
        result!.FinalStatus.Should().Be(ProcedureReturnRequestStatus.Rechazada);
        result.NewTramiteStatus.Should().BeNull(); // No cambia el estado del trámite

        // El estado del trámite NO cambió
        instance.Status.Should().Be(TramiteEstado.Aprobado);

        // La solicitud quedó rechazada
        request.Status.Should().Be(ProcedureReturnRequestStatus.Rechazada);

        // Ni el recorder directo ni el lifecycle se invocaron
        await _transitionRecorder.DidNotReceive().RecordAsync(
            Arg.Any<TramiteTransitionRecord>(), Arg.Any<CancellationToken>());
        await _lifecycleService.DidNotReceive().TransitionAsync(
            Arg.Any<TramiteTransitionCommand>(), Arg.Any<CancellationToken>());
    }

    // ── RUNT al aprobar ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(TramiteEstado.Aprobado, RuntCheckOutcome.AlreadyRegistered, DecideReturnRequestHandler.RuntYaConfirmado)]
    [InlineData(TramiteEstado.Asignado, RuntCheckOutcome.AlreadyRegistered, DecideReturnRequestHandler.RuntYaConfirmado)]
    [InlineData(TramiteEstado.Aprobado, RuntCheckOutcome.Error, DecideReturnRequestHandler.ConsultaRuntFallida)]
    [InlineData(TramiteEstado.Asignado, RuntCheckOutcome.Error, DecideReturnRequestHandler.ConsultaRuntFallida)]
    [InlineData(TramiteEstado.Aprobado, RuntCheckOutcome.IncompleteData, SubmitReturnRequestHandler.RuntDatosIncompletos)]
    [InlineData(TramiteEstado.Asignado, RuntCheckOutcome.IncompleteData, SubmitReturnRequestHandler.RuntDatosIncompletos)]
    public async Task Aprobar_ConRuntConfirmadoOConsultaFallida_NoCambiaNada(
        string estado, RuntCheckOutcome runt, string codigo)
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = MakeInstance(instanceId, tenantId, estado);
        var request = PendingRequest(instanceId, estado);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>()).Returns(request);
        _runtChecker.CheckAsync(instance, Arg.Any<CancellationToken>()).Returns(runt);

        var (result, error, _) = await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Aprobar), CancellationToken.None);

        result.Should().BeNull();
        error.Should().Be(codigo);
        instance.Status.Should().Be(estado);
        instance.Plate.Should().Be("DEF456");
        request.Status.Should().Be(ProcedureReturnRequestStatus.Pendiente);
        await _returnRepo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _lifecycleService.DidNotReceive().TransitionAsync(
            Arg.Any<TramiteTransitionCommand>(), Arg.Any<CancellationToken>());
        await _instanceRepo.DidNotReceive().ReleasePlateReservationAsync(
            Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await _instanceRepo.DidNotReceive().AddEventAsync(
            Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rechazar_NoConsultaElRunt()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = MakeInstance(instanceId, tenantId, TramiteEstado.Aprobado);

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>()).Returns(instance);
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns(PendingRequest(instanceId, TramiteEstado.Aprobado));

        await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Rechazar, "No procede."), CancellationToken.None);

        await _runtChecker.DidNotReceive().CheckAsync(Arg.Any<ProcedureInstance>(), Arg.Any<CancellationToken>());
    }

    // ── AC4 — Sin observaciones ───────────────────────────────────────────────────

    [Fact]
    public async Task AC4_ObservacionesVacias_NoRegistraDecision()
    {
        var (_, error, detail) = await Handler().HandleAsync(
            Command(Guid.NewGuid(), Guid.NewGuid(), ReturnRequestDecision.Aprobar, "   "),
            CancellationToken.None);

        error.Should().Be(DecideReturnRequestHandler.ObservacionesRequeridas);
        detail.Should().Contain("observaciones son obligatorias");
        await _instanceRepo.DidNotReceive().GetByIdAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC4_ObservacionesNull_NoRegistraDecision()
    {
        var (_, error, _) = await Handler().HandleAsync(
            Command(Guid.NewGuid(), Guid.NewGuid(), ReturnRequestDecision.Rechazar, null),
            CancellationToken.None);

        error.Should().Be(DecideReturnRequestHandler.ObservacionesRequeridas);
    }

    // ── Solicitud no existe / no pendiente ────────────────────────────────────────

    [Fact]
    public async Task SolicitudNoExiste_Retorna404Error()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>())
            .Returns(MakeInstance(instanceId, tenantId, TramiteEstado.Aprobado));
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>())
            .Returns((ProcedureReturnRequest?)null);

        var (_, error, _) = await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Aprobar), CancellationToken.None);

        error.Should().Be(DecideReturnRequestHandler.SolicitudNoEncontrada);
    }

    [Fact]
    public async Task SolicitudYaDecidida_Retorna409()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var alreadyDecided = new ProcedureReturnRequest
        {
            Id = Guid.NewGuid(),
            ProcedureInstanceId = instanceId,
            Status = ProcedureReturnRequestStatus.Rechazada,
            OriginState = TramiteEstado.Aprobado,
        };

        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>())
            .Returns(MakeInstance(instanceId, tenantId, TramiteEstado.Aprobado));
        _returnRepo.FindByProcedureInstanceIdAsync(instanceId, Arg.Any<CancellationToken>()).Returns(alreadyDecided);

        var (_, error, _) = await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Aprobar), CancellationToken.None);

        error.Should().Be(DecideReturnRequestHandler.SolicitudNoEsPendiente);
    }

    // ── Trámite no encontrado ─────────────────────────────────────────────────────

    [Fact]
    public async Task TramiteNoEncontrado_Retorna404()
    {
        var instanceId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        _instanceRepo.GetByIdAsync(instanceId, tenantId, Arg.Any<CancellationToken>())
            .Returns((ProcedureInstance?)null);

        var (_, error, _) = await Handler().HandleAsync(
            Command(instanceId, tenantId, ReturnRequestDecision.Rechazar),
            CancellationToken.None);

        error.Should().Be(TramiteEstadoErrores.NoEncontrado);
    }

    // ── Decisión inválida ─────────────────────────────────────────────────────────

    [Fact]
    public async Task DecisionInvalida_Retorna422()
    {
        var (_, error, _) = await Handler().HandleAsync(
            Command(Guid.NewGuid(), Guid.NewGuid(), "suspender", "Observaciones válidas."),
            CancellationToken.None);
        error.Should().Be(DecideReturnRequestHandler.DecisionInvalida);
    }
}

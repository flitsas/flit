using System.Text.Json;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #14949 (Feature #14942) — observación del FUR con el trámite en Entregado: se guarda en <c>fur_observations</c>,
/// regenera el FUR, invalida el consolidado, deja el evento de control y NO toca el historial de estados.
/// </summary>
public sealed class GuardarFurObservacionesHu14949Tests
{
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IExpedienteHotDocumentsRegenerator _regen = Substitute.For<IExpedienteHotDocumentsRegenerator>();
    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _user = Guid.NewGuid();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly List<ProcedureInstanceEvent> _events = [];

    public GuardarFurObservacionesHu14949Tests()
    {
        _repo.AddEventAsync(Arg.Do<ProcedureInstanceEvent>(e => _events.Add(e)), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _regen.RegenerateHotDocumentsAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns((string?)null);
    }

    private GuardarFurObservacionesHandler Handler() => new(_repo, _regen);

    private ProcedureInstance Instance(string status, string? observacionActual = null)
    {
        var instance = new ProcedureInstance
        {
            Id = _id,
            TenantId = _tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = status,
            ConsolidadoMaestroVigente = true,
            ConsolidadoWizardVigente = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        if (observacionActual is not null)
        {
            instance.FieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(),
                ProcedureInstanceId = _id,
                FieldKey = GuardarFurObservacionesHandler.FieldKey,
                ValueText = observacionActual,
                Source = "user",
            });
        }
        _repo.GetByIdWithDetailsAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns(instance);
        return instance;
    }

    [Fact]
    public async Task Entregado_guarda_fur_observations_regenera_el_fur_e_invalida_el_consolidado()
    {
        var instance = Instance(TramiteEstado.Entregado);

        var (result, error) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest("  Placa pendiente de entrega  "), _user, _ct);

        error.Should().BeNull();
        result!.Cambio.Should().BeTrue();
        result.FurRegenerado.Should().BeTrue();
        result.Observacion.Should().Be("Placa pendiente de entrega");
        instance.FieldValues.Should().ContainSingle(f => f.FieldKey == "fur_observations")
            .Which.ValueText.Should().Be("Placa pendiente de entrega");
        _repo.Received(1).Add(Arg.Is<ProcedureInstanceFieldValue>(f => f.FieldKey == "fur_observations"));
        instance.ConsolidadoMaestroVigente.Should().BeFalse();
        instance.ConsolidadoWizardVigente.Should().BeFalse();
        instance.Status.Should().Be(TramiteEstado.Entregado);
        await _repo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        // El FUR se regenera DESPUÉS de persistir (lee de base de datos).
        Received.InOrder(() =>
        {
            _repo.SaveChangesAsync(Arg.Any<CancellationToken>());
            _regen.RegenerateHotDocumentsAsync(_id, _tenant, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Deja_evento_de_control_con_autor_y_hora_y_no_escribe_historial_de_estados()
    {
        var instance = Instance(TramiteEstado.Entregado, observacionActual: "Texto previo");

        var (_, error) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest("Texto nuevo"), _user, _ct);

        error.Should().BeNull();
        var evento = _events.Should().ContainSingle().Subject;
        evento.Tipo.Should().Be("observacion_fur_actualizada");
        evento.CreatedBy.Should().Be(_user);
        evento.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        using var doc = JsonDocument.Parse(evento.Payload!);
        doc.RootElement.GetProperty("observacion").GetString().Should().Be("Texto nuevo");
        doc.RootElement.GetProperty("observacion_anterior").GetString().Should().Be("Texto previo");
        doc.RootElement.GetProperty("estado").GetString().Should().Be(TramiteEstado.Entregado);

        // No es un cambio de estado: ni línea de historial ni cambio de status.
        instance.StatusHistory.Should().BeEmpty();
        instance.Status.Should().Be(TramiteEstado.Entregado);
        _repo.DidNotReceive().Add(Arg.Any<ProcedureInstanceStatusHistory>());
        instance.FieldValues.Single(f => f.FieldKey == "fur_observations").ValueText.Should().Be("Texto nuevo");
    }

    [Theory]
    [InlineData(TramiteEstado.Borrador)]
    [InlineData(TramiteEstado.Asignado)]
    [InlineData(TramiteEstado.Aprobado)]
    [InlineData(TramiteEstado.Rechazado)]
    public async Task Otro_estado_responde_estado_invalido_sin_cambios(string estado)
    {
        var instance = Instance(estado, observacionActual: "Previa");

        var (result, error) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest("Nueva"), _user, _ct);

        result.Should().BeNull();
        error.Should().Be(GuardarFurObservacionesHandler.EstadoInvalido);
        instance.FieldValues.Single().ValueText.Should().Be("Previa");
        instance.ConsolidadoMaestroVigente.Should().BeTrue();
        _events.Should().BeEmpty();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _regen.DidNotReceive().RegenerateHotDocumentsAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Texto_vacio_limpia_la_observacion_vigente_y_regenera_el_fur()
    {
        var instance = Instance(TramiteEstado.Entregado, observacionActual: "Previa");

        var (result, error) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest("   "), _user, _ct);

        error.Should().BeNull();
        result!.Cambio.Should().BeTrue();
        result.Observacion.Should().BeNull();
        instance.FieldValues.Single().ValueText.Should().BeNull();
        _events.Should().ContainSingle();
        await _regen.Received(1).RegenerateHotDocumentsAsync(_id, _tenant, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Texto_vacio_sin_observacion_previa_no_cambia_nada()
    {
        Instance(TramiteEstado.Entregado);

        var (result, error) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest(null), _user, _ct);

        error.Should().BeNull();
        result!.Cambio.Should().BeFalse();
        _events.Should().BeEmpty();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _regen.DidNotReceive().RegenerateHotDocumentsAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Tope_2000_caracteres_acepta_el_limite_y_rechaza_el_exceso()
    {
        Instance(TramiteEstado.Entregado);

        var (ok, errorOk) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest(new string('a', 2000)), _user, _ct);
        errorOk.Should().BeNull();
        ok!.Cambio.Should().BeTrue();

        var (rechazado, error) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest(new string('a', 2001)), _user, _ct);
        rechazado.Should().BeNull();
        error.Should().Be(GuardarFurObservacionesHandler.ObservacionDemasiadoLarga);
    }

    [Fact]
    public async Task Si_el_fur_no_se_puede_regenerar_la_observacion_queda_guardada_y_se_informa()
    {
        var instance = Instance(TramiteEstado.Entregado);
        _regen.RegenerateHotDocumentsAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns("organismo_requerido");

        var (result, error) = await Handler().HandleAsync(
            _id, _tenant, new GuardarFurObservacionesRequest("Nota"), _user, _ct);

        error.Should().BeNull();
        result!.FurRegenerado.Should().BeFalse();
        result.ErrorRegeneracion.Should().Be("organismo_requerido");
        instance.FieldValues.Should().ContainSingle(f => f.ValueText == "Nota");
    }

    [Fact]
    public async Task Tramite_inexistente_responde_not_found()
    {
        _repo.GetByIdWithDetailsAsync(_id, _tenant, Arg.Any<CancellationToken>()).Returns((ProcedureInstance?)null);

        var (_, error) = await Handler().HandleAsync(_id, _tenant, new GuardarFurObservacionesRequest("x"), _user, _ct);

        error.Should().Be("not_found");
    }
}

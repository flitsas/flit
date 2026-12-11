using System.Text.Json;
using Flit.Tramites.Application.Tracking;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

public sealed class PatchFieldValuesTests
{
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly PatchFieldValuesHandler _sut;

    public PatchFieldValuesTests()
    {
        _sut = new PatchFieldValuesHandler(_repo);
    }

    private static ProcedureInstance Instance(Guid id, Guid tenantId, string status) =>
        new()
        {
            ProcedureType = ProcedureTypeFixture.Matricula,
            Id = id,
            TenantId = tenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-2026-000001",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow
        };

    [Fact]
    public async Task HandleAsync_NotFound_ReturnsNotFound()
    {
        var ct = TestContext.Current.CancellationToken;
        _repo.GetByIdWithDetailsAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), ct)
            .Returns((ProcedureInstance?)null);

        var request = new PatchFieldValuesRequest([]);
        var (result, error) = await _sut.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), request, ct);

        error.Should().Be("not_found");
        result.Should().BeNull();
    }

    [Theory]
    [InlineData("submitted")]
    [InlineData("completed")]
    public async Task HandleAsync_NotDraft_NonTransitField_ReturnsNotDraft(string status)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(Instance(id, tenantId, status));

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, "plate", "ABC123", null)]);
        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().Be("not_draft");
        result.Should().BeNull();
    }

    [Fact]
    public async Task HandleAsync_Submitted_TransitOfficeKeys_Allowed()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Entregado);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);
        _repo.GetFormFieldIdByKeyAsync(Arg.Any<Guid>(), Arg.Any<string>(), ct).Returns((Guid?)null);

        var request = new PatchFieldValuesRequest(
        [
            new FieldValueInput(null, "transit_office_code", "11001000", null),
            new FieldValueInput(null, "transit_office_name", "SDM", null),
            new FieldValueInput(null, "transit_office_city", "Bogotá", null),
        ]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        instance.FieldValues.Should().HaveCount(3);
        result.Should().NotBeNull();
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    /// <summary>
    /// Bug #13194 (review 2, SEC-High) — <c>soat_estado</c> y <c>soat_vencimiento</c> son claves de SISTEMA
    /// (consulta RUNT / OCR del PDF): el PATCH del gestor las rechaza en cualquier estado, incluido
    /// borrador y el post-envío que antes (Feature #10587) las dejaba pasar. Nada se persiste.
    /// </summary>
    [Theory]
    [InlineData(TramiteEstado.Borrador, "soat_estado", "vigente")]
    [InlineData(TramiteEstado.Asignado, "soat_estado", "vigente")]
    [InlineData(TramiteEstado.Entregado, "SOAT_ESTADO", "vigente")]
    [InlineData(TramiteEstado.Borrador, "soat_vencimiento", "2099-12-31")]
    public async Task HandleAsync_ClaveSoatDeSistema_Rechazada(string status, string key, string value)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, status);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest(
        [
            new FieldValueInput(null, "vehicle_color", "ROJO", null),
            new FieldValueInput(null, key, value, null),
        ]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().Be(PatchFieldValuesHandler.ClaveDeSistemaError);
        result.Should().BeNull();
        instance.FieldValues.Should().BeEmpty();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Forzar matrícula — <c>matricula_forzada</c> es marca de SISTEMA: el PATCH del cliente la rechaza
    /// (400 clave_de_sistema) en cualquier estado y no persiste nada, ni siquiera los demás ítems.
    /// </summary>
    [Theory]
    [InlineData(TramiteEstado.Borrador, "matricula_forzada")]
    [InlineData(TramiteEstado.Asignado, "MATRICULA_FORZADA")]
    public async Task HandleAsync_MarcaMatriculaForzada_Rechazada(string status, string key)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, status);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest(
        [
            new FieldValueInput(null, "vehicle_color", "ROJO", null),
            new FieldValueInput(null, key, "true", null),
        ]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().Be(PatchFieldValuesHandler.ClaveDeSistemaError);
        result.Should().BeNull();
        instance.FieldValues.Should().BeEmpty();
        await _repo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ── HU #10870 (AC1): subsanación reabre la edición COMPLETA, no solo transit_office_* ─────────

    [Fact]
    public async Task HandleAsync_Subsanacion_NonTransitField_IsAllowed()
    {
        // A diferencia de otros estados post-envío (solo transit_office_*/soat_estado), en
        // subsanación cualquier campo del trámite vuelve a ser editable SIN pasar por borrador.
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Rechazado);
        instance.SubsanacionActiva = true;
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);
        _repo.GetFormFieldIdByKeyAsync(Arg.Any<Guid>(), Arg.Any<string>(), ct).Returns((Guid?)null);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(Guid.NewGuid(), "plate", "ABC123", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        instance.FieldValues.Should().ContainSingle(f => f.FieldKey == "plate" && f.ValueText == "ABC123");
        result.Should().NotBeNull();
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    /// <summary>HU #13264 AC3 — la edición del gestor en subsanación no pisa la marca de pago puesta por FLITO.</summary>
    [Theory]
    [InlineData("flito", "true", "true", "flito")]
    [InlineData("user", "true", "false", "user")]
    public async Task AC3_Subsanacion_ImpuestoPagado_SoloSeProtegeSiLaMarcaEsDeFlito(
        string fuenteInicial, string valorInicial, string valorNuevo, string fuenteEsperada)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Rechazado);
        instance.SubsanacionActiva = true;
        var marca = new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = id,
            FieldKey = EnvioOtCheckFields.ImpuestoDepartamentalPagado, ValueText = valorInicial, Source = fuenteInicial,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        instance.FieldValues.Add(marca);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, EnvioOtCheckFields.ImpuestoDepartamentalPagado, valorNuevo, null)]);
        var (_, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        marca.Source.Should().Be(fuenteEsperada == "flito" ? "flito" : "user");
        marca.ValueText.Should().Be(fuenteInicial == "flito" ? "true" : valorNuevo);
    }

    [Fact]
    public async Task HandleAsync_Subsanacion_ExistingField_IsUpdated()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Rechazado);
        instance.SubsanacionActiva = true;
        var existing = new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            FormFieldId = Guid.NewGuid(),
            FieldKey = "plate",
            ValueText = "OLD",
            Source = "user",
            CreatedAt = DateTimeOffset.UtcNow
        };
        instance.FieldValues.Add(existing);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(existing.FormFieldId, "plate", "NEW", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        existing.ValueText.Should().Be("NEW");
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Draft_NewField_IsAdded()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(Guid.NewGuid(), "plate", "ABC123", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        instance.FieldValues.Should().ContainSingle(f => f.FieldKey == "plate" && f.ValueText == "ABC123");
        result!.FieldValues.Should().ContainSingle(f => f.FieldKey == "plate");
        // El hijo NUEVO se marca Added explícito → INSERT (no inferencia de estado por PK store-generated).
        _repo.Received(1).Add(Arg.Is<ProcedureInstanceFieldValue>(f => f.FieldKey == "plate"));
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Draft_NewField_NullFormFieldId_ResolvesByFieldKey()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);
        var resolvedFieldId = Guid.NewGuid();
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);
        _repo.GetFormFieldIdByKeyAsync(instance.ProcedureTypeId, "plate", ct).Returns(resolvedFieldId);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, "plate", "ABC123", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        instance.FieldValues.Should().ContainSingle(f =>
            f.FieldKey == "plate" && f.ValueText == "ABC123" && f.FormFieldId == resolvedFieldId);
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Draft_NewField_NonFormKey_PersistsAsLooseValue()
    {
        // Claves de sistema/consulta (p.ej. transit_office_code del organismo M5) no son
        // form_fields: deben persistir como valor "loose" con FormFieldId = null, NO rechazarse.
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);
        _repo.GetFormFieldIdByKeyAsync(Arg.Any<Guid>(), Arg.Any<string>(), ct).Returns((Guid?)null);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, "transit_office_code", "11001000", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        instance.FieldValues.Should().ContainSingle(f =>
            f.FieldKey == "transit_office_code"
            && f.ValueText == "11001000"
            && f.FormFieldId == null);
        result!.FieldValues.Should().ContainSingle(f =>
            f.FieldKey == "transit_office_code" && f.FormFieldId == null);
        _repo.Received(1).Add(Arg.Is<ProcedureInstanceFieldValue>(f =>
            f.FieldKey == "transit_office_code" && f.FormFieldId == null));
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Draft_ExistingField_IsUpdated()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);
        var existing = new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            FormFieldId = Guid.NewGuid(),
            FieldKey = "plate",
            ValueText = "OLD",
            Source = "user",
            CreatedAt = DateTimeOffset.UtcNow
        };
        instance.FieldValues.Add(existing);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(existing.FormFieldId, "plate", "NEW", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        instance.FieldValues.Should().HaveCount(1);
        existing.ValueText.Should().Be("NEW");
        existing.UpdatedAt.Should().NotBeNull();
        result!.FieldValues.Should().ContainSingle(f => f.FieldKey == "plate" && f.ValueText == "NEW");
        // Actualizar un value EXISTENTE (ya trackeado) NO debe marcar Added: queda como UPDATE.
        _repo.DidNotReceive().Add(Arg.Any<ProcedureInstanceFieldValue>());
    }

    // ── B11 (HU #10659): OT inmutable en traspaso ─────────────────────────────

    private static ProcedureInstance TraspasoInstance(Guid id, Guid tenantId, string status)
    {
        var instance = Instance(id, tenantId, status);
        instance.ProcedureType = ProcedureTypeFixture.For("traspaso");
        return instance;
    }

    [Theory]
    [InlineData("transit_office_id")]
    [InlineData("transit_office_code")]
    [InlineData("transit_office_name")]
    [InlineData("transit_office_city")]
    public async Task HandleAsync_Traspaso_TransitOfficeChange_Rejected(string fieldKey)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(TraspasoInstance(id, tenantId, TramiteEstado.Borrador));

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, fieldKey, "cualquier valor", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().Be("ot_traspaso_no_modificable");
        result.Should().BeNull();
        await _repo.DidNotReceive().SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Traspaso_Submitted_TransitOfficeChange_StillRejected()
    {
        // La excepción post-submit (IsPostSubmitTransitOfficeKey) NO aplica en traspaso.
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(TraspasoInstance(id, tenantId, TramiteEstado.Entregado));

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, "transit_office_code", "11001000", null)]);

        var (_, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().Be("ot_traspaso_no_modificable");
        await _repo.DidNotReceive().SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Traspaso_Subsanacion_TransitOfficeChange_StillRejected()
    {
        // HU #10870 — subsanación reabre la edición general, pero el bloqueo B11 del OT en traspaso
        // (lo fija el RUNT) sigue vigente: no es una excepción a esa regla.
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var traspaso = TraspasoInstance(id, tenantId, TramiteEstado.Rechazado);
        traspaso.SubsanacionActiva = true;
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(traspaso);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, "transit_office_code", "11001000", null)]);

        var (_, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().Be("ot_traspaso_no_modificable");
        await _repo.DidNotReceive().SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Traspaso_NonTransitField_Allowed()
    {
        // El bloqueo es específico de claves transit_office_*: otros campos siguen editables en borrador.
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = TraspasoInstance(id, tenantId, TramiteEstado.Borrador);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(Guid.NewGuid(), "plate", "ABC123", null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        result.Should().NotBeNull();
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    [Fact]
    public async Task HandleAsync_Matricula_TransitOfficeChange_Allowed()
    {
        // Matrícula: sin cambios — el operador elige/cambia el OT libremente.
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador); // modalidad matrícula por defecto.
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);
        _repo.GetFormFieldIdByKeyAsync(Arg.Any<Guid>(), Arg.Any<string>(), ct).Returns((Guid?)null);

        var request = new PatchFieldValuesRequest(
            [new FieldValueInput(null, "transit_office_id", Guid.NewGuid().ToString(), null)]);

        var (result, error) = await _sut.HandleAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        instance.FieldValues.Should().ContainSingle(f => f.FieldKey == "transit_office_id");
        await _repo.Received(1).SaveChangesAsync(ct);
    }

    // ── HU #14172 — bitácora de cambios de field_values ─────────────────────

    /// <summary>
    /// AC1: un campo visible cambia → se persiste un evento dato_modificado con el actor,
    /// la etiqueta correcta y los valores anterior/nuevo. CreatedAt en UTC (offset 0).
    /// </summary>
    [Fact]
    public async Task HU14172_AC1_CambioCampoVisible_EmiteEventoConActorYPayloadCorrectos()
    {
        var ct = TestContext.Current.CancellationToken;
        var actorUserId = Guid.NewGuid();
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);
        var existing = new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = id,
            FieldKey = "plate", ValueText = "ABC123", Source = "user",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        instance.FieldValues.Add(existing);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        // Capturar el evento que se pasa a AddEventAsync.
        var capturedEvents = new List<ProcedureInstanceEvent>();
        _repo.When(r => r.AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>()))
             .Do(ci => capturedEvents.Add(ci.ArgAt<ProcedureInstanceEvent>(0)));

        var request = new PatchFieldValuesRequest([new FieldValueInput(null, "plate", "XYZ987", null)]);
        var (result, error) = await _sut.HandleAsync(id, tenantId, request, actorUserId, ct);

        error.Should().BeNull();
        result.Should().NotBeNull();

        // Exactamente un evento persistido.
        capturedEvents.Should().HaveCount(1);
        var evt = capturedEvents[0];

        evt.Tipo.Should().Be(ProcedureFieldChangeRecorder.EventType);         // "dato_modificado"
        evt.CreatedBy.Should().Be(actorUserId);
        evt.TenantId.Should().Be(tenantId);
        evt.ProcedureInstanceId.Should().Be(id);
        evt.CreatedAt.Offset.Should().Be(TimeSpan.Zero);                      // UTC

        // Payload: etiqueta, campo, anterior, nuevo
        var payload = JsonDocument.Parse(evt.Payload).RootElement;
        payload.GetProperty("etiqueta").GetString().Should().Be("Placa");
        payload.GetProperty("campo").GetString().Should().Be("plate");
        payload.GetProperty("anterior").GetString().Should().Be("ABC123");
        payload.GetProperty("nuevo").GetString().Should().Be("XYZ987");
    }

    /// <summary>
    /// AC2: guardar el mismo valor que ya está persistido → el recorder descarta el cambio
    /// y AddEventAsync no se llama en absoluto.
    /// </summary>
    [Fact]
    public async Task HU14172_AC2_MismoValor_NoEmiteEvento()
    {
        var ct = TestContext.Current.CancellationToken;
        var actorUserId = Guid.NewGuid();
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);
        var existing = new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = id,
            FieldKey = "plate", ValueText = "ABC123", Source = "user",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        instance.FieldValues.Add(existing);
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        // Mismo valor
        var request = new PatchFieldValuesRequest([new FieldValueInput(null, "plate", "ABC123", null)]);
        var (result, error) = await _sut.HandleAsync(id, tenantId, request, actorUserId, ct);

        error.Should().BeNull();
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Tres campos distintos en el mismo PATCH → 3 eventos, mismo CreatedAt y mismo CreatedBy.
    /// </summary>
    [Fact]
    public async Task HU14172_TresCamposCambian_Genera3EventosConMismoCreatedAtYCreatedBy()
    {
        var ct = TestContext.Current.CancellationToken;
        var actorUserId = Guid.NewGuid();
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);

        foreach (var (key, old) in new[] { ("plate", "OLD-P"), ("vin", "OLD-V"), ("vehicle_brand", "OLD-B") })
        {
            instance.FieldValues.Add(new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = id,
                FieldKey = key, ValueText = old, Source = "user", CreatedAt = DateTimeOffset.UtcNow,
            });
        }
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var capturedEvents = new List<ProcedureInstanceEvent>();
        _repo.When(r => r.AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>()))
             .Do(ci => capturedEvents.Add(ci.ArgAt<ProcedureInstanceEvent>(0)));

        var request = new PatchFieldValuesRequest(
        [
            new FieldValueInput(null, "plate",         "NEW-P", null),
            new FieldValueInput(null, "vin",           "NEW-V", null),
            new FieldValueInput(null, "vehicle_brand", "NEW-B", null),
        ]);
        var (_, error) = await _sut.HandleAsync(id, tenantId, request, actorUserId, ct);

        error.Should().BeNull();
        capturedEvents.Should().HaveCount(3);
        capturedEvents.Should().OnlyContain(e => e.CreatedBy == actorUserId);
        // Todos comparten el mismo CreatedAt (un único DateTimeOffset.UtcNow por lote).
        capturedEvents.Select(e => e.CreatedAt).Distinct().Should().ContainSingle();
    }

    /// <summary>
    /// HandleSystemSeedAsync (siembra de sistema) NO debe registrar eventos de historial,
    /// aunque los valores cambien efectivamente.
    /// </summary>
    [Fact]
    public async Task HU14172_HandleSystemSeedAsync_NoRegistraHistorial()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var instance = Instance(id, tenantId, TramiteEstado.Borrador);
        instance.FieldValues.Add(new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = id,
            FieldKey = "plate", ValueText = "ABC123", Source = "user", CreatedAt = DateTimeOffset.UtcNow,
        });
        _repo.GetByIdWithDetailsAsync(id, tenantId, ct).Returns(instance);

        var request = new PatchFieldValuesRequest([new FieldValueInput(null, "plate", "XYZ999", null)]);
        var (result, error) = await _sut.HandleSystemSeedAsync(id, tenantId, request, ct);

        error.Should().BeNull();
        result.Should().NotBeNull();
        // La siembra de sistema no produce eventos de bitácora.
        await _repo.DidNotReceive().AddEventAsync(Arg.Any<ProcedureInstanceEvent>(), Arg.Any<CancellationToken>());
    }
}

using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>Un solo trámite en proceso por vehículo al crear, al editar y al reabrir la subsanación.</summary>
public sealed class VehiculoEnProcesoTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Existente = Guid.NewGuid();

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IProcedureTypeRepository _tipos = Substitute.For<IProcedureTypeRepository>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TramiteValidationPolicy Politica(TramiteValidationMode modo) => new(modo, TramiteValidationMode.Block);

    // ── Crear ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Crear_ConVin_LoGuardaEnElMismoInsertYCompruebaElVehiculo()
    {
        var tipo = Tipo("MATRICULAS");
        ProcedureInstance? insertada = null;
        VehiculoLlave? llave = null;
        _repo.AddIfVehicleFreeAsync(Arg.Do<ProcedureInstance>(i => insertada = i), Arg.Do<VehiculoLlave>(l => llave = l), Ct)
            .Returns((AddProcedureInstanceOutcome.Created, (Guid?)null));

        var (resultado, error) = await Crear(tipo, vin: " 9bw-zzz 123 ");

        error.Should().BeNull();
        resultado.Should().NotBeNull();
        llave!.Valor.Should().Be("9BWZZZ123");
        llave.Familia.Should().Be(ProcedureFamily.Matriculas);
        insertada!.FieldValues.Should().ContainSingle(f => f.FieldKey == "vin" && f.ValueText == "9BWZZZ123");
    }

    [Fact]
    public async Task Crear_VehiculoOcupado_DevuelveElTramiteQueLoOcupa()
    {
        var tipo = Tipo("TRASPASO");
        _repo.AddIfVehicleFreeAsync(Arg.Any<ProcedureInstance>(), Arg.Any<VehiculoLlave>(), Ct)
            .Returns((AddProcedureInstanceOutcome.Created, (Guid?)Existente));

        var (resultado, error) = await Crear(tipo, plate: "abc123");

        resultado.Should().BeNull();
        TramiteActivoDuplicado.TryParse(error, out var id).Should().BeTrue();
        id.Should().Be(Existente);
    }

    [Fact]
    public async Task Crear_SinVehiculo_SigueComoAntes()
    {
        _repo.AddWithUniqueReferenceAsync(Arg.Any<ProcedureInstance>(), Ct).Returns(AddProcedureInstanceOutcome.Created);

        var (_, error) = await Crear(Tipo("MATRICULAS"));

        error.Should().BeNull();
        await _repo.DidNotReceiveWithAnyArgs().AddIfVehicleFreeAsync(default!, default!, Ct);
    }

    [Theory]
    [InlineData("OTROS", TramiteValidationMode.Block)]
    [InlineData("TRASPASO", TramiteValidationMode.Warn)]
    [InlineData("TRASPASO", TramiteValidationMode.Off)]
    public async Task Crear_FamiliaSinLlaveOModoNoBloqueante_GuardaLaPlacaSinComprobar(string familia, TramiteValidationMode modo)
    {
        ProcedureInstance? insertada = null;
        _repo.AddWithUniqueReferenceAsync(Arg.Do<ProcedureInstance>(i => insertada = i), Ct).Returns(AddProcedureInstanceOutcome.Created);

        var (_, error) = await Crear(Tipo(familia), plate: "ABC123", politica: Politica(modo));

        error.Should().BeNull();
        insertada!.FieldValues.Should().ContainSingle(f => f.FieldKey == "plate" && f.ValueText == "ABC123");
    }

    [Fact]
    public async Task Crear_IdentificadorQueNoCabe_SeRechazaSinCrear()
    {
        var (_, error) = await Crear(Tipo("MATRICULAS"), vin: new string('A', 21));

        error.Should().Be(CreateProcedureInstanceHandler.IdentificadorInvalidoError);
        await _repo.DidNotReceiveWithAnyArgs().AddIfVehicleFreeAsync(default!, default!, Ct);
    }

    // ── Editar ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Editar_PonerUnaPlacaOcupada_SeRechaza()
    {
        var tramite = Borrador(ProcedureTypeFixture.Traspaso);
        _repo.SaveChangesIfVehicleFreeAsync(Tenant, Arg.Is<VehiculoLlave>(l => l.Valor == "ABC123"), tramite.Id, Ct)
            .Returns((Guid?)Existente);

        var (resultado, error) = await Editar(tramite, "plate", "abc123");

        resultado.Should().BeNull();
        error.Should().Be(TramiteActivoDuplicado.Error(Existente));
        await _repo.DidNotReceive().SaveChangesAsync(Ct);
    }

    [Theory]
    [InlineData("plate", "abc123 ")] // misma placa con otro formato
    [InlineData("color", "ROJO")]
    [InlineData("vin", "9BWZZZ123")] // en traspaso la llave es la placa
    public async Task Editar_SinCambiarElVehiculo_NoComprueba(string campo, string valor)
    {
        var tramite = Borrador(ProcedureTypeFixture.Traspaso, ("plate", "ABC123"));

        var (_, error) = await Editar(tramite, campo, valor);

        error.Should().BeNull();
        await _repo.DidNotReceiveWithAnyArgs().SaveChangesIfVehicleFreeAsync(default, default!, default, Ct);
        await _repo.Received(1).SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Editar_PorLaEntradaDeLasIntegraciones_NoComprueba()
    {
        var tramite = Borrador(ProcedureTypeFixture.Traspaso);

        var (_, error) = await new PatchFieldValuesHandler(_repo).HandleAsync(
            tramite.Id, Tenant, new PatchFieldValuesRequest([new FieldValueInput(null, "plate", "ABC123", null)]), Ct);

        error.Should().BeNull();
        await _repo.Received(1).SaveChangesAsync(Ct);
    }

    // ── Reabrir la subsanación ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Subsanar_ConOtroEnProceso_SeRechazaSinTocarElTramite()
    {
        var tramite = Borrador(ProcedureTypeFixture.Traspaso, ("plate", "ABC123"));
        tramite.Status = TramiteEstado.Rechazado;
        _repo.FindTramitesByPlacaAsync(Tenant, "ABC123", tramite.Id, Ct)
            .Returns([new PlacaTramiteExistente(Existente, TramiteEstado.Borrador, "ABC123")]);

        var (_, error) = await new StartSubsanacionHandler(_repo).HandleAsync(tramite.Id, Tenant, Guid.NewGuid(), ct: Ct);

        error.Should().Be(TramiteActivoDuplicado.Error(Existente));
        tramite.SubsanacionActiva.Should().BeFalse();
        await _repo.DidNotReceive().SaveChangesWithConcurrencyGuardAsync(Ct);
        await _repo.DidNotReceiveWithAnyArgs().SaveChangesWithConcurrencyGuardIfVehicleFreeAsync(default, default!, default, default, Ct);
    }

    [Fact]
    public async Task Subsanar_SiOtroLoTomaAlGuardar_SeRechaza()
    {
        var tramite = Borrador(ProcedureTypeFixture.Traspaso, ("plate", "ABC123"));
        tramite.Status = TramiteEstado.Rechazado;
        _repo.SaveChangesWithConcurrencyGuardIfVehicleFreeAsync(
                Tenant, Arg.Is<VehiculoLlave>(l => l.Valor == "ABC123"), tramite.Id, true, Ct)
            .Returns(((Guid?)Existente, false));

        var (resultado, error) = await new StartSubsanacionHandler(_repo).HandleAsync(tramite.Id, Tenant, Guid.NewGuid(), ct: Ct);

        resultado.Should().BeNull();
        error.Should().Be(TramiteActivoDuplicado.Error(Existente));
    }

    [Fact]
    public async Task Subsanar_ConElOtroYaCerrado_SeActiva()
    {
        var tramite = Borrador(ProcedureTypeFixture.Traspaso, ("plate", "ABC123"));
        tramite.Status = TramiteEstado.Rechazado;
        _repo.FindTramitesByPlacaAsync(Tenant, "ABC123", tramite.Id, Ct)
            .Returns([new PlacaTramiteExistente(Existente, TramiteEstado.Anulado, "ABC123")]);
        _repo.SaveChangesWithConcurrencyGuardAsync(Ct).Returns(true);

        var (_, error) = await new StartSubsanacionHandler(_repo).HandleAsync(tramite.Id, Tenant, Guid.NewGuid(), ct: Ct);

        error.Should().BeNull();
        tramite.SubsanacionActiva.Should().BeTrue();
    }

    // ── datos ────────────────────────────────────────────────────────────────────────────────────

    private ProcedureType Tipo(string familia)
    {
        var tipo = new ProcedureType
        {
            Id = Guid.NewGuid(),
            Code = "TIPO_PRUEBA",
            Name = "Tipo de prueba",
            Family = familia,
            PublicationStatus = PublicationStatus.Published,
            WizardEnabled = true,
        };
        _tipos.GetByIdAsync(tipo.Id, Arg.Any<CancellationToken>()).Returns(tipo);
        return tipo;
    }

    private Task<(ProcedureInstanceSummary? Result, string? Error)> Crear(
        ProcedureType tipo, string? vin = null, string? plate = null, TramiteValidationPolicy? politica = null) =>
        new CreateProcedureInstanceHandler(_repo, _tipos, validationPolicy: politica).HandleAsync(
            new CreateProcedureInstanceRequest(Tenant, tipo.Id, Guid.NewGuid(), TransitOfficeId: null, Vin: vin, Plate: plate), Ct);

    private Task<(ProcedureInstanceDetailDto? Result, string? Error)> Editar(ProcedureInstance tramite, string campo, string valor) =>
        new PatchFieldValuesHandler(_repo).HandleEdicionAsync(
            tramite.Id, Tenant, new PatchFieldValuesRequest([new FieldValueInput(null, campo, valor, null)]), Guid.NewGuid(), Ct);

    private ProcedureInstance Borrador(ProcedureType tipo, params (string Campo, string Valor)[] campos)
    {
        var tramite = new ProcedureInstance
        {
            Id = Guid.NewGuid(),
            TenantId = Tenant,
            ProcedureTypeId = tipo.Id,
            ProcedureType = tipo,
            ReferenceNumber = "1",
            Status = TramiteEstado.Borrador,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        foreach (var (campo, valor) in campos)
            tramite.FieldValues.Add(new ProcedureInstanceFieldValue { Id = Guid.NewGuid(), TenantId = Tenant, ProcedureInstanceId = tramite.Id, FieldKey = campo, ValueText = valor });
        _repo.GetByIdWithDetailsAsync(tramite.Id, Tenant, Arg.Any<CancellationToken>()).Returns(tramite);
        return tramite;
    }
}

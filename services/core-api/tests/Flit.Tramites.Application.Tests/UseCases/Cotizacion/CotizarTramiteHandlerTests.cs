using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15304 y #15305 — cotizar y recotizar. Uso de ejemplo:
/// <c>await handler.HandleAsync(tramiteId, tenantId, actorId, currentQuoteId, ct)</c>.
/// </summary>
public sealed class CotizarTramiteHandlerTests
{
    private readonly EscenarioCotizacion _e = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void SinConsultas()
    {
        _e.Dobles.Vehiculos.Should().BeEmpty();
        _e.Dobles.Multas.Should().BeEmpty();
        _e.Dobles.Avaluos.Should().BeEmpty();
    }

    // ── #15304 ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HU15304_AC1_GuardaTotalYConceptos_YLosDevuelve()
    {
        var (cotizacion, error, _) = await _e.CotizarAsync();

        error.Should().BeNull();
        var guardada = _e.Guardadas.Todas.Should().ContainSingle().Subject;
        guardada.IsCurrent.Should().BeTrue();
        guardada.TenantId.Should().Be(CotizacionDobles.Empresa);
        guardada.ProcedureInstanceId.Should().Be(CotizacionDobles.Tramite);
        guardada.QuotedBy.Should().Be(EscenarioCotizacion.Usuario);
        guardada.QuotedAt.Should().Be(CotizacionDobles.Ahora);
        guardada.TotalCop.Should().Be(350_000 + 500_000 + 80_000 + 300_000);
        guardada.Lines.Should().HaveCount(5);
        cotizacion!.Id.Should().Be(guardada.Id);
        cotizacion.TotalCop.Should().Be(guardada.TotalCop);
        cotizacion.CanRequote.Should().BeTrue();
    }

    [Fact]
    public async Task HU15304_AC2_TramiteDeOtraEmpresa_NoSeCotizaNiGastaCupo()
    {
        _e.Tramite = null;
        _e.Limitador = Substitute.For<ICotizacionLimitador>();

        (await _e.CotizarAsync()).Error.Should().Be("tramite_no_encontrado");

        SinConsultas();
        _e.Limitador.DidNotReceiveWithAnyArgs().Tomar(default!);
    }

    [Theory]
    [InlineData("error", "provider", "runt_no_disponible")]
    [InlineData("fail", "vehiculo", "vehiculo_no_encontrado")]
    [InlineData("warn", "input", "vehiculo_no_consultable")]
    public async Task HU15304_AC2_SinVehiculo_NoGuardaNada_YConservaLaAnterior(string estado, string check, string esperado)
    {
        await _e.CotizarAsync();
        var anterior = _e.Guardadas.Vigente!;
        _e.Dobles.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.SoloCheck(check, estado));

        (await _e.CotizarAsync(anterior.Id)).Error.Should().Be(esperado);

        _e.Guardadas.Todas.Should().ContainSingle().Which.IsCurrent.Should().BeTrue();
        _e.Dobles.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo());
        (await _e.CotizarAsync(anterior.Id)).Error.Should().BeNull("el cupo del intento fallido se liberó");
    }

    [Fact]
    public async Task HU15304_AC1_SoloEscribeEnLasCotizaciones()
    {
        await _e.CotizarAsync();

        _e.Tramites.ReceivedCalls().Select(c => c.GetMethodInfo().Name).Distinct()
            .Should().Equal(nameof(IProcedureInstanceRepository.GetByIdWithWizardGraphAsync));
    }

    // ── #15305 ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HU15305_AC1_Recotizar_ReconsultaTodo_YDejaUnaVigente()
    {
        var primera = (await _e.CotizarAsync()).Cotizacion!;
        _e.Tramite!.Commercial!.ValorVenta = 70_000_000m;
        _e.Guardadas.Releido = EscenarioCotizacion.Traspaso();
        _e.Guardadas.Releido.Commercial!.ValorVenta = 70_000_000m;

        var segunda = (await _e.CotizarAsync(primera.Id)).Cotizacion!;

        segunda.Id.Should().NotBe(primera.Id);
        segunda.ProcedureInstanceId.Should().Be(primera.ProcedureInstanceId);
        segunda.SaleCop.Should().Be(70_000_000);
        segunda.Lines.Single(l => l.Concept == "retention").AmountCop.Should().Be(700_000);
        _e.Dobles.Vehiculos.Should().HaveCount(2);
        _e.Dobles.Avaluos.Should().HaveCount(2);
        _e.Guardadas.Todas.Select(c => c.IsCurrent).Should().Equal(false, true);
    }

    [Theory]
    [InlineData("2027-01-01T04:30:00Z", 2026)]
    [InlineData("2027-01-01T05:30:00Z", 2027)]
    public async Task HU15305_AC1_ElAnioEsElDeBogotaEnEsaFecha(string instante, int anio)
    {
        _e.Reloj.Ahora = DateTimeOffset.Parse(instante, System.Globalization.CultureInfo.InvariantCulture);

        (await _e.CotizarAsync()).Cotizacion!.TariffYear.Should().Be(anio);

        _e.Dobles.Tarifas.Should().ContainSingle().Which.Anio.Should().Be(anio);
    }

    [Theory]
    [InlineData("preparado")]
    [InlineData("preasignacion")]
    [InlineData("asignado")]
    [InlineData("entregado")]
    [InlineData("aprobado")]
    [InlineData("rechazado")]
    [InlineData("anulado")]
    [InlineData("revocado")]
    public async Task HU15305_AC2_FueraDeBorrador_NoCotizaNiConsulta(string estado)
    {
        _e.Tramite!.Status = estado;

        (await _e.CotizarAsync()).Error.Should().Be("cotizacion_solo_borrador");

        SinConsultas();
        _e.Guardadas.Todas.Should().BeEmpty();
    }

    [Fact]
    public async Task HU15305_VigenteDistintaDeLaQueVeElUsuario_ConflictoSinConsultar()
    {
        (await _e.CotizarAsync(Guid.NewGuid())).Error.Should().Be("conflicto_concurrencia", "dice ver una y no hay");
        SinConsultas();

        await _e.CotizarAsync();
        var consultas = _e.Dobles.Vehiculos.Count;
        (await _e.CotizarAsync()).Error.Should().Be("conflicto_concurrencia", "dice no ver ninguna y hay una");
        (await _e.CotizarAsync(Guid.NewGuid())).Error.Should().Be("conflicto_concurrencia");

        _e.Dobles.Vehiculos.Should().HaveCount(consultas);
    }

    [Fact]
    public async Task CG1_ApagadaPorOmision_NoConsulta_YTrasComprobarElAcceso()
    {
        new CotizacionOpciones().Habilitada.Should().BeFalse();
        new CotizacionOpciones().SimuladorHabilitado.Should().BeFalse();
        _e.Dobles.Opciones.Habilitada = false;

        (await _e.CotizarAsync()).Error.Should().Be("cotizacion_no_habilitada");
        SinConsultas();
        _e.Tramite = null;
        (await _e.CotizarAsync()).Error.Should().Be("tramite_no_encontrado");
    }

    [Fact]
    public async Task SF14_LoQueNoSePuedeCotizar_NoGastaCupo()
    {
        _e.Limitador = Substitute.For<ICotizacionLimitador>();

        _e.Tramite!.FieldValues.Clear();
        (await _e.CotizarAsync()).Error.Should().Be("vehiculo_no_consultable");
        _e.Tramite = EscenarioCotizacion.Traspaso();
        _e.Tramite.Commercial!.ValorVenta = 1_000_000_000_000m;
        (await _e.CotizarAsync()).Error.Should().Be("total_fuera_de_rango");
        _e.Tramite = EscenarioCotizacion.Traspaso();
        _e.Tramite.TenantId = CotizacionInsumosResolver.EmpresaPersonaNatural;
        (await _e.CotizarAsync()).Error.Should().Be("cotizacion_no_aplica");

        _e.Limitador.DidNotReceiveWithAnyArgs().Tomar(default!);
        SinConsultas();
    }

    [Fact]
    public async Task SF14_DosALaVez_LaSegundaSeRechaza_YSoloSePagaUnaConsulta()
    {
        var runt = new TaskCompletionSource<ConsultationResult>();
        _e.Dobles.AlConsultarVehiculo = _ => runt.Task;

        var primera = _e.CotizarAsync();
        var segunda = await _e.CotizarAsync();
        runt.SetResult(CotizacionDobles.Vehiculo());

        segunda.Error.Should().Be("cotizacion_en_curso");
        (await primera).Error.Should().BeNull();
        _e.Dobles.Vehiculos.Should().ContainSingle();
    }

    [Fact]
    public async Task SF14_LaOnceDeLaHora_SeRechazaConLaEspera_YSinConsultar()
    {
        Guid? vigente = null;
        for (var i = 0; i < 10; i++)
        {
            vigente = (await _e.CotizarAsync(vigente)).Cotizacion!.Id;
            _e.Reloj.Ahora += TimeSpan.FromMinutes(1);
        }

        var once = await _e.CotizarAsync(vigente);

        once.Error.Should().Be("limite_cotizaciones");
        once.ReintentarEnSegundos.Should().Be(3000);
        _e.Dobles.Vehiculos.Should().HaveCount(10);
    }

    [Fact]
    public async Task SF14_ElCupoLlevaLaEmpresaDelTramite()
    {
        _e.Limitador = Substitute.For<ICotizacionLimitador>();
        _e.Limitador.Tomar(Arg.Any<CotizacionPedidoCupo>()).Returns(CotizacionCupo.EnCurso());

        (await _e.CotizarAsync()).Error.Should().Be("cotizacion_en_curso");

        var clave = $"tramite:{CotizacionDobles.Tramite}";
        _e.Limitador.Received(1).Tomar(new CotizacionPedidoCupo(clave, clave, 10, EscenarioCotizacion.Usuario, CotizacionDobles.Empresa));
        SinConsultas();
    }

    [Fact]
    public async Task CF7_SiElClienteCorta_NoGuarda_YLiberaElCupo()
    {
        using var corte = new CancellationTokenSource();
        _e.Dobles.AlConsultarVehiculo = _ =>
        {
            corte.Cancel();
            return Task.FromResult(CotizacionDobles.Vehiculo());
        };

        await ((Func<Task>)(() => _e.CotizarAsync(ct: corte.Token))).Should().ThrowAsync<OperationCanceledException>();

        _e.Guardadas.Todas.Should().BeEmpty();
        _e.Dobles.Log.Texto.Should().Contain("no se guardó, cancelada:OperationCanceledException").And.Contain($"por {EscenarioCotizacion.Usuario}");
        _e.Dobles.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo());
        (await _e.CotizarAsync()).Error.Should().BeNull();
    }

    [Fact]
    public async Task SF12_SiFallaAlGuardar_QuedaRegistradoQuienYQue_SinElMensaje()
    {
        _e.Guardadas.AlGuardar = new InvalidOperationException("ABC123 CENTINELANOMBRE");

        await ((Func<Task>)(() => _e.CotizarAsync())).Should().ThrowAsync<InvalidOperationException>();

        _e.Dobles.Log.Texto.Should().Contain("no se guardó, error_inesperado:InvalidOperationException")
            .And.Contain($"por {EscenarioCotizacion.Usuario}").And.NotContain("ABC123").And.NotContain("CENTINELANOMBRE");
        _e.Guardadas.AlGuardar = null;
        (await _e.CotizarAsync()).Error.Should().BeNull("el cupo se liberó");
    }

    [Theory]
    [InlineData(CotizacionGuardado.TramiteNoEncontrado, "tramite_no_encontrado")]
    [InlineData(CotizacionGuardado.FueraDeBorrador, "cotizacion_solo_borrador")]
    [InlineData(CotizacionGuardado.Conflicto, "conflicto_concurrencia")]
    public async Task HU15305_LoQueCambioDuranteLasConsultas_SeInforma(CotizacionGuardado guardado, string esperado)
    {
        _e.Guardadas.Respuesta = guardado;

        var resultado = await _e.CotizarAsync();

        resultado.Error.Should().Be(esperado);
        resultado.Cotizacion.Should().BeNull();
    }

    public static TheoryData<string, Action<ProcedureInstance>> Cambios => new()
    {
        { "venta", t => t.Commercial!.ValorVenta = 40_000_001m },
        { "sin datos comerciales", t => t.Commercial = null },
        { "placa", t => t.FieldValues.Single(f => f.FieldKey == "plate").ValueText = "XYZ987" },
        { "VIN", t => t.FieldValues.Single(f => f.FieldKey == "vin").ValueText = "OTRO" },
        { "propietario", t => t.FieldValues.Single(f => f.FieldKey == "owner_document_number").ValueText = "999" },
        { "organismo", t => t.TransitOfficeId = Guid.NewGuid() },
        { "tipo de trámite", t => t.ProcedureTypeId = Guid.NewGuid() },
        { "número del segundo vendedor", t => t.Actors.Single(a => a.Ordinal == 2).DocumentNumber = "102" },
        { "tipo de documento del comprador", t => t.Actors.Single(a => a.ActorType == "comprador").DocumentType = "NIT" },
        { "un comprador más", t => t.Actors.Add(new ProcedureInstanceActor { ActorType = "comprador", DocumentType = "CC", DocumentNumber = "201", Ordinal = 2 }) },
        { "sin vendedores", t => t.Actors = [.. t.Actors.Where(a => a.ActorType != "vendedor")] },
    };

    [Theory]
    [MemberData(nameof(Cambios), DisableDiscoveryEnumeration = true)]
    public async Task CF2_SiCambianLosDatosMientrasConsulta_NoGuardaUnaCotizacionVieja(string que, Action<ProcedureInstance> cambiar)
    {
        _e.Guardadas.Releido = EscenarioCotizacion.Traspaso();
        cambiar(_e.Guardadas.Releido);

        (await _e.CotizarAsync()).Error.Should().Be("conflicto_concurrencia", que);

        _e.Guardadas.Todas.Should().BeEmpty();
    }

    [Fact]
    public async Task CF2_UnCambioQueNoSeCotiza_NoEstorba()
    {
        _e.Guardadas.Releido = EscenarioCotizacion.Traspaso();
        _e.Guardadas.Releido.Commercial!.Causal = "DONACION";
        foreach (var actor in _e.Guardadas.Releido.Actors)
            actor.FullName = "Otro nombre";

        (await _e.CotizarAsync()).Error.Should().BeNull();
    }

    [Fact]
    public async Task SF12_ElRegistro_LlevaEstadosYMotivos_SinDatosPersonales()
    {
        _e.Dobles.AlConsultarMultas = (proveedor, _, _) => Task.FromResult(CotizacionDobles.ConMultas(proveedor, ("CENTINELANUMERO", 10_000m)));
        await _e.CotizarAsync();
        _e.Dobles.AlConsultarVehiculo = _ => throw new InvalidOperationException("ABC123 CENTINELANOMBRE");
        await _e.CotizarAsync(_e.Guardadas.Vigente!.Id);

        var log = _e.Dobles.Log.Texto;
        log.Should().Contain(CotizacionDobles.Tramite.ToString()).And.Contain("runt_no_disponible").And.Contain("organism=calculated");
        log.Split('\n').Where(l => l.Contains("guardada en", StringComparison.Ordinal) || l.Contains("no se guardó", StringComparison.Ordinal))
            .Should().HaveCount(2).And.OnlyContain(l => l.Contains($"por {EscenarioCotizacion.Usuario}", StringComparison.Ordinal));
        foreach (var centinela in new[] { "ABC123", "VINGUARDADO0000001", "VINDELRUNT00000001", "CENTINELANOMBRE", "CENTINELANUMERO", "CENTINELA-MENSAJE" })
            log.Should().NotContain(centinela);
    }
}

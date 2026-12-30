using System.Text.Json;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;
using static Flit.Tramites.Application.Tests.UseCases.Cotizacion.CotizacionDobles;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15301 — insumos de la cotización: RUNT, organismo, avalúo, venta y tiempos (contrato F4a §3.2 y §3.5).
/// Uso de ejemplo: <c>resolver.ResolverAsync(solicitud, quotedAt, ct)</c>.
/// </summary>
public sealed class CotizacionInsumosResolverTests
{
    private readonly CotizacionDobles _d = new();

    private static CotizacionSolicitud Matricula() => Traspaso() with
    {
        Familia = ProcedureFamily.Matriculas,
        Placa = null,
        Vin = "VINGUARDADO0000001",
        DocumentoPropietario = null,
        CriterioOrganismo = new CotizacionCriterioOrganismo(LoEligeElGestor: true, Envigado),
        Vendedores = [],
    };

    private async Task DebeRechazar(CotizacionSolicitud solicitud, string error)
    {
        var resultado = await _d.ResolverAsync(solicitud);

        resultado.Error.Should().Be(error);
        resultado.Insumos.Should().BeNull();
        _d.Multas.Should().BeEmpty("sin vehículo no se paga nada más");
        _d.Avaluos.Should().BeEmpty();
    }

    [Fact]
    public async Task AC1_Traspaso_UsaLoQueDevuelveElRuntEnEsaConsulta()
    {
        var insumos = await _d.InsumosAsync(Traspaso());

        var (kind, contexto) = _d.Vehiculos.Should().ContainSingle().Subject;
        kind.Should().Be(ConsultationKind.VehiclePlate);
        contexto.TenantId.Should().Be(Empresa);
        contexto.InstanceId.Should().Be(Tramite);
        contexto.FieldValues.Should().Equal(new Dictionary<string, string?>
        {
            ["plate"] = "ABC123",
            ["owner_document_type"] = "CC",
            ["owner_document_number"] = "100",
        });
        _d.Tarifas.Should().Equal(new Domain.Integration.CotizacionTarifasConsulta(Empresa, Tipo, 2026, Sabaneta, "AUTOMOVIL", 1600));
        insumos.QuotedAt.Should().Be(Ahora);
        insumos.AnioTarifas.Should().Be(2026);
        insumos.ClaseRunt.Should().Be("AUTOMOVIL");
        insumos.ClaseCanonicaId.Should().Be(Clase);
        insumos.Organismo.Id.Should().Be(Sabaneta, "en traspaso manda el del vehículo");
        insumos.Soat.Should().BeEquivalentTo(new { EstadoCheck = "fail", TieneRegistro = true, EstadoTarifa = CotizacionSoatTarifaEstado.Disponible });
        insumos.ValorVenta.Should().Be(40_000_000m);
        insumos.VendedorNatural.Should().BeTrue();
        CotizadorCompaniaCalculator.Calcular(insumos).TotalCop.Should().Be(350_000 + 500_000 + 80_000 + 300_000);
    }

    [Fact]
    public async Task AC1_MatriculaSinPlaca_ConsultaPorVin_ConElOrganismoDelGestor()
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(Vehiculo(("plate", null)));

        var insumos = await _d.InsumosAsync(Matricula());

        var (kind, contexto) = _d.Vehiculos.Should().ContainSingle().Subject;
        kind.Should().Be(ConsultationKind.VehicleVin);
        contexto.FieldValues.Should().Equal(new Dictionary<string, string?> { ["vin"] = "VINGUARDADO0000001" });
        insumos.Organismo.Id.Should().Be(Envigado, "lo eligió el gestor aunque el RUNT traiga otro");
        insumos.Comparendos.TienePlaca.Should().BeFalse();
        insumos.VendedorNatural.Should().BeNull();
        _d.Multas.Should().ContainSingle("sin placa se consulta al comprador (DH-5)")
            .Which.Contexto.FieldValues.Should().ContainKey("owner_document_number").WhoseValue.Should().Be("200");
    }

    [Theory]
    [InlineData(ProcedureFamily.Matriculas, "ABC123", "VIN1", ConsultationKind.VehicleVin, "vin")]
    [InlineData(ProcedureFamily.Matriculas, "ABC123", " ", ConsultationKind.VehiclePlate, "plate")]
    [InlineData(ProcedureFamily.Otros, "ABC123", "VIN1", ConsultationKind.VehiclePlate, "plate")]
    [InlineData(ProcedureFamily.Traspaso, null, "VIN1", ConsultationKind.VehicleVin, "vin")]
    public async Task Vehiculo_NuncaEnviaPlacaYVinJuntos(ProcedureFamily familia, string? placa, string vin, ConsultationKind kind, string clave)
    {
        await _d.InsumosAsync(Traspaso() with { Familia = familia, Placa = placa, Vin = vin });

        var consulta = _d.Vehiculos.Should().ContainSingle().Subject;
        consulta.Kind.Should().Be(kind);
        consulta.Contexto.FieldValues.Keys.Where(k => k is "plate" or "vin").Should().Equal(clave);
    }

    [Theory]
    [InlineData(null, false, "envigado")]
    [InlineData("ORGANISMO NO HABILITADO", false, null)]
    [InlineData("SABANETA", true, "envigado")]
    public async Task Organismo_SegunQuienLoElige(string? delRunt, bool loEligeElGestor, string? esperado)
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(Vehiculo(("transit_office_name", delRunt)));

        var insumos = await _d.InsumosAsync(Traspaso() with
        {
            CriterioOrganismo = new CotizacionCriterioOrganismo(loEligeElGestor, Envigado),
        });

        insumos.Organismo.Id.Should().Be(esperado is null ? null : Envigado);
        _d.Politicas.Should().Equal(esperado is null ? [] : [Envigado]);
    }

    [Fact]
    public async Task Enmienda12_SinOrganismo_NoSeAplicaLaRestriccionDeOtro_YSeConsultanLosComparendos()
    {
        _d.MultasInhabilitadas = true;
        _d.AlConsultarVehiculo = _ => Task.FromResult(Vehiculo(("transit_office_name", "ORGANISMO NO HABILITADO")));

        var insumos = await _d.InsumosAsync(Traspaso());

        insumos.Comparendos.Inhabilitados.Should().BeFalse();
        _d.Multas.Should().NotBeEmpty();
        _d.Politicas.Should().BeEmpty();
    }

    [Fact]
    public async Task HU15310_EnUnTramite_OrganismoDelCatalogoSinHabilitar_SigueSinIdentificar()
    {
        _d.EnCatalogoSinHabilitar.Add("ITAGUI");
        _d.AlConsultarVehiculo = _ => Task.FromResult(Vehiculo(("transit_office_name", "ITAGUI")));

        var insumos = await _d.InsumosAsync(Traspaso());

        insumos.EsSimulacion.Should().BeFalse();
        insumos.Organismo.Id.Should().BeNull();
        insumos.Organismo.NoHabilitado.Should().BeFalse("solo se distingue al simular");
        CotizadorCompaniaCalculator.Calcular(insumos).Rubros[0].Motivo.Should().Be("organismo_no_identificado");
    }

    [Fact]
    public async Task Organismo_ElegidoPeroNoHabilitado_QuedaSinIdentificar()
    {
        var insumos = await _d.InsumosAsync(Matricula() with { CriterioOrganismo = new(true, Guid.NewGuid()) });

        insumos.Organismo.Id.Should().BeNull();
    }

    [Fact]
    public async Task AC1_Avaluo_EsElDeFasecolda_ConsultadoConDatosDelRunt()
    {
        var insumos = await _d.InsumosAsync(Traspaso());

        _d.Avaluos.Should().ContainSingle().Which.Should().Equal(new Dictionary<string, string?>
        {
            ["vin"] = "VINDELRUNT00000001",
            ["plate"] = "ABC123",
            ["vehicle_year"] = "2020",
            ["vehicle_engine_displacement"] = "1600",
            ["vehicle_fuel"] = "GASOLINA",
            ["vehicle_passengers"] = "5",
        });
        CotizadorCompaniaCalculator.Calcular(insumos).AvaluoCop.Should().Be(50_000_000, "no el sugerido, que es de Mercado Libre");
    }

    [Theory]
    [InlineData(ProcedureFamily.Traspaso, "CC", null, true)]
    [InlineData(ProcedureFamily.Traspaso, "NIT", null, false)]
    [InlineData(ProcedureFamily.Traspaso, "NIT", 1, true)]
    [InlineData(ProcedureFamily.Otros, "CC", null, false)]
    [InlineData(ProcedureFamily.Otros, "CC", 0, false)]
    [InlineData(ProcedureFamily.Otros, "CC", 1, true)]
    public async Task Avaluo_SoloSeConsultaSiHayRetencionOVentaQueComparar(ProcedureFamily familia, string documento, int? venta, bool consulta)
    {
        await _d.InsumosAsync(Traspaso() with
        {
            Familia = familia,
            VentaCop = venta,
            Vendedores = [new CotizacionDocumento(documento, "100")],
        });

        _d.Avaluos.Should().HaveCount(consulta ? 1 : 0);
    }

    [Theory]
    [InlineData("ok", null, null, "ok", false, "soat_vigente")]
    [InlineData("fail", "vencido", "2025-01-01", "fail", true, null)]
    [InlineData("fail", "unknown", "2025-01-01", null, true, "soat_sin_vigencia")]
    [InlineData("fail", null, "2025-01-01", null, true, "soat_sin_vigencia")]
    [InlineData("fail", null, null, null, false, "soat_sin_vigencia")]
    public async Task Soat_SoloSeCobraSiElRuntDiceVencido(
        string check, string? estado, string? vencimiento, string? esperado, bool registro, string? motivo)
    {
        // Un proveedor responde «fail» también cuando no hay ningún SOAT o no conoce su estado (enmienda 12).
        _d.AlConsultarVehiculo = _ => Task.FromResult(Vehiculo(("soat_estado", estado), ("soat_vencimiento", vencimiento)) with
        {
            Checks = [new ConsultationCheck("soat", "SOAT", check, "intempo", null)],
        });

        var insumos = await _d.InsumosAsync(Traspaso());

        insumos.Soat.EstadoCheck.Should().Be(esperado);
        insumos.Soat.TieneRegistro.Should().Be(registro);
        CotizadorCompaniaCalculator.Calcular(insumos).Rubros.Single(r => r.Concepto == "soat").Motivo.Should().Be(motivo);
    }

    [Fact]
    public async Task DatosQueElRuntNoTrajo_QuedanAusentes_YNoSeTomanDelTramite()
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(new ConsultationResult("intempo", "yellow", [], []));

        var insumos = await _d.InsumosAsync(Traspaso());

        insumos.ClaseRunt.Should().BeNull();
        insumos.ClaseCanonicaId.Should().BeNull();
        insumos.Soat.EstadoCheck.Should().BeNull();
        _d.Tarifas[0].CilindrajeCc.Should().BeNull();
        insumos.Comparendos.TienePlaca.Should().BeTrue("la placa sí puede salir del trámite");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(" ", "")]
    public async Task AC2_SinPlacaNiVin_NoSeConsultaNada(string? placa, string? vin)
    {
        await DebeRechazar(Traspaso() with { Placa = placa, Vin = vin }, "vehiculo_no_consultable");
        _d.Vehiculos.Should().BeEmpty();
    }

    [Fact]
    public async Task AC2_ElProveedorPideUnDatoQueFalta_VehiculoNoConsultable()
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(SoloCheck("input", "unknown"));

        await DebeRechazar(Traspaso() with { DocumentoPropietario = null }, "vehiculo_no_consultable");
        _d.Vehiculos.Should().ContainSingle("no se rechaza antes de preguntar: Intempo no pide el documento (EF-5)")
            .Which.Contexto.FieldValues.Should().Equal(new Dictionary<string, string?> { ["plate"] = "ABC123" });
    }

    [Fact]
    public async Task AC2_MatriculaCuyoVinNoAparece_VehiculoNoEncontrado()
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(SoloCheck("vehiculo", "fail"));

        await DebeRechazar(Matricula(), "vehiculo_no_encontrado");
    }

    [Fact]
    public async Task AC2_PersonaNatural_NoAplicaNiConsulta()
    {
        await DebeRechazar(Traspaso() with { TenantId = CotizacionInsumosResolver.EmpresaPersonaNatural }, "cotizacion_no_aplica");
        _d.Vehiculos.Should().BeEmpty();
    }

    public static TheoryData<string> FallosDelRunt => ["error", "excepcion", "cancelada", "tarda"];

    private static Task<T> Fallar<T>(string caso, T conError, CancellationToken ct) => caso switch
    {
        "error" => Task.FromResult(conError),
        "excepcion" => Task.FromException<T>(new InvalidOperationException("CENTINELA-EXCEPCION")),
        "cancelada" => Task.FromException<T>(new OperationCanceledException("CENTINELA-EXCEPCION")),
        _ => TardarAsync<T>(ct),
    };

    private static async Task<T> TardarAsync<T>(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(5), ct);
        throw new InvalidOperationException("debía cortarse antes");
    }

    [Theory]
    [MemberData(nameof(FallosDelRunt))]
    public async Task RuntCaidoOTardio_NoDisponible(string caso)
    {
        _d.Opciones.Tiempos.Runt = TimeSpan.FromMilliseconds(100);
        _d.AlConsultarVehiculo = ct => Fallar(caso, SoloCheck("provider", "error"), ct);

        await DebeRechazar(Traspaso(), "runt_no_disponible");
        _d.Log.Texto.Should().NotContain("CENTINELA");
    }

    [Fact]
    public async Task RuntSimulado_SoloSirveConPermiso()
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(Vehiculo() with { Simulado = true });
        await DebeRechazar(Traspaso(), "runt_no_disponible");

        _d.Opciones.PermitirSimulado = true;
        var insumos = await _d.InsumosAsync(Traspaso());
        insumos.VehiculoSimulado.Should().BeTrue();
        insumos.PermitirSimulado.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(FallosDelRunt))]
    public async Task AvaluoCaidoOTardio_SoloDejaSinRetencion(string caso)
    {
        _d.Opciones.Tiempos.Avaluo = TimeSpan.FromMilliseconds(100);
        _d.AlConsultarAvaluo = ct => Fallar(caso, new SuggestedCommercialValue(null, null, []), ct);

        var resultado = CotizadorCompaniaCalculator.Calcular(await _d.InsumosAsync(Traspaso()));

        resultado.Rubros.Single(r => r.Concepto == "retention").Motivo.Should().Be("avaluo_no_disponible");
        resultado.Rubros.Single(r => r.Concepto == "organism").Estado.Should().Be("calculated");
        _d.Log.Texto.Should().NotContain("CENTINELA");
    }

    [Fact]
    public async Task TopeTotal_CortaAunqueCadaConsultaTengaMasTiempo()
    {
        _d.Opciones.Tiempos.Total = TimeSpan.FromMilliseconds(100);
        _d.AlConsultarVehiculo = TardarAsync<ConsultationResult>;

        await DebeRechazar(Traspaso(), "runt_no_disponible");
    }

    [Fact]
    public async Task TopeTotal_AgotadoTrasElRunt_DejaSinAvaluoNiComparendos_PeroCotiza()
    {
        _d.Opciones.Tiempos.Total = TimeSpan.FromMilliseconds(200);
        _d.AlConsultarAvaluo = TardarAsync<SuggestedCommercialValue>;
        _d.AlConsultarMultas = (_, _, ct) => TardarAsync<ConsultationResult>(ct);

        var rubros = CotizadorCompaniaCalculator.Calcular(await _d.InsumosAsync(Traspaso())).Rubros;

        rubros.Single(r => r.Concepto == "retention").Motivo.Should().Be("avaluo_no_disponible");
        rubros.Single(r => r.Concepto == "fines").Motivo.Should().Be("comparendos_consulta_fallida");
        rubros.Single(r => r.Concepto == "organism").Estado.Should().Be("calculated");
    }

    [Theory]
    [InlineData("provider", "error", "runt_no_disponible")]
    [InlineData("vehiculo", "fail", "vehiculo_no_encontrado")]
    [InlineData("input", "unknown", "vehiculo_no_consultable")]
    [InlineData("soat", "ok", "ok")]
    public async Task ElRegistro_DiceQueRespondioElRunt(string check, string estado, string esperado)
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(SoloCheck(check, estado));

        await _d.ResolverAsync(Traspaso());

        _d.Log.Texto.Should().Contain($"consulta vehiculo respondió {esperado} en").And.NotContain("CENTINELA");
    }

    public static TheoryData<AvaluoResult?, string> RespuestasDelAvaluo => new()
    {
        { AvaluoResult.Ok("fasecolda", 1), "ok" },
        { AvaluoResult.Error("fasecolda", "CENTINELA"), "error" },
        { AvaluoResult.NoData("fasecolda", "CENTINELA"), "no_data" },
        { AvaluoResult.Ok("mercado_libre", 1), "sin_datos" },
        { null, "sin_datos" },
    };

    [Theory]
    [MemberData(nameof(RespuestasDelAvaluo), DisableDiscoveryEnumeration = true)]
    public async Task ElRegistro_DiceQueRespondioFasecolda(AvaluoResult? fuente, string esperado)
    {
        _d.AlConsultarAvaluo = _ => Task.FromResult(new SuggestedCommercialValue(null, null, fuente is null ? [] : [fuente]));

        await _d.InsumosAsync(Traspaso());

        _d.Log.Texto.Should().Contain($"consulta avaluo respondió {esperado} en").And.NotContain("CENTINELA");
    }

    [Theory]
    [InlineData("runt")]
    [InlineData("avaluo")]
    [InlineData("multas")]
    public async Task SiElClienteCorta_SePropagaYNoHayResultado(string donde)
    {
        using var cliente = new CancellationTokenSource();
        Task<T> Cortar<T>(CancellationToken ct)
        {
            cliente.Cancel();
            return Task.FromException<T>(new InvalidOperationException("RpcException(Cancelled)"));
        }

        if (donde == "runt")
            _d.AlConsultarVehiculo = Cortar<ConsultationResult>;
        else if (donde == "avaluo")
            _d.AlConsultarAvaluo = Cortar<SuggestedCommercialValue>;
        else
            _d.AlConsultarMultas = (_, _, ct) => Cortar<ConsultationResult>(ct);

        var resolver = () => _d.ResolverAsync(Traspaso(), cliente.Token);

        await resolver.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task AvaluoYComparendos_VanEnParalelo()
    {
        var avaluoEmpezo = new TaskCompletionSource();
        var lecturasAlConsultar = new System.Collections.Concurrent.ConcurrentQueue<(int Tarifas, int Politicas)>();
        _d.AlConsultarMultas = async (proveedor, _, ct) =>
        {
            lecturasAlConsultar.Enqueue((_d.Tarifas.Count, _d.Politicas.Count));
            await avaluoEmpezo.Task.WaitAsync(ct);
            return SinMultas(proveedor);
        };
        var multasEmpezaron = () => !_d.Multas.IsEmpty;
        _d.AlConsultarAvaluo = async ct =>
        {
            lecturasAlConsultar.Enqueue((_d.Tarifas.Count, _d.Politicas.Count));
            while (!multasEmpezaron())
                await Task.Delay(5, ct);
            avaluoEmpezo.SetResult();
            return new SuggestedCommercialValue(null, null, [AvaluoResult.Ok("fasecolda", 50_000_000)]);
        };

        var resultado = CotizadorCompaniaCalculator.Calcular(await _d.InsumosAsync(Traspaso()));

        resultado.AvaluoCop.Should().Be(50_000_000);
        resultado.Rubros.Single(r => r.Concepto == "fines").Motivo.Should().Be("sin_comparendos");
        lecturasAlConsultar.Should().HaveCountGreaterThan(1).And.OnlyContain(l => l.Tarifas == 1 && l.Politicas == 1, "la base ya no se usa");
    }

    [Fact]
    public async Task VentaFueraDeRango_FallaAntesDeConsultar()
    {
        var resolver = () => _d.ResolverAsync(Traspaso() with { VentaCop = 1_000_000_000_000m });

        await resolver.Should().ThrowAsync<CotizacionFueraDeRangoException>();
        _d.Vehiculos.Should().BeEmpty();
    }

    [Theory]
    [InlineData("2026-12-31T23:30:00-05:00", 2026)]
    [InlineData("2027-01-01T00:30:00-05:00", 2027)]
    public async Task Anio_SaleDelMismoInstanteDeLaCotizacion(string instante, int anio)
    {
        var quotedAt = DateTimeOffset.Parse(instante, System.Globalization.CultureInfo.InvariantCulture);

        var insumos = (await _d.Resolver().ResolverAsync(Traspaso(), quotedAt, TestContext.Current.CancellationToken)).Insumos!;

        insumos.QuotedAt.Should().Be(quotedAt);
        insumos.AnioTarifas.Should().Be(anio);
        _d.Tarifas.Should().ContainSingle().Which.Anio.Should().Be(anio);
    }

    [Fact]
    public async Task VendedorNaturalDeclarado_ValeSinDocumento_YNoAplicaASusComparendos()
    {
        var insumos = await _d.InsumosAsync(Traspaso() with { TramiteId = null, Vendedores = [], VendedorNatural = true });

        insumos.VendedorNatural.Should().BeTrue();
        insumos.Comparendos.Vendedores.Should().Be(0);
        _d.Vehiculos.Should().ContainSingle().Which.Contexto.InstanceId.Should().Be(Guid.Empty);
    }

    [Fact]
    public async Task SG3_NadaPersonalEnTextosLogsNiInsumos()
    {
        var persona = new CotizacionDocumento("CC", "CENTINELA-DOC");
        var solicitud = Traspaso() with
        {
            Placa = "CENTINELA-PLACA",
            Vin = "CENTINELA-VIN",
            DocumentoPropietario = persona,
            Compradores = [persona],
            Vendedores = [persona],
        };
        _d.AlConsultarVehiculo = _ => Task.FromResult(Vehiculo(("plate", "CENTINELA-PLACA"), ("vin", "CENTINELA-VIN")));
        _d.AlConsultarMultas = (p, c, _) => c.FieldValues.ContainsKey("plate")
            ? Task.FromException<ConsultationResult>(new InvalidOperationException("CENTINELA-EXCEPCION"))
            : Task.FromResult(ConMultas(p, ("CENTINELA-NUMERO", 1m)));

        var insumos = await _d.InsumosAsync(solicitud);

        $"{solicitud} {persona} {solicitud.CriterioOrganismo} {_d.Tarifas[0]} {insumos} {insumos.Comparendos} {insumos.Comparendos.Consultas[1]}"
            .Should().NotContain("CENTINELA");
        _d.Log.Texto.Should().Contain(Tramite.ToString()).And.NotContain("CENTINELA");
        var sinMultas = insumos with { Comparendos = insumos.Comparendos with { Consultas = [] } };
        JsonSerializer.Serialize(sinMultas).Should().NotContain("CENTINELA");
    }
}

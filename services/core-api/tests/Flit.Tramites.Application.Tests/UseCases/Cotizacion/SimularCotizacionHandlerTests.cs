using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15310 — simular una cotización sin trámite. Uso de ejemplo:
/// <c>await handler.HandleAsync(new SimularCotizacionRequest { Plate = "ABC123", … }, actorId, ct)</c>.
/// </summary>
public sealed class SimularCotizacionHandlerTests : ISimulacionCotizacionCatalogo, ISimulacionCotizacionRastro
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Guid Usuario = EscenarioCotizacion.Usuario;
    private static readonly string[] NoSonDeLaSimulacion = ["id", "procedureInstanceId", "quotedAt", "frozenAt", "canRequote", "reconciliation", "fines"];

    private readonly CotizacionDobles _d = new();
    private readonly RelojDeCotizacion _reloj = new(CotizacionDobles.Ahora);
    private readonly List<SimulacionCotizacionRegistro> _rastro = [];
    private readonly LimitadorObservado _limitador;
    private ProcedureFamily _familia = ProcedureFamily.Traspaso;
    private SimulacionTipoTramite? _tipo;
    private SimulacionCompania? _compania = new(CotizacionDobles.Empresa, "Gestora Uno", Gestiona: true);
    private int _consultasAlRegistrar = -1;
    private int _lecturasDeCatalogo;

    public SimularCotizacionHandlerTests()
    {
        _d.Opciones.SimuladorHabilitado = true;
        _limitador = new LimitadorObservado(new CotizacionLimitador(_d.Opciones.Limites, _reloj));
        _tipo = new(CotizacionDobles.Tipo, "Traspaso", _familia, Activo: true);
    }

    Task<SimulacionTipoTramite?> ISimulacionCotizacionCatalogo.BuscarTipoAsync(Guid id, CancellationToken ct)
    {
        _lecturasDeCatalogo++;
        return Task.FromResult(id == CotizacionDobles.Tipo && _tipo is not null ? _tipo with { Familia = _familia } : null);
    }

    Task<SimulacionCompania?> ISimulacionCotizacionCatalogo.BuscarCompaniaAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(id == CotizacionDobles.Empresa ? _compania : null);

    Task<(string? Organismo, CotizacionMatrizClase? Clase)> ISimulacionCotizacionCatalogo.LeerNombresAsync(Guid? organismoId, Guid? claseId, CancellationToken ct) =>
        Task.FromResult<(string?, CotizacionMatrizClase?)>(
            (organismoId is null ? null : "Sabaneta", claseId is { } c ? new CotizacionMatrizClase(c, "CARRO", "Carro") : null));

    Task ISimulacionCotizacionRastro.RegistrarAsync(SimulacionCotizacionRegistro registro)
    {
        _consultasAlRegistrar = _d.Vehiculos.Count;
        _rastro.Add(registro);
        return Task.CompletedTask;
    }

    private static SimulacionDocumentoRequest Doc(string numero, string tipo = "CC") => new() { Type = tipo, Number = numero };

    private static SimularCotizacionRequest Pedido(
        string? placa = "ABC123", decimal? venta = 40_000_000m, bool? natural = null, SimulacionDocumentoRequest? comprador = null,
        SimulacionDocumentoRequest? vendedor = null, Guid? tipo = null, Guid? compania = null, JsonElement? vin = null) => new()
        {
            Plate = placa,
            Vin = vin,
            ProcedureTypeId = tipo ?? CotizacionDobles.Tipo,
            CompanyTenantId = compania ?? CotizacionDobles.Empresa,
            SaleCop = venta,
            SellerIsNaturalPerson = natural,
            BuyerDocument = comprador,
            SellerDocument = vendedor,
        };

    private static SimularCotizacionRequest Completo() => Pedido(natural: true, comprador: Doc("20000"), vendedor: Doc("10000"));

    private Task<SimularCotizacionResultado> SimularAsync(SimularCotizacionRequest? pedido, Guid? actor = null, CancellationToken? ct = null) =>
        new SimularCotizacionHandler(this, this, _d.Resolver(), _limitador, _d.Opciones, _reloj, _d.Log.Para<SimularCotizacionHandler>())
            .HandleAsync(pedido, actor ?? Usuario, ct ?? TestContext.Current.CancellationToken);

    private async Task<QuoteSimulationDto> SimuladaAsync(SimularCotizacionRequest pedido)
    {
        var resultado = await SimularAsync(pedido);
        resultado.Error.Should().BeNull();
        return resultado.Simulacion!;
    }

    private async Task DebeRechazarSinConsultarAsync(SimularCotizacionRequest? pedido, string error, string? campo = null)
    {
        var resultado = await SimularAsync(pedido);

        resultado.Simulacion.Should().BeNull();
        resultado.Error.Should().Be(error);
        resultado.Campo.Should().Be(campo);
        SinConsultas();
        _rastro.Should().BeEmpty();
        _limitador.Pedidos.Should().BeEmpty("lo inválido no gasta cupo");
    }

    private void SinConsultas()
    {
        _d.Vehiculos.Should().BeEmpty();
        _d.Multas.Should().BeEmpty();
        _d.Avaluos.Should().BeEmpty();
    }

    private static QuoteLineDto Rubro(QuoteSimulationDto simulada, string concepto) => simulada.Lines.Single(l => l.Concept == concepto);

    // ── AC1: mismas reglas del motor ────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_Completo_DevuelveRubrosTotalYNombres()
    {
        var simulada = await SimuladaAsync(Completo());

        simulada.TotalCop.Should().Be(350_000 + 500_000 + 80_000 + 300_000);
        simulada.SimulatedAt.Should().Be(CotizacionDobles.Ahora);
        simulada.TariffYear.Should().Be(2026);
        simulada.ProcedureType.Should().Be(new QuoteSimulationRefDto(CotizacionDobles.Tipo, "Traspaso"));
        simulada.Company.Should().Be(new QuoteSimulationRefDto(CotizacionDobles.Empresa, "Gestora Uno"));
        simulada.TransitOffice.Should().Be(new QuoteTransitOfficeDto(CotizacionDobles.Sabaneta, "Sabaneta"));
        simulada.CanonicalClass!.Code.Should().Be("CARRO");
        simulada.Lines.Select(l => l.Concept).Should().Equal("organism", "retention", "flit_service", "soat", "fines");
    }

    public static TheoryData<string> Escenarios() =>
        ["base", "multas", "multa repetida sin número", "vendedor jurídico", "sin avalúo", "sin venta", "SOAT vigente", "sin clase", "comparendos caídos", "comparendos inhabilitados", "de prueba", "vendedor declarado", "otros"];

    [Theory]
    [MemberData(nameof(Escenarios))]
    public async Task AC1_Paridad_LosMismosInsumosDanLoMismoQueUnTramite(string escenario)
    {
        var tramite = new EscenarioCotizacion();
        var (tipoVendedor, venta) = (escenario == "vendedor jurídico" ? "NIT" : "CC", escenario == "sin venta" ? (decimal?)null : 40_000_000m);
        tramite.Tramite = EscenarioCotizacion.Traspaso();
        tramite.Tramite.Actors = [Actor("comprador", "CC", "20000"), Actor("vendedor", tipoVendedor, "10000")];
        tramite.Tramite.FieldValues = [EscenarioCotizacion.Campo("plate", "ABC123")];
        tramite.Tramite.Commercial = new ProcedureInstanceCommercial { ValorVenta = venta };
        if (escenario == "otros")
        {
            _familia = ProcedureFamily.Otros;
            tramite.Tramite.ProcedureType = ProcedureTypeFixture.Blindaje;
            tramite.Tramite.Actors = [Actor("comprador", "CC", "20000")];
        }

        tramite.Guardadas.Releido = tramite.Tramite;
        _tipo = new(CotizacionDobles.Tipo, "Traspaso", ProcedureFamily.Traspaso, Activo: true);
        foreach (var dobles in new[] { tramite.Dobles, _d })
            Preparar(dobles, escenario);

        var (cotizada, error, _) = await tramite.CotizarAsync();
        error.Should().BeNull();
        var simulada = await SimuladaAsync(Pedido(
            venta: venta, natural: escenario == "vendedor declarado" ? true : null, comprador: Doc("20000"),
            vendedor: escenario == "otros" ? null : Doc("10000", tipoVendedor)));

        var esperado = JsonSerializer.SerializeToNode(cotizada, Web)!.AsObject();
        foreach (var campo in NoSonDeLaSimulacion)
            esperado.Remove(campo).Should().BeTrue();
        var obtenido = JsonSerializer.SerializeToNode(simulada, Web)!.AsObject();
        foreach (var propio in new[] { "simulatedAt", "procedureType", "company" })
            obtenido.Remove(propio).Should().BeTrue();
        JsonNode.DeepEquals(obtenido, esperado).Should().BeTrue("{0} debe ser igual a {1}", obtenido, esperado);
        _d.Tarifas.Single().Should().Be(tramite.Dobles.Tarifas.Single() with { TipoTramiteId = CotizacionDobles.Tipo });

        static ProcedureInstanceActor Actor(string rol, string tipo, string numero) =>
            new() { ActorType = rol, DocumentType = tipo, DocumentNumber = numero, FullName = "x", Ordinal = 1 };

        static void Preparar(CotizacionDobles dobles, string escenario)
        {
            switch (escenario)
            {
                case "multas":
                    dobles.AlConsultarMultas = (p, _, _) => Task.FromResult(CotizacionDobles.ConMultas(p, ("A1", 10_000m), ("B2", 5_000m)));
                    break;
                case "multa repetida sin número":
                    dobles.AlConsultarMultas = (p, _, _) => Task.FromResult(CotizacionDobles.ConMultas(p, (null, 10_000m), ("A1", 7_000m)));
                    break;
                case "sin avalúo":
                    dobles.AlConsultarAvaluo = _ => throw new InvalidOperationException("sin servicio");
                    break;
                case "SOAT vigente":
                    dobles.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo() with
                    { Checks = [new ConsultationCheck("soat", "SOAT", "ok", "prueba", null)] });
                    break;
                case "sin clase":
                    dobles.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo(("vehicle_class", null)));
                    break;
                case "comparendos caídos":
                    dobles.AlConsultarMultas = (_, _, _) => throw new InvalidOperationException("sin servicio");
                    break;
                case "comparendos inhabilitados":
                    dobles.MultasInhabilitadas = true;
                    break;
                case "de prueba":
                    dobles.Opciones.PermitirSimulado = true;
                    dobles.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo() with { Simulado = true });
                    break;
            }
        }
    }

    [Fact]
    public async Task AC1_SG7_ConsultaPorPlaca_YCadaProveedorRecibeSoloLoSuyo()
    {
        await SimuladaAsync(Completo());

        var (kind, contexto) = _d.Vehiculos.Should().ContainSingle().Subject;
        kind.Should().Be(ConsultationKind.VehiclePlate);
        contexto.InstanceId.Should().Be(Guid.Empty);
        contexto.TenantId.Should().Be(CotizacionDobles.Empresa);
        contexto.FieldValues.Should().BeEquivalentTo(new Dictionary<string, string?>
        {
            ["plate"] = "ABC123",
            ["owner_document_type"] = "CC",
            ["owner_document_number"] = "10000",
        });
        _d.Multas.Should().HaveCount(3);
        _d.Multas.Should().OnlyContain(m => m.Contexto.FieldValues.ContainsKey("plate") != m.Contexto.FieldValues.ContainsKey("owner_document_number"));
        _d.Avaluos.Should().ContainSingle().Which["vin"].Should().Be("VINDELRUNT00000001", "el VIN lo da el RUNT");
    }

    [Fact]
    public async Task AC1_SG7_LaMismaPersonaEnLosDosRoles_SeConsultaUnaVezYSusComparendosSumanUnaVez()
    {
        _d.AlConsultarMultas = (p, c, _) => Task.FromResult(
            c.FieldValues.ContainsKey("plate") ? CotizacionDobles.SinMultas(p) : CotizacionDobles.ConMultas(p, (null, 9_000m)));

        var simulada = await SimuladaAsync(Pedido(comprador: Doc("10000"), vendedor: Doc("10000")));

        _d.Multas.Should().HaveCount(2);
        Rubro(simulada, "fines").AmountCop.Should().Be(9_000);
    }

    [Theory]
    [InlineData(ProcedureFamily.Otros)]
    [InlineData(ProcedureFamily.Matriculas)]
    public async Task AC1_FueraDeTraspaso_ElPropietarioEsElComprador_YElOrganismoSaleDelRunt(ProcedureFamily familia)
    {
        _familia = familia;
        _d.AlConsultarMultas = (p, _, _) => Task.FromResult(CotizacionDobles.ConMultas(p, ("A1", 10_000m)));

        var simulada = await SimuladaAsync(Pedido(venta: null, comprador: Doc("20000")));

        _d.Vehiculos.Single().Contexto.FieldValues["owner_document_number"].Should().Be("20000");
        _d.Vehiculos.Single().Kind.Should().Be(ConsultationKind.VehiclePlate);
        _d.Tarifas.Single().OrganismoId.Should().Be(CotizacionDobles.Sabaneta);
        Rubro(simulada, "retention").ReasonCode.Should().Be("no_es_traspaso");

        var sinDocumento = await SimuladaAsync(Pedido(venta: null));
        Rubro(sinDocumento, "fines").Warning.Should().Be("No incluye los comparendos del propietario: no se indicó su documento.");
    }

    [Fact]
    public async Task AC1_ElVendedorPedidoDecideLaRetencion_SinSuDocumento()
    {
        Rubro(await SimuladaAsync(Pedido(natural: true)), "retention").AmountCop.Should().Be(500_000);
        Rubro(await SimuladaAsync(Pedido(natural: false)), "retention").ReasonCode.Should().Be("vendedor_juridico");
        Rubro(await SimuladaAsync(Pedido()), "retention").Should().Match<QuoteLineDto>(l => l.Status == "unavailable" && l.ReasonCode == "vendedor_no_informado");
    }

    // ── AC2 ─────────────────────────────────────────────────────────────────────────────────────

    public static TheoryData<string?, string> PlacasRechazadas() => new()
    {
        { null, "simulacion_requiere_placa" },
        { "", "simulacion_requiere_placa" },
        { " - ", "simulacion_requiere_placa" },
        { "1HGCM82633A004352", "simulacion_requiere_placa" },
        { "ABC1", "placa_invalida" },
        { "ABC12345", "placa_invalida" },
        { "ABC123\n", "placa_invalida" },
        { "ABC\u0000123", "placa_invalida" },
        { "ABC\u0661\u0662\u0663", "placa_invalida" },
        { "ABC12$", "placa_invalida" },
    };

    [Theory]
    [MemberData(nameof(PlacasRechazadas))]
    public async Task AC2_SG8_SinPlacaUtil_NoConsulta(string? placa, string error)
    {
        await DebeRechazarSinConsultarAsync(Pedido(placa), error);
        _lecturasDeCatalogo.Should().Be(0);
    }

    [Theory]
    [InlineData("\"VINCENTINELA00001\"")]
    [InlineData("\"\"")]
    [InlineData("123")]
    public async Task AC2_SG8_ConVin_SeRechazaSinRegistrarlo(string vin)
    {
        await DebeRechazarSinConsultarAsync(Pedido(vin: JsonSerializer.Deserialize<JsonElement>(vin)), "simulacion_requiere_placa");
        _d.Log.Texto.Should().NotContain("VINCENTINELA");
    }

    [Fact]
    public async Task AC2_VinNulo_NoCuentaComoVin()
    {
        (await SimularAsync(Pedido(comprador: Doc("20000"), vendedor: Doc("10000"), vin: JsonSerializer.Deserialize<JsonElement>("null")))).Error.Should().BeNull();
        await SimuladaAsync(Pedido("abc-1 23"));
        _d.Vehiculos.Last().Contexto.FieldValues["plate"].Should().Be("ABC123", "se quitan espacios y guiones y se pasa a mayúsculas");
    }

    [Fact]
    public async Task SinCuerpo_PideLaPlaca() => await DebeRechazarSinConsultarAsync(null, "simulacion_requiere_placa");

    [Fact]
    public async Task AC2_OrganismoDelRunt_AusenteDesconocidoONoHabilitado()
    {
        foreach (var (nombre, motivo) in new[] { ((string?)null, "organismo_no_identificado"), ("NO EXISTE", "organismo_no_identificado"), ("ITAGUI", "organismo_no_habilitado") })
        {
            _d.EnCatalogoSinHabilitar.Add("ITAGUI");
            _d.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo(("transit_office_name", nombre)));

            var simulada = await SimuladaAsync(Completo());

            Rubro(simulada, "organism").Should().Match<QuoteLineDto>(l => l.Status == "unavailable" && l.ReasonCode == motivo);
            simulada.TransitOffice.Should().BeNull();
        }
    }

    [Fact]
    public async Task AC2_SinAvaluo_LaRetencionNoEstaDisponible()
    {
        _d.AlConsultarAvaluo = _ => Task.FromResult(new SuggestedCommercialValue(null, null, []));

        Rubro(await SimuladaAsync(Completo()), "retention").ReasonCode.Should().Be("avaluo_no_disponible");
    }

    [Fact]
    public async Task AC2_CG4_SinDocumentos_SumaLoDelVehiculoYDiceQueFalta_SinNumeros()
    {
        _d.AlConsultarMultas = (p, _, _) => Task.FromResult(CotizacionDobles.ConMultas(p, ("CENTINELAMULTA", 10_000m)));

        var simulada = await SimuladaAsync(Pedido());

        var rubro = Rubro(simulada, "fines");
        rubro.AmountCop.Should().Be(10_000);
        rubro.Warning.Should().Be("No incluye los comparendos del comprador ni del vendedor: no se indicaron sus documentos.");
        simulada.HasFines.Should().BeTrue();
        simulada.FinesSources.Should().Equal(
            new QuoteFinesSourceDto("vehicle", "answered", null, 1, 10_000),
            new QuoteFinesSourceDto("buyer", "not_requested", "documento_no_informado", null, null),
            new QuoteFinesSourceDto("seller", "not_requested", "documento_no_informado", null, null));
        JsonSerializer.Serialize(simulada, Web).Should().NotContain("CENTINELAMULTA");
    }

    // ── Validación, en el orden del contrato ────────────────────────────────────────────────────

    [Fact]
    public async Task VariosErroresALaVez_SeInformaElPrimeroDelContrato()
    {
        _familia = ProcedureFamily.Otros;
        _tipo = _tipo! with { Activo = false };
        _compania = _compania! with { Gestiona = false };
        var (malo, nit, bueno) = (Doc("x"), Doc("900123456", "NIT"), Doc("20000"));
        var vin = JsonSerializer.SerializeToElement("1HGCM82633A004352");
        var (otroTipo, otraCompania) = (Guid.NewGuid(), Guid.NewGuid());

        // Cada paso corrige solo el error que se acaba de informar.
        await DebeRechazarSinConsultarAsync(Pedido("A", -1, true, malo, malo, otroTipo, otraCompania, vin), "simulacion_requiere_placa");
        await DebeRechazarSinConsultarAsync(Pedido("A", -1, true, malo, malo, otroTipo, otraCompania), "placa_invalida");
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, malo, malo, otroTipo, otraCompania), "tipo_no_encontrado");
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, malo, malo, null, otraCompania), "tipo_inactivo");
        _tipo = _tipo with { Activo = true };
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, malo, malo, null, otraCompania), "compania_no_encontrada");
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, malo, malo), "compania_no_aplica");
        _compania = _compania with { Gestiona = true };
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, malo, malo), "documento_invalido", "buyerDocument");
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, bueno, malo), "documento_invalido", "sellerDocument");
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, bueno, nit), "vendedor_no_aplica");
        _familia = ProcedureFamily.Traspaso;
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, true, bueno, nit), "vendedor_inconsistente");
        await DebeRechazarSinConsultarAsync(Pedido("ABC123", -1, false, bueno, nit), "monto_invalido");
        await SimuladaAsync(Pedido("ABC123", 0, false, bueno, nit));
    }

    [Fact]
    public async Task Catalogos_TipoYCompania()
    {
        await DebeRechazarSinConsultarAsync(Pedido(tipo: Guid.NewGuid(), compania: Guid.NewGuid()), "tipo_no_encontrado");
        await DebeRechazarSinConsultarAsync(Pedido(compania: Guid.NewGuid()), "compania_no_encontrada");
        await DebeRechazarSinConsultarAsync(new SimularCotizacionRequest { Plate = "ABC123" }, "tipo_no_encontrado");
        await DebeRechazarSinConsultarAsync(new SimularCotizacionRequest { Plate = "ABC123", ProcedureTypeId = CotizacionDobles.Tipo }, "compania_no_encontrada");
        _compania = _compania! with { Gestiona = false };
        await DebeRechazarSinConsultarAsync(Completo(), "compania_no_aplica");
        _tipo = _tipo! with { Activo = false };
        await DebeRechazarSinConsultarAsync(Completo(), "tipo_inactivo");
    }

    [Theory]
    [InlineData("XX", "10000")]
    [InlineData("cc", "10000")]
    [InlineData(null, "10000")]
    [InlineData("CC", null)]
    [InlineData("CC", "12")]
    [InlineData("CC", "10.000")]
    [InlineData("CC", "10000\n")]
    [InlineData("CC", "123456789012345678901")]
    [InlineData("NIT", "8001234567")]
    [InlineData("NIT", "9001234567")]
    public async Task DocumentoInvalido_DiceDeQuien(string? tipo, string? numero)
    {
        var malo = new SimulacionDocumentoRequest { Type = tipo, Number = numero };

        await DebeRechazarSinConsultarAsync(Pedido(comprador: malo, vendedor: Doc("10000")), "documento_invalido", "buyerDocument");
        await DebeRechazarSinConsultarAsync(Pedido(comprador: Doc("20000"), vendedor: malo), "documento_invalido", "sellerDocument");
    }

    [Theory]
    [InlineData("NIT", "900123456")]
    [InlineData("NIT", "1012345678")]
    [InlineData("CC", "8001234567")]
    [InlineData("PAS", "AB123")]
    [InlineData("PPT", "123456")]
    public async Task DocumentoValido_SeAcepta(string tipo, string numero) =>
        (await SimularAsync(Pedido(comprador: Doc(numero, tipo)))).Error.Should().BeNull();

    [Fact]
    public async Task Vendedor_NoAplicaOInconsistente()
    {
        await DebeRechazarSinConsultarAsync(Pedido(natural: true, vendedor: Doc("900123456", "NIT")), "vendedor_inconsistente");
        await DebeRechazarSinConsultarAsync(Pedido(natural: false, vendedor: Doc("10000")), "vendedor_inconsistente");
        _familia = ProcedureFamily.Otros;
        await DebeRechazarSinConsultarAsync(Pedido(natural: false), "vendedor_no_aplica");
        await DebeRechazarSinConsultarAsync(Pedido(vendedor: Doc("10000")), "vendedor_no_aplica");
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1000000000000")]
    [InlineData("9223372036854775807")]
    [InlineData("1.5")]
    public async Task MontoInvalido_NoConsulta(string venta) =>
        await DebeRechazarSinConsultarAsync(Pedido(venta: decimal.Parse(venta, System.Globalization.CultureInfo.InvariantCulture)), "monto_invalido");

    // ── Interruptor, proveedores, límites y rastro ──────────────────────────────────────────────

    [Fact]
    public async Task SG6_Apagado_NoConsultaNiValida()
    {
        _d.Opciones.SimuladorHabilitado = false;
        _d.Opciones.Habilitada = true;

        await DebeRechazarSinConsultarAsync(Completo(), "cotizacion_no_habilitada");
        await DebeRechazarSinConsultarAsync(Pedido(null), "cotizacion_no_habilitada");
        _lecturasDeCatalogo.Should().Be(0);
    }

    [Theory]
    [InlineData("warn", "input", "documento_propietario_requerido")]
    [InlineData("fail", "vehiculo", "vehiculo_no_encontrado")]
    [InlineData("error", "provider", "runt_no_disponible")]
    public async Task SinVehiculo_DiceElMotivo_DejaRastroYLiberaElCupo(string estado, string check, string error)
    {
        _d.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.SoloCheck(check, estado));

        (await SimularAsync(Completo())).Error.Should().Be(error);
        (await SimularAsync(Completo())).Error.Should().Be(error, "no queda en curso");

        _rastro.Should().HaveCount(2);
        _d.Multas.Should().BeEmpty();
    }

    [Fact]
    public async Task SG6_DatosDePrueba_NoSumanSiNoSePermiten()
    {
        _d.AlConsultarMultas = (p, _, _) => Task.FromResult(CotizacionDobles.ConMultas(p, ("A1", 10_000m)) with { Simulado = true });

        Rubro(await SimuladaAsync(Completo()), "fines").ReasonCode.Should().Be("consulta_simulada");
    }

    [Fact]
    public async Task CG2_SG4_ElRastroVaAntesDelPrimerProveedor_YSoloDiceSiHuboDocumentos()
    {
        await SimuladaAsync(Pedido(comprador: Doc("20000")));

        _rastro.Should().Equal(new SimulacionCotizacionRegistro(Usuario, CotizacionDobles.Empresa, CotizacionDobles.Tipo, true, false));
        _consultasAlRegistrar.Should().Be(0);
    }

    [Fact]
    public async Task SG4_SG5_CortarDuranteElRunt_ConservaElRastroYLiberaElCupo()
    {
        using var corte = new CancellationTokenSource();
        _d.AlConsultarVehiculo = async ct =>
        {
            await corte.CancelAsync();
            ct.ThrowIfCancellationRequested();
            return CotizacionDobles.Vehiculo();
        };

        await FluentActions.Awaiting(() => SimularAsync(Completo(), ct: corte.Token)).Should().ThrowAsync<OperationCanceledException>();

        _rastro.Should().ContainSingle();
        _limitador.Libres.Should().Be(1);
        _d.Log.Texto.Should().Contain("cancelada").And.Contain(Usuario.ToString());
        _d.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo());
        (await SimularAsync(Completo())).Error.Should().BeNull();
    }

    [Fact]
    public async Task CG3_SG5_TreintaPorHoraPorUsuario_AunqueCambieLaPlaca()
    {
        for (var i = 0; i < 30; i++)
        {
            (await SimularAsync(Pedido($"ABC{i:000}"))).Error.Should().BeNull();
            _reloj.Ahora += TimeSpan.FromSeconds(10);
        }

        var consultas = _d.Vehiculos.Count;
        var (_, error, _, espera) = await SimularAsync(Pedido("XYZ999"));

        error.Should().Be("limite_cotizaciones");
        espera.Should().Be(3600 - 300);
        _d.Vehiculos.Should().HaveCount(consultas);
        _rastro.Should().HaveCount(30, "lo rechazado no consultó a nadie");
        (await SimularAsync(Pedido("XYZ999"), actor: Guid.NewGuid())).Error.Should().BeNull("el tope es de cada usuario");
        _reloj.Ahora += TimeSpan.FromSeconds(espera!.Value);
        (await SimularAsync(Pedido("XYZ999"))).Error.Should().BeNull();
    }

    [Fact]
    public async Task SG5_LaPlacaSoloVaEnLaClaveEnCurso()
    {
        await SimuladaAsync(Completo());

        var pedido = _limitador.Pedidos.Should().ContainSingle().Subject;
        pedido.ClaveEnCurso.Should().Be($"sim:{Usuario}:ABC123");
        pedido.ClavePorHora.Should().Be($"sim:{Usuario}");
        pedido.TopePorHora.Should().Be(30);
        pedido.Usuario.Should().Be(Usuario);
        pedido.Empresa.Should().Be(CotizacionDobles.Empresa);
        _limitador.Libres.Should().Be(1);
    }

    [Fact]
    public async Task SG5_MismaPlacaALaVez_YDosEnCursoEntreSimularYCotizar()
    {
        var espera = new TaskCompletionSource<ConsultationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _d.AlConsultarVehiculo = _ => espera.Task;
        var primera = SimularAsync(Completo());

        (await SimularAsync(Pedido("abc 123"))).Error.Should().Be("cotizacion_en_curso");

        using var cotizando = _limitador.Tomar(new CotizacionPedidoCupo("tramite:1", "tramite:1", 10, Usuario, CotizacionDobles.Empresa));
        cotizando.Error.Should().BeNull();
        (await SimularAsync(Pedido("XYZ999"))).Error.Should().Be("limite_cotizaciones");
        _d.Vehiculos.Should().ContainSingle();

        espera.SetResult(CotizacionDobles.Vehiculo());
        (await primera).Error.Should().BeNull();
    }

    [Fact]
    public async Task TotalFueraDeRango_SeInforma()
    {
        _d.AlConsultarMultas = (p, _, _) => Task.FromResult(CotizacionDobles.ConMultas(p, ("A1", 999_999_999_999m)));

        (await SimularAsync(Completo())).Error.Should().Be("total_fuera_de_rango");
    }

    // ── SG-2, SG-3 y SG-7 ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void SG2_NoRecibeRepositorios_NiPorConstructor()
    {
        var recibidos = typeof(SimularCotizacionHandler).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();

        recibidos.Should().BeEquivalentTo(
        [
            typeof(ISimulacionCotizacionCatalogo), typeof(ISimulacionCotizacionRastro), typeof(CotizacionInsumosResolver), typeof(ICotizacionLimitador),
            typeof(CotizacionOpciones), typeof(TimeProvider), typeof(ILogger<SimularCotizacionHandler>),
        ]);
        recibidos.Should().NotContain(t => t.Namespace == typeof(IProcedureInstanceQuoteRepository).Namespace);
    }

    [Fact]
    public async Task SG3_Centinelas_FueraDeLogsTextosYRespuesta()
    {
        string[] centinelas = ["ZZC987", "CENTCOMPRADOR", "CENTVENDEDOR", "CENTINELAVIN", "CENTINELAMULTA", "CENTINELAERROR"];
        var pedido = Pedido("ZZC987", comprador: Doc("CENTCOMPRADOR"), vendedor: Doc("CENTVENDEDOR"));
        _d.AlConsultarMultas = (p, _, _) => Task.FromResult(CotizacionDobles.ConMultas(p, ("CENTINELAMULTA", 10_000m)));
        _d.AlConsultarVehiculo = _ => Task.FromResult(CotizacionDobles.Vehiculo(("plate", "ZZC987"), ("vin", "CENTINELAVIN")));
        var exito = await SimularAsync(pedido);
        _d.AlConsultarVehiculo = _ => throw new InvalidOperationException("CENTINELAERROR ZZC987");
        var fallo = await SimularAsync(pedido);
        fallo.Error.Should().Be("runt_no_disponible");
        exito.Error.Should().BeNull();

        var texto = string.Join('\n',
            _d.Log.Texto, JsonSerializer.Serialize(exito, Web), exito.ToString(), fallo.ToString(), pedido.ToString(), pedido.BuyerDocument!.ToString(),
            string.Join(' ', _rastro), string.Join(' ', _limitador.Pedidos));

        foreach (var centinela in centinelas)
            texto.Should().NotContain(centinela);
        _d.Log.Texto.Should().Contain(Usuario.ToString()).And.Contain("fines=calculated").And.Contain("runt_no_disponible");
    }

    [Fact]
    public async Task SG7_LaRespuesta_EsUnaListaCerrada()
    {
        var json = JsonSerializer.SerializeToNode(await SimuladaAsync(Completo()), Web)!.AsObject();

        json.Select(p => p.Key).Should().BeEquivalentTo(
            "simulatedAt", "procedureType", "company", "tariffYear", "totalCop", "transitOffice", "runtClass", "canonicalClass", "saleCop",
            "appraisalCop", "saleBelowAppraisal", "taxOrSemaforizacionNotice", "hasFines", "lines", "organismBreakdown", "matrix",
            "additionalCharges", "finesSources");
    }

    /// <summary>El limitador real, anotando lo que se le pide y lo que se libera.</summary>
    private sealed class LimitadorObservado(ICotizacionLimitador real) : ICotizacionLimitador
    {
        public List<CotizacionPedidoCupo> Pedidos { get; } = [];

        public int Libres { get; private set; }

        public CotizacionCupo Tomar(CotizacionPedidoCupo pedido)
        {
            Pedidos.Add(pedido);
            var cupo = real.Tomar(pedido);
            return cupo.Error is not null ? cupo : CotizacionCupo.Concedido(() =>
            {
                Libres++;
                cupo.Dispose();
            });
        }
    }
}

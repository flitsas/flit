using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15164 — consulta personalizada: filtros combinables, campos elegidos, paginación y alcance. Postgres real.</summary>
public sealed class ConsultaPersonalizadaTests : BaseConsulta
{
    private const string Otro = "IRUC-OTRO";
    private static readonly string[] Todos = [.. CamposConsulta.Todos];
    private static readonly string[] ClavesFechaYResultado = ["fecha", "id", "resultado"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ConsultaPersonalizadaHandler Handler(IrucDb db) => new(new ConsumosRepositorio(db), Reloj);

    private async Task<ResultadoOperacion<ResultadoConsultaPersonalizada>> BuscarAsync(
        Alcance quien, FiltrosConsulta? filtros = null, string[]? campos = null, int? pagina = null, int? tamano = null)
    {
        await using var db = NuevoContexto();
        return await Handler(db).EjecutarAsync(
            quien, new SolicitudConsultaPersonalizada { Filtros = filtros, Campos = campos ?? Todos, Pagina = pagina, Tamano = tamano }, Ct);
    }

    private async Task ConsultarServicioAsync(Guid tenant, string servicio, string dato)
    {
        await using var db = NuevoContexto();
        await Consulta(db).EjecutarAsync(Cliente(tenant), servicio, new ConsultarSolicitud { Dato = dato }, Ct);
        Reloj.Avanzar(TimeSpan.FromMinutes(1));
    }

    /// <summary>Dos servicios; el cliente A consulta AAA123 y AAA12A en ambos y BBB999 en uno; el cliente B, AAA123.</summary>
    private async Task SembrarAsync()
    {
        await SembrarServicioAsync();
        await using (var db = NuevoContexto())
            await Semilla.ServicioAsync(db, Otro);
        await HabilitarAsync(Semilla.ClienteA, cupo: 100, nombre: "Cliente Uno SAS");
        await HabilitarAsync(Semilla.ClienteB, cupo: 100, nombre: "Cliente Dos SAS");
        await using (var db = NuevoContexto())
        {
            await Habilitaciones(db).HabilitarAsync(new HabilitarSolicitud
            {
                TenantId = Semilla.ClienteA, NombreCliente = "Cliente Uno SAS", Servicio = Otro, Precio = 900m, Cupo = 100,
                Inicio = new DateOnly(2026, 12, 1), CorreoAvisos = "contacto@cliente.test",
            }, "admin-1", Ct);
        }

        await ConsultarServicioAsync(Semilla.ClienteA, Semilla.Servicio, "AAA123");
        await ConsultarServicioAsync(Semilla.ClienteA, Semilla.Servicio, "AAA12A");
        await ConsultarServicioAsync(Semilla.ClienteA, Semilla.Servicio, "BBB999");
        await ConsultarServicioAsync(Semilla.ClienteA, Otro, "AAA123");
        await ConsultarServicioAsync(Semilla.ClienteA, Otro, "CCC111");
        await ConsultarServicioAsync(Semilla.ClienteB, Semilla.Servicio, "AAA123");
    }

    private static List<string?> Columna(ResultadoConsultaPersonalizada r, string campo) => [.. r.Filas.Select(f => f[campo] as string)];

    [Fact]
    public async Task FiltrosCombinados_ServicioY_AlgunaDeLasPlacas()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var r = await BuscarAsync(Cliente(Semilla.ClienteA), new FiltrosConsulta { Servicios = [Semilla.Servicio], Placas = "AAA123,AAA12A" });

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Total.Should().Be(2);
        Columna(r.Valor, "placa").Should().BeEquivalentTo("AAA123", "AAA12A");
        Columna(r.Valor, "servicio").Should().OnlyContain(s => s == $"Consulta {Semilla.Servicio}");
    }

    [Fact]
    public async Task VariosServicios_TraenCualquieraDeLosDos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var r = await BuscarAsync(Cliente(Semilla.ClienteA), new FiltrosConsulta { Servicios = [Semilla.Servicio, Otro.ToLowerInvariant()] });

        r.Valor!.Total.Should().Be(5);
    }

    [Theory]
    [InlineData("AAA123 AAA12A")]
    [InlineData("aaa-123,\nAAA12A; aaa123")]
    public void ListaPegada_SeLeenLasPlacasSinEditar(string texto)
    {
        var (placas, error) = ReglasConsulta.Placas(texto);

        error.Should().BeNull();
        placas.Should().BeEquivalentTo("AAA123", "AAA12A");
    }

    [Fact]
    public void ListaDePlacas_MasDe500_OConAlgoQueNoEsPlaca_EsError()
    {
        var quinientasUna = string.Join(' ', Enumerable.Range(0, 501).Select(i => $"ABC{i:D3}"));

        ReglasConsulta.Placas(quinientasUna).Error.Should().Contain("500");
        ReglasConsulta.Placas("AAA123 hola").Error.Should().Contain("hola");
    }

    [Fact]
    public async Task Total_EsElDeTodasLasCoincidencias_NoElDeLaPagina()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 100);
        for (var i = 0; i < 14; i++)
        {
            await ConsultarAsync(Semilla.ClienteA, $"AAA{i:D3}");
            Reloj.Avanzar(TimeSpan.FromMinutes(1));
        }

        var primera = await BuscarAsync(Cliente(Semilla.ClienteA), tamano: 10);
        var segunda = await BuscarAsync(Cliente(Semilla.ClienteA), pagina: 2, tamano: 10);
        var fuera = await BuscarAsync(Cliente(Semilla.ClienteA), pagina: 3, tamano: 10);

        primera.Valor!.Total.Should().Be(14);
        primera.Valor.Filas.Should().HaveCount(10);
        primera.Valor.Filas[0]["placa"].Should().Be("AAA013");
        segunda.Valor!.Filas.Should().HaveCount(4);
        fuera.Valor!.Total.Should().Be(14);
        fuera.Valor.Filas.Should().BeEmpty();
    }

    [Fact]
    public async Task Cliente_QuePideOtraCompania_SoloVeLaSuya()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var r = await BuscarAsync(Cliente(Semilla.ClienteB), new FiltrosConsulta { TenantId = Semilla.ClienteA });

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Total.Should().Be(1);
        Columna(r.Valor, "placa").Should().Equal("AAA123");
        r.Valor.Filas[0].Should().NotContainKey("compania");
    }

    [Fact]
    public async Task Compania_SoloLaRecibeElSuperAdmin_YElClienteSoloConEseCampoVeLosDemas()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        string[] sinCompania = [.. Todos.Where(c => c is not ("compania" or "valorCobrado" or "ciclo" or "duracion" or "proveedor" or "costoProveedor" or "margen"))];

        var cliente = await BuscarAsync(Cliente(Semilla.ClienteB), campos: ["placa", "compania"]);
        var soloCompania = await BuscarAsync(Cliente(Semilla.ClienteB), campos: ["compania"]);
        var super = await BuscarAsync(SuperAdmin(), new FiltrosConsulta { TenantId = Semilla.ClienteB }, ["compania"]);

        cliente.Valor!.Campos.Should().Equal("placa");
        cliente.Valor.Filas[0].Should().NotContainKey("compania");
        soloCompania.Valor!.Campos.Should().Equal(sinCompania);
        soloCompania.Valor.Filas[0].Keys.Should().BeEquivalentTo(sinCompania.Append("id"));
        super.Valor!.Campos.Should().Equal("compania");
        Columna(super.Valor, "compania").Should().Equal("Cliente Dos SAS");
    }

    [Fact]
    public async Task SuperAdmin_EligeCompania_OVeTodas_YSinCompaniaNoHayAcceso()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var una = await BuscarAsync(SuperAdmin(), new FiltrosConsulta { TenantId = Semilla.ClienteB });
        var todas = await BuscarAsync(SuperAdmin());
        var sinCompania = await BuscarAsync(new Alcance(false, null, "usuario-x"));

        una.Valor!.Total.Should().Be(1);
        todas.Valor!.Total.Should().Be(6);
        sinCompania.Estado.Should().Be(EstadoOperacion.Prohibido);
        sinCompania.Valor.Should().BeNull();
    }

    [Fact]
    public async Task SinCoincidencias_ListaVaciaYTotalCero()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var r = await BuscarAsync(Cliente(Semilla.ClienteA), new FiltrosConsulta { Servicios = ["SIN-CONSULTAS"] });

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Total.Should().Be(0);
        r.Valor.Filas.Should().BeEmpty();
    }

    [Fact]
    public async Task SoloLlegan_LosCamposPedidos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var r = await BuscarAsync(Cliente(Semilla.ClienteA), campos: ["resultado", "fecha"]);

        r.Valor!.Campos.Should().Equal("fecha", "resultado");
        r.Valor.Filas.Should().OnlyContain(f => f.Keys.Order().SequenceEqual(ClavesFechaYResultado));
        System.Text.Json.JsonSerializer.Serialize(r.Valor).Should().NotContain("AAA123").And.NotContain("Cliente Uno");
    }

    [Theory]
    [InlineData("dato")]
    [InlineData("Fecha")]
    [InlineData("contenidoCifrado")]
    public async Task CampoFueraDeLaLista_EsInvalido(string campo)
    {
        var r = await new ConsultaPersonalizadaHandler(null!, Reloj).EjecutarAsync(
            Cliente(Semilla.ClienteA), new SolicitudConsultaPersonalizada { Campos = ["fecha", campo] }, Ct);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores.Should().ContainKey("campos");
    }

    [Fact]
    public async Task SinCampos_DejaAlMenosUnaColumna()
    {
        var r = await new ConsultaPersonalizadaHandler(null!, Reloj).EjecutarAsync(
            Cliente(Semilla.ClienteA), new SolicitudConsultaPersonalizada { Campos = [] }, Ct);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores["campos"].Should().Equal("Deja al menos una columna.");
    }

    [Theory]
    [InlineData("ayer", null, 20, "periodo")]
    [InlineData(null, "Pendiente", 20, "resultados")]
    [InlineData(null, "1", 20, "resultados")]
    [InlineData(null, null, 100, "tamano")]
    public async Task ValoresNoPermitidos_SonInvalidos(string? periodo, string? resultado, int tamano, string campo)
    {
        var filtros = new FiltrosConsulta { Periodo = periodo, Resultados = resultado is null ? null : [resultado] };

        var r = await new ConsultaPersonalizadaHandler(null!, Reloj).EjecutarAsync(
            Cliente(Semilla.ClienteA), new SolicitudConsultaPersonalizada { Filtros = filtros, Campos = ["fecha"], Tamano = tamano }, Ct);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores.Should().ContainKey(campo);
    }

    [Fact]
    public void RangoYPeriodo_SeCuentanEnDiasDeColombia()
    {
        // 03:00 UTC del día 10 todavía es el día 9 en Colombia.
        var ahora = new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero);

        var (hoy, desde, hasta, _, _) = ReglasConsulta.Criterio(new FiltrosConsulta { Periodo = "hoy", Desde = new DateOnly(2020, 1, 1) }, ahora);
        var (semana, _, _, _, _) = ReglasConsulta.Criterio(new FiltrosConsulta { Periodo = "7dias" }, ahora);
        var invertido = ReglasConsulta.Criterio(new FiltrosConsulta { Desde = new DateOnly(2026, 12, 10), Hasta = new DateOnly(2026, 12, 9) }, ahora);

        desde.Should().Be(new DateOnly(2026, 12, 9));
        hasta.Should().Be(new DateOnly(2026, 12, 9));
        hoy!.Desde.Should().Be(new DateTimeOffset(2026, 12, 9, 5, 0, 0, TimeSpan.Zero));
        hoy.HastaExclusivo.Should().Be(new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero));
        semana!.Desde.Should().Be(new DateTimeOffset(2026, 12, 3, 5, 0, 0, TimeSpan.Zero));
        invertido.Campo.Should().Be("desde");
    }

    [Fact]
    public async Task ResultadoYRango_AcotanLasFilas_YElOrdenPorServicioAgrupa()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        Reloj.Avanzar(TimeSpan.FromDays(2));
        Proveedor.Respuesta = new RespuestaProveedor(false, null, 500);
        await ConsultarServicioAsync(Semilla.ClienteA, Semilla.Servicio, "DDD222");

        var fallidas = await BuscarAsync(Cliente(Semilla.ClienteA), new FiltrosConsulta { Resultados = ["fallida"] });
        var primerDia = await BuscarAsync(Cliente(Semilla.ClienteA), new FiltrosConsulta { Desde = new DateOnly(2026, 12, 2), Hasta = new DateOnly(2026, 12, 2) });
        var porServicio = await BuscarAsync(Cliente(Semilla.ClienteA), new FiltrosConsulta { Orden = "servicio" });

        Columna(fallidas.Valor!, "placa").Should().Equal("DDD222");
        primerDia.Valor!.Total.Should().Be(5);
        Columna(porServicio.Valor!, "servicio").Should().BeInAscendingOrder(StringComparer.Ordinal);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Consultas.Grpc.V1;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Verificacion;

/// <summary>Verificación de SOAT y técnico-mecánica contra el RUNT (F5, ADR-0102): lectura de la respuesta tipada y endpoint de punta a punta.</summary>
public sealed class VerificacionRuntTests
{
    private const string Flota = Program.Prefijo + "/flota";
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar];
    private static readonly string[] CincoPlacas = ["abc-123", "DEF456", "GHI789", "JKL012", "ZZZ999"];
    private static readonly string[] Abc = ["ABC123"];
    private static readonly string[] Ninguna = [];
    private static readonly string[] Excede = [.. Enumerable.Range(0, 101).Select(i => $"AAA{i:000}")];

    private static async Task<JsonElement> Json(HttpResponseMessage r, CancellationToken ct) => await r.Content.ReadFromJsonAsync<JsonElement>(ct);

    private static async Task<ApiDePrueba> ApiAsync()
    {
        var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
        {
            var motivo = api.Omitir;
            await api.DisposeAsync();
            Assert.Skip(motivo);
        }

        return api;
    }

    [Theory]
    [InlineData("31/12/2026", "2026-12-31")]
    [InlineData("1/2/2027", "2027-02-01")]
    [InlineData("2027-03-15", "2027-03-15")]
    [InlineData("", null)]
    [InlineData("31/02/2026", null)]
    [InlineData("01/01/1999", null)]
    [InlineData("pendiente", null)]
    public void Lee_las_fechas_del_RUNT(string texto, string? esperado) =>
        FuenteRuntIntempo.FechaRunt(texto).Should().Be(esperado is null ? null : DateOnly.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Toma_el_SOAT_y_la_revision_mas_lejanos_y_descarta_el_resto_del_mensaje()
    {
        var respuesta = new ConsultarVehiculoIntempoResponse { Resultado = ResultadoRuntIntempo.Encontrado, Vehiculo = new VehiculoIntempo() };
        respuesta.Vehiculo.Soat.Add(new SoatIntempo { FechaVencimiento = "01/03/2025" });
        respuesta.Vehiculo.Soat.Add(new SoatIntempo { FechaVencimiento = "01/03/2026" });
        respuesta.Vehiculo.TecnoMecanica.Add(new TecnoMecanicaIntempo { FechaVigente = "15/06/2026" });
        respuesta.Vehiculo.Owner.Add(new PersonaIntempo());

        var r = FuenteRuntIntempo.Mapear(respuesta);

        r.Resultado.Should().Be("ok");
        r.SoatVence.Should().Be(new DateOnly(2026, 3, 1));
        r.RtmVence.Should().Be(new DateOnly(2026, 6, 15));
    }

    [Fact]
    public void Distingue_entre_no_encontrado_sin_fechas_y_error()
    {
        FuenteRuntIntempo.Mapear(new ConsultarVehiculoIntempoResponse { Resultado = ResultadoRuntIntempo.NoEncontrado }).Resultado.Should().Be("sin_datos");
        FuenteRuntIntempo.Mapear(new ConsultarVehiculoIntempoResponse { Resultado = ResultadoRuntIntempo.Encontrado, Vehiculo = new VehiculoIntempo() }).Resultado.Should().Be("sin_datos");
        FuenteRuntIntempo.Mapear(new ConsultarVehiculoIntempoResponse { Resultado = ResultadoRuntIntempo.Error }).Resultado.Should().Be("error", "un error nunca se lee como «no encontrado»");
    }

    [Fact]
    public async Task Verifica_las_placas_y_guarda_solo_las_fechas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123, DEF456, GHI789, JKL012" }, ct);
        await c.PutAsJsonAsync(Flota + "/vehiculos/" + await IdDe(c, "DEF456", ct) + "/vencimientos", new { soat = "2030-01-01", rtm = "2030-02-02" }, ct);
        api.Runt.Poner("ABC123", new DocumentosRunt("ok", new DateOnly(2027, 5, 1), new DateOnly(2027, 6, 1)));
        api.Runt.Poner("DEF456", new DocumentosRunt("ok", new DateOnly(2028, 1, 1), null));
        api.Runt.Poner("GHI789", new DocumentosRunt("sin_datos", null, null));

        var r = await Json(await c.PostAsJsonAsync(Flota + "/verificar", new { placas = CincoPlacas }, ct), ct);

        r.GetProperty("ok").GetInt32().Should().Be(2);
        r.GetProperty("sinDatos").GetInt32().Should().Be(1);
        r.GetProperty("errores").GetInt32().Should().Be(1, "JKL012 falló: queda como estaba y se puede reintentar");
        r.GetProperty("fueraDeFlota").GetInt32().Should().Be(1);
        var lista = await Json(await c.GetAsync(Flota + "/vehiculos", ct), ct);
        var porPlaca = lista.GetProperty("filas").EnumerateArray().ToDictionary(x => x.GetProperty("placa").GetString()!);
        porPlaca["ABC123"].GetProperty("soatVence").GetString().Should().Be("2027-05-01");
        porPlaca["ABC123"].GetProperty("documentosOrigen").GetString().Should().Be("plataforma");
        porPlaca["DEF456"].GetProperty("soatVence").GetString().Should().Be("2028-01-01");
        porPlaca["DEF456"].GetProperty("rtmVence").GetString().Should().Be("2030-02-02", "el RUNT no trajo la revisión: no se borra la que había");
        porPlaca["GHI789"].GetProperty("soatVence").ValueKind.Should().Be(JsonValueKind.Null);
        porPlaca["JKL012"].GetProperty("documentosAt").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static async Task<Guid> IdDe(HttpClient c, string placa, CancellationToken ct)
    {
        var lista = await Json(await c.GetAsync(Flota + "/vehiculos", ct), ct);
        return lista.GetProperty("filas").EnumerateArray().Single(x => x.GetProperty("placa").GetString() == placa).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Rechaza_pedidos_invalidos_y_responde_409_si_el_RUNT_no_esta_conectado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));

        (await c.PostAsJsonAsync(Flota + "/verificar", new { placas = Ninguna }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await c.PostAsJsonAsync(Flota + "/verificar", new { placas = Excede }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        api.Runt.Disponible = false;
        var sinRunt = await c.PostAsJsonAsync(Flota + "/verificar", new { placas = Abc }, ct);
        sinRunt.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(sinRunt, ct)).GetProperty("code").GetString().Should().Be("VERIFICACION_NO_DISPONIBLE");
        api.Runt.Consultas.Should().Be(0);
    }

    [Fact]
    public async Task Pide_el_permiso_de_gestion_y_no_toca_vehiculos_de_otra_empresa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var a = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var b = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var soloVer = api.Cliente(api.Token(Guid.NewGuid(), [Permisos.FlotaVer]));
        await a.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);
        api.Runt.Poner("ABC123", new DocumentosRunt("ok", new DateOnly(2027, 5, 1), null));

        (await soloVer.PostAsJsonAsync(Flota + "/verificar", new { placas = Abc }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var deB = await Json(await b.PostAsJsonAsync(Flota + "/verificar", new { placas = Abc }, ct), ct);

        deB.GetProperty("fueraDeFlota").GetInt32().Should().Be(1);
        deB.GetProperty("ok").GetInt32().Should().Be(0);
        api.Runt.Consultas.Should().Be(0, "la placa no es de la flota de B: ni se consulta");
    }
}

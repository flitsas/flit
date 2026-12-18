using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Alertas;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Flotas.Tests.Alertas;

/// <summary>Fase 4: la bandeja web guarda un aviso por frente y placa, sin repetirlo cada día, y cada empresa ve solo los suyos.</summary>
public sealed class AvisosFlotaTests
{
    private const string Ruta = Program.Prefijo + "/alertas";
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar];
    private static readonly string[] Correo = ["uno@empresa.test"];
    private static readonly string[] Cuatro = ["soat", "rtm", "comparendos", "impuesto"];
    private static readonly string[] Malo = ["gasolina"];
    private static readonly string[] SoloImpuesto = ["impuesto"];

    private sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = ahora;

        public override DateTimeOffset GetUtcNow() => Ahora;
    }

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

    [Fact]
    public async Task Los_avisos_llegan_a_la_bandeja_una_sola_vez_por_estado_y_se_marcan_como_leidos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas", "comparendos", "impuestos");
        api.Comparendos.AgregarPendiente("C1", "ABC123", new DateOnly(2026, 11, 1), 400_000m, "Cobro coactivo");
        api.Impuestos.Poner(new ImpuestoDePlaca("ABC123", "COACTIVO", true, 800_000m));
        using var c = api.Cliente(api.Token(empresa, Todo));
        using var otra = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Program.Prefijo + "/flota/vehiculos", new { placas = "ABC123 DEF456" }, ct);
        var lista = await c.GetFromJsonAsync<JsonElement>(Program.Prefijo + "/flota/vehiculos", ct);
        var ids = lista.GetProperty("filas").EnumerateArray().ToDictionary(x => x.GetProperty("placa").GetString()!, x => x.GetProperty("id").GetGuid());
        await c.PutAsJsonAsync($"{Program.Prefijo}/flota/vehiculos/{ids["ABC123"]}/vencimientos", new { soat = "2026-12-01", rtm = "2027-12-01" }, ct);
        await c.PutAsJsonAsync($"{Program.Prefijo}/flota/vehiculos/{ids["DEF456"]}/vencimientos", new { soat = "2026-12-30", rtm = "2027-12-01" }, ct);
        (await c.PutAsJsonAsync(Ruta, new { habilitada = true, correos = Correo, frentes = Cuatro }, ct)).EnsureSuccessStatusCode();
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 16, 13, 0, 0, TimeSpan.Zero));
        var trabajador = new TrabajadorAlertasVencimientos(api.App.Services, reloj, NullLogger<TrabajadorAlertasVencimientos>.Instance);

        await trabajador.EnviarPendientesAsync(ct);
        var bandeja = await c.GetFromJsonAsync<JsonElement>(Program.Prefijo + "/avisos", ct);
        var frentes = bandeja.GetProperty("filas").EnumerateArray().Select(f => f.GetProperty("frente").GetString() + ":" + f.GetProperty("placa").GetString()).ToList();
        frentes.Should().BeEquivalentTo("soat:ABC123", "soat:DEF456", "comparendos:ABC123", "impuesto:ABC123");
        bandeja.GetProperty("noLeidos").GetInt32().Should().Be(4);
        (await otra.GetFromJsonAsync<JsonElement>(Program.Prefijo + "/avisos", ct)).GetProperty("noLeidos").GetInt32().Should().Be(0);

        reloj.Ahora = reloj.Ahora.AddDays(1);
        await trabajador.EnviarPendientesAsync(ct);
        (await c.GetFromJsonAsync<JsonElement>(Program.Prefijo + "/avisos", ct)).GetProperty("filas").GetArrayLength().Should().Be(4, "el mismo estado no se repite");

        (await c.PostAsJsonAsync(Program.Prefijo + "/avisos/leer", new { }, ct)).EnsureSuccessStatusCode();
        (await c.GetFromJsonAsync<JsonElement>(Program.Prefijo + "/avisos?soloNoLeidos=true", ct)).GetProperty("filas").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Elige_frentes_validos_y_por_defecto_vigila_solo_los_documentos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        var inicial = await c.GetFromJsonAsync<JsonElement>(Ruta, ct);
        inicial.GetProperty("frentes").EnumerateArray().Select(x => x.GetString()).Should().Equal("soat", "rtm");
        (await c.PutAsJsonAsync(Ruta, new { habilitada = false, correos = Correo, frentes = Malo }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var ok = await c.PutAsJsonAsync(Ruta, new { habilitada = false, correos = Correo, frentes = SoloImpuesto }, ct);
        (await ok.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("frentes").EnumerateArray().Select(x => x.GetString()).Should().Equal("impuesto");
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Alertas;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Flotas.Tests.Alertas;

/// <summary>Alertas de vencimientos (F5): configuración de correos por empresa y resumen diario encolado hacia Notificaciones.</summary>
public sealed class AlertasVencimientosTests
{
    private const string Ruta = Program.Prefijo + "/alertas";
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar];
    private static readonly string[] SoloVer = [Permisos.FlotaVer];
    private static readonly string[] Ninguno = [];
    private static readonly string[] Malo = ["no-es-correo"];
    private static readonly string[] Repetidos = [" Flota@Empresa.test ", "flota@empresa.test", "otro@empresa.test"];
    private static readonly string[] Dos = ["uno@empresa.test", "dos@empresa.test"];
    private static readonly string[] Uno = ["uno@empresa.test"];
    private static readonly string[] Seis = [.. Enumerable.Range(0, 6).Select(i => $"a{i}@empresa.test")];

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

    private static TrabajadorAlertasVencimientos Trabajador(ApiDePrueba api, RelojFijo reloj) =>
        new(api.App.Services, reloj, NullLogger<TrabajadorAlertasVencimientos>.Instance);

    private static async Task<List<JsonElement>> Correos(ApiDePrueba api, CancellationToken ct)
    {
        await using var db = api.Contexto(null);
        var filas = await db.Set<OutboxMessage>().Where(m => m.RoutingKey == "notificaciones.email.send").Select(m => m.Payload).ToListAsync(ct);
        return [.. filas.Select(p => JsonDocument.Parse(p).RootElement.Clone())];
    }

    [Fact]
    public async Task Nace_apagada_valida_los_correos_y_pide_permiso_de_gestion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var admin = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var lector = api.Cliente(api.Token(Guid.NewGuid(), SoloVer));

        var inicial = await admin.GetFromJsonAsync<JsonElement>(Ruta, ct);
        var sinCorreos = await admin.PutAsJsonAsync(Ruta, new { habilitada = true, correos = Ninguno }, ct);
        var malo = await admin.PutAsJsonAsync(Ruta, new { habilitada = false, correos = Malo }, ct);
        var muchos = await admin.PutAsJsonAsync(Ruta, new { habilitada = false, correos = Seis }, ct);
        var prohibido = await lector.PutAsJsonAsync(Ruta, new { habilitada = false, correos = Ninguno }, ct);
        var bien = await admin.PutAsJsonAsync(Ruta, new { habilitada = true, correos = Repetidos }, ct);

        inicial.GetProperty("habilitada").GetBoolean().Should().BeFalse();
        sinCorreos.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        malo.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        muchos.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        prohibido.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var r = await bien.Content.ReadFromJsonAsync<JsonElement>(ct);
        r.GetProperty("correos").EnumerateArray().Select(x => x.GetString()).Should().Equal("flota@empresa.test", "otro@empresa.test");
        (await lector.GetFromJsonAsync<JsonElement>(Ruta, ct)).GetProperty("habilitada").GetBoolean().Should().BeFalse("cada empresa ve la suya");
    }

    [Fact]
    public async Task Encola_un_correo_por_destinatario_una_sola_vez_al_dia_y_solo_con_vencimientos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        using var c = api.Cliente(api.Token(empresa, Todo));
        using var otra = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Program.Prefijo + "/flota/vehiculos", new { placas = "ABC123, DEF456, GHI789" }, ct);
        var lista = await c.GetFromJsonAsync<JsonElement>(Program.Prefijo + "/flota/vehiculos", ct);
        var ids = lista.GetProperty("filas").EnumerateArray().ToDictionary(x => x.GetProperty("placa").GetString()!, x => x.GetProperty("id").GetGuid());
        await c.PutAsJsonAsync($"{Program.Prefijo}/flota/vehiculos/{ids["ABC123"]}/vencimientos", new { soat = "2026-12-01", rtm = "2027-12-01" }, ct);
        await c.PutAsJsonAsync($"{Program.Prefijo}/flota/vehiculos/{ids["DEF456"]}/vencimientos", new { soat = "2026-12-30", rtm = "2027-12-01" }, ct);
        await c.PutAsJsonAsync($"{Program.Prefijo}/flota/vehiculos/{ids["GHI789"]}/vencimientos", new { soat = "2028-01-01", rtm = "2028-01-01" }, ct);
        await c.PutAsJsonAsync(Ruta, new { habilitada = true, correos = Dos }, ct);
        await otra.PostAsJsonAsync(Program.Prefijo + "/flota/vehiculos", new { placas = "ZZZ999" }, ct);
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 16, 13, 0, 0, TimeSpan.Zero)); // 08:00 en Bogotá
        var trabajador = Trabajador(api, reloj);

        var primera = await trabajador.EnviarPendientesAsync(ct);
        var segunda = await trabajador.EnviarPendientesAsync(ct);

        primera.Should().Be(1);
        segunda.Should().Be(0, "hoy ya se envió");
        var correos = await Correos(api, ct);
        correos.Should().HaveCount(2);
        correos.Select(x => x.GetProperty("data").GetProperty("destinatario").GetProperty("email").GetString()).Should().BeEquivalentTo("uno@empresa.test", "dos@empresa.test");
        correos.Select(x => x.GetProperty("tenantId").GetGuid()).Should().OnlyContain(t => t == empresa);
        var data = correos[0].GetProperty("data");
        data.GetProperty("plantilla").GetString().Should().Be("flotas.vencimientos.resumen");
        data.GetProperty("canal").GetString().Should().Be("flit_smtp");
        var html = data.GetProperty("html").GetString()!;
        html.Should().Contain("ABC123").And.Contain("vencido hace 15 día(s)").And.Contain("DEF456").And.Contain("vence en 14 día(s)");
        html.Should().NotContain("GHI789", "vigente").And.NotContain("ZZZ999", "es de otra empresa");

        reloj.Ahora = reloj.Ahora.AddDays(1);
        (await trabajador.EnviarPendientesAsync(ct)).Should().Be(1, "al día siguiente vuelve a avisar");
    }

    [Fact]
    public async Task No_manda_antes_de_la_hora_ni_apagada_ni_si_no_hay_nada_que_avisar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await c.PostAsJsonAsync(Program.Prefijo + "/flota/vehiculos", new { placas = "ABC123" }, ct);
        var lista = await c.GetFromJsonAsync<JsonElement>(Program.Prefijo + "/flota/vehiculos", ct);
        var id = lista.GetProperty("filas")[0].GetProperty("id").GetGuid();
        await c.PutAsJsonAsync($"{Program.Prefijo}/flota/vehiculos/{id}/vencimientos", new { soat = "2030-01-01", rtm = "2030-01-01" }, ct);
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 16, 11, 0, 0, TimeSpan.Zero)); // 06:00: antes de las 7
        var trabajador = Trabajador(api, reloj);

        (await trabajador.EnviarPendientesAsync(ct)).Should().Be(0, "apagada");
        await c.PutAsJsonAsync(Ruta, new { habilitada = true, correos = Uno }, ct);
        (await trabajador.EnviarPendientesAsync(ct)).Should().Be(0, "todavía no es la hora");
        reloj.Ahora = reloj.Ahora.AddHours(2);
        (await trabajador.EnviarPendientesAsync(ct)).Should().Be(0, "todo vigente: no hay correo");

        (await Correos(api, ct)).Should().BeEmpty();
        (await c.GetFromJsonAsync<JsonElement>(Ruta, ct)).GetProperty("ultimoEnvio").GetString().Should().Be("2026-12-16", "el día se marca igual");
    }
}

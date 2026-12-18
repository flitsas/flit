using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.SoloFlotas;
using Flit.Flotas.Api.Modulos.Webhooks;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Flotas.Tests.SoloFlotas;

/// <summary>Fases 5 y 6: consulta externa con presupuesto y vigencia para quien no tiene Comparendos, y webhooks firmados con destinos seguros.</summary>
public sealed class SoloFlotasYWebhooksTests
{
    private const string Base = Program.Prefijo;
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar];
    private static readonly string[] Ver = [Permisos.FlotaVer];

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
    public async Task Sin_activar_Solo_Flotas_no_consulta_nada_y_activado_muestra_el_resultado_con_su_fecha()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas");
        api.Multas.Poner("AAA111", new MultasDePlaca(false, 2, 700_000m, 1));
        using var c = api.Cliente(api.Token(empresa, Todo));
        (await c.PostAsJsonAsync(Base + "/flota/vehiculos", new { placas = "AAA111 BBB222" }, ct)).EnsureSuccessStatusCode();

        (await c.PostAsync(Base + "/flota/consultar-externas", null, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        api.Multas.Llamadas.Should().Be(0);
        var antes = await c.GetFromJsonAsync<JsonElement>(Base + "/flota/vehiculos", ct);
        antes.GetProperty("filas")[0].GetProperty("comparendos").GetProperty("estado").GetString().Should().Be("sin_producto");

        (await c.PutAsJsonAsync(Base + "/solo-flotas", new { habilitada = true }, ct)).EnsureSuccessStatusCode();
        var r = await c.PostAsync(Base + "/flota/consultar-externas", null, ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("consultadas").GetInt32().Should().Be(2);

        var despues = await c.GetFromJsonAsync<JsonElement>(Base + "/flota/vehiculos", ct);
        var a = despues.GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("placa").GetString() == "AAA111").GetProperty("comparendos");
        a.GetProperty("estado").GetString().Should().Be("ok");
        a.GetProperty("pendientes").GetInt32().Should().Be(2);
        a.GetProperty("coactivo").GetInt32().Should().Be(1);
        a.GetProperty("consultadoEn").ValueKind.Should().NotBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Reutiliza_lo_vigente_y_respeta_el_presupuesto_diario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas");
        using var c = api.Cliente(api.Token(empresa, Todo));
        (await c.PostAsJsonAsync(Base + "/flota/vehiculos", new { placas = "AAA111 BBB222 CCC333" }, ct)).EnsureSuccessStatusCode();
        (await c.PutAsJsonAsync(Base + "/solo-flotas", new { habilitada = true }, ct)).EnsureSuccessStatusCode();

        await c.PostAsync(Base + "/flota/consultar-externas", null, ct);
        api.Multas.Llamadas.Should().Be(3);
        var segunda = await (await c.PostAsync(Base + "/flota/consultar-externas", null, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        segunda.GetProperty("vigentes").GetInt32().Should().Be(3);
        api.Multas.Llamadas.Should().Be(3, "lo vigente no vuelve a la fuente");
        var estado = await c.GetFromJsonAsync<JsonElement>(Base + "/solo-flotas", ct);
        estado.GetProperty("consumoHoy").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task Solo_Flotas_exige_permiso_de_gestion_y_no_mezcla_empresas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var lector = api.Cliente(api.Token(Guid.NewGuid(), Ver));
        (await lector.PutAsJsonAsync(Base + "/solo-flotas", new { habilitada = true }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var otra = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        (await otra.GetFromJsonAsync<JsonElement>(Base + "/solo-flotas", ct)).GetProperty("habilitada").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void Mapear_el_chequeo_de_multas_distingue_error_de_cero()
    {
        FuenteMultasConsultas.Mapear(null).Error.Should().BeTrue();
        var ok = new Flit.Consultas.Grpc.V1.ResultadoConsulta();
        ok.Chequeos.Add(new Flit.Consultas.Grpc.V1.Chequeo { Clave = "multas", Estado = Flit.Consultas.Grpc.V1.EstadoChequeo.Ok });
        FuenteMultasConsultas.Mapear(ok).Should().Be(new MultasDePlaca(false));
        var caido = new Flit.Consultas.Grpc.V1.ResultadoConsulta();
        caido.Chequeos.Add(new Flit.Consultas.Grpc.V1.Chequeo { Clave = "multas", Estado = Flit.Consultas.Grpc.V1.EstadoChequeo.Error });
        FuenteMultasConsultas.Mapear(caido).Error.Should().BeTrue();
        var con = new Flit.Consultas.Grpc.V1.ResultadoConsulta();
        var q = new Flit.Consultas.Grpc.V1.Chequeo { Clave = "multas", Estado = Flit.Consultas.Grpc.V1.EstadoChequeo.Fail };
        q.Comparendos.Add(new Flit.Consultas.Grpc.V1.Comparendo { Valor = "400000.50", Estado = "Cobro coactivo" });
        q.Comparendos.Add(new Flit.Consultas.Grpc.V1.Comparendo { Valor = "100000" });
        con.Chequeos.Add(q);
        FuenteMultasConsultas.Mapear(con).Should().Be(new MultasDePlaca(false, 2, 500000.50m, 1));
    }

    [Theory]
    [InlineData("https://cliente.com/hook", true)]
    [InlineData("http://cliente.com/hook", false)]
    [InlineData("https://localhost/x", false)]
    [InlineData("https://10.0.0.5/x", false)]
    [InlineData("https://192.168.1.9/x", false)]
    [InlineData("https://169.254.169.254/latest", false)]
    [InlineData("https://[::1]/x", false)]
    [InlineData("https://usuario:clave@cliente.com/x", false)]
    [InlineData("https://core-api.flit2-dev.svc/x", false)]
    [InlineData("https://intranet/x", false)]
    [InlineData("https://8.8.8.8/x", true)]
    [InlineData("", false)]
    public void Solo_se_aceptan_destinos_https_y_publicos(string url, bool permitida) =>
        ReglasWebhook.UrlPermitida(url).Should().Be(permitida);

    [Fact]
    public void La_firma_es_estable_y_los_reintentos_se_acaban()
    {
        ReglasWebhook.Firmar("secreto", 1700000000, "{\"a\":1}").Should().Be(ReglasWebhook.Firmar("secreto", 1700000000, "{\"a\":1}"));
        ReglasWebhook.Firmar("secreto", 1700000000, "{\"a\":1}").Should().StartWith("sha256=").And.HaveLength(7 + 64);
        ReglasWebhook.Firmar("otro", 1700000000, "{\"a\":1}").Should().NotBe(ReglasWebhook.Firmar("secreto", 1700000000, "{\"a\":1}"));
        ReglasWebhook.Espera(1).Should().Be(TimeSpan.FromMinutes(1));
        ReglasWebhook.Espera(ReglasWebhook.MaximoIntentos).Should().BeNull();
    }

    [Fact]
    public async Task El_webhook_rechaza_urls_inseguras_muestra_el_secreto_una_vez_y_pide_permiso()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var c = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        (await c.PutAsJsonAsync(Base + "/webhooks", new { habilitado = true, url = "http://10.0.0.5/x" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var ok = await c.PutAsJsonAsync(Base + "/webhooks", new { habilitado = true, url = "https://cliente.com/hook" }, ct);
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ok.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("secreto").GetString().Should().StartWith("whsec_");
        var leido = await c.GetFromJsonAsync<JsonElement>(Base + "/webhooks", ct);
        leido.GetProperty("tieneSecreto").GetBoolean().Should().BeTrue();
        leido.TryGetProperty("secreto", out _).Should().BeFalse("el secreto no vuelve a mostrarse");
        var segunda = await c.PutAsJsonAsync(Base + "/webhooks", new { habilitado = true, url = "https://cliente.com/hook" }, ct);
        (await segunda.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("secreto").ValueKind.Should().Be(JsonValueKind.Null);
        using var lector = api.Cliente(api.Token(Guid.NewGuid(), Ver));
        (await lector.GetAsync(Base + "/webhooks", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private sealed class FabricaFalsa(HttpStatusCode codigo, List<HttpRequestMessage> vistas) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Falso(codigo, vistas));

        private sealed class Falso(HttpStatusCode codigo, List<HttpRequestMessage> vistas) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                vistas.Add(request);
                return Task.FromResult(new HttpResponseMessage(codigo));
            }
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "entregado", 1)]
    [InlineData(HttpStatusCode.InternalServerError, "pendiente", 1)]
    public async Task El_trabajador_firma_la_entrega_y_reintenta_si_el_destino_falla(HttpStatusCode respuesta, string estado, int intentos)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        var empresa = Guid.NewGuid();
        using var c = api.Cliente(api.Token(empresa, Todo));
        var guardado = await (await c.PutAsJsonAsync(Base + "/webhooks", new { habilitado = true, url = "https://8.8.8.8/hook" }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        var secreto = guardado.GetProperty("secreto").GetString()!;
        var ahora = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        var cuerpo = ReglasWebhook.CuerpoDeAviso(Guid.NewGuid(), "soat", "ABC123", "alta", "SOAT de ABC123 venció", ahora);
        await using (var db = api.Contexto(empresa))
        {
            db.Entregas.Add(new EntregaWebhook { TenantId = empresa, AvisoId = Guid.NewGuid(), Cuerpo = cuerpo, ProximoIntento = ahora, CreadoEn = ahora });
            await db.SaveChangesAsync(ct);
        }

        var vistas = new List<HttpRequestMessage>();
        var trabajador = new TrabajadorWebhooks(api.App.Services, new FijoReloj(ahora), new FabricaFalsa(respuesta, vistas), Microsoft.Extensions.Logging.Abstractions.NullLogger<TrabajadorWebhooks>.Instance);
        await trabajador.EnviarPendientesAsync(ct);

        vistas.Should().HaveCount(1);
        var marca = long.Parse(vistas[0].Headers.GetValues("X-Flotas-Timestamp").Single(), System.Globalization.CultureInfo.InvariantCulture);
        vistas[0].Headers.GetValues("X-Flotas-Signature").Single().Should().Be(ReglasWebhook.Firmar(secreto, marca, cuerpo));
        await using var lectura = api.Contexto(null);
        var e = lectura.Entregas.IgnoreQueryFilters().Single(x => x.TenantId == empresa);
        e.Estado.Should().Be(estado);
        e.Intentos.Should().Be(intentos);
        if (estado == "pendiente")
            e.ProximoIntento.Should().Be(ahora + TimeSpan.FromMinutes(1));
    }

    private sealed class FijoReloj(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }
}

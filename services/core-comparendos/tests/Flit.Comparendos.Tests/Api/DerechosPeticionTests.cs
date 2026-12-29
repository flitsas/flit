using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>HU #13488 (el derecho de petición de un comparendo), #13489 (los lotes de antes) y #13490 (respuesta del OT).</summary>
public sealed class DerechosPeticionTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static readonly string[] Operador =
    [
        Permisos.BandejaVer, Permisos.DpGenerar, Permisos.DpEnviar, Permisos.DpEnviarMasivo, Permisos.DpResponder, Permisos.RepresentantesGestionar,
        Permisos.ConfiguracionEditar,
    ];

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private async Task<Guid> TipologiaAsync(string codigo) =>
        (await Super.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/admin/tipologias")).EnumerateArray().Single(t => t.GetProperty("codigo").GetString() == codigo).GetProperty("id").GetGuid();

    private async Task<(Guid Empresa, HttpClient Cliente)> EmpresaConDpAsync(bool conRepresentante = true, params string[] tipologias)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        (await Super.PatchAsJsonAsync("/api/v1/comparendos/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { "radicacion@movilidad.test" } })).EnsureSuccessStatusCode();
        var empresa = await EmpresaAsync(api, dp: true);
        foreach (var t in tipologias)
            (await Super.PutAsJsonAsync($"/api/v1/comparendos/admin/empresas/{empresa}/tipologias/{await TipologiaAsync(t)}", new { habilitada = true })).EnsureSuccessStatusCode();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Operador));
        if (conRepresentante)
        {
            var rl = await (await cliente.PostAsJsonAsync("/api/v1/comparendos/representantes", new
            {
                alcance = "Empresa", tipoDocumento = "CC", numeroDocumento = "52123456", nombres = "María Gómez", correo = "rl@gestora.test", cargo = "Representante legal",
                direccionNotificacion = "Calle 100 # 9A-45", permisoEnvioDp = true, permisoCambioContraventor = true,
            })).Content.ReadFromJsonAsync<JsonElement>();
            const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
            using var firma = new MultipartFormDataContent { { new ByteArrayContent(Convert.FromBase64String(png)) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }, "archivo", "firma.png" } };
            (await cliente.PostAsync($"/api/v1/comparendos/representantes/{rl.GetProperty("id").GetGuid()}/documentos/firma", firma)).EnsureSuccessStatusCode();
        }

        return (empresa, cliente);
    }

    [Fact]
    public async Task HU13488_Envio_ConSusCopias_YUnSoloDp()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente) = await EmpresaConDpAsync(true, "DA");
        var id = (await IngresarAsync(api, empresa, Item("DP-1"))).Values.Single();
        var da = await TipologiaAsync("DA");
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == empresa).ExecuteUpdateAsync(u => u
            .SetProperty(e => e.Cc, """[{"correo":"juridico@gestora.test","tipos":["DpOt"]},{"correo":"solo-avisos@gestora.test","tipos":["Aviso1"]}]""")
            .SetProperty(e => e.Bcc, """[{"correo":"archivo@gestora.test","tipos":[]}]"""), ct));

        var envio = await EnviarDpAsync(api, cliente, id, da, ct);
        envio.StatusCode.Should().Be(HttpStatusCode.Accepted, await envio.Content.ReadAsStringAsync(ct));
        var destinatarios = await api.EnDbAsync(db => db.Comunicaciones.Where(m => m.ComparendoId == id && m.Tipo == TipoComunicacion.DpOt).Select(m => m.Destinatarios).ToListAsync(ct));
        destinatarios.SelectMany(ServicioCorreo.Para).Should().BeEquivalentTo(["radicacion@movilidad.test", "juridico@gestora.test"], "§7.3.1: solo las copias configuradas para los DP");
        destinatarios.Should().OnlyContain(d => d.Contains("archivo@gestora.test") && !d.Contains("solo-avisos@gestora.test"));
        var c = await api.EnDbAsync(db => db.Comparendos.SingleAsync(x => x.Id == id, ct));
        c.EstadoGestion.Should().Be(EstadoGestion.DpEnviado);
        c.TieneDp.Should().BeTrue();
        var dp = await api.EnDbAsync(db => db.DerechosPeticion.SingleAsync(d => d.ComparendoId == id, ct));
        dp.Estado.Should().Be(EstadoDp.Enviado);
        dp.Radicado.Should().MatchRegex(@"^DA-261009090000-\d{3}$", "formato de la Epic #12980: PREFIJO-AAMMDDHHMMSS-mmm en hora de Colombia");
        dp.FechaLimiteRespuestaOt.Should().Be(new DateOnly(2026, 11, 3), "15 días hábiles desde el 9-oct (12-oct y 2-nov festivos)");

        var segundo = await EnviarDpAsync(api, cliente, id, da, ct);
        (await segundo.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("YA_TIENE_DP");
    }

    [Fact]
    public async Task HU13488_Bloqueos_Pagado_YSinRepresentanteConAlerta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente) = await EmpresaConDpAsync(false, "DA");
        await cliente.PutAsJsonAsync("/api/v1/comparendos/configuracion/correo", new { canalCorreo = "FlitSmtp", correosAlertaOperativa = new[] { "alertas@gestora.test" } }, ct);
        var ids = await IngresarAsync(api, empresa, Item("DP-2"), Item("DP-3"));

        var da = await TipologiaAsync("DA");
        var sinRl = await EnviarDpAsync(api, cliente, ids["DP2"], da, ct);
        (await sinRl.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("SIN_REPRESENTANTE_LEGAL");
        (await api.EnDbAsync(db => db.Timeline.AnyAsync(t => t.ComparendoId == ids["DP2"] && t.Tipo == TipoEventoTimeline.DpBloqueadoSinRl, ct))).Should().BeTrue();
        await EnviarDpAsync(api, cliente, ids["DP3"], da, ct);
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(x => x.TenantId == empresa && x.Tipo == TipoComunicacion.AlertaSinRepresentante, ct))).Should().Be(1, "máximo una alerta por empresa y día");

        await api.EnDbAsync(db => db.Comparendos.Where(x => x.Id == ids["DP3"]).ExecuteUpdateAsync(u => u.SetProperty(x => x.Pagado, true)));
        var pagado = await EnviarDpAsync(api, cliente, ids["DP3"], da, ct);
        (await pagado.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("COMPARENDO_PAGADO");
    }

    /// <summary>Hallazgo B9-1: el DP va a nombre del propietario; si la fuente dice que es otra empresa, no se envía.</summary>
    [Fact]
    public async Task PropietarioAjeno_BloqueaElDp()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente) = await EmpresaConDpAsync(true, "DA");
        var id = (await IngresarAsync(api, empresa, Item("DP-AJ") with { NumeroDocumentoInfractor = "860000001", NombreInfractor = "OTRA EMPRESA S.A.S." })).Values.Single();

        var da = await TipologiaAsync("DA");
        var preparada = await (await cliente.PostAsJsonAsync("/api/v1/comparendos/cartas-dp/preparar", new { comparendoIds = new[] { id }, tipologiaId = da }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        preparada.GetProperty("cartas").GetArrayLength().Should().Be(0);
        preparada.GetProperty("fuera").EnumerateArray().Select(b => b.GetProperty("codigo").GetString()).Should().Equal("PROPIETARIO_AJENO");
        var envio = await EnviarDpAsync(api, cliente, id, da, ct);
        (await envio.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("PROPIETARIO_AJENO");
    }

    [Fact]
    public async Task HU13490_RespuestaDelOt_QuedaBloqueada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente) = await EmpresaConDpAsync(true, "DA");
        var id = (await IngresarAsync(api, empresa, Item("DP-4"))).Values.Single();
        (await EnviarDpAsync(api, cliente, id, await TipologiaAsync("DA"), ct)).EnsureSuccessStatusCode();

        MultipartFormDataContent Formulario() => new()
        {
            { new StringContent("OT-2026-555"), "radicadoOt" }, { new StringContent("2026-10-09"), "fecha" }, { new StringContent("Favorable"), "sentido" },
            { new ByteArrayContent("%PDF-1.4"u8.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "archivo", "respuesta.pdf" },
        };
        (await cliente.PostAsync($"/api/v1/comparendos/comparendos/{id}/dp/respuesta", Formulario(), ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await cliente.PostAsync($"/api/v1/comparendos/comparendos/{id}/dp/respuesta", Formulario(), ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var detalle = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos/{id}", ct);
        detalle.GetProperty("estadoProceso").GetString().Should().Be("RespuestaFavorable");

        async Task<IEnumerable<string?>> Bandeja(string resultado) =>
            (await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos?resultadoDp={resultado}", ct)).GetProperty("items").EnumerateArray().Select(f => f.GetProperty("id").GetString());
        (await Bandeja("Favorable")).Should().Contain(id.ToString(), "el filtro «resultado del DP» de la bandeja (§7.1)");
        (await Bandeja("Desfavorable")).Should().NotContain(id.ToString());
        (await Bandeja("SinRespuesta")).Should().NotContain(id.ToString());
    }

    /// <summary>Los envíos masivos de antes de las cartas se consultan, pero ya no se crean.</summary>
    [Fact]
    public async Task HU13489_LosLotesDeAntes_SoloSeConsultan()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente) = await EmpresaConDpAsync(false);
        var ids = await IngresarAsync(api, empresa, Item("LT-1"), Item("LT-2"));
        var lote = Guid.CreateVersion7();
        await api.EnDbAsync(async db =>
        {
            db.LotesDp.Add(new LoteDp
            {
                Id = lote, TenantId = empresa, TipologiaId = await db.Tipologias.Where(t => t.Codigo == "DC").Select(t => t.Id).SingleAsync(ct), OrganismoTransitoId = Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001"),
                Estado = EstadoLoteDp.Completado, Total = 2, Enviados = 1, Omitidos = 1, CreadoPor = Guid.NewGuid(), CreadoEn = api.Reloj.Ahora,
            });
            db.LoteDpItems.AddRange(
                new LoteDpItem { Id = Guid.CreateVersion7(), LoteId = lote, ComparendoId = ids["LT1"], Estado = EstadoItemLote.Omitido, Motivo = "El comparendo ya tiene un derecho de petición." },
                new LoteDpItem { Id = Guid.CreateVersion7(), LoteId = lote, ComparendoId = ids["LT2"], Estado = EstadoItemLote.Enviado });
            return await db.SaveChangesAsync(ct);
        });

        (await cliente.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/dp/lotes", ct)).EnumerateArray().Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(lote);
        var detalle = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/dp/lotes/{lote}", ct);
        detalle.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("numero").GetString() == "LT-1").GetProperty("motivo").GetString().Should().Contain("ya tiene");
        var (_, otra) = await EmpresaConDpAsync(false);
        (await otra.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/dp/lotes", ct)).GetArrayLength().Should().Be(0);
        (await otra.GetAsync($"/api/v1/comparendos/dp/lotes/{lote}", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ConMembretePropio_ElCorreoAlOrganismo_YLaAlertaSinRepresentante_LlevanSuColor()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        async Task<string> CorreoAsync(bool conRepresentante, string numero, TipoComunicacion tipo)
        {
            var (empresa, cliente) = await EmpresaConDpAsync(conRepresentante, "DA");
            (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionEditar])).PutAsJsonAsync("/api/v1/comparendos/configuracion/correo", new { canalCorreo = "FlitSmtp", correosAlertaOperativa = new[] { "alertas@gestora.test" } }, ct)).EnsureSuccessStatusCode();
            await api.EnDbAsync(async db =>
            {
                db.MembretesEmpresa.Add(new MembreteEmpresa { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = EstadoMembrete.Publicado, ColorCorreo = "#7A1F3D", ClavePublica = Guid.NewGuid(), CreadoEn = api.Reloj.Ahora });
                return await db.SaveChangesAsync(ct);
            });
            var id = (await IngresarAsync(api, empresa, Item(numero))).Values.Single();
            await EnviarDpAsync(api, cliente, id, await TipologiaAsync("DA"), ct);
            var archivo = await api.EnDbAsync(db => db.Comunicaciones.Where(m => m.TenantId == empresa && m.Tipo == tipo).Select(m => m.CuerpoHtmlArchivoId).FirstAsync(ct));
            await using var scope = api.App.Services.CreateAsyncScope();
            return System.Text.Encoding.UTF8.GetString((await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().LeerAsync(archivo, ct))!.Value.Contenido);
        }

        (await CorreoAsync(true, "COLOR-1", TipoComunicacion.DpOt)).Should().Contain("#7A1F3D");
        (await CorreoAsync(false, "COLOR-2", TipoComunicacion.AlertaSinRepresentante)).Should().Contain("#7A1F3D");
    }

    /// <summary>Todo sale por una carta: por las rutas de antes nacería un derecho de petición sin ella.</summary>
    [Theory]
    [InlineData("POST", "comparendos/{0}/dp")]
    [InlineData("POST", "comparendos/{0}/dp/vista-previa")]
    [InlineData("GET", "comparendos/{0}/dp/vista-previa.pdf")]
    [InlineData("GET", "comparendos/{0}/dp/decision")]
    [InlineData("POST", "dp/lotes")]
    public async Task LasRutasDeAntes_YaNoExisten(string metodo, string ruta)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente) = await EmpresaConDpAsync(true, "DA");
        var id = (await IngresarAsync(api, empresa, Item("RUTA-1"))).Values.Single();
        using var pedido = new HttpRequestMessage(new HttpMethod(metodo), $"/api/v1/comparendos/{ruta.Replace("{0}", id.ToString(), StringComparison.Ordinal)}");
        if (metodo == "POST")
            pedido.Content = JsonContent.Create(new { tipologiaId = await TipologiaAsync("DA"), comparendoIds = new[] { id } });

        (await cliente.SendAsync(pedido, ct)).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);

        (await api.EnDbAsync(db => db.DerechosPeticion.AnyAsync(d => d.ComparendoId == id, ct))).Should().BeFalse();
    }

    [Fact]
    public async Task SoloSeOfrecenLosTresEscritosAMano_AunqueLaEmpresaTuvieraOtros()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, cliente) = await EmpresaConDpAsync(false, "DA", "AA");
        await api.EnDbAsync(async db =>
        {
            foreach (var t in await db.Tipologias.Where(t => t.Codigo == "DC" || t.Codigo == "DCI").Select(t => t.Id).ToListAsync(ct))
                db.TipologiasEmpresa.Add(new TipologiaEmpresa { TenantId = empresa, TipologiaId = t, Habilitada = true, CreadoEn = api.Reloj.Ahora });
            return await db.SaveChangesAsync(ct);
        });
        var id = (await IngresarAsync(api, empresa, Item("OFRECE-1"))).Values.Single();

        var lista = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos/{id}/dp/tipologias", ct);

        lista.EnumerateArray().Select(t => t.GetProperty("codigo").GetString()).Should().BeEquivalentTo(["AA", "DA"], "AN no la tiene habilitada y las demás van como argumentos de la carta");
    }
}

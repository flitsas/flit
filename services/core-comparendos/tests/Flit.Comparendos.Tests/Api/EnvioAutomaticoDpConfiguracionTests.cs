using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Plataforma;
using FluentAssertions;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// HU #14614: el interruptor y el tope diario (en cartas) del envío automático de derechos de petición. Desde DP 2.0 ya no se elige qué
/// tipologías salen solas: lo que decide es el texto aprobado de la carta (EnvioAutomaticoDpTests).
/// </summary>
public sealed class EnvioAutomaticoDpConfiguracionTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Base = "/api/v1/comparendos";

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private async Task<Guid> TipologiaAsync(string codigo) =>
        (await Super.GetFromJsonAsync<JsonElement>($"{Base}/admin/tipologias", TestContext.Current.CancellationToken))
        .EnumerateArray().Single(t => t.GetProperty("codigo").GetString() == codigo).GetProperty("id").GetGuid();

    private async Task HabilitarAsync(Guid empresa, string codigo) =>
        (await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/tipologias/{await TipologiaAsync(codigo)}", new { habilitada = true }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

    private async Task<HttpResponseMessage> AutomatizarAsync(Guid empresa, string codigo, bool valor, HttpClient? cliente = null) =>
        await (cliente ?? Super).PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/tipologias/{await TipologiaAsync(codigo)}/automatizable", new { automatizable = valor }, TestContext.Current.CancellationToken);

    /// <summary>La plantilla del documento de una tipología en el conjunto Flit y su versión publicada.</summary>
    private async Task<(Guid Plantilla, Guid Version)> DocumentoAsync(string codigo)
    {
        var tipologia = await TipologiaAsync(codigo);
        var lista = await Super.GetFromJsonAsync<JsonElement>($"{Base}/plantillas?conjunto=Flit&tipo=DpDocumento", TestContext.Current.CancellationToken);
        var p = lista.EnumerateArray().Single(x => x.GetProperty("tipologiaId").GetGuid() == tipologia);
        return (p.GetProperty("id").GetGuid(), p.GetProperty("publicada").GetProperty("id").GetGuid());
    }

    private Task<HttpResponseMessage> AprobarAsync(Guid version, string nota = "Texto revisado por el abogado.") =>
        Super.PostAsJsonAsync($"{Base}/admin/plantillas/versiones/{version}/revision-juridica", new { nota }, TestContext.Current.CancellationToken);

    private async Task<JsonElement> ConfiguracionAsync(Guid empresa) =>
        await Super.GetFromJsonAsync<JsonElement>($"{Base}/admin/empresas/{empresa}/configuracion", TestContext.Current.CancellationToken);

    // ---------- AC1: apagado por defecto ----------

    [Fact]
    public async Task AC1_Una_empresa_nace_con_el_envio_automatico_apagado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);

        var config = await ConfiguracionAsync(empresa);

        config.GetProperty("dpAutomaticoActivo").GetBoolean().Should().BeFalse();
        config.GetProperty("dpAutomaticoTopeDiario").GetInt32().Should().Be(50);
    }

    // ---------- Encender y fijar el tope ----------

    [Fact]
    public async Task El_SuperAdmin_enciende_el_envio_y_fija_el_tope()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);

        var r = await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = 80 }, TestContext.Current.CancellationToken);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var config = await ConfiguracionAsync(empresa);
        config.GetProperty("dpAutomaticoActivo").GetBoolean().Should().BeTrue();
        config.GetProperty("dpAutomaticoTopeDiario").GetInt32().Should().Be(80);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(501)]
    public async Task Un_tope_fuera_de_rango_se_rechaza_y_no_cambia_nada(int tope)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);

        var r = await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = tope }, TestContext.Current.CancellationToken);

        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("TOPE_INVALIDO").And.Contain("cartas", "el tope cuenta cartas, no comparendos");
        (await ConfiguracionAsync(empresa)).GetProperty("dpAutomaticoActivo").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Sin_el_modulo_de_derechos_de_peticion_no_se_enciende()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: false);

        var r = await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = 50 }, TestContext.Current.CancellationToken);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("CAPACIDAD_DP_INACTIVA");
    }

    [Fact]
    public async Task Apagar_el_modulo_de_derechos_de_peticion_apaga_el_envio_automatico()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = await EmpresaAsync(api, dp: true);
        (await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = 50 }, ct)).EnsureSuccessStatusCode();

        (await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/capacidades", new
        {
            hasRightPetitionModule = false, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = false,
            tipoIntegracionConductor = "Manual", requiereRepresentanteLegal = true,
        }, ct)).EnsureSuccessStatusCode();

        (await ConfiguracionAsync(empresa)).GetProperty("dpAutomaticoActivo").GetBoolean().Should().BeFalse();
    }

    // ---------- AC3: permiso ----------

    [Fact]
    public async Task AC3_Sin_ser_SuperAdmin_se_rechaza_con_403()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);
        var operador = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionEditar, Permisos.ConfiguracionVer]));

        (await operador.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = 50 }, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AutomatizarAsync(empresa, "DA", true, operador)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await operador.PostAsJsonAsync($"{Base}/admin/plantillas/versiones/{Guid.NewGuid()}/revision-juridica", new { nota = "x" }, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ConfiguracionAsync(empresa)).GetProperty("dpAutomaticoActivo").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Una_tipologia_no_habilitada_no_se_automatiza()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);

        var r = await AutomatizarAsync(empresa, "DLL", true);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("TIPOLOGIA_NO_HABILITADA");
    }

    [Fact]
    public async Task Una_tipologia_sin_regla_automatica_solo_la_envia_una_persona()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);
        await HabilitarAsync(empresa, "DA");
        var (_, version) = await DocumentoAsync("DA");
        (await AprobarAsync(version)).EnsureSuccessStatusCode();

        var r = await AutomatizarAsync(empresa, "DA", true);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("TIPOLOGIA_SIN_REGLA_AUTOMATICA");
    }

    // ---------- La revisión jurídica ----------

    [Fact]
    public async Task La_revision_exige_nota_y_una_version_publicada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (plantilla, publicada) = await DocumentoAsync("AN");
        var borrador = await (await Super.PostAsJsonAsync($"{Base}/admin/plantillas/{plantilla}/versiones", new { asunto = "AN", cuerpoHtml = "<p>{{comparendo.numero}}</p>" }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);

        (await AprobarAsync(publicada, "   ")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await AprobarAsync(borrador.GetProperty("id").GetGuid())).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await AprobarAsync(Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var ok = await AprobarAsync(publicada);
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ok.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("revisadaJuridicamenteEn").ValueKind.Should().Be(JsonValueKind.String);
    }
}

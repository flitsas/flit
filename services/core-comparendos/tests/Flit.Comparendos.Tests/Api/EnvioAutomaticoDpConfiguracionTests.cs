using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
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

    [Fact]
    public async Task Guardar_solo_el_tope_no_enciende_lo_que_otra_persona_apago()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = await EmpresaAsync(api, dp: true);
        async Task<(bool Activo, int Tope)> GuardarAsync(object pedido)
        {
            api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(1);
            var r = await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", pedido, ct);
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
            var queda = await r.Content.ReadFromJsonAsync<JsonElement>(ct);
            return (queda.GetProperty("dpAutomaticoActivo").GetBoolean(), queda.GetProperty("dpAutomaticoTopeDiario").GetInt32());
        }

        (await GuardarAsync(new { activo = true, topeDiario = 50 })).Should().Be((true, 50));
        (await GuardarAsync(new { topeDiario = 60 })).Should().Be((true, 60), "el tope tampoco lo apaga");
        (await GuardarAsync(new { activo = false })).Should().Be((false, 60), "apagarlo no cambia el tope");
        // Quien abrió la pantalla cuando estaba encendido guarda el tope.
        (await GuardarAsync(new { topeDiario = 20 })).Should().Be((false, 20));

        var auditoria = await api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.TenantId == empresa && a.Entidad == "configuracion_empresa").OrderBy(a => a.RegistradoEn).ToListAsync(ct));
        auditoria.TakeLast(4).Select(a => a.Accion).Should().Equal("ACTIVAR", "ACTUALIZAR", "DESACTIVAR", "ACTUALIZAR");
        auditoria[^1].Cambios.Should().Contain("dp_automatico_tope_diario").And.NotContain("dp_automatico_activo");
    }

    [Fact]
    public async Task Sin_encendido_ni_tope_no_hay_nada_que_guardar()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);

        var r = await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { }, TestContext.Current.CancellationToken);

        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("SIN_CAMBIOS");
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

    // ---------- DP 2.0: la insistencia tiene su propio interruptor ----------

    [Fact]
    public async Task La_insistencia_nace_apagada_y_se_enciende_sin_tocar_el_envio_de_cartas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = await EmpresaAsync(api, dp: true);
        async Task<(bool Cartas, bool Insistencia, int Tope)> QuedaAsync()
        {
            var c = await ConfiguracionAsync(empresa);
            return (c.GetProperty("dpAutomaticoActivo").GetBoolean(), c.GetProperty("dpInsistenciaAutomaticaActiva").GetBoolean(), c.GetProperty("dpAutomaticoTopeDiario").GetInt32());
        }

        (await QuedaAsync()).Should().Be((false, false, 50));
        foreach (var (pedido, queda) in new (object, (bool, bool, int))[]
        {
            (new { insistenciaActiva = true }, (false, true, 50)),
            (new { activo = true }, (true, true, 50)),
            (new { insistenciaActiva = false }, (true, false, 50)),
            (new { activo = false, insistenciaActiva = true }, (false, true, 50)),
        })
        {
            api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(1);
            (await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", pedido, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await QuedaAsync()).Should().Be(queda);
        }

        var auditoria = await api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.TenantId == empresa && a.Entidad == "configuracion_empresa").OrderBy(a => a.RegistradoEn).ToListAsync(ct));
        auditoria.TakeLast(4).Select(a => a.Accion).Should().Equal("ACTIVAR", "ACTIVAR", "DESACTIVAR", "ACTUALIZAR");
        auditoria[^2].Cambios.Should().Contain("dp_insistencia_automatica_activa").And.NotContain("dp_automatico_activo");
    }

    [Fact]
    public async Task Sin_el_modulo_la_insistencia_no_se_enciende_y_al_quitarlo_se_apaga()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var sin = await EmpresaAsync(api, dp: false);
        var r = await Super.PutAsJsonAsync($"{Base}/admin/empresas/{sin}/envio-automatico-dp", new { insistenciaActiva = true }, ct);
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("CAPACIDAD_DP_INACTIVA");

        var empresa = await EmpresaAsync(api, dp: true);
        (await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { insistenciaActiva = true }, ct)).EnsureSuccessStatusCode();
        (await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/capacidades", new
        {
            hasRightPetitionModule = false, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = false,
            tipoIntegracionConductor = "Manual", requiereRepresentanteLegal = true,
        }, ct)).EnsureSuccessStatusCode();
        (await ConfiguracionAsync(empresa)).GetProperty("dpInsistenciaAutomaticaActiva").GetBoolean().Should().BeFalse();
    }

    [Theory]
    [InlineData("juridica@gestora.test", CanalCorreo.FlitSmtp, "Quita el correo de respuesta propio")]
    [InlineData(null, CanalCorreo.EmpresaApi, "envía desde su propio correo")]
    [InlineData("TramitesVehiculos@flitsas.com", CanalCorreo.FlitSmtp, null)]
    public async Task Si_los_organismos_contestan_donde_FLIT_no_lee_la_insistencia_no_se_enciende(string? correo, CanalCorreo canal, string? motivo)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = await EmpresaAsync(api, dp: true);
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(e => e.CorreoRespuesta, correo).SetProperty(e => e.CanalCorreo, canal), ct));

        var r = await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/envio-automatico-dp", new { insistenciaActiva = true }, ct);

        r.StatusCode.Should().Be(motivo is null ? HttpStatusCode.OK : HttpStatusCode.Conflict);
        if (motivo is not null)
            (await r.Content.ReadAsStringAsync(ct)).Should().Contain("RESPUESTAS_FUERA_DE_FLIT").And.Contain(motivo);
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
        (await ConfiguracionAsync(empresa)).GetProperty("dpAutomaticoActivo").GetBoolean().Should().BeFalse();
    }
}

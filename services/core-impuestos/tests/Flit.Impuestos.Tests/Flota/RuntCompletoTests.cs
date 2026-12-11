using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api;
using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.ApiLiquidacion;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (C7, D14) — <c>GET …/items/{itemId}/runt</c>: el RUNT completo por secciones (información general, datos técnicos,
/// SOAT, RTM, propietarios, gravámenes y limitaciones) con cada lectura auditada (quién y cuándo); 403 sin el permiso de ver al
/// propietario; <c>disponible=false</c> con <c>cuerpo_no_disponible</c> o <c>sin_consulta</c>. Si el formateo del RUNT falla se
/// guarda el marcador <c>cuerpo_no_disponible</c> y se registra el evento <c>runt_cuerpo_no_formateado</c> sin datos.
/// </summary>
/// <example>
/// <code>
/// var (empresa, lote, item) = await ItemConRuntAsync(api, runt, Cuerpo, ct);
/// using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetAsync(Ruta(lote, item), ct);
/// </code>
/// </example>
public sealed class RuntCompletoTests
{
    private static readonly string[] Ver = [Permisos.LiquidacionesVer];

    private const string Cuerpo = """
        {"plate":"ANT001","informacionGeneral":{"marca":"CHEVROLET","clase":"AUTOMOVIL","combustible":"GASOLINA","fechaMatricula":"2019-03-01"},
         "datosTecnicos":{"cilindraje":"1400"},"soat":[{"numeroPoliza":"P1"}],"tecnoMecanica":[{"numeroCertificado":"T1"}],
         "garantiasMobiliarias":[{"acreedor":"BANCO"}],"limitacionPropiedad":[{"tipo":"EMBARGO"}],
         "propietariosActuales":[{"nombreCompleto":"PROPIETARIO PRUEBA"}]}
        """;

    [Fact]
    public async Task C7_lectura_auditada_con_las_secciones_del_runt()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba { Responder = _ => new ConsultaRunt.Encontrado(RuntDePrueba.Antioquia()) { CuerpoCompleto = Cuerpo } };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await ItemConRuntAsync(api, ct);
        var usuario = Guid.NewGuid();

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Ver, usuario: usuario)).GetAsync(Ruta(lote, item), ct);

        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        using var json = JsonDocument.Parse(texto);
        var raiz = json.RootElement;
        raiz.GetProperty("disponible").GetBoolean().Should().BeTrue();
        raiz.GetProperty("consultadoEn").ValueKind.Should().Be(JsonValueKind.String);
        var s = raiz.GetProperty("secciones");
        s.GetProperty("informacionGeneral").GetProperty("clase").GetString().Should().Be("AUTOMOVIL");
        s.GetProperty("datosTecnicos").GetProperty("cilindraje").GetString().Should().Be("1400");
        s.GetProperty("soat").GetArrayLength().Should().Be(1);
        s.GetProperty("rtm")[0].GetProperty("numeroCertificado").GetString().Should().Be("T1");
        s.GetProperty("propietarios").GetArrayLength().Should().Be(1);
        s.GetProperty("gravamenes").GetArrayLength().Should().Be(1);
        s.GetProperty("limitaciones")[0].GetProperty("tipo").GetString().Should().Be("EMBARGO");
        var lecturas = await SqlFlota.FilasAsync(api,
            "SELECT actor_id, recurso, en FROM impuestos.auditoria_lectura_backoffice WHERE tenant_id = @e AND recurso LIKE 'runt_completo:%'", ct, ("e", empresa));
        lecturas.Should().ContainSingle();
        lecturas[0]["actor_id"].Should().Be(usuario);
        lecturas[0]["recurso"].Should().Be($"runt_completo:{item}");
    }

    [Fact]
    public async Task C7_sin_permiso_de_ver_al_propietario_responde_403()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba { Responder = _ => new ConsultaRunt.Encontrado(RuntDePrueba.Antioquia()) { CuerpoCompleto = Cuerpo } };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await ItemConRuntAsync(api, ct);

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: [Permisos.DashboardVer])).GetAsync(Ruta(lote, item), ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await r.Content.ReadAsStringAsync(ct)).Should().NotContain("CHEVROLET");
    }

    [Fact]
    public async Task C7_formateo_fallido_guarda_el_marcador_y_el_evento_sin_datos()
    {
        var ct = TestContext.Current.CancellationToken;
        using var logs = new RegistroDeLogs();
        var runt = new RuntDePrueba { Responder = _ => new ConsultaRunt.Encontrado(RuntDePrueba.Antioquia()) { CuerpoNoFormateado = true } };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt, logs: logs);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await ItemConRuntAsync(api, ct);

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetAsync(Ruta(lote, item), ct);

        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        using var json = JsonDocument.Parse(texto);
        json.RootElement.GetProperty("disponible").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("motivo").GetString().Should().Be("cuerpo_no_disponible");
        await using var db = api.Contexto(empresa);
        var fila = await db.Set<ConsultaRuntGuardada>().AsNoTracking().SingleAsync(ct);
        var proteccion = api.App.Services.GetRequiredService<IProteccionImpuestos>();
        JsonSerializer.Deserialize<DatosRuntGuardados>(proteccion.DesprotegerPii(fila.DatosCifrado))!.Marcador.Should().Be("cuerpo_no_disponible");
        logs.Todo.Should().Contain("runt_cuerpo_no_formateado").And.NotContain("1000000001").And.NotContain("ANT001");
    }

    [Fact]
    public async Task C7_item_sin_consulta_runt_responde_sin_consulta()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001"], ct, EstadoItem.Error);

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetAsync(Ruta(lote, items[0]), ct);

        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        using var json = JsonDocument.Parse(texto);
        json.RootElement.GetProperty("disponible").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("motivo").GetString().Should().Be("sin_consulta");
        json.RootElement.GetProperty("secciones").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static string Ruta(Guid lote, Guid item) => $"{Program.Prefijo}/liquidaciones/{lote}/items/{item}/runt";

    /// <summary>Compañía lista, un ítem y la consulta RUNT del día guardada por el repositorio (con el doble de RUNT del entorno).</summary>
    private static async Task<(Guid Empresa, Guid Lote, Guid Item)> ItemConRuntAsync(ApiDePrueba api, CancellationToken ct)
    {
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001"], ct, EstadoItem.Enviado);
        Guid consulta;
        await using (var scope = api.App.Services.CreateAsyncScope())
        {
            var r = await scope.ServiceProvider.GetRequiredService<RepositorioConsultasRunt>().ObtenerAsync(empresa, "ANT001", forzarConsulta: true, ct);
            consulta = r.ConsultaRuntId!.Value;
        }

        await using var db = api.Contexto(empresa);
        await db.Set<LiquidacionItem>().Where(i => i.Id == items[0]).ExecuteUpdateAsync(s => s.SetProperty(i => i.ConsultaRuntId, consulta), ct);
        return (empresa, lote, items[0]);
    }
}

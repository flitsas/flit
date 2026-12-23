using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Alertas;
using Flit.Impuestos.Api.Modulos.Avisos;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Aprovisionamiento;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Platform.Sdk.Messaging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using M = Flit.Impuestos.Tests.Liquidaciones.EntornoMasiva;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Resultados;

/// <summary>
/// Épica 15107 — cinco fallas que cuentan (HTTP 400, 5xx o <c>parse_error</c>) avisan una sola vez a
/// <c>soporte@flitsas.com</c>, publican una novedad y no usan <c>correos_aviso</c>. La sexta no repite el aviso.
/// Una consulta buena reinicia el departamento. Un 403 y un timeout no mueven la racha.
/// </summary>
/// <example>
/// <code>
/// var aplicacion = await EntornoResultados.AplicarAsync(api, empresa, item.Id,
///     EntornoResultados.Consulta("c-1", status: "failed", errorCode: "http_status", httpStatus: 500), ct);
/// </code>
/// </example>
public sealed class RachaFallasTests
{
    private const string Soporte = "soporte@flitsas.com";
    private const string AvisoDeLaCompania = "aviso@empresa.com";
    private const string Detalle = "status 500 en https://portal.ejemplo/consulta";

    [Fact]
    public void El_cuerpo_del_correo_lleva_la_frase_y_las_placas_sin_el_detalle_tecnico()
    {
        var html = AvisoRachaFallas.Html(FraseErrorPlaca.PortalFallo, ["LHQ479", "ABC123"]);

        html.Should().Contain(FraseErrorPlaca.PortalFallo).And.Contain("LHQ479").And.Contain("ABC123");
        html.Should().NotContain("http_status").And.NotContain("https://").And.NotContain("status 500");
        AvisoRachaFallas.Asunto("Cundinamarca").Should().Be("Cundinamarca sumó cinco fallas seguidas");
    }

    [Fact]
    public async Task Cinco_fallas_avisan_una_vez_y_una_consulta_buena_permite_volver_a_avisar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync(configurar: b => b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AvisoRachaFallas.ClaveCorreo] = Soporte,
        }));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await R.SembrarEmpresaAsync(api, EstadoAprovisionamiento.Listo, R.Secreto, ct);
        await M.SembrarConfiguracionAsync(api, empresa, ct, correos: [AvisoDeLaCompania]);
        var lote = await R.SembrarLoteAsync(api, empresa, EstadoLote.EnProceso, 1, ct);
        var item = await R.SembrarItemAsync(api, empresa, lote, EstadoItem.Enviado, ct, i => i.ConsultaApiId = "c-1");

        await Fallo(api, empresa, item.Id, 1, "timeout", null, ct);
        await Fallo(api, empresa, item.Id, 2, "http_status", 403, ct);
        (await Racha(api, empresa, ct)).Should().BeNull("un timeout y un 403 no abren la racha");

        for (var n = 0; n < 4; n++)
            await Fallo(api, empresa, item.Id, 3 + n, "http_status", 500, ct);
        (await Racha(api, empresa, ct))!.Conteo.Should().Be(4);
        (await Correos(api, ct)).Should().BeEmpty();

        await Fallo(api, empresa, item.Id, 7, "http_status", 500, ct);
        var quinta = (await Racha(api, empresa, ct))!;
        quinta.Conteo.Should().Be(5);
        quinta.Avisada.Should().BeTrue();
        quinta.Placas.Should().Equal("LHQ479");
        quinta.Frase.Should().Be(FraseErrorPlaca.PortalFallo);
        await CorreoUnico(api, ct);

        await Fallo(api, empresa, item.Id, 8, "http_status", 500, ct);
        (await Racha(api, empresa, ct))!.Conteo.Should().Be(6);
        (await Correos(api, ct)).Should().ContainSingle("la sexta falla que cuenta no manda otro correo");

        (await R.AplicarAsync(api, empresa, item.Id, R.Consulta("c-1", status: "succeeded", attempt: 9), ct)).Should().Be(Aplicacion.Aplicado);
        var reiniciada = (await Racha(api, empresa, ct))!;
        reiniciada.Conteo.Should().Be(0);
        reiniciada.Avisada.Should().BeFalse();
        reiniciada.Placas.Should().BeEmpty();

        for (var n = 0; n < 5; n++)
            await Fallo(api, empresa, item.Id, 10 + n, "parse_error", null, ct);
        (await Racha(api, empresa, ct))!.Conteo.Should().Be(5);
        (await Correos(api, ct)).Should().HaveCount(2, "otras cinco fallas, después de una consulta buena, vuelven a avisar");

        using var alertas = await Alertas(api, empresa, ct);
        var tipos = alertas.RootElement.GetProperty("items").EnumerateArray().Select(a => a.GetProperty("tipo").GetString()).ToList();
        tipos.Should().Contain(ServicioAlertas.RachaFallas);
        var novedad = alertas.RootElement.GetProperty("items").EnumerateArray().Single(a => a.GetProperty("tipo").GetString() == ServicioAlertas.RachaFallas);
        novedad.GetProperty("texto").GetString().Should().Be("CUNDINAMARCA sumó cinco fallas seguidas");
        novedad.GetProperty("frase").GetString().Should().Be(FraseErrorPlaca.PortalCambio);
        novedad.GetProperty("placas").EnumerateArray().Select(p => p.GetString()).Should().Equal("LHQ479");
    }

    [Fact]
    public async Task El_gestor_ve_la_frase_y_el_super_admin_ve_el_detalle_tecnico()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync(configurar: b => b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AvisoRachaFallas.ClaveCorreo] = Soporte,
        }));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await R.SembrarEmpresaAsync(api, EstadoAprovisionamiento.Listo, R.Secreto, ct);
        var lote = await R.SembrarLoteAsync(api, empresa, EstadoLote.EnProceso, 1, ct);
        var item = await R.SembrarItemAsync(api, empresa, lote, EstadoItem.Enviado, ct, i => i.ConsultaApiId = "c-1");
        await Fallo(api, empresa, item.Id, 1, "http_status", 500, ct);

        var gestor = await Ejecucion(api, api.Token(empresa: empresa, permisos: [Permisos.LiquidacionesVer]), null, ct);
        gestor.GetProperty("mensajeAmigable").GetString().Should().Be(FraseErrorPlaca.PortalFallo);
        gestor.GetProperty("errorCodigo").ValueKind.Should().Be(JsonValueKind.Null);
        gestor.GetProperty("errorHttpStatus").ValueKind.Should().Be(JsonValueKind.Null);
        gestor.GetProperty("errorDetalle").ValueKind.Should().Be(JsonValueKind.Null);
        gestor.GetProperty("errorClase").GetString().Should().Be("REINTENTABLE");

        var sa = await Ejecucion(api, api.Token(superAdmin: true, tipoEmpresa: "FLIT", permisos: [Permisos.LiquidacionesVer]), empresa, ct);
        sa.GetProperty("mensajeAmigable").GetString().Should().Be(FraseErrorPlaca.PortalFallo);
        sa.GetProperty("errorCodigo").GetString().Should().Be("http_status");
        sa.GetProperty("errorHttpStatus").GetInt32().Should().Be(500);
        sa.GetProperty("errorDetalle").GetString().Should().Be(Detalle);
    }

    private static async Task Fallo(ApiDePrueba api, Guid empresa, Guid item, int attempt, string codigo, int? http, CancellationToken ct)
    {
        var aplicacion = await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", attempt: attempt, errorCode: codigo,
            errorMessage: "catalogo", httpStatus: http, errorDetail: http == 500 ? Detalle : null), ct);
        aplicacion.Should().Be(Aplicacion.Aplicado);
    }

    private static async Task<RachaDepartamento?> Racha(ApiDePrueba api, Guid empresa, CancellationToken ct)
    {
        await using var db = api.Contexto(empresa);
        return await db.Set<RachaDepartamento>().SingleOrDefaultAsync(ct);
    }

    private static async Task<List<OutboxMessage>> Correos(ApiDePrueba api, CancellationToken ct)
    {
        var todos = await M.CorreosAsync(api, ct);
        return todos.Where(c => M.Datos(c).GetProperty("plantilla").GetString() == AvisoRachaFallas.Plantilla).ToList();
    }

    private static async Task CorreoUnico(ApiDePrueba api, CancellationToken ct)
    {
        var correos = await Correos(api, ct);
        var correo = correos.Should().ContainSingle().Subject;
        var datos = M.Datos(correo);
        datos.GetProperty("canal").GetString().Should().Be(AvisoLoteTerminado.Canal);
        datos.GetProperty("destinatario").GetProperty("email").GetString().Should().Be(Soporte);
        datos.GetProperty("asunto").GetString().Should().Be("CUNDINAMARCA sumó cinco fallas seguidas");
        var html = datos.GetProperty("html").GetString()!;
        html.Should().Contain(FraseErrorPlaca.PortalFallo).And.Contain("LHQ479");
        html.Should().NotContain(Detalle).And.NotContain("http_status").And.NotContain(AvisoDeLaCompania);
        correo.Payload.Should().NotContain(AvisoDeLaCompania);
    }

    private static async Task<JsonDocument> Alertas(ApiDePrueba api, Guid empresa, CancellationToken ct)
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: [Permisos.AlertasVer])).GetAsync("/api/v1/impuestos/alertas", ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        return JsonDocument.Parse(cuerpo);
    }

    private static async Task<JsonElement> Ejecucion(ApiDePrueba api, string token, Guid? empresaDeConsulta, CancellationToken ct)
    {
        var consulta = empresaDeConsulta is { } id ? $"?empresa={id}" : string.Empty;
        using var r = await api.Cliente(token).GetAsync($"/api/v1/impuestos/liquidaciones/placas/LHQ479/ejecuciones{consulta}", ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        using var doc = JsonDocument.Parse(cuerpo);
        return doc.RootElement.GetProperty("items").EnumerateArray().Single().Clone();
    }
}

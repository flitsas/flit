using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// DP 2.0: para enviar cartas a una empresa le falta un texto aprobado, no tipologías. Lo dicen igual la lista de empresas y el Inicio
/// del SuperAdmin.
/// </summary>
public sealed class FaltanteTextoDpTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Base = "/api/v1/comparendos";
    private const string SinTexto = "Sin texto aprobado para las cartas";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private Task<int> TextoDeFlitAsync(EstadoTextoDp estado) =>
        api.EnDbAsync(db => db.TextosDpVersion.Where(v => v.TenantId == null).ExecuteUpdateAsync(u => u.SetProperty(v => v.Estado, estado), Ct));

    private Task<int> TextoPropioAsync(Guid empresa, EstadoTextoDp estado) => api.EnDbAsync(async db =>
    {
        db.TextosDpVersion.Add(new TextoDpVersion { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = estado, CreadoEn = api.Reloj.Ahora });
        return await db.SaveChangesAsync(Ct);
    });

    /// <summary>Con consultas, NIT vigilado, representante y correo para respuestas: solo puede faltarle lo de las cartas.</summary>
    private async Task<Guid> EmpresaAlDiaAsync(string numero, bool dp = true)
    {
        var empresa = await EmpresaAsync(api, dp: dp);
        await IngresarAsync(api, empresa, Item(numero));
        await RepresentanteDelNitAsync(api, api.Cliente(new UsuarioDePrueba(empresa, [Permisos.RepresentantesGestionar])), empresa, Ct);
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(c => c.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(c => c.CorreoRespuesta, "respuestas@empresa.test"), Ct));
        return empresa;
    }

    /// <summary>Lo que dicen las dos pantallas de la misma empresa.</summary>
    private async Task<(string Estado, string[] EnEmpresas, string[] EnInicio)> LeerAsync(Guid empresa)
    {
        var fila = (await Super.GetFromJsonAsync<JsonElement>($"{Base}/admin/empresas", Ct)).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == empresa);
        var inicio = (await Super.GetFromJsonAsync<JsonElement>($"{Base}/admin/resumen", Ct)).GetProperty("necesitanAlgo").EnumerateArray()
            .Where(e => e.GetProperty("empresaId").GetGuid() == empresa).SelectMany(e => e.GetProperty("motivos").EnumerateArray());
        return (fila.GetProperty("estadoConfiguracion").GetString()!, [.. fila.GetProperty("faltantes").EnumerateArray().Select(m => m.GetString()!)], [.. inicio.Select(m => m.GetString()!)]);
    }

    private async Task CompletaAsync(Guid empresa)
    {
        var (estado, enEmpresas, enInicio) = await LeerAsync(empresa);
        enEmpresas.Should().BeEmpty();
        enInicio.Should().BeEmpty();
        estado.Should().Be("Activa");
    }

    private async Task SinTextoAsync(Guid empresa)
    {
        var (estado, enEmpresas, enInicio) = await LeerAsync(empresa);
        enEmpresas.Should().Equal(SinTexto);
        enInicio.Should().Equal(SinTexto);
        estado.Should().Be("Pendiente");
    }

    [Fact(DisplayName = "Sin tipologías habilitadas pero con el texto de FLIT aprobado, a la empresa no le falta nada")]
    public async Task ConElTextoDeFlit()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await TextoDeFlitAsync(EstadoTextoDp.Aprobada);
        var empresa = await EmpresaAlDiaAsync("FALTANTE-1");
        (await api.EnDbAsync(db => db.TipologiasEmpresa.AnyAsync(t => t.TenantId == empresa, Ct))).Should().BeFalse();
        await CompletaAsync(empresa);
    }

    [Fact(DisplayName = "Con tipologías habilitadas pero solo borradores, queda pendiente: un borrador no sirve para enviar")]
    public async Task SoloBorradores()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await TextoDeFlitAsync(EstadoTextoDp.Borrador);
        var empresa = await EmpresaAlDiaAsync("FALTANTE-2");
        var da = await api.EnDbAsync(db => db.Tipologias.Where(t => t.Codigo == "DA").Select(t => t.Id).SingleAsync(Ct));
        (await Super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/tipologias/{da}", new { habilitada = true }, Ct)).EnsureSuccessStatusCode();
        await TextoPropioAsync(empresa, EstadoTextoDp.Borrador);
        await SinTextoAsync(empresa);
    }

    [Fact(DisplayName = "Con su propio texto aprobado no depende del de FLIT, y ese texto no le sirve a otra empresa")]
    public async Task ConSuPropioTexto()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await TextoDeFlitAsync(EstadoTextoDp.Borrador);
        var (propia, otra) = (await EmpresaAlDiaAsync("FALTANTE-3"), await EmpresaAlDiaAsync("FALTANTE-4"));
        await TextoPropioAsync(propia, EstadoTextoDp.Aprobada);
        await CompletaAsync(propia);
        await SinTextoAsync(otra);
    }

    [Fact(DisplayName = "Sin el módulo de derechos de petición no se le pide texto")]
    public async Task SinElModulo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await TextoDeFlitAsync(EstadoTextoDp.Borrador);
        await CompletaAsync(await EmpresaAlDiaAsync("FALTANTE-5", dp: false));
    }
}

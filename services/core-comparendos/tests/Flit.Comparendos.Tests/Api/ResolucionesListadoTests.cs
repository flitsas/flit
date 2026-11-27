using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>HU #14758: GET /api/v1/comparendos/comparendos/resoluciones, filtrado por NIT, con el permiso de la bandeja y paginado.</summary>
public sealed class ResolucionesListadoTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Ruta = "/api/v1/comparendos/comparendos/resoluciones";

    private static ItemFuente Item(string comparendo, string resolucion, decimal total) => new()
    {
        Numero = comparendo,
        Placa = "ABC123",
        FechaImposicion = new DateOnly(2016, 7, 31),
        ValorTotal = total,
        EstadoFuente = "Cobro coactivo",
        Secretaria = "SECRETARIA DISTRITAL DE MOVILIDAD DE BOGOTA",
        NumeroResolucion = resolucion,
        TipoResolucion = "1",
        FechaResolucion = new DateOnly(2016, 8, 7),
    };

    private async Task AgregarNit(Guid empresa, string nit)
    {
        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]))
            .PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }, TestContext.Current.CancellationToken);
        r.EnsureSuccessStatusCode();
    }

    private HttpClient Lector(Guid empresa) => api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer]));

    private static async Task<JsonElement> Leer(HttpResponseMessage r)
    {
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return await r.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    private async Task<Guid> EmpresaConDosNits(string nitA, string nitB, int deA = 1, int deB = 1)
    {
        var empresa = Guid.NewGuid();
        await AgregarNit(empresa, nitA);
        await AgregarNit(empresa, nitB);
        api.Fuente.Respuestas[$"SimitNit:{nitA}"] = () => RespuestaFuente.Exitosa([.. Enumerable.Range(1, deA).Select(i => Item($"A-{nitA}-{i}", $"{nitA}{i}", 1000m * i))]);
        api.Fuente.Respuestas[$"SimitNit:{nitB}"] = () => RespuestaFuente.Exitosa([.. Enumerable.Range(1, deB).Select(i => Item($"B-{nitB}-{i}", $"{nitB}{i}", 50m * i))]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        return empresa;
    }

    [Fact]
    public async Task HU14758_AC1_FiltroPorNit_SoloLasDeEseNit_ConIdNumeroYConSinDigito()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConDosNits("900142001", "900142002", 2, 1);
        var cliente = Lector(empresa);

        var todas = await Leer(await cliente.GetAsync(Ruta, TestContext.Current.CancellationToken));
        todas.GetProperty("total").GetInt32().Should().Be(3);

        var deA = await Leer(await cliente.GetAsync($"{Ruta}?nit=900142001", TestContext.Current.CancellationToken));
        deA.GetProperty("total").GetInt32().Should().Be(2);
        deA.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("nit").GetString()).Should().OnlyContain(n => n == "900142001");

        var dv = Nit.Variantes("900142001")[1][^1];
        foreach (var forma in new[] { $"900142001-{dv}", Nit.Variantes("900142001")[1] })
            (await Leer(await cliente.GetAsync($"{Ruta}?nit={forma}", TestContext.Current.CancellationToken))).GetProperty("total").GetInt32().Should().Be(2, forma);
        (await Leer(await cliente.GetAsync($"{Ruta}?nit=abc", TestContext.Current.CancellationToken))).GetProperty("total").GetInt32().Should().Be(0);

        var id = await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa && n.NumeroBase == "900142002").Select(n => n.Id).SingleAsync());
        var deB = await Leer(await cliente.GetAsync($"{Ruta}?nit={id}", TestContext.Current.CancellationToken));
        var fila = deB.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        (fila.GetProperty("numero").GetString(), fila.GetProperty("nit").GetString(), fila.GetProperty("tipo").GetString(), fila.GetProperty("fechaResolucion").GetString(),
            fila.GetProperty("valorTotal").GetDecimal(), fila.GetProperty("numeroComparendo").GetString(), fila.GetProperty("estadoFuente").GetString())
            .Should().Be(("9001420021", "900142002", "1", "2016-08-07", 50m, "B-900142002-1", "Cobro coactivo"));
        fila.GetProperty("comparendoId").GetGuid().Should().NotBeEmpty();
    }

    [Fact]
    public async Task HU14758_AC2_SinPermisoDeVerComparendos_Da403()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sin = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.MonitoreoVer]));
        (await sin.GetAsync(Ruta, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task HU14758_AC3_Paginacion_TraeLaPaginaPedida_YElTotal_YNoVeLasDeOtraEmpresa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConDosNits("900143001", "900143002", 12, 1);
        var otra = await EmpresaConDosNits("900143003", "900143004");
        var cliente = Lector(empresa);

        var p1 = await Leer(await cliente.GetAsync($"{Ruta}?tamano=10", TestContext.Current.CancellationToken));
        (p1.GetProperty("total").GetInt32(), p1.GetProperty("items").GetArrayLength(), p1.GetProperty("paginaActual").GetInt32(), p1.GetProperty("tamanoPagina").GetInt32()).Should().Be((13, 10, 1, 10));
        var p2 = await Leer(await cliente.GetAsync($"{Ruta}?tamano=10&pagina=2", TestContext.Current.CancellationToken));
        (p2.GetProperty("total").GetInt32(), p2.GetProperty("items").GetArrayLength(), p2.GetProperty("paginaActual").GetInt32()).Should().Be((13, 3, 2));
        var ids = p1.GetProperty("items").EnumerateArray().Concat(p2.GetProperty("items").EnumerateArray()).Select(i => i.GetProperty("id").GetGuid()).ToList();
        ids.Should().OnlyHaveUniqueItems().And.HaveCount(13);

        (await Leer(await cliente.GetAsync($"{Ruta}?tamano=7", TestContext.Current.CancellationToken))).GetProperty("tamanoPagina").GetInt32().Should().Be(10, "solo 10, 20, 30 o 50");
        (await Leer(await Lector(otra).GetAsync(Ruta, TestContext.Current.CancellationToken))).GetProperty("total").GetInt32().Should().Be(2, "cada empresa ve solo las suyas");
    }
}

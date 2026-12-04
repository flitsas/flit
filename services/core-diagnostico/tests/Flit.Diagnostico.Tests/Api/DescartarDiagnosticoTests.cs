using System.Net;
using System.Net.Http.Json;
using Flit.Diagnostico.Api.Modulos.Configuracion;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Diagnosticos;
using Flit.Diagnostico.Tests.Aislamiento;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Diagnostico.Tests.Configuracion.ConfiguracionOperativaTests;

namespace Flit.Diagnostico.Tests.Api;

/// <summary>
/// DELETE /diagnosticos/{id}: un lote CREADO sin vehículos sale del listado. 404 entre compañías. 409 si ya no está en CREADO.
/// </summary>
public sealed class DescartarDiagnosticoTests
{
    [Fact]
    public async Task Quita_la_cabecera_CREADO_y_su_historial()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresas = DosEmpresas.En(api);
        await SembrarAsync(empresas.A, new ConfiguracionEmpresa { FuentesHabilitadas = [Fuente.Runt], FuentesPorDefecto = [Fuente.Runt], LimiteVehiculosLote = 5 }, ct);

        var creado = await api.Cliente(Cabeceras.TokenUsuario(api, empresas.A.Id)).PostAsync(
            Cabeceras.Ruta, Cuerpo(Cabeceras.Json("MAS-02 límite 6 placas", "SIMPLE", null, ["RUNT"])), ct);
        var id = (await creado.Content.ReadFromJsonAsync<JsonId>(ct))!.Id;

        var borrado = await api.Cliente(Cabeceras.TokenUsuario(api, empresas.A.Id)).DeleteAsync($"{Cabeceras.Ruta}/{id}", ct);
        borrado.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Cabeceras.ContarAsync(api, empresas.A.Id, ct)).Should().Be(0);
        await using var db = DosEmpresas.Contexto(api.BaseDeDatos, empresas.A.Id);
        (await db.Set<HistorialEstadoDiagnostico>().CountAsync(h => h.DiagnosticoId == id, ct)).Should().Be(0);
    }

    [Fact]
    public async Task Otra_compania_recibe_404_y_el_lote_sigue()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresas = DosEmpresas.En(api);
        await SembrarAsync(empresas.A, new ConfiguracionEmpresa { FuentesHabilitadas = [Fuente.Runt], FuentesPorDefecto = [Fuente.Runt], LimiteVehiculosLote = 5 }, ct);

        var creado = await api.Cliente(Cabeceras.TokenUsuario(api, empresas.A.Id)).PostAsync(
            Cabeceras.Ruta, Cuerpo(Cabeceras.Json("Lote A", "SIMPLE", null, ["RUNT"])), ct);
        var id = (await creado.Content.ReadFromJsonAsync<JsonId>(ct))!.Id;

        var ajeno = await api.Cliente(Cabeceras.TokenUsuario(api, empresas.B.Id)).DeleteAsync($"{Cabeceras.Ruta}/{id}", ct);
        ajeno.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Cabeceras.LeerAsync(api, empresas.A.Id, id, ct)).Estado.Should().Be(EstadoDiagnostico.Creado);
    }

    [Fact]
    public async Task Un_lote_en_proceso_responde_409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresas = DosEmpresas.En(api);
        await SembrarAsync(empresas.A, new ConfiguracionEmpresa { FuentesHabilitadas = [Fuente.Runt], FuentesPorDefecto = [Fuente.Runt], LimiteVehiculosLote = 5 }, ct);

        var creado = await api.Cliente(Cabeceras.TokenUsuario(api, empresas.A.Id)).PostAsync(
            Cabeceras.Ruta, Cuerpo(Cabeceras.Json("Lote lanzado", "SIMPLE", null, ["RUNT"])), ct);
        var id = (await creado.Content.ReadFromJsonAsync<JsonId>(ct))!.Id;
        await using (var db = DosEmpresas.Contexto(api.BaseDeDatos, empresas.A.Id))
        {
            var cabecera = await db.Set<CabeceraDiagnostico>().SingleAsync(c => c.Id == id, ct);
            cabecera.Estado = EstadoDiagnostico.EnProceso;
            await db.SaveChangesAsync(ct);
        }

        var respuesta = await api.Cliente(Cabeceras.TokenUsuario(api, empresas.A.Id)).DeleteAsync($"{Cabeceras.Ruta}/{id}", ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await respuesta.Content.ReadAsStringAsync(ct)).Should().Contain(ServicioCabecera.CodigoNoDescartable);
        (await Cabeceras.LeerAsync(api, empresas.A.Id, id, ct)).Estado.Should().Be(EstadoDiagnostico.EnProceso);
    }

    private static StringContent Cuerpo(string json) => new(json, System.Text.Encoding.UTF8, "application/json");

    private sealed record JsonId([property: System.Text.Json.Serialization.JsonPropertyName("id")] Guid Id);
}

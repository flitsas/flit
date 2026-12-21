using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15205 — la consulta responde los códigos de error que anuncia el contrato del servicio.</summary>
public sealed class CodigosErrorConsultaTests : BaseConsulta
{
    private static async Task<(int Estado, JsonObject Cuerpo)> EnHttpAsync(RespuestaConsulta r)
    {
        await using var servicios = new ServiceCollection().AddLogging().BuildServiceProvider();
        using var salida = new MemoryStream();
        var http = new DefaultHttpContext { RequestServices = servicios };
        http.Response.Body = salida;
        await ConsultasEndpoints.ResponderConsulta(r).ExecuteAsync(http);
        return (http.Response.StatusCode, JsonNode.Parse(salida.ToArray())!.AsObject());
    }

    private async Task<(int Estado, JsonObject Cuerpo)> ConsultarHttpAsync(Guid tenant, string dato = "DATO-FICTICIO-001") =>
        await EnHttpAsync(await ConsultarAsync(tenant, dato));

    private async Task PrepararAsync(long cupo = 10)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo);
    }

    [Fact]
    public async Task FaltaElDato_400ConDatoRequerido_YElMismoMensaje()
    {
        await PrepararAsync();

        var (estado, cuerpo) = await ConsultarHttpAsync(Semilla.ClienteA, dato: "   ");

        estado.Should().Be(400);
        cuerpo["codigo"]!.GetValue<string>().Should().Be("dato_requerido");
        cuerpo["mensaje"]!.GetValue<string>().Should().StartWith("Indique el dato a consultar");
        Proveedor.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task Otro400QueNoEsPorElDato_NoLlevaCodigo()
    {
        await PrepararAsync();

        var (estado, cuerpo) = await EnHttpAsync(await ConsultarAsync(Semilla.ClienteA, origen: "otro"));

        estado.Should().Be(400);
        cuerpo.ContainsKey("codigo").Should().BeFalse();
    }

    [Fact]
    public async Task SinHabilitacion_404ConNoHabilitado()
    {
        await PrepararAsync();

        var (estado, cuerpo) = await ConsultarHttpAsync(Semilla.ClienteB);

        estado.Should().Be(404);
        cuerpo["codigo"]!.GetValue<string>().Should().Be("no_habilitado");
        cuerpo["mensaje"]!.GetValue<string>().Should().Be("El servicio no está habilitado para su compañía.");
    }

    [Fact]
    public async Task ProveedorFalla_502ConProveedorNoResponde_SinDescontarCupo()
    {
        await PrepararAsync();
        Proveedor.Respuesta = new RespuestaProveedor(false, null, 500);

        var (estado, cuerpo) = await ConsultarHttpAsync(Semilla.ClienteA);

        estado.Should().Be(502);
        cuerpo["codigo"]!.GetValue<string>().Should().Be("proveedor_no_responde");
        cuerpo["cupoRestante"]!.GetValue<long>().Should().Be(10);
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, TestContext.Current.CancellationToken)).Consumido.Should().Be(0);
    }

    [Fact]
    public async Task LaExitosa_NoCambia()
    {
        await PrepararAsync();

        var (estado, cuerpo) = await ConsultarHttpAsync(Semilla.ClienteA);

        estado.Should().Be(200);
        cuerpo.Select(p => p.Key).Should().BeEquivalentTo("mensaje", "cupoRestante", "datos");
    }

    /// <summary>El 401 no lo emite core-iruc sino la fachada de core-api, por eso no se compara aquí.</summary>
    [Fact]
    public async Task CadaErrorDelContrato_SaleDeLaConsultaConElMismoEstado()
    {
        await PrepararAsync(cupo: 1);
        var anunciados = JsonNode.Parse(GeneradorContrato.Teorico(Semilla.Servicio, [], []))!["errores"]!.AsArray()
            .Select(e => (Estado: e!["estado"]!.GetValue<int>(), Codigo: e["codigo"]!.GetValue<string>()))
            .Where(e => e.Estado != 401).ToList();

        var reales = new List<(int Estado, string Codigo)>();
        void Anotar((int Estado, JsonObject Cuerpo) r) => reales.Add((r.Estado, r.Cuerpo["codigo"]!.GetValue<string>()));
        Anotar(await ConsultarHttpAsync(Semilla.ClienteA, dato: ""));
        Anotar(await ConsultarHttpAsync(Semilla.ClienteB));
        await ConsultarHttpAsync(Semilla.ClienteA); // gasta el único cupo
        Anotar(await ConsultarHttpAsync(Semilla.ClienteA));
        await using (var db = NuevoContexto())
            (await Habilitaciones(db).RecargarAsync(
                db.Habilitaciones.Single().Id, new RecargarSolicitud { Valor = 900m, Destinatarios = ["contacto@cliente.test"] }, "admin-1", CancellationToken.None)).Estado.Should().Be(EstadoOperacion.Ok);
        Proveedor.Lanza = new HttpRequestException("sin respuesta");
        Anotar(await ConsultarHttpAsync(Semilla.ClienteA));

        reales.Should().BeEquivalentTo(anunciados);
    }
}

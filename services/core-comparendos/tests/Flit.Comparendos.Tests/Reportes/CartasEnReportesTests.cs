using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using Flit.Comparendos.Tests.Buzon;
using Flit.Comparendos.Tests.InformeGerencial;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Reportes;

/// <summary>DP 2.0 (S3.6): los reportes cuentan comparendos y, al lado, cartas. Insistir no cuenta como otro envío.</summary>
public sealed class CartasEnReportesTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private const string Octubre = "desde=2026-10-01&hasta=2026-10-31", Noviembre = "desde=2026-11-01&hasta=2026-11-30";

    /// <summary>Una carta de tres comparendos del 9 de octubre, insistida el 5 de noviembre: uno contestado a favor el 20, otro sin fondo y otro esperando.</summary>
    private async Task<(Guid Empresa, HttpClient Cliente)> InsistidaAsync(string prefijo)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, 3);
        (await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/capacidades", new
        {
            hasRightPetitionModule = true, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = true,
            tipoIntegracionConductor = "Manual", conjuntoPlantillas = "Flit", requiereRepresentanteLegal = true,
        }, Ct)).EnsureSuccessStatusCode();
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        await InsistenciaDePrueba.EnviadaAsync(Api, id, Buzon);
        Api.Reloj.Hoy(new DateOnly(2026, 11, 25));
        async Task ResponderAsync(Guid comparendo, EstadoDp estado, SentidoRespuestaOt sentido) => await Api.EnDbAsync(async db =>
        {
            await db.Comparendos.Where(c => c.Id == comparendo).ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoGestion, EstadoGestion.RespuestaOt), Ct);
            return await db.DerechosPeticion.Where(d => d.ComparendoId == comparendo).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, estado).SetProperty(d => d.RespuestaSentido, sentido)
                .SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.Operador).SetProperty(d => d.RespuestaFecha, new DateOnly(2026, 11, 20)), Ct);
        });
        await ResponderAsync(ids[0], EstadoDp.Respondido, SentidoRespuestaOt.Favorable);
        await ResponderAsync(ids[1], EstadoDp.Enviado, SentidoRespuestaOt.SinFondo);
        return (empresa, Api.Cliente(new UsuarioDePrueba(empresa, [.. Operador, Permisos.ReportesVer, Permisos.ProductividadVer])));
    }

    private static Task<JsonElement> LeerAsync(HttpClient cliente, string ruta) => cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/{ruta}", Ct);

    private static int N(JsonElement e, string campo) => e.GetProperty(campo).GetInt32();

    [Fact]
    public async Task ElEnvioCuentaEnElMesDeLaCarta_YLaRespuestaTardiaNoSaleATiempo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente) = await InsistidaAsync("REPDP");

        var octubre = (await LeerAsync(cliente, $"reportes/dp?{Octubre}")).GetProperty("dp");
        (N(octubre, "enviados"), N(octubre, "cartas")).Should().Be((3, 1));
        var organismo = octubre.GetProperty("porOrganismo")[0];
        (N(organismo, "enviados"), N(organismo, "cartas"), N(organismo, "sinRespuesta")).Should().Be((3, 1, 2), "sin fondo sigue esperando");
        octubre.GetProperty("porInfraccion")[0].GetProperty("cartas").ValueKind.Should().Be(JsonValueKind.Null);
        N(octubre, "totalVencidos").Should().Be(0, "corre el plazo de la insistencia");

        var noviembre = (await LeerAsync(cliente, $"reportes/dp?{Noviembre}")).GetProperty("dp");
        (N(noviembre, "enviados"), N(noviembre, "cartas"), N(noviembre, "favorables")).Should().Be((0, 0, 1));
        noviembre.GetProperty("porOrganismo")[0].GetProperty("diasPromedio").GetDecimal().Should().Be(42);
        noviembre.GetProperty("positivos")[0].GetProperty("fechaRadicacion").GetString().Should().Be("2026-10-09");

        var gerente = await LeerAsync(cliente, $"reportes/gerente/dp?{Noviembre}");
        (N(gerente, "respondidos"), N(gerente, "aTiempo")).Should().Be((1, 0), "contestó después del plazo de la carta");
        (await LeerAsync(cliente, $"reportes/gerente/dp?{Octubre}")).GetProperty("tipologias").EnumerateArray().Sum(t => N(t, "enviados")).Should().Be(3);

        var consolidado = (await LeerAsync(Super, $"reportes/dp?{Octubre}")).GetProperty("dp").GetProperty("consolidado").EnumerateArray().Single(c => c.GetProperty("empresaId").GetGuid() == empresa);
        (N(consolidado, "enviados"), N(consolidado, "cartas")).Should().Be((3, 1));

        // Ya vencida la insistencia, el listado de vencidos cuenta desde su plazo.
        Api.Reloj.Hoy(new DateOnly(2026, 11, 30));
        var vencidos = (await LeerAsync(cliente, $"reportes/dp?{Noviembre}")).GetProperty("dp").GetProperty("vencidos").EnumerateArray().ToList();
        vencidos.Select(v => (v.GetProperty("fechaRadicacion").GetString(), v.GetProperty("fechaLimite").GetString(), N(v, "diasVencido"))).Should().Equal(("2026-10-09", "2026-11-27", 3), ("2026-10-09", "2026-11-27", 3));
    }

    [Fact]
    public async Task LaOperacion_LaProductividadYElResumenPorCorreo_DicenEnCuantasCartas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente) = await InsistidaAsync("REPOP");

        var operacion = (await LeerAsync(cliente, "comparendos/operacion")).GetProperty("operacion");
        var pasos = operacion.GetProperty("gestion").GetProperty("pasos").EnumerateArray().Select(p => (p.GetProperty("estadoProceso").GetString(), N(p, "cantidad"))).ToList();
        pasos.Should().Equal(("SinProcesar", 0), ("DerechoPeticion", 1), ("RespuestaDesfavorable", 0), ("RespuestaFavorable", 1), ("RespuestaPorConfirmar", 0), ("RespuestaSinFondo", 1));
        var organismo = operacion.GetProperty("dpPorOrganismo")[0];
        (N(organismo, "enviados"), N(organismo, "cartas"), N(organismo, "respondidos")).Should().Be((3, 1, 1));

        async Task<(int Dps, int Cartas, int Gestionados)> ProductividadAsync(string periodo)
        {
            var filas = (await LeerAsync(cliente, $"reportes/productividad?{periodo}")).GetProperty("filas").EnumerateArray().ToList();
            return (filas.Sum(f => N(f, "dpEnviados")), filas.Sum(f => N(f, "cartasEnviadas")), filas.Sum(f => N(f, "gestionados")));
        }

        (await ProductividadAsync(Octubre)).Should().Be((3, 1, 3));
        (await ProductividadAsync(Noviembre)).Should().Be((0, 0, 0));

        await using var scope = Api.App.Services.CreateAsyncScope();
        var reportes = scope.ServiceProvider.GetRequiredService<ServicioReportes>();
        var serie = (await reportes.SerieAsync(new Alcance(empresa, null, new(2026, 10, 1), new(2026, 10, 31)), Ct)).Where(p => p.DpEnviados > 0).Select(p => (p.Periodo, p.DpEnviados));
        serie.Should().Equal(("2026-10", 3));
        (await scope.ServiceProvider.GetServices<IEjecutorTrabajo>().OfType<ReportesAutomaticos>().Single().ArmarAsync(new Alcance(empresa, null, new(2026, 10, 1), new(2026, 10, 31)), "Gestora", false, Ct)).Should().Contain("3, en 1 carta");
    }

    [Theory]
    [InlineData(4, "29 derechos de petición enviados en 4 cartas, con una tasa")]
    [InlineData(1, "29 derechos de petición enviados en 1 carta, con una tasa")]
    [InlineData(29, "29 derechos de petición enviados, con una tasa")]
    public void ElInformeGerencial_DiceLasCartas_SiSonMenosQueLosEnviados(int cartas, string esperado)
    {
        var datos = InformeGerencialPdfTests.Ejemplo();
        InformeGerencialConstructor.Construir(datos with { Dp = datos.Dp with { Cartas = cartas } }).LecturaJuridica.Should().Contain(esperado);
    }
}

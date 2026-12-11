using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.InformeGerencial;

/// <summary>
/// HU #14985 — el cierre semanal y mensual (<see cref="ReportesAutomaticos"/>) lleva adjunto el informe gerencial del mismo periodo
/// y de toda la empresa; si el informe falla, el correo sale igual y sin adjunto; un cierre no sale (ni se genera) dos veces el
/// mismo día. El informe se reemplaza por el generador de verdad con los datos de ejemplo: los métodos de S1 se prueban al integrar.
/// </summary>
public sealed class InformeGerencialCierreTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private async Task<Guid> EmpresaConDestinatariosAsync()
    {
        var empresa = await EmpresaAsync(api, reportes: true);
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == empresa)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.DestinatariosReportes, ["gerencia@cliente.test"]), TestContext.Current.CancellationToken));
        return empresa;
    }

    private async Task CorrerAsync(Guid empresa, TipoTrabajo tipo, Func<Alcance, CancellationToken, Task<(byte[] Pdf, string Archivo)>> informe)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var ejecutor = scope.ServiceProvider.GetServices<IEjecutorTrabajo>().OfType<ReportesAutomaticos>().Single();
        ejecutor.GenerarInforme = informe;
        await ejecutor.EjecutarAsync(new SolicitudTrabajo(tipo, Disparo.Programado, empresa), CancellationToken.None);
    }

    private Task<List<(string Nombre, Guid Comunicacion)>> AdjuntosAsync(Guid empresa, TipoComunicacion tipo) =>
        api.EnDbAsync(db => (from c in db.Comunicaciones
                             join a in db.ComunicacionAdjuntos on c.Id equals a.ComunicacionId
                             where c.TenantId == empresa && c.Tipo == tipo
                             select new { a.Nombre, c.Id }).ToListAsync(TestContext.Current.CancellationToken))
            .ContinueWith(t => t.Result.Select(x => (x.Nombre, x.Id)).ToList(), TaskScheduler.Default);

    private static Func<Alcance, CancellationToken, Task<(byte[] Pdf, string Archivo)>> Ejemplo(List<Alcance> pedidos) =>
        (a, _) =>
        {
            pedidos.Add(a);
            var datos = InformeGerencialPdfTests.Ejemplo() with { Desde = a.Desde, Hasta = a.Hasta, Nit = null };
            return Task.FromResult((new InformeGerencialPdfGenerador().Generar(InformeGerencialConstructor.Construir(datos)),
                InformeGerencialServicio.NombreArchivo("Gestora de prueba", a.Desde, a.Hasta)));
        };

    [Fact]
    public async Task Semanal_y_mensual_llevan_el_informe_del_mismo_periodo_de_toda_la_empresa_y_no_se_repiten()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9)); // viernes
        var empresa = await EmpresaConDestinatariosAsync();
        var pedidos = new List<Alcance>();

        await CorrerAsync(empresa, TipoTrabajo.ReporteSemanal, Ejemplo(pedidos));
        await CorrerAsync(empresa, TipoTrabajo.ReporteSemanal, Ejemplo(pedidos));
        await CorrerAsync(empresa, TipoTrabajo.ReporteMensual, Ejemplo(pedidos));

        pedidos.Should().Equal(
            [new Alcance(empresa, null, new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 9)), new Alcance(empresa, null, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 9))],
            "el segundo cierre semanal del día no sale y tampoco genera otro informe");
        (await AdjuntosAsync(empresa, TipoComunicacion.ReporteSemanal)).Should().ContainSingle()
            .Which.Nombre.Should().Be("informe-gerencial-gestora-de-prueba-2026-10-05-2026-10-09.pdf");
        (await AdjuntosAsync(empresa, TipoComunicacion.ReporteMensual)).Should().ContainSingle()
            .Which.Nombre.Should().Be("informe-gerencial-gestora-de-prueba-2026-10-01-2026-10-09.pdf");
        var correo = await api.EnDbAsync(db => db.Comunicaciones.SingleAsync(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.ReporteSemanal, ct));
        correo.Destinatarios.Should().Contain("gerencia@cliente.test");
    }

    [Fact]
    public async Task Si_el_informe_falla_el_cierre_sale_igual_sin_adjunto()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaConDestinatariosAsync();

        await CorrerAsync(empresa, TipoTrabajo.ReporteSemanal, (_, _) => throw new InvalidOperationException("fallo de prueba"));

        var correos = await api.EnDbAsync(db => db.Comunicaciones.Where(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.ReporteSemanal).ToListAsync(ct));
        correos.Should().ContainSingle("el cierre no se pierde por el PDF").Which.Destinatarios.Should().Contain("gerencia@cliente.test");
        (await AdjuntosAsync(empresa, TipoComunicacion.ReporteSemanal)).Should().BeEmpty();
    }
}

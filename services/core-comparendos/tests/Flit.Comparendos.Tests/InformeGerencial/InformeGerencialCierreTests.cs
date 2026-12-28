using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.InformeGerencial;

/// <summary>
/// HU #14985 — el cierre semanal y mensual (<see cref="ReportesAutomaticos"/>) lleva adjunto el informe gerencial del mismo periodo
/// y de toda la empresa; si el informe falla, el correo sale igual y sin adjunto; un cierre no sale (ni se genera) dos veces el
/// mismo día. Las primeras pruebas reemplazan el informe por el generador con datos de ejemplo; la de Renting usa el informe de verdad.
/// </summary>
public sealed class InformeGerencialCierreTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private async Task<Guid> EmpresaConDestinatariosAsync(bool renting = false)
    {
        var empresa = await EmpresaAsync(api, reportes: true, conjunto: renting ? "Renting" : "Flit");
        if (renting)
        {
            // HU #13882: el conjunto sale del enrutamiento de Trámites; «API Renting cliente» es Renting (como en AutorizacionMembreteTests).
            api.Empresas.Agregar(empresa, "Renting Colombia S.A.S", Flit.Comparendos.Api.Plataforma.CanalDeTramites.NitRenting, CanalCorreo.EmpresaApi);
            api.App.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove(Flit.Comparendos.Api.Plataforma.CanalDeTramites.ClaveCache);
        }

        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == empresa)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.DestinatariosReportes, ["gerencia@cliente.test"]), TestContext.Current.CancellationToken));
        return empresa;
    }

    private async Task CorrerAsync(Guid empresa, TipoTrabajo tipo, Func<Alcance, CancellationToken, Task<(byte[] Pdf, string Archivo)>>? informe)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var ejecutor = scope.ServiceProvider.GetServices<IEjecutorTrabajo>().OfType<ReportesAutomaticos>().Single();
        if (informe is not null)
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

    [Fact]
    public async Task Renting_de_punta_a_punta_el_cierre_lleva_el_informe_real_en_A4_sin_rastro_de_FLIT()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaConDestinatariosAsync(renting: true);
        await IngresarAsync(api, empresa, Item("92000001", placa: "GZL987"), Item("92000002", placa: "LLX518", valor: 900_000m));

        await CorrerAsync(empresa, TipoTrabajo.ReporteSemanal, informe: null); // el informe real: los métodos de S1 sobre la base

        // Con adjunto no pasó por el camino de fallo (el que escribe «El cierre sale sin el informe gerencial…» en el log).
        var adjunto = (await AdjuntosAsync(empresa, TipoComunicacion.ReporteSemanal)).Should().ContainSingle().Subject;
        adjunto.Nombre.Should().MatchRegex("^informe-gerencial-[a-z0-9-]+-2026-10-05-2026-10-09\\.pdf$");
        var pdf = await api.EnDbAsync(async db =>
        {
            var archivo = await (from a in db.ComunicacionAdjuntos
                                 join f in db.Archivos on a.ArchivoId equals f.Id
                                 where a.ComunicacionId == adjunto.Comunicacion
                                 select f).SingleAsync(ct);
            archivo.ContentType.Should().Be("application/pdf");
            await using var scope = api.App.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Infraestructura.Archivos.IAlmacenArchivos>().LeerAsync(archivo.Referencia, ct);
        });
        pdf.Should().NotBeNull();
        if (pdf is null)
            return;
        pdf.Take(4).Should().Equal(0x25, 0x50, 0x44, 0x46);
        System.Text.Encoding.Latin1.GetString(pdf).Should().MatchRegex(@"/MediaBox\s*\[\s*0\s+0\s+595(\.\d+)?\s+842(\.\d+)?", "el membrete de Renting es A4");
        if (InformeGerencialPdfTests.Pdftotext(pdf) is { } texto)
            texto.Should().NotContainEquivalentOf("flit").And.Contain("5 al 9 de octubre de 2026")
                .And.Contain("tiene 2 comparendos pendientes en 2 vehículos", "la cartera es «a hoy»; las tablas del periodo de la semana van con su frase de vacío");
    }

    /// <summary>
    /// REX, bloqueante 1: la cartera del informe es «a hoy». En un cierre semanal con todo lo pendiente impuesto (e ingresado) antes
    /// del lunes, las placas, las infracciones y el calendario no salen vacíos, y «Nuevos en 30 días» es la cifra de 30 días del Inicio.
    /// </summary>
    [Fact]
    public async Task Cierre_semanal_la_cartera_es_a_hoy_aunque_lo_pendiente_sea_anterior_al_lunes()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        api.Reloj.Hoy(new DateOnly(2026, 10, 9)); // viernes: el cierre semanal va del lunes 5 al viernes 9
        var empresa = await EmpresaConDestinatariosAsync();
        // Impuestos hace casi un año y notificados: caducan dentro de los próximos seis meses (el calendario no queda vacío).
        var viejo = new DateOnly(2025, 11, 20);
        await IngresarAsync(api, empresa,
            Item("93000001", placa: "QWE111", notificacion: viejo.AddDays(5)) with { FechaImposicion = viejo },
            Item("93000002", placa: "QWE111", notificacion: viejo.AddDays(5)) with { FechaImposicion = viejo },
            Item("93000003", placa: "RTY222", notificacion: viejo.AddDays(5)) with { FechaImposicion = viejo });
        // Ingresados hace 14 días: entran en «Nuevos en 30 días», pero no en la semana del cierre.
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.CreadoEn, new DateTimeOffset(2026, 9, 25, 15, 0, 0, TimeSpan.Zero)), ct));
        var inicio = await api.Cliente(new UsuarioDePrueba(empresa, [Flit.Comparendos.Api.Plataforma.Permisos.BandejaVer]))
            .GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/comparendos/comparendos/operacion", ct);
        var nuevos30 = inicio.GetProperty("operacion").GetProperty("resumen").GetProperty("nuevos30").GetInt32();
        nuevos30.Should().Be(3);
        byte[]? pdf = null;

        await CorrerAsync(empresa, TipoTrabajo.ReporteSemanal, async (a, c) =>
        {
            await using var scope = api.App.Services.CreateAsyncScope();
            var r = await new InformeGerencialServicio(scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>(),
                scope.ServiceProvider.GetRequiredService<ServicioReportes>(), scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Modulos.Bandeja.ConsultaBandeja>(),
                scope.ServiceProvider.GetRequiredService<IMarcaEmpresa>(), scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Plataforma.Reloj>()).GenerarAsync(a, c);
            pdf = r.Pdf;
            return r;
        });

        pdf.Should().NotBeNull();
        var datos = InformeGerencialConstructor.Construir(await LeerAsync(empresa, new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 9)));
        datos.Placas.Filas.Select(f => f[0]).Should().Equal("QWE111", "RTY222");
        datos.Infracciones.Filas.Should().ContainSingle().Which[0].Should().StartWith("C29");
        datos.Calendario.Should().NotBeEmpty();
        datos.Indicadores.Single(i => i.Etiqueta == "Nuevos en 30 días").Valor.Should().Be(nuevos30.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (pdf is not null && InformeGerencialPdfTests.Pdftotext(pdf) is { } texto)
        {
            var plano = System.Text.RegularExpressions.Regex.Replace(texto, @"\s+", " ");
            plano.Should().Contain("QWE111").And.Contain("A hoy, ordenadas por valor pendiente.")
                .And.NotContain(InformeGerencialConstructor.SinPlacas).And.NotContain(InformeGerencialConstructor.SinInfracciones).And.NotContain(InformeGerencialConstructor.SinCalendario);
        }
    }

    private async Task<InformeGerencialDatos> LeerAsync(Guid empresa, DateOnly desde, DateOnly hasta)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        return await new InformeGerencialServicio(sp.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>(), sp.GetRequiredService<ServicioReportes>(),
            sp.GetRequiredService<Flit.Comparendos.Api.Modulos.Bandeja.ConsultaBandeja>(), sp.GetRequiredService<IMarcaEmpresa>(), sp.GetRequiredService<Flit.Comparendos.Api.Plataforma.Reloj>())
            .LeerAsync(new Alcance(empresa, null, desde, hasta), TestContext.Current.CancellationToken);
    }
}

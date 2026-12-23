using System.IO.Compression;
using System.Net;
using Flit.Impuestos.Api.Infraestructura.Excel;
using Flit.Impuestos.Api.Modulos.Reportes;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E14, D15) — exportación de los reportes de flota: Excel en streaming de hasta 50.000 filas por archivo; por encima, un
/// .zip nombrado con el id de exportación con las partes «parte i de N» y las mismas columnas; PDF hasta 1.000 filas con el literal
/// «El PDF admite hasta 1.000 filas. Usa Excel.».
/// </summary>
/// <example>
/// <code>
/// var archivo = ExportacionFlota.Excel("flota-pagos", columnas, filas, id);
/// </code>
/// </example>
public sealed class ExportacionFlotaTests
{
    private static readonly ColumnaReporteDto[] Columnas = [new("placa", "Placa"), new("vigencia", "Vigencia"), new("pagado", "Pagado")];

    private static IEnumerable<CeldaReporte[]> Filas(int n)
    {
        for (var i = 0; i < n; i++)
            yield return [new CeldaReporte($"P{i:D6}"), new CeldaReporte("2026", 2026m), new CeldaReporte("Sin dato")];
    }

    [Fact]
    public void E14_hasta_50000_filas_un_solo_xlsx()
    {
        var archivo = ExportacionFlota.Excel("flota-liquidaciones", Columnas, Filas(35_000), 35_000, Guid.NewGuid(), TestContext.Current.CancellationToken);

        archivo.ContentType.Should().Be(ExcelReporte.ContentType);
        archivo.Nombre.Should().EndWith(".xlsx");
        LectorXlsx.Leer(archivo.Contenido, 60_000)!.Filas.Should().HaveCount(35_000);
    }

    [Fact]
    public void E14_mas_de_50000_filas_se_parte_en_un_zip_con_el_id()
    {
        var id = Guid.NewGuid();

        var archivo = ExportacionFlota.Excel("flota-pagos", Columnas, Filas(120_000), 120_000, id, TestContext.Current.CancellationToken);

        archivo.ContentType.Should().Be("application/zip");
        archivo.Nombre.Should().Be($"{id}.zip");
        using var zip = new ZipArchive(new MemoryStream(archivo.Contenido), ZipArchiveMode.Read);
        zip.Entries.Select(e => e.Name).Should().Equal(
            "reporte-impuestos-flota-pagos-parte-1-de-3.xlsx", "reporte-impuestos-flota-pagos-parte-2-de-3.xlsx", "reporte-impuestos-flota-pagos-parte-3-de-3.xlsx");
        var total = 0;
        foreach (var entrada in zip.Entries)
        {
            using var memoria = new MemoryStream();
            using (var s = entrada.Open())
                s.CopyTo(memoria);
            var tabla = LectorXlsx.Leer(memoria.ToArray(), 60_000)!;
            tabla.Encabezados.Should().Equal("Placa", "Vigencia", "Pagado");
            total += tabla.Filas.Count;
        }

        total.Should().Be(120_000);
    }

    [Fact]
    public void E14_pdf_por_encima_del_tope()
    {
        var accion = () => ExportacionFlota.ExigirPdf(1_500);

        var ex = accion.Should().Throw<ReglaException>().Which;
        ex.Codigo.Should().Be("PDF_TOPE");
        ex.Message.Should().Be("El PDF admite hasta 1.000 filas. Usa Excel.");
        ExportacionFlota.ExigirPdf(1_000);
    }

    [Fact]
    public async Task E14_la_ruta_de_exportacion_devuelve_el_xlsx_del_reporte_de_flota()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "EXP001", "EXP002");
        await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct);
        await EntornoLibro.ObligacionAsync(flota, 1, 2026, ct, o => o.DescuentoUltimo = null);

        using var r = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: [Permisos.ReportesVer, Permisos.ReportesExportar]))
            .GetAsync("/api/v1/impuestos/reportes/flota-pagos/excel", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        r.Headers.GetValues("X-Flit-Exportacion-Id").Single().Should().NotBeNullOrEmpty();
        var tabla = LectorXlsx.Leer(await r.Content.ReadAsByteArrayAsync(ct), 100)!;
        tabla.Filas.Should().HaveCount(2);
        tabla.Filas.Should().Contain(f => f.Celdas.Contains("Sin dato"), "el descuento null no se exporta como 0");
    }
}

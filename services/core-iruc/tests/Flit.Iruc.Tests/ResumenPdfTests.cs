using System.Text;
using FluentAssertions;
using Flit.Iruc.Api.Habilitaciones;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15160 — PDF del resumen de la consulta rápida.</summary>
public sealed class ResumenPdfTests
{
    private static ResumenPdfSolicitud Resumen(int filas = 2) =>
        new("Consulta de placa", "18/12/2026 10:00", Enumerable.Range(1, filas).Select(i => new ResumenPdfFila($"Campo {i}", $"Valor {i}")).ToList());

    [Fact]
    public void ResumenConFilas_GeneraUnPdfValido()
    {
        var r = Resumen();
        ResumenPdfGenerador.Validar(r).Should().BeNull();
        var pdf = ResumenPdfGenerador.Generar(r);
        Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
        pdf.Length.Should().BeGreaterThan(500);
    }

    [Fact]
    public void ResumenSinFilas_DaElMensajeExactoYNoGenera()
    {
        ResumenPdfGenerador.Validar(new ResumenPdfSolicitud("S", "F", [])).Should().Be("No hay resumen para descargar.");
        ResumenPdfGenerador.Validar(new ResumenPdfSolicitud("S", "F", null)).Should().Be("No hay resumen para descargar.");
        ResumenPdfGenerador.Validar(null).Should().Be("No hay resumen para descargar.");
        ResumenPdfGenerador.Validar(new ResumenPdfSolicitud("S", "F", [new(" ", "x")])).Should().Be("No hay resumen para descargar.");
    }

    [Fact]
    public void MasDe200Filas_SeRechaza()
    {
        ResumenPdfGenerador.Validar(Resumen(201)).Should().Contain("200");
        ResumenPdfGenerador.Validar(Resumen(200)).Should().BeNull();
    }

    [Fact]
    public void Endpoint_RequiereUsuarioIruc_ElTopeDeCuerpoYNoUsaBaseDeDatos()
    {
        // Sin sesión o sin acceso: el endpoint cuelga del grupo con PoliticaUsuarioIruc (401/403 antes de generar nada).
        var fuente = File.ReadAllText(Path.Combine(RaizServicio(), "src", "Flit.Iruc.Api", "Habilitaciones", "ConsultasEndpoints.cs"));
        var inicio = fuente.IndexOf("resumen-pdf", StringComparison.Ordinal);
        inicio.Should().BeGreaterThan(0);
        fuente.IndexOf("RequireAuthorization(PoliticaUsuarioIruc.Nombre)", StringComparison.Ordinal).Should().BeLessThan(inicio);
        var bloque = fuente[inicio..fuente.IndexOf("WithName(\"ResumenPdfConsultaIruc\")", StringComparison.Ordinal)];
        // No cobra ni guarda: el endpoint no recibe handlers ni IrucDb ni escribe archivos.
        bloque.Should().NotContain("Handler").And.NotContain("IrucDb").And.NotContain("File.Write");
        ResumenPdfGenerador.MaxBytesCuerpo.Should().Be(256 * 1024);
    }

    private static string RaizServicio()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Flit.Iruc.Api"))) d = d.Parent;
        return d!.FullName;
    }
}

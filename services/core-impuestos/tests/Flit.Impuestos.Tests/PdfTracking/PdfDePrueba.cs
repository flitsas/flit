using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Infraestructura.Pdf;
using FluentAssertions;

namespace Flit.Impuestos.Tests.PdfTracking;

/// <summary>Ayudas de las pruebas de los PDF de tracking (Feature B, Oleada 4): texto con pdftotext, ProblemDetails y palabras prohibidas.</summary>
internal static class PdfDePrueba
{
    private static readonly string[] Rutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    /// <summary>Además de <see cref="PdfSaneo.PalabrasProhibidas"/>: lo que no debe salir en un PDF de Impuestos.</summary>
    public static readonly string[] Prohibidas = [.. PdfSaneo.PalabrasProhibidas, "api key", "api ", "secret", "token", "polling", "callback"];

    /// <summary>El texto del PDF; null si pdftotext no está instalado (la prueba se omite con <c>Assert.SkipWhen</c>).</summary>
    public static string? Texto(byte[] pdf)
    {
        var exe = Rutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null;
        var dir = Directory.CreateTempSubdirectory("impuestos-pdf-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            var psi = new System.Diagnostics.ProcessStartInfo(exe, [archivo, "-"]) { RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return texto;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    public static void SinProhibidas(string texto)
    {
        var minusculas = texto.ToLowerInvariant();
        foreach (var palabra in Prohibidas)
            minusculas.Should().NotContain(palabra);
    }

    public static async Task<string> EsProblemaAsync(HttpResponseMessage r, HttpStatusCode codigo, string detalle, CancellationToken ct)
    {
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(codigo, cuerpo);
        JsonDocument.Parse(cuerpo).RootElement.GetProperty("detail").GetString().Should().Be(detalle);
        return cuerpo;
    }

    public static string NombreArchivo(HttpResponseMessage r) => r.Content.Headers.ContentDisposition!.FileName!.Trim('"');
}

/// <summary>Un generador que siempre falla, para H-1.</summary>
internal sealed class GeneradorQueFalla : IDocumentoPdfGenerador
{
    public byte[] Generar(DocumentoPdf documento, DateTimeOffset generado) => throw new InvalidOperationException("Npgsql host=10.0.0.5 api key=sk-123");
}

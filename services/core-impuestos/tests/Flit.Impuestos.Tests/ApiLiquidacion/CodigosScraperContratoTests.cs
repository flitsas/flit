using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.ApiLiquidacion;

/// <summary>
/// HU #14959 (C5) — cada código de la copia versionada del contrato del scraper (<c>CodigosScraper.txt</c>, CONTRATO §6 y el 422
/// de §2) tiene clase en <see cref="ClasificacionErrores.Tabla"/> (los de error) o es parcial (los que acompañan un
/// <c>partial</c>). Un código nuevo del contrato sin clase hace fallar la prueba con su nombre.
/// </summary>
/// <example>
/// <code>
/// // CodigosScraper.txt: "error debt_not_liquidable" ⇒ ClasificacionErrores.Tabla debe tener "debt_not_liquidable".
/// </code>
/// </example>
public sealed class CodigosScraperContratoTests
{
    [Fact]
    public void Cada_codigo_de_error_del_contrato_tiene_clase()
    {
        var sinClase = Codigos("error").Where(c => !ClasificacionErrores.Tabla.ContainsKey(c)).ToList();

        sinClase.Should().BeEmpty("cada código de CONTRATO §6 necesita su clase (tabla 3f); faltan: {0}", string.Join(", ", sinClase));
    }

    [Fact]
    public void Los_codigos_parciales_no_son_error()
    {
        foreach (var codigo in Codigos("parcial"))
        {
            ClasificacionErrores.EsParcial(codigo).Should().BeTrue(codigo);
            ClasificacionErrores.Tabla.Should().NotContainKey(codigo);
        }
    }

    [Fact]
    public void La_tabla_no_tiene_codigos_que_el_contrato_no_declara()
    {
        ClasificacionErrores.Tabla.Keys.Should().BeSubsetOf(Codigos("error"), "un código fuera de contrato cae a DEPENDE sin clase propia");
    }

    [Fact]
    public void La_copia_tiene_los_dieciocho_codigos_de_error()
    {
        Codigos("error").Should().HaveCount(18).And.Contain(["debt_not_liquidable", "department_unsupported"]).And.NotContain("job_not_retryable");
    }

    private static List<string> Codigos(string tipo) =>
        [.. File.ReadAllLines(Ruta())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 2 && p[0] == tipo)
            .Select(p => p[1])];

    /// <summary>La copia vive junto a esta prueba en el código fuente: se busca subiendo desde la carpeta de salida.</summary>
    private static string Ruta()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidata = Path.Combine(dir.FullName, "ApiLiquidacion", "CodigosScraper.txt");
            if (File.Exists(candidata))
                return candidata;
        }

        throw new FileNotFoundException("No se encontró ApiLiquidacion/CodigosScraper.txt.");
    }
}

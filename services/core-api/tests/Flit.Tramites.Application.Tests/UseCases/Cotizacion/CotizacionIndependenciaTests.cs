using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Flit.Tramites.Application.UseCases.Cotizacion;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15301 a #15303 — el motor no usa el de Persona Natural, no escribe y no toca los gates de SOAT, comparendos,
/// impuesto ni paz y salvo. Se comprueba sobre el código fuente: ninguna de esas piezas conoce a la otra.
/// </summary>
public sealed partial class CotizacionIndependenciaTests
{
    private static readonly string[] CarpetasDelMotor =
    [
        "Flit.Tramites.Domain/Tramites/Cotizacion",
        "Flit.Tramites.Application/UseCases/Cotizacion",
        "Flit.Infrastructure/Cotizacion",
    ];

    private static readonly string[] Proyectos =
        ["Flit.Tramites.Domain", "Flit.Tramites.Application", "Flit.Infrastructure", "Flit.Modules.Consultas"];

    [Theory]
    [InlineData("motor de Persona Natural", @"PersonaNaturalTarifa|CotizadorPersonaNatural|Tramites\.PersonaNatural|persona_natural|PaquetePersonaNatural")]
    [InlineData("gates", @"SoatGate|BlockingPolicy|BlockingCriteria|OtRuleGate|RadicationGate|OperabilityGate|ImpuestoGate|PazYSalvo|PreflightCommand|RunPreflight")]
    [InlineData("escritura en el trámite", @"RunConsultationHandler|UpsertHydratedFields|SaveChanges|ExecuteUpdate|ExecuteDelete|ExecuteSql|InvalidarConsolidados|\.(Add|Update|Remove)Async\(")]
    [InlineData("avalúo de otra fuente", @"\.Sugerido\b|FuentePrincipal")]
    [InlineData("mensaje de una excepción o de un proveedor", @"\bex\.Message|\.Message\b")]
    public void ElMotor_NoUsa(string que, string patron)
    {
        var archivos = CarpetasDelMotor.SelectMany(Fuentes).ToList();

        archivos.Should().HaveCountGreaterThanOrEqualTo(12);
        archivos.Where(a => Regex.IsMatch(a.Codigo, patron)).Select(a => a.Ruta).Should().BeEmpty(que);
    }

    [Fact]
    public void LosGatesYPersonaNatural_NoConocenElMotor()
    {
        var archivos = Proyectos
            .SelectMany(Fuentes)
            .Where(a => GateOPersonaNatural().IsMatch(Path.GetFileName(a.Ruta)))
            .ToList();

        archivos.Should().HaveCountGreaterThan(20);
        archivos.Where(a => Regex.IsMatch(a.Codigo, @"\b(CotizadorCompania|CotizacionInsumos|CotizacionComparendos|ICotizacionTarifas)"))
            .Select(a => a.Ruta).Should().BeEmpty();
    }

    [Fact]
    public void ElResolver_NoRecibeRepositorios()
    {
        foreach (var tipo in new[] { typeof(CotizacionInsumosResolver), typeof(CotizacionComparendos) })
        {
            tipo.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType.Name)
                .Should().NotContain(n => n.Contains("Repository", StringComparison.Ordinal) || n.Contains("DbContext", StringComparison.Ordinal));
        }
    }

    [GeneratedRegex("Gate|Preflight|Blocking|PersonaNatural|Checklist|TramiteLifecycle|RunConsultation")]
    private static partial Regex GateOPersonaNatural();

    [GeneratedRegex(@"//[^\n]*")]
    private static partial Regex Comentarios();

    private static IEnumerable<(string Ruta, string Codigo)> Fuentes(string carpeta) =>
        Directory.EnumerateFiles(Path.Combine(Raiz(), carpeta), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "obj" or "bin" or "Migrations"))
            .Select(f => (f, Comentarios().Replace(File.ReadAllText(f), string.Empty)));

    private static string Raiz([CallerFilePath] string aqui = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(aqui)!, "..", "..", "..", "..", "src"));
}

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Plataforma;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dp;

/// <summary>
/// DP 2.0: la API y la pantalla se hacen en sesiones distintas. Cada registro que viaja por la red tiene los mismos campos en
/// <c>frontend-comparendos/lib</c>, y cada permiso nuevo existe en los dos lados.
/// </summary>
public sealed partial class ContratoPantallaDp2Tests
{
    [Theory]
    [InlineData("cartasDp.ts", typeof(CartaPreparadaDto))]
    [InlineData("textosDp.ts", typeof(EstadoTextosDto))]
    [InlineData("membrete.ts", typeof(EstadoMembreteDto))]
    public void LosCamposSonLosMismosEnLaPantalla(string archivo, Type delMismoContrato)
    {
        ArgumentNullException.ThrowIfNull(delMismoContrato);
        var pantalla = Interfaz().Matches(File.ReadAllText(Lib(archivo))).ToDictionary(m => m.Groups[1].Value, m => Campo().Matches(m.Groups[2].Value).Select(c => c.Groups[1].Value).ToList());
        // Los registros públicos del mismo espacio de nombres que son contrato: terminan en Dto o Resumen, o son lo que manda la pantalla.
        var registros = delMismoContrato.Assembly.GetExportedTypes()
            .Where(t => t.Namespace == delMismoContrato.Namespace && t.GetMethod("<Clone>$") is not null && !NoViajan.Contains(t)).ToList();
        registros.Should().Contain(delMismoContrato);
        foreach (var r in registros)
        {
            var nombre = r.Name.EndsWith("Dto", StringComparison.Ordinal) ? r.Name[..^3] : r.Name;
            pantalla.Should().ContainKey(nombre, $"falta «{nombre}» en lib/{archivo}");
            pantalla[nombre].Should().BeEquivalentTo(r.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]), $"los campos de «{nombre}» cambiaron");
        }
    }

    [Fact]
    public void LosPermisosNuevosExistenEnLaPantalla()
    {
        var nav = File.ReadAllText(Lib("nav.ts"));
        nav.Should().Contain($"dpTextos: \"{Permisos.DpTextos}\"").And.Contain($"membreteEditar: \"{Permisos.MembreteEditar}\"");
    }

    /// <summary>Entre servicios, no por la red.</summary>
    private static readonly HashSet<Type> NoViajan =
    [
        typeof(CanalOrganismo), typeof(FiltrosCartas), typeof(TextoVigente), typeof(PeticionarioCarta), typeof(DestinatarioCarta), typeof(RenglonCarta), typeof(SolicitudCarta), typeof(SolicitudInsistencia),
        typeof(DocumentoCarta), typeof(CorreoCarta), typeof(MarcaCorreo), typeof(MarcaVigente), typeof(MarcaCongelada), typeof(RespuestaCarta),
    ];

    [GeneratedRegex(@"export interface (\w+) \{\n(.*?)\n\}", RegexOptions.Singleline)]
    private static partial Regex Interfaz();

    [GeneratedRegex(@"^  (\w+)\??: ", RegexOptions.Multiline)]
    private static partial Regex Campo();

    private static string Lib(string archivo, [CallerFilePath] string fuente = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(fuente)!, "..", "..", "..", "..", "..", "frontend-comparendos", "lib", archivo));
}

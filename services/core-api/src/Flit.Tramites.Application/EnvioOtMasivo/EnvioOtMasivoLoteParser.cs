using System.Globalization;
using System.Text.RegularExpressions;

namespace Flit.Tramites.Application.EnvioOtMasivo;

/// <summary>Una línea de datos del lote pegado. <see cref="Linea"/> es la línea del TEXTO pegado (la cabecera es la 1).</summary>
public sealed record EnvioOtMasivoLinea(int Linea, Guid ProcedureInstanceId, string Radicado);

/// <summary>Lote ya validado en forma (HU #14910). No dice nada del estado de los trámites.</summary>
public sealed record EnvioOtMasivoLoteParseado(
    string Clave, string Destino, int Declarados, IReadOnlyList<EnvioOtMasivoLinea> Lineas);

/// <summary>Error que invalida el lote completo (400, sin veredictos). <see cref="Linea"/> solo en errores por línea.</summary>
public sealed record EnvioOtMasivoErrorTexto(string Error, string Detail, int? Linea = null);

/// <summary>Códigos estables de error de lote completo.</summary>
public static class EnvioOtMasivoErrores
{
    public const string CabeceraInvalida = "cabecera_invalida";
    public const string DestinoInvalido = "destino_invalido";
    public const string ConteoNoCoincide = "conteo_no_coincide";
    public const string LineaInvalida = "linea_invalida";

    /// <summary>
    /// Decisión (HU #14910): un Guid repetido en el lote invalida el lote completo (400) y no un veredicto por ítem:
    /// aplicar dos veces el mismo trámite haría que la segunda línea saliera como «ya entregado» y el conteo del lote engañaría.
    /// <c>linea</c> = la línea de la SEGUNDA aparición.
    /// </summary>
    public const string LineaDuplicada = "linea_duplicada";
}

/// <summary>
/// Parser del texto pegado (HU #14910):
/// <code>
/// LOTE &lt;clave&gt; · destino=entregado · n=&lt;N&gt;
/// &lt;Guid ProcedureInstance.Id&gt;&lt;TAB&gt;&lt;radicado&gt;
/// </code>
/// Tolera <c>\r\n</c>, espacios extra y líneas vacías AL FINAL. Sin tope de ítems.
/// </summary>
public static partial class EnvioOtMasivoLoteParser
{
    public const string DestinoEntregado = "entregado";
    public const int ClaveMaxLength = 64;

    [GeneratedRegex(
        @"^\s*LOTE\s+(?<clave>[^\s·]+)\s*·\s*destino\s*=\s*(?<destino>[^\s·]*)\s*·\s*n\s*=\s*(?<n>\S*)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Cabecera();

    public static (EnvioOtMasivoLoteParseado? Lote, EnvioOtMasivoErrorTexto? Error) Parse(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return (null, new(EnvioOtMasivoErrores.CabeceraInvalida, "El texto está vacío."));

        var lineas = texto.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').ToList();
        while (lineas.Count > 0 && string.IsNullOrWhiteSpace(lineas[^1]))
            lineas.RemoveAt(lineas.Count - 1);

        var match = Cabecera().Match(lineas[0]);
        if (!match.Success)
            return (null, new(EnvioOtMasivoErrores.CabeceraInvalida,
                "La primera línea debe ser «LOTE <clave> · destino=entregado · n=<N>»."));

        var clave = match.Groups["clave"].Value;
        if (clave.Length > ClaveMaxLength)
            return (null, new(EnvioOtMasivoErrores.CabeceraInvalida, $"La clave del lote supera {ClaveMaxLength} caracteres."));

        var destino = match.Groups["destino"].Value.ToLowerInvariant();
        if (destino != DestinoEntregado)
            return (null, new(EnvioOtMasivoErrores.DestinoInvalido, "Solo se admite destino=entregado."));

        if (!int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var declarados)
            || declarados < 1)
            return (null, new(EnvioOtMasivoErrores.CabeceraInvalida, "n debe ser un entero mayor que 0."));

        var datos = lineas.Skip(1).ToList();
        if (datos.Count != declarados)
            return (null, new(EnvioOtMasivoErrores.ConteoNoCoincide,
                $"La cabecera declara n={declarados} pero el texto trae {datos.Count} líneas de datos."));

        var resultado = new List<EnvioOtMasivoLinea>(datos.Count);
        var vistos = new HashSet<Guid>();
        for (var i = 0; i < datos.Count; i++)
        {
            var numeroLinea = i + 2; // la cabecera es la línea 1
            var tab = datos[i].IndexOf('\t', StringComparison.Ordinal);
            if (tab < 0)
                return (null, new(EnvioOtMasivoErrores.LineaInvalida,
                    $"Línea {numeroLinea}: falta el tabulador que separa el Guid del radicado.", numeroLinea));

            var rawGuid = datos[i][..tab].Trim();
            var radicado = datos[i][(tab + 1)..].Trim();
            if (!Guid.TryParse(rawGuid, out var id) || id == Guid.Empty)
                return (null, new(EnvioOtMasivoErrores.LineaInvalida, $"Línea {numeroLinea}: el Guid no es válido.", numeroLinea));
            if (radicado.Length == 0 || radicado.Contains('\t', StringComparison.Ordinal))
                return (null, new(EnvioOtMasivoErrores.LineaInvalida, $"Línea {numeroLinea}: falta el radicado.", numeroLinea));

            if (!vistos.Add(id))
                return (null, new(EnvioOtMasivoErrores.LineaDuplicada,
                    $"Línea {numeroLinea}: el trámite ya aparece antes en el lote.", numeroLinea));

            resultado.Add(new EnvioOtMasivoLinea(numeroLinea, id, radicado));
        }

        return (new EnvioOtMasivoLoteParseado(clave, destino, declarados, resultado), null);
    }
}

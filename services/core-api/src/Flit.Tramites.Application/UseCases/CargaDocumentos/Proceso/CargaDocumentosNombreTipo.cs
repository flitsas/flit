using System.Text;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.ExternalSync;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

/// <summary>
/// Épica #14676 (HU #15001) — propone el tipo de documento a partir del NOMBRE del archivo (el primero de los tres caminos: nombre
/// → OCR → selector manual). Regla pura, sin IO.
/// <para>El nombre se normaliza (minúsculas, sin tildes, separadores a «_», sin extensión ni contadores finales como «_1» o
/// «(2)») y se compara por TOKENS con los códigos de tipo conocidos: <c>soat.pdf</c>, <c>ABC123_soat.pdf</c> y
/// <c>SOAT (1).pdf</c> dan <c>soat</c>. Gana el código con más tokens (<c>escritura_representante_vendedor</c> sobre
/// <c>escritura_representante</c>); si dos tipos distintos empatan, el nombre es ambiguo y no se propone nada. Las bolsas
/// (<c>otro</c>, <c>anexos_generales</c>) solo se proponen con el nombre exacto: «otro» dentro de «otro_documento» no es un tipo.</para>
/// </summary>
public static class CargaDocumentosNombreTipo
{
    /// <summary>Códigos que se reconocen siempre (los de la subida del gestor más el que carga FLITO).</summary>
    public static IReadOnlySet<string> Base { get; } = new HashSet<string>(
        AttachmentRules.ValidTipos.Append(ExternalAttachmentRules.LiquidacionImpuesto), StringComparer.OrdinalIgnoreCase);

    /// <param name="nombreArchivo">Nombre original (puede traer extensión y espacios).</param>
    /// <param name="conocidos">Códigos de tipo válidos para este caso (la base más los del trámite).</param>
    /// <returns>El código tal como viene en <paramref name="conocidos"/>, o <c>null</c> si el nombre no dice el tipo.</returns>
    public static string? Proponer(string? nombreArchivo, IEnumerable<string> conocidos)
    {
        ArgumentNullException.ThrowIfNull(conocidos);
        var tokens = Tokens(Path.GetFileNameWithoutExtension(nombreArchivo ?? string.Empty));
        while (tokens.Count > 0 && tokens[^1].All(char.IsDigit))
            tokens.RemoveAt(tokens.Count - 1);
        if (tokens.Count == 0)
            return null;

        string? mejor = null;
        var mejorLargo = 0;
        var empate = false;
        foreach (var codigo in conocidos.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var t = Tokens(codigo);
            if (t.Count == 0 || t.Count > tokens.Count)
                continue;

            var coincide = AttachmentRules.TiposMultiples.Contains(codigo)
                ? t.SequenceEqual(tokens, StringComparer.Ordinal)
                : Contiene(tokens, t);
            if (!coincide)
                continue;

            if (t.Count > mejorLargo)
            {
                (mejor, mejorLargo, empate) = (codigo, t.Count, false);
            }
            else if (t.Count == mejorLargo && !string.Equals(mejor, codigo, StringComparison.OrdinalIgnoreCase))
            {
                empate = true;
            }
        }

        return empate ? null : mejor;
    }

    private static bool Contiene(List<string> tokens, List<string> buscado)
    {
        for (var i = 0; i + buscado.Count <= tokens.Count; i++)
        {
            var igual = true;
            for (var j = 0; j < buscado.Count && igual; j++)
                igual = string.Equals(tokens[i + j], buscado[j], StringComparison.Ordinal);
            if (igual)
                return true;
        }

        return false;
    }

    private static List<string> Tokens(string texto)
    {
        // Sin tildes por tabla (no depende de la normalización Unicode del sistema ni de la cultura).
        var sb = new StringBuilder(texto.Length);
        foreach (var original in texto)
        {
            var c = char.ToLowerInvariant(original) switch
            {
                'á' or 'à' or 'ä' or 'â' => 'a',
                'é' or 'è' or 'ë' or 'ê' => 'e',
                'í' or 'ì' or 'ï' or 'î' => 'i',
                'ó' or 'ò' or 'ö' or 'ô' => 'o',
                'ú' or 'ù' or 'ü' or 'û' => 'u',
                'ñ' => 'n',
                var otro => otro,
            };
            sb.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '_');
        }

        return [.. sb.ToString().Split('_', StringSplitOptions.RemoveEmptyEntries)];
    }
}

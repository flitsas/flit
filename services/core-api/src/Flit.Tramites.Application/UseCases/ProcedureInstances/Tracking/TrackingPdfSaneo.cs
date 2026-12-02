using System.Text.RegularExpressions;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

/// <summary>
/// Épica #14781 — regla «el usuario nunca ve cómo se validó»: el TEXTO LIBRE del PDF de tracking (descripción, etiqueta,
/// motivo/causa) no nombra al proveedor, el flujo manual, el modo simulado ni la migración. Las frases se reescriben a un
/// equivalente neutro en español.
/// <para>
/// NO se aplica a datos de personas reales (nombres, compañías, documentos), radicado, placa, OT ni fechas: un documento
/// que sirve de evidencia no puede alterar un nombre. Todas las expresiones llevan límite de palabra (<c>\b</c>), de modo
/// que «Manualidades», «Proveedora» o «inmigración» quedan intactos; la mayúscula inicial se conserva solo al comienzo
/// del texto o de una oración.
/// </para>
/// </summary>
public static partial class TrackingPdfSaneo
{
    /// <summary>Palabras que NUNCA deben salir en el texto libre del PDF (para las pruebas y para quien revise).</summary>
    public static readonly string[] PalabrasProhibidas = ["kyverum", "manual", "proveedor", "simulad", "migraci", "migrad"];

    public static string? Limpio(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;

        var t = Reemplazar(Kyverum(), texto, "la validación");
        t = Reemplazar(RevisionManual(), t, "revisión");
        t = Reemplazar(FlujoManual(), t, "flujo de revisión");
        t = Reemplazar(Manualmente(), t, "en revisión");
        t = Reemplazar(Manual(), t, "de revisión");
        t = Reemplazar(Proveedor(), t, "servicio de identidad");
        t = Reemplazar(Simulado(), t, "de prueba");
        t = Reemplazar(Migracion(), t, "histórico");
        return t;
    }

    /// <summary>Reemplaza; la mayúscula inicial solo se conserva al comienzo del texto o de una oración.</summary>
    private static string Reemplazar(Regex regex, string texto, string reemplazo) =>
        regex.Replace(texto, m =>
            char.IsUpper(m.Value[0]) && ComienzaOracion(texto, m.Index)
                ? char.ToUpperInvariant(reemplazo[0]) + reemplazo[1..]
                : reemplazo);

    private static bool ComienzaOracion(string texto, int indice)
    {
        for (var i = indice - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(texto[i]))
                continue;
            return texto[i] is '.' or '!' or '?' or ':' or ';' or '—' or '-';
        }

        return true;
    }

    [GeneratedRegex(@"\bkyverum\b", RegexOptions.IgnoreCase)]
    private static partial Regex Kyverum();

    [GeneratedRegex(@"\brevisi[oó]n manual\b", RegexOptions.IgnoreCase)]
    private static partial Regex RevisionManual();

    [GeneratedRegex(@"\bflujo manual\b", RegexOptions.IgnoreCase)]
    private static partial Regex FlujoManual();

    [GeneratedRegex(@"\bmanualmente\b", RegexOptions.IgnoreCase)]
    private static partial Regex Manualmente();

    [GeneratedRegex(@"\bmanual(es)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Manual();

    [GeneratedRegex(@"\bproveedor(es)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Proveedor();

    [GeneratedRegex(@"\b(simulad[oa]s?|mock)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Simulado();

    [GeneratedRegex(@"\b(migraci[oó]n(es)?|migrad[oa]s?|migration(_v1)?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Migracion();
}

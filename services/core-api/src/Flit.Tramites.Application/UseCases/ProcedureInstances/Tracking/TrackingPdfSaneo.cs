using System.Text.RegularExpressions;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

/// <summary>
/// Épica #14781 — regla «el usuario nunca ve cómo se validó»: ningún texto del PDF de tracking nombra al proveedor,
/// el flujo manual, el modo simulado ni la migración. Se aplica a todo texto libre que llegue al PDF (motivos,
/// etiquetas, mensajes de la bitácora). Las frases se reescriben a un equivalente neutro en español.
/// </summary>
public static partial class TrackingPdfSaneo
{
    /// <summary>Palabras que NUNCA deben salir en el PDF (para las pruebas y para quien revise).</summary>
    public static readonly string[] PalabrasProhibidas = ["kyverum", "manual", "proveedor", "simulad", "migraci", "migrad"];

    public static string? Limpio(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;

        var t = Kyverum().Replace(texto, "el servicio de identidad");
        t = RevisionManual().Replace(t, "revisión");
        t = FlujoManual().Replace(t, "flujo de revisión");
        t = Manualmente().Replace(t, "en revisión");
        t = Manual().Replace(t, "de revisión");
        t = Proveedor().Replace(t, "servicio de identidad");
        t = Simulado().Replace(t, "de prueba");
        t = Migracion().Replace(t, "histórico");
        return t;
    }

    [GeneratedRegex("kyverum", RegexOptions.IgnoreCase)]
    private static partial Regex Kyverum();

    [GeneratedRegex(@"revisi[oó]n manual", RegexOptions.IgnoreCase)]
    private static partial Regex RevisionManual();

    [GeneratedRegex(@"flujo manual", RegexOptions.IgnoreCase)]
    private static partial Regex FlujoManual();

    [GeneratedRegex("manualmente", RegexOptions.IgnoreCase)]
    private static partial Regex Manualmente();

    [GeneratedRegex(@"manual(es)?", RegexOptions.IgnoreCase)]
    private static partial Regex Manual();

    [GeneratedRegex(@"proveedor(es)?", RegexOptions.IgnoreCase)]
    private static partial Regex Proveedor();

    [GeneratedRegex(@"simulad[oa]s?|mock", RegexOptions.IgnoreCase)]
    private static partial Regex Simulado();

    [GeneratedRegex(@"migraci[oó]n(es)?|migrad[oa]s?|migration(_v1)?", RegexOptions.IgnoreCase)]
    private static partial Regex Migracion();
}

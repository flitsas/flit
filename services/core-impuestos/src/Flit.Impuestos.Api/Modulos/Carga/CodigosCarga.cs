namespace Flit.Impuestos.Api.Modulos.Carga;

/// <summary>
/// Mapa de códigos de error del trabajo de carga masiva a su texto amigable en español (A4), el mismo de
/// <c>x-flit-literales.errores</c> de impuestos.v1.yaml. El estado del trabajo nunca muestra el nombre de una excepción.
/// </summary>
/// <example>
/// <code>
/// var texto = CodigosCarga.Literal("CARGA_ARCHIVO_ILEGIBLE"); // «No pudimos leer el archivo…»
/// </code>
/// </example>
public static class CodigosCarga
{
    public const string ArchivoIlegible = "CARGA_ARCHIVO_ILEGIBLE";
    public const string ErrorInterno = "CARGA_ERROR_INTERNO";
    public const string NoReintentable = "TRABAJO_NO_REINTENTABLE";

    private static readonly Dictionary<string, string> Literales = new(StringComparer.Ordinal)
    {
        [ArchivoIlegible] = "No pudimos leer el archivo. Revisa que no esté dañado y vuelve a subirlo.",
        [ErrorInterno] = "La carga se interrumpió. Puedes reintentarla.",
        [NoReintentable] = "Esta carga no se puede reintentar. Vuelve a subir el archivo.",
        [ErroresCarga.FormatoNoSoportado] = ErroresCarga.LiteralFormato,
        [ErroresCarga.ArchivoDemasiadoGrande] = ErroresCarga.LiteralDemasiadoGrande,
        [ErroresCarga.ColumnaPlacaAusente] = ErroresCarga.LiteralColumnaAusente,
        [ErroresCarga.ArchivoSinPlacas] = ErroresCarga.LiteralSinPlacas,
        [ErroresCarga.FilasSuperanTope] = ErroresCarga.LiteralFilasSuperan,
        [ErroresCarga.LimiteSuperado] = "El archivo supera el tope de placas por lote.",
    };

    /// <summary>Texto amigable del código; un código fuera del mapa cae al de error interno.</summary>
    public static string Literal(string codigo) =>
        Literales.TryGetValue(codigo, out var texto) ? texto : Literales[ErrorInterno];
}

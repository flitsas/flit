namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Contrato de la plantilla estándar de 21 columnas (HU #15293).</summary>
public static class OtTariffTemplateCatalog
{
    public const string SheetName = "Tarifas";
    public const string Subtitle = "Valores en pesos. NO APLICA suma cero.";
    public const string EmptyTitle = "Tarifas {OT} {año} (código {codigo_ot})";
    public const string SpreadsheetMimetype =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string DownloadFileName = "plantilla-tarifas-ot.xlsx";
    public const string NotApplicable = "NO APLICA";
    public const string SinTipoActivo = "SIN TIPO ACTIVO";
    public const string Variante = "VARIANTE";

    /// <summary>
    /// Tope del historial de lotes por organismo × año (B7). El listado no pagina en esta HU;
    /// devuelve como máximo los <see cref="MaxImportHistory"/> más recientes.
    /// </summary>
    public const int MaxImportHistory = 100;

    /// <summary>
    /// Tope de filas vigentes por organismo × año (B7). El GET no pagina en esta HU;
    /// devuelve como máximo <see cref="MaxCurrentRows"/> filas.
    /// </summary>
    public const int MaxCurrentRows = 2000;

    public static readonly IReadOnlyList<string> Headers =
    [
        "CÓDIGO TRÁMITE *",
        "TRÁMITE",
        "VARIANTE",
        "CLASE *",
        "NOMBRE EN EL DOCUMENTO",
        "TIPO EN FLIT",
        "DERECHOS DEL ORGANISMO",
        "DERECHOS MINISTERIO",
        "DERECHOS RUNT",
        "CUPL (MINISTERIO + RUNT EN UN COBRO)",
        "LICENCIA, TARJETA O LÁMINA",
        "ESPECIE VENAL PLACA",
        "EXPEDICIÓN DE PLACA",
        "PERMISO PROVISIONAL SIN PLACA",
        "AUTOADHESIVOS (TAXI)",
        "TARJETA DE OPERACIÓN",
        "TOTAL *",
        "SUMA DE CONCEPTOS",
        "CONTROL",
        "PÁGINA",
        "OBSERVACIÓN",
    ];

    public static readonly IReadOnlySet<string> ControlStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        "OK",
        "SIN DESGLOSE",
        "TOTAL EN CERO",
        "FALTA TOTAL",
    };
}

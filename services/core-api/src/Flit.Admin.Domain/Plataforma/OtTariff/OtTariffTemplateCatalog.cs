namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Contrato de la plantilla estándar de 21 columnas (HU #15293).</summary>
public static class OtTariffTemplateCatalog
{
    public const string SheetName = "Tarifas";
    public const string OrganismSheetName = "Organismo";
    public const string ChargesSheetName = "Cobros adicionales";
    public const string ServicesSheetName = "Otros servicios";
    public const string SingleSheet = "single_sheet";
    public const string Workbook = "workbook";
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
    /// Tope de filas por organismo × año (B7), igual para el archivo y para el GET, que no pagina:
    /// así nunca se importa una fila que después no se lista.
    /// </summary>
    public const int MaxCurrentRows = 2000;

    /// <summary>Tamaño máximo del archivo .xlsx.</summary>
    public const int MaxFileBytes = 5 * 1024 * 1024;

    /// <summary>Valor máximo admitido, en pesos, para TOTAL y conceptos (C-5).</summary>
    public const long MaxAmountCop = 999_999_999_999;

    /// <summary>Tope de celdas rechazadas que se informan por archivo.</summary>
    public const int MaxCellIssues = 50;

    /// <summary>Tope de cambios sobre registros manuales que se listan; el conteo es siempre el total (SP-19).</summary>
    public const int MaxManualChanges = 200;

    /// <summary>Tope de valores distintos no reconocidos que se guardan por lote (C-2).</summary>
    public const int MaxUnrecognizedTypes = 50;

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

    /// <summary>Letra de Excel de una de las 21 columnas (0 = A).</summary>
    public static string ColumnLetter(int column) => ((char)('A' + column)).ToString();
}

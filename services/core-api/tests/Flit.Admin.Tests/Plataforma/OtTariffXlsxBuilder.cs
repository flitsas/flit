using System.Globalization;
using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// Genera .xlsx sintéticos de la plantilla de 21 columnas (HU #15293).
/// No lee archivos de producción.
/// </summary>
internal static class OtTariffXlsxBuilder
{
    public static readonly string[] Headers =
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

    public static byte[] Valid(
        string officeName,
        short year,
        string officeCode,
        IReadOnlyList<string[]> dataRows,
        string sheetName = "Tarifas",
        IReadOnlyList<string>? headers = null)
    {
        headers ??= Headers;
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();

            sheetData.Append(TextRow(1, [$"Tarifas {officeName} {year} (código {officeCode})"]));
            sheetData.Append(TextRow(2, ["Valores en pesos. NO APLICA suma cero."]));
            sheetData.Append(new Row { RowIndex = 3 });
            sheetData.Append(TextRow(4, headers));

            for (var i = 0; i < dataRows.Count; i++)
            {
                sheetData.Append(TextRow((uint)(i + 5), dataRows[i]));
            }

            worksheetPart.Worksheet = new Worksheet(sheetData);
            worksheetPart.Worksheet.Save();
            workbookPart.Workbook.AppendChild(new Sheets(new Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = 1,
                Name = sheetName,
            }));
            workbookPart.Workbook.Save();
        }

        return buffer.ToArray();
    }

    public static string[] BaseRow(
        string procedureCode,
        string procedureName,
        string variant,
        string vehicleClass,
        string documentName,
        string flitType,
        string organismRights,
        string ministryRights,
        string runtRights,
        string total,
        string conceptsSum,
        string control,
        string page,
        string observation) =>
    [
        procedureCode,
        procedureName,
        variant,
        vehicleClass,
        documentName,
        flitType,
        organismRights,
        ministryRights,
        runtRights,
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        "NO APLICA",
        total,
        conceptsSum,
        control,
        page,
        observation,
    ];

    /// <summary>Celda con tipo explícito, para probar números, fórmulas y errores de Excel.</summary>
    public static Cell Numero(string xmlValue) => new() { CellValue = new CellValue(xmlValue) };

    public static Cell Texto(string value) => new()
    {
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(value) { Space = SpaceProcessingModeValues.Preserve }),
    };

    public static Cell ErrorExcel(string code) => new() { DataType = CellValues.Error, CellValue = new CellValue(code) };

    public static Cell Formula(string? resultado) => new()
    {
        CellFormula = new CellFormula("1+1"),
        CellValue = resultado is null ? null : new CellValue(resultado),
    };

    /// <summary>Fila base válida (MATRICULA_INICIAL, CARRO) con celdas sustituidas por letra de columna.</summary>
    public static Cell[] Fila(params (string Columna, Cell Celda)[] cambios)
    {
        var celdas = BaseRow(
                "MATRICULA_INICIAL", "Matricula", "", "CARRO", "Documento", "MATRICULA_NUEVA",
                "100000", "50000", "29000", "179000", "179000", "OK", "1", "")
            .Select(Texto)
            .ToArray();
        foreach (var (columna, celda) in cambios)
            celdas[columna[0] - 'A'] = celda;
        return celdas;
    }

    public static Cell[] FilaVacia() => Enumerable.Range(0, Headers.Length).Select(_ => Texto(string.Empty)).ToArray();

    /// <summary>Libro con las filas de datos dadas desde la 5 y las hojas adicionales vacías que se pidan.</summary>
    public static byte[] Libro(
        string title,
        IEnumerable<Cell[]> filas,
        string sheetName = "Tarifas",
        IReadOnlyList<string>? hojasExtra = null)
    {
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var sheets = new Sheets();
            var data = new SheetData();
            data.Append(ConReferencias(1, [Texto(title)]));
            data.Append(TextRow(4, Headers));
            var index = 5u;
            foreach (var fila in filas)
                data.Append(ConReferencias(index++, fila));

            AgregarHoja(workbookPart, sheets, sheetName, data);
            foreach (var extra in hojasExtra ?? [])
                AgregarHoja(workbookPart, sheets, extra, new SheetData());
            workbookPart.Workbook.AppendChild(sheets);
            workbookPart.Workbook.Save();
        }

        return buffer.ToArray();
    }

    /// <summary>Reescribe el paquete zip: permite partes que el SDK no genera (DTD, macros, entradas de más).</summary>
    public static byte[] EditarPaquete(byte[] xlsx, Action<ZipArchive> editar)
    {
        using var buffer = new MemoryStream();
        buffer.Write(xlsx);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
            editar(zip);
        return buffer.ToArray();
    }

    public static void EditarEntrada(ZipArchive zip, string nombre, Func<string, string> editar)
    {
        var entry = zip.GetEntry(nombre)!;
        string xml;
        using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
            xml = reader.ReadToEnd();
        entry.Delete();
        using var writer = new StreamWriter(zip.CreateEntry(nombre).Open(), new UTF8Encoding(false));
        writer.Write(editar(xml));
    }

    private static void AgregarHoja(WorkbookPart workbookPart, Sheets sheets, string name, SheetData data)
    {
        var part = workbookPart.AddNewPart<WorksheetPart>();
        part.Worksheet = new Worksheet(data);
        part.Worksheet.Save();
        sheets.Append(new Sheet
        {
            Id = workbookPart.GetIdOfPart(part),
            SheetId = (uint)sheets.ChildElements.Count + 1,
            Name = name,
        });
    }

    private static Row ConReferencias(uint index, Cell[] cells)
    {
        var row = new Row { RowIndex = index };
        for (var c = 0; c < cells.Length; c++)
        {
            cells[c].CellReference = ColumnName(c) + index.ToString(CultureInfo.InvariantCulture);
            row.Append(cells[c]);
        }

        return row;
    }

    private static Row TextRow(uint index, IReadOnlyList<string> values)
    {
        var row = new Row { RowIndex = index };
        for (var c = 0; c < values.Count; c++)
        {
            row.Append(InlineCell(c, index, values[c]));
        }

        return row;
    }

    private static Cell InlineCell(int column, uint row, string value) => new()
    {
        CellReference = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture),
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(value ?? string.Empty)),
    };

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        var current = index + 1;
        while (current > 0)
        {
            var rem = (current - 1) % 26;
            name = ((char)('A' + rem)).ToString(CultureInfo.InvariantCulture) + name;
            current = (current - 1) / 26;
        }

        return name;
    }
}

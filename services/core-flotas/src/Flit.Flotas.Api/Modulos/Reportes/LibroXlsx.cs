using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Flit.Flotas.Api.Modulos.Reportes;

/// <summary>Escribe y lee libros .xlsx de una hoja (DocumentFormat.OpenXml, la misma librería del resto de la suite).</summary>
public static class LibroXlsx
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const int MaximoFilasLectura = 20_000;

    /// <summary>Una hoja con encabezado en negrita y panel congelado. Las celdas son texto o número; las fechas ya vienen formateadas.</summary>
    public static byte[] Escribir(string hoja, IReadOnlyList<string> encabezados, IEnumerable<IReadOnlyList<object?>> filas)
    {
        using var memoria = new MemoryStream();
        using (var libro = SpreadsheetDocument.Create(memoria, SpreadsheetDocumentType.Workbook))
        {
            var parteLibro = libro.AddWorkbookPart();
            parteLibro.Workbook = new Workbook();
            var estilos = parteLibro.AddNewPart<WorkbookStylesPart>();
            estilos.Stylesheet = new Stylesheet(
                new Fonts(new Font(), new Font(new Bold())),
                new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })),
                new Borders(new Border()),
                new CellFormats(new CellFormat(), new CellFormat { FontId = 1, ApplyFont = true }));
            var parteHoja = parteLibro.AddNewPart<WorksheetPart>();
            var datos = new SheetData();
            parteHoja.Worksheet = new Worksheet(
                new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }),
                new Columns(encabezados.Select((_, i) => new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = 20, CustomWidth = true })),
                datos);
            parteLibro.Workbook.AppendChild(new Sheets(new Sheet { Id = parteLibro.GetIdOfPart(parteHoja), SheetId = 1, Name = Limpio(hoja) }));

            datos.Append(Fila(1, encabezados.Cast<object?>().ToList(), estilo: 1));
            uint n = 2;
            foreach (var f in filas)
                datos.Append(Fila(n++, f, estilo: 0));
            parteLibro.Workbook.Save();
        }

        return memoria.ToArray();
    }

    private static Row Fila(uint numero, IReadOnlyList<object?> celdas, uint estilo)
    {
        var fila = new Row { RowIndex = numero };
        for (var i = 0; i < celdas.Count; i++)
        {
            var referencia = Columna(i) + numero.ToString(System.Globalization.CultureInfo.InvariantCulture);
            fila.Append(celdas[i] switch
            {
                null => new Cell { CellReference = referencia, StyleIndex = estilo },
                int or long or decimal or double => new Cell
                {
                    CellReference = referencia, StyleIndex = estilo, DataType = CellValues.Number,
                    CellValue = new CellValue(Convert.ToString(celdas[i], System.Globalization.CultureInfo.InvariantCulture)!),
                },
                _ => new Cell
                {
                    CellReference = referencia, StyleIndex = estilo, DataType = CellValues.InlineString,
                    InlineString = new InlineString(new Text(Texto(celdas[i]!)) { Space = SpaceProcessingModeValues.Preserve }),
                },
            });
        }

        return fila;
    }

    /// <summary>
    /// Un texto que empieza con <c>=</c>, <c>+</c>, <c>-</c> o <c>@</c> puede ejecutarse como fórmula al abrir el archivo en Excel: se antepone una comilla
    /// (inyección de fórmulas). Los números van tipados y no pasan por aquí.
    /// </summary>
    internal static string Texto(object valor)
    {
        var t = Convert.ToString(valor, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        return t.Length > 0 && t[0] is '=' or '+' or '-' or '@' ? "'" + t : t;
    }

    private static string Columna(int i)
    {
        var s = string.Empty;
        for (var n = i + 1; n > 0; n = (n - 1) / 26)
            s = (char)('A' + ((n - 1) % 26)) + s;
        return s;
    }

    private static string Limpio(string nombre) => new string(nombre.Where(c => !"[]:*?/\\".Contains(c, StringComparison.Ordinal)).ToArray()) is { Length: > 0 } n ? n[..Math.Min(n.Length, 31)] : "Hoja1";

    /// <summary>
    /// Primera hoja de un .xlsx como texto CSV (coma, comillas dobles): el mismo camino que ya sigue un archivo CSV en la pantalla. Tope de filas y de celdas
    /// para no leer un archivo desmesurado; fechas de Excel (número de serie con formato de fecha) se devuelven como <c>yyyy-MM-dd</c>.
    /// </summary>
    public static string LeerComoCsv(Stream contenido)
    {
        using var libro = SpreadsheetDocument.Open(contenido, false);
        var parteLibro = libro.WorkbookPart ?? throw new InvalidDataException("El archivo no es un libro de Excel válido.");
        var hoja = parteLibro.WorksheetParts.FirstOrDefault() ?? throw new InvalidDataException("El libro no tiene hojas.");
        var compartidos = parteLibro.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        var formatosDeFecha = FormatosDeFecha(parteLibro);
        var csv = new System.Text.StringBuilder();
        var filas = 0;
        foreach (var fila in hoja.Worksheet.Descendants<Row>())
        {
            if (++filas > MaximoFilasLectura + 1)
                throw new InvalidDataException($"El archivo supera {MaximoFilasLectura:N0} filas.");
            var valores = new SortedDictionary<int, string>();
            foreach (var c in fila.Elements<Cell>())
            {
                var indice = IndiceDeColumna(c.CellReference?.Value);
                if (indice < 0 || indice > 60)
                    continue;
                valores[indice] = ValorDe(c, compartidos, formatosDeFecha);
            }

            if (valores.Count == 0)
                continue;
            var ultima = valores.Keys.Max();
            csv.AppendJoin(',', Enumerable.Range(0, ultima + 1).Select(i => Escapar(valores.GetValueOrDefault(i, string.Empty)))).Append('\n');
        }

        return csv.ToString();
    }

    private static string ValorDe(Cell c, List<string> compartidos, HashSet<uint> formatosDeFecha)
    {
        var crudo = c.CellValue?.Text ?? c.InnerText;
        if (c.DataType?.Value == CellValues.SharedString && int.TryParse(crudo, out var i) && i >= 0 && i < compartidos.Count)
            return compartidos[i];
        if (c.DataType?.Value == CellValues.InlineString)
            return c.InlineString?.InnerText ?? string.Empty;
        if (formatosDeFecha.Contains(c.StyleIndex?.Value ?? 0) && double.TryParse(crudo, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var serie))
            return new DateTime(1899, 12, 30).AddDays(serie).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return crudo ?? string.Empty;
    }

    private static HashSet<uint> FormatosDeFecha(WorkbookPart parte)
    {
        var resultado = new HashSet<uint>();
        var estilos = parte.WorkbookStylesPart?.Stylesheet;
        if (estilos?.CellFormats is null)
            return resultado;
        var propios = estilos.NumberingFormats?.Elements<NumberingFormat>().ToDictionary(f => f.NumberFormatId?.Value ?? 0, f => f.FormatCode?.Value ?? string.Empty) ?? [];
        uint i = 0;
        foreach (var f in estilos.CellFormats.Elements<CellFormat>())
        {
            var id = f.NumberFormatId?.Value ?? 0;
            var interno = id is (>= 14 and <= 22) or (>= 45 and <= 47);
            var codigo = propios.TryGetValue(id, out var cod) ? cod.ToLowerInvariant() : string.Empty;
            if (interno || (codigo.Contains('y', StringComparison.Ordinal) && codigo.Contains('d', StringComparison.Ordinal)))
                resultado.Add(i);
            i++;
        }

        return resultado;
    }

    private static int IndiceDeColumna(string? referencia)
    {
        if (string.IsNullOrEmpty(referencia))
            return -1;
        var n = 0;
        foreach (var ch in referencia)
        {
            if (!char.IsLetter(ch))
                break;
            n = (n * 26) + (char.ToUpperInvariant(ch) - 'A' + 1);
        }

        return n - 1;
    }

    private static string Escapar(string v) => v.Contains(',', StringComparison.Ordinal) || v.Contains('"', StringComparison.Ordinal) || v.Contains('\n', StringComparison.Ordinal)
        ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
        : v;
}

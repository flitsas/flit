using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FluentAssertions;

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

    /// <summary>Fórmula cuyo resultado guardado es texto, incluido el vacío, como la escribe Excel.</summary>
    public static Cell FormulaTexto(string resultado) => new()
    {
        DataType = CellValues.String,
        CellFormula = new CellFormula("1+1"),
        CellValue = new CellValue(resultado),
    };

    /// <summary>Hoja con filas en posiciones dadas; una celda nula no se escribe.</summary>
    public sealed record Hoja(string Nombre, IReadOnlyList<(uint Fila, Cell?[] Celdas)> Filas);

    public static Hoja HojaOrganismo(Cell? codigo, Cell? anio, Cell? marca, string? nombre = "Organismo sintetico") =>
        new("Organismo",
        [
            (1, [Texto("Organismo de tránsito")]),
            (4, [Texto("CAMPO"), Texto("VALOR"), Texto("NOTA")]),
            (5, [Texto("Código del organismo *"), codigo]),
            (6, [Texto("Nombre en FLIT"), nombre is null ? null : Texto(nombre)]),
            (9, [Texto("Año de las tarifas *"), anio]),
            (10, [Texto("Cobra impuesto o semaforización *"), marca]),
        ]);

    public static Hoja HojaTarifas(params Cell[][] filas) =>
        new("Tarifas", [(1, [Texto("Tarifas: trámites de vehículo")]), (4, Headers.Select(Texto).ToArray()), .. Desde5(filas)]);

    public static Hoja HojaCobros(params Cell?[][] filas) =>
        new("Cobros adicionales",
        [
            (1, [Texto("Cobros adicionales")]),
            (4, new[] { "CONCEPTO", "¿APLICA? *", "TRÁMITES", "CLASE", "TIPO DE VALOR", "VALOR", "OBSERVACIÓN" }.Select(Texto).ToArray()),
            .. Desde5(filas),
        ]);

    public static Hoja HojaOtrosServicios(params Cell?[][] filas) =>
        new("Otros servicios", [(1, [Texto("Otros servicios")]), (4, Headers.Select(Texto).ToArray()), .. Desde5(filas)]);

    /// <summary>Fila de la hoja de cobros; el valor va con su tipo de celda.</summary>
    public static Cell?[] Cobro(
        string concepto, string aplica, string tramites, string clase, string tipo, Cell? valor, string observacion = "") =>
        [Texto(concepto), Texto(aplica), Texto(tramites), Texto(clase), Texto(tipo), valor, Texto(observacion)];

    public static byte[] VariasHojas(params Hoja[] hojas)
    {
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var sheets = new Sheets();
            foreach (var hoja in hojas)
            {
                var data = new SheetData();
                foreach (var (fila, celdas) in hoja.Filas)
                    data.Append(ConReferencias(fila, celdas));
                AgregarHoja(workbookPart, sheets, hoja.Nombre, data);
            }

            workbookPart.Workbook.AppendChild(sheets);
            workbookPart.Workbook.Save();
        }

        return buffer.ToArray();
    }

    /// <summary>Excel real del repo: <c>tarifas-por-ot</c> (una hoja) o <c>plantillas</c> (varias).</summary>
    public static byte[] ExcelReal(string carpeta, string archivo)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "cotizacion-tramite")))
            dir = dir.Parent;
        return File.ReadAllBytes(Path.Combine(dir!.FullName, "docs", "cotizacion-tramite", carpeta, archivo));
    }

    private static IEnumerable<(uint Fila, Cell?[] Celdas)> Desde5(IEnumerable<Cell?[]> filas) =>
        filas.Select((celdas, i) => ((uint)i + 5, celdas));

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

    public static void Renombrar(ZipArchive zip, string nombre, string nuevo)
    {
        var entry = zip.GetEntry(nombre)!;
        using var contenido = new MemoryStream();
        using (var origen = entry.Open())
            origen.CopyTo(contenido);
        entry.Delete();
        using var destino = zip.CreateEntry(nuevo).Open();
        destino.Write(contenido.ToArray());
    }

    /// <summary>Añade la parte de cadenas compartidas con el XML dado, escrita a mano.</summary>
    public static void AgregarCadenasCompartidas(ZipArchive zip, string contenido)
    {
        EditarEntrada(zip, "[Content_Types].xml", xml => xml.Replace(
            "</Types>",
            "<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/></Types>",
            StringComparison.Ordinal));
        EditarEntrada(zip, "xl/_rels/workbook.xml.rels", xml => xml.Replace(
            "</Relationships>",
            "<Relationship Id=\"rCadenas\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings\" Target=\"/xl/sharedStrings.xml\"/></Relationships>",
            StringComparison.Ordinal));
        using var writer = new StreamWriter(zip.CreateEntry("xl/sharedStrings.xml").Open(), new UTF8Encoding(false));
        writer.Write("<x:sst xmlns:x=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" + contenido + "</x:sst>");
    }

    /// <summary>
    /// Cambia en el directorio central el tamaño descomprimido declarado, con la extensión zip64, sin tocar
    /// los datos: es lo que hace un archivo que miente sobre lo que ocupa.
    /// </summary>
    public static byte[] DeclararTamano(byte[] zip, string nombre, long tamano)
    {
        const int FinLargo = 22;
        var fin = zip.Length - FinLargo;
        BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(fin)).Should().Be(0x06054B50u);
        var inicio = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(fin + 16));
        using var salida = new MemoryStream();
        salida.Write(zip, 0, inicio);

        var encontrado = false;
        for (var p = inicio; p < fin;)
        {
            var largoNombre = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 28));
            var largoExtra = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 30));
            var largoComentario = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 32));
            var cabecera = zip.AsSpan(p, 46 + largoNombre + largoExtra + largoComentario).ToArray();
            p += cabecera.Length;
            if (Encoding.UTF8.GetString(cabecera, 46, largoNombre) != nombre)
            {
                salida.Write(cabecera);
                continue;
            }

            encontrado = true;
            var extra = new byte[12];
            BinaryPrimitives.WriteUInt16LittleEndian(extra, 1);
            BinaryPrimitives.WriteUInt16LittleEndian(extra.AsSpan(2), 8);
            BinaryPrimitives.WriteInt64LittleEndian(extra.AsSpan(4), tamano);
            BinaryPrimitives.WriteUInt32LittleEndian(cabecera.AsSpan(24), uint.MaxValue);
            BinaryPrimitives.WriteUInt16LittleEndian(cabecera.AsSpan(30), (ushort)(largoExtra + extra.Length));
            salida.Write(cabecera, 0, 46 + largoNombre);
            salida.Write(extra);
            salida.Write(cabecera, 46 + largoNombre, largoExtra + largoComentario);
        }

        encontrado.Should().BeTrue();
        var cierre = zip.AsSpan(fin).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(cierre.AsSpan(12), (uint)(salida.Length - inicio));
        salida.Write(cierre);
        return salida.ToArray();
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

    private static Row ConReferencias(uint index, Cell?[] cells)
    {
        var row = new Row { RowIndex = index };
        for (var c = 0; c < cells.Length; c++)
        {
            if (cells[c] is not { } cell)
                continue;
            cell.CellReference = ColumnName(c) + index.ToString(CultureInfo.InvariantCulture);
            row.Append(cell);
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

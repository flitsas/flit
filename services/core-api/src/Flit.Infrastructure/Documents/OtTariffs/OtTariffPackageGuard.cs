using System.IO.Compression;
using System.Xml;

namespace Flit.Infrastructure.Documents.OtTariffs;

/// <summary>
/// Revisa el paquete .xlsx antes de que DocumentFormat.OpenXml cargue ninguna parte. La librería recorre
/// el XML de forma recursiva: un anidamiento profundo desborda la pila y tumba el proceso sin excepción
/// que capturar, y un exceso de nodos ocupa un hilo sin mirar el token.
/// </summary>
internal static class OtTariffPackageGuard
{
    private const int MaxUncompressedBytes = 20 * 1024 * 1024;
    private const int MaxEntries = 200;
    private const int MaxDepth = 64;
    private const int MaxNodesPerPart = 300_000;
    private const int MaxAttributesPerElement = 256;

    /// <summary>
    /// Nodos dentro de una celda o de una cadena compartida. La librería las carga enteras en memoria y el
    /// tiempo crece mucho más que el número de nodos: 300 000 en una sola celda (26 KB) tardaban 16 s.
    /// </summary>
    private const int MaxNodesPerValue = 1_000;

    /// <summary>El libro también se carga entero; aquí caben sus hojas y nombres definidos.</summary>
    private const int MaxNodesInWorkbook = 10_000;
    private const int CancellationCheckEvery = 1_024;

    private static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        CloseInput = false,
    };

    /// <summary>
    /// Falso si el paquete no es seguro de abrir. Un zip o un XML mal formados lanzan
    /// <see cref="InvalidDataException"/> o <see cref="XmlException"/>, que el lector trata igual.
    /// </summary>
    public static bool IsSafe(Stream package, CancellationToken cancellationToken)
    {
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);

        // El tamaño declarado lo escribe quien arma el archivo: sirve para rechazar pronto, no para aceptar.
        if (zip.Entries.Count > MaxEntries
            || zip.Entries.Any(e => e.Length is < 0 or > MaxUncompressedBytes))
        {
            return false;
        }

        long total = 0;
        using var content = new MemoryStream();
        foreach (var entry in zip.Entries)
        {
            content.SetLength(0);
            if (!TryReadEntry(entry, content, ref total, cancellationToken))
                return false;

            // Toda entrada que empiece como XML, se llame como se llame: la librería carga las partes por
            // su relación, no por su extensión.
            content.Position = 0;
            if (StartsLikeXml(content) && !IsXmlBounded(content, cancellationToken))
                return false;
        }

        return true;
    }

    /// <summary>Descomprime sumando los bytes reales de todo el paquete y corta al pasar el tope.</summary>
    private static bool TryReadEntry(
        ZipArchiveEntry entry, MemoryStream destination, ref long total, CancellationToken cancellationToken)
    {
        using var source = entry.Open();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total += read;
            if (total > MaxUncompressedBytes)
                return false;
            destination.Write(chunk, 0, read);
        }

        return true;
    }

    /// <summary>
    /// Primer carácter visible «&lt;», saltando espacios, marcas de orden de bytes y los ceros de UTF-16.
    /// Sin él, ningún lector XML llega a abrir un elemento.
    /// </summary>
    private static bool StartsLikeXml(MemoryStream content)
    {
        int value;
        while ((value = content.ReadByte()) >= 0)
        {
            if (value is 0x00 or 0x09 or 0x0A or 0x0D or 0x20 or 0xEF or 0xBB or 0xBF or 0xFE or 0xFF)
                continue;
            content.Position = 0;
            return value == '<';
        }

        return false;
    }

    private static bool IsXmlBounded(MemoryStream content, CancellationToken cancellationToken)
    {
        using var reader = XmlReader.Create(content, Settings);
        var nodes = 0;
        var loadedDepth = -1;
        var loadedLimit = 0;
        while (reader.Read())
        {
            if (reader.Depth <= loadedDepth)
                loadedDepth = -1;

            // Comentarios e instrucciones también crean un nodo en la librería; el texto solo va entre ellos.
            if (reader.NodeType is XmlNodeType.EndElement or XmlNodeType.Text
                or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                continue;
            }

            if (++nodes > MaxNodesPerPart || reader.Depth > MaxDepth || reader.AttributeCount > MaxAttributesPerElement)
                return false;
            if (loadedDepth >= 0)
            {
                if (nodes > loadedLimit)
                    return false;
            }
            else if (LoadedWholeLimit(reader) is { } limit)
            {
                loadedDepth = reader.Depth;
                loadedLimit = nodes + limit;
            }

            if (nodes % CancellationCheckEvery == 0)
                cancellationToken.ThrowIfCancellationRequested();
        }

        return true;
    }

    private static int? LoadedWholeLimit(XmlReader reader) =>
        reader.NodeType != XmlNodeType.Element || reader.IsEmptyElement
            ? null
            : reader.LocalName switch
            {
                "c" or "si" => MaxNodesPerValue,
                "workbook" => MaxNodesInWorkbook,
                _ => null,
            };
}

using System.IO.Compression;
using System.Text;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Entrada del zip que se intentará guardar: ya validada en su ruta, aún sin leer su contenido.</summary>
/// <param name="Entry">Entrada del archivo comprimido.</param>
/// <param name="Nombre">Nombre del archivo (último segmento de la ruta), sin caracteres de control.</param>
/// <param name="Carpeta">Primer segmento de la ruta (carpeta <c>ID_placa</c>); <c>null</c> si el archivo está en la raíz.</param>
public sealed record EntradaZipCandidata(ZipArchiveEntry Entry, string Nombre, string? Carpeta);

/// <summary>Entrada descartada con su motivo, para informar a la persona usuaria sin frenar el resto.</summary>
public sealed record EntradaZipDescartada(string Nombre, string Codigo, string Motivo);

public sealed record InventarioZip(
    IReadOnlyList<EntradaZipCandidata> Candidatas,
    IReadOnlyList<EntradaZipDescartada> Descartadas);

/// <summary>El zip completo se rechaza (bomba de descompresión, demasiados archivos): no se guarda nada.</summary>
public sealed class ZipRechazadoException(string codigo, string mensaje) : Exception(mensaje)
{
    public string Codigo { get; } = codigo;
}

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100 §7.8) — lectura SEGURA del zip de la plantilla (<c>ID_placa/archivo</c>). No reutiliza
/// <c>AnalyzeBatchHandler.ExpandZip</c> (privado y del cargue dentro del trámite). Defensas:
/// <list type="bullet">
///   <item>Rutas con <c>..</c>, absolutas (<c>/x</c>, <c>\x</c>, <c>C:</c>) o con caracteres de control: la entrada se descarta con motivo.</item>
///   <item>Basura de sistema (<c>__MACOSX</c>, archivos ocultos, <c>Thumbs.db</c>) y <c>faltantes.txt</c> se ignoran en silencio.</item>
///   <item>Zip dentro de zip no se expande: se descarta con motivo.</item>
///   <item>Tope de archivos y de bytes DESCOMPRIMIDOS: la cabecera del zip miente, así que además la lectura cuenta los bytes reales
///   (<see cref="LeerEntradaAsync"/>); si cualquiera de las dos cuentas supera el tope, el zip se rechaza completo.</item>
/// </list>
/// Solo se lee el ID de la carpeta (<see cref="IdDeCarpeta"/>); la placa del nombre es ayuda visual y nunca decide.
/// </summary>
public static class ZipPlantillaLector
{
    public const string FaltantesTxt = "faltantes.txt";
    private const int MaxLongitudNombre = 255;
    private const int MaxLongitudCarpeta = 100;

    /// <summary>ID de negocio de la carpeta <c>FT1-0000101_AAA123</c>: lo que está antes del primer guion bajo.</summary>
    public static string IdDeCarpeta(string? carpeta)
    {
        if (string.IsNullOrWhiteSpace(carpeta))
            return string.Empty;
        var corte = carpeta.IndexOf('_', StringComparison.Ordinal);
        return (corte >= 0 ? carpeta[..corte] : carpeta).Trim().ToUpperInvariant();
    }

    /// <exception cref="ZipRechazadoException">Más archivos de los que cabe en el lote o suma declarada sobre el tope.</exception>
    public static InventarioZip Inventariar(ZipArchive zip, int maxArchivos, long maxBytesDescomprimidos)
    {
        ArgumentNullException.ThrowIfNull(zip);
        var candidatas = new List<EntradaZipCandidata>();
        var descartadas = new List<EntradaZipDescartada>();

        foreach (var entry in zip.Entries)
        {
            var ruta = entry.FullName.Replace('\\', '/');
            if (ruta.EndsWith('/'))
                continue; // carpeta

            var nombreVisible = Nombre(ruta);
            if (EsRutaInsegura(entry.FullName))
            {
                descartadas.Add(new EntradaZipDescartada(nombreVisible, CargaDocumentosErrores.RutaInsegura, CargaDocumentosErrores.MensajeRutaInsegura));
                continue;
            }

            var segmentos = ruta.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segmentos.Length == 0)
                continue;
            var nombre = segmentos[^1];
            if (segmentos.Any(EsBasuraDeSistema) || nombre.Equals(FaltantesTxt, StringComparison.OrdinalIgnoreCase))
                continue;

            if (nombre.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                descartadas.Add(new EntradaZipDescartada(Limpiar(nombre, MaxLongitudNombre), CargaDocumentosErrores.ZipAnidado, CargaDocumentosErrores.MensajeZipAnidado));
                continue;
            }

            candidatas.Add(new EntradaZipCandidata(
                entry,
                Limpiar(nombre, MaxLongitudNombre),
                segmentos.Length > 1 ? Limpiar(segmentos[0], MaxLongitudCarpeta) : null));
        }

        if (candidatas.Count > maxArchivos)
            throw new ZipRechazadoException(CargaDocumentosErrores.ExcedeTopeArchivos, CargaDocumentosErrores.MensajeTopeArchivos(maxArchivos));

        long declarado = 0;
        foreach (var c in candidatas)
        {
            declarado = checked(declarado + Math.Max(0, c.Entry.Length));
            if (declarado > maxBytesDescomprimidos)
                throw new ZipRechazadoException(
                    CargaDocumentosErrores.ZipDemasiadoGrande,
                    CargaDocumentosErrores.MensajeZipDescomprimido((int)(maxBytesDescomprimidos / (1024 * 1024))));
        }

        return new InventarioZip(candidatas, descartadas);
    }

    /// <summary>
    /// Lee la entrada contando los bytes REALES descomprimidos (no la cabecera). Devuelve el contenido, o <c>null</c> si supera
    /// <paramref name="maxBytes"/> (el contenido parcial no se conserva).
    /// </summary>
    /// <exception cref="InvalidDataException">Entrada dañada o cifrada con contraseña: el zip se trata como inválido.</exception>
    public static async Task<MemoryStream?> LeerEntradaAsync(ZipArchiveEntry entry, long maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var destino = new MemoryStream();
        try
        {
            await using var origen = entry.Open();
            var buffer = new byte[81920];
            int leidos;
            while ((leidos = await origen.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (destino.Length + leidos > maxBytes)
                {
                    await destino.DisposeAsync().ConfigureAwait(false);
                    return null;
                }

                destino.Write(buffer, 0, leidos);
            }

            destino.Position = 0;
            return destino;
        }
        catch
        {
            await destino.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static bool EsRutaInsegura(string ruta)
    {
        if (string.IsNullOrEmpty(ruta))
            return true;
        if (ruta.Any(char.IsControl))
            return true;
        if (ruta[0] is '/' or '\\')
            return true;
        if (ruta.Length >= 2 && ruta[1] == ':')
            return true; // C:\...
        return ruta.Replace('\\', '/').Split('/').Any(s => s == "..");
    }

    private static bool EsBasuraDeSistema(string segmento) =>
        segmento.StartsWith("__MACOSX", StringComparison.OrdinalIgnoreCase)
        || segmento.StartsWith('.')
        || segmento.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || segmento.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    private static string Nombre(string ruta)
    {
        var s = ruta.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return Limpiar(s.Length == 0 ? ruta : s[^1], MaxLongitudNombre);
    }

    private static string Limpiar(string texto, int max)
    {
        var sb = new StringBuilder(Math.Min(texto.Length, max));
        foreach (var c in texto)
        {
            if (char.IsControl(c))
                continue;
            sb.Append(c);
            if (sb.Length >= max)
                break;
        }

        return sb.ToString().Trim();
    }
}

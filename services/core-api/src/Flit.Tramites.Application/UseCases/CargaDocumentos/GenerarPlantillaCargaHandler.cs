using System.IO.Compression;
using System.Text;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Datos de la plantilla: los trámites con documentos por cargar, ya validados por visibilidad, y los que no entran.</summary>
public sealed record PlantillaCargaDatos(
    IReadOnlyList<TramiteFaltantesDto> Items,
    IReadOnlyList<NoDisponibleLoteDto> NoDisponibles);

/// <summary>Ningún trámite de la petición se puede armar (no se ven, no existen o no admiten cambios). Sin pistas de cuál.</summary>
public sealed class PlantillaSinTramitesException()
    : InvalidOperationException("Ninguno de los trámites pedidos admite carga de documentos.");

/// <summary>
/// Épica #14676 (HU #14998, ADR-0100 §5.2) — plantilla <c>plantilla-carga.zip</c>: una carpeta <c>ID_placa/</c> por trámite con
/// su <c>faltantes.txt</c>. NO recalcula nada: parte de <see cref="ConsultarFaltantesLoteHandler"/> (la misma consulta de la HU
/// #14993: mismo principal, mismo alcance, mismos topes y errores) y solo da forma al resultado. Un trámite que no se ve o no
/// admite cambios no genera carpeta ni pista (la consulta ya lo dejó en <c>noDisponibles</c>).
/// </summary>
/// <remarks>
/// Uso de ejemplo:
/// <code>
/// var datos = await handler.HandleAsync(principal, ids, null, ct);   // 100 trámites: 2 consultas, sin N+1
/// await GenerarPlantillaCargaHandler.EscribirZipAsync(respuesta.Body, datos, ct);
/// </code>
/// </remarks>
public sealed class GenerarPlantillaCargaHandler(ConsultarFaltantesLoteHandler faltantes)
{
    public const string NombreArchivoZip = "plantilla-carga.zip";

    /// <exception cref="SeleccionVaciaException">Sin trámites en la petición.</exception>
    /// <exception cref="ExcedeTopeTramitesException">Más de 100 trámites.</exception>
    /// <exception cref="PlantillaSinTramitesException">Ninguno es elegible.</exception>
    public async Task<PlantillaCargaDatos> HandleAsync(
        CargaDocumentosPrincipal principal,
        IReadOnlyCollection<Guid>? instanceIds,
        IReadOnlyCollection<CargaDocumentosReferencia>? tramites,
        CancellationToken ct = default)
    {
        var consulta = await faltantes.HandleAsync(principal, instanceIds, tramites, ct).ConfigureAwait(false);
        if (consulta.Items.Count == 0)
            throw new PlantillaSinTramitesException();
        return new PlantillaCargaDatos(consulta.Items, consulta.NoDisponibles);
    }

    /// <summary>
    /// Escribe el zip en <paramref name="destino"/> (carpeta por trámite + <c>faltantes.txt</c>). Solo texto: el volumen es de
    /// pocos KB incluso con 100 trámites, así que se arma en un buffer acotado y se copia con escritura asíncrona (Kestrel no
    /// admite E/S síncrona; <see cref="ZipArchive"/> sí la usa al cerrar cada entrada).
    /// </summary>
    public static async Task EscribirZipAsync(Stream destino, PlantillaCargaDatos datos, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destino);
        ArgumentNullException.ThrowIfNull(datos);

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
        {
            var usadas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in datos.Items)
            {
                ct.ThrowIfCancellationRequested();
                var carpeta = PlantillaCargaNombres.Carpeta(item.Id, item.Placa);
                // Dos trámites no comparten carpeta (mismo ID y placa no se da, pero un ID saneado igual a otro sí podría).
                var unica = carpeta;
                for (var n = 2; !usadas.Add(unica); n++)
                    unica = $"{carpeta}-{n}";

                zip.CreateEntry($"{unica}/"); // carpeta vacía lista para soltar los archivos
                var entrada = zip.CreateEntry($"{unica}/{ZipPlantillaLector.FaltantesTxt}", CompressionLevel.Optimal);
                var bytes = PlantillaCargaNombres.ContenidoFaltantes(item);
                await using var salida = entrada.Open();
                await salida.WriteAsync(bytes, ct).ConfigureAwait(false);
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(destino, ct).ConfigureAwait(false);
    }
}

/// <summary>Nombres seguros de carpeta y texto de <c>faltantes.txt</c>. La regla de la carpeta es la que lee <see cref="ZipPlantillaLector"/>.</summary>
public static class PlantillaCargaNombres
{
    private const int MaxSegmento = 40;
    private const string SinPlaca = "SINPLACA";

    /// <summary>
    /// Segmento seguro del ID de negocio: solo letras ASCII, dígitos y guion, en mayúsculas. Sin <c>_</c> (separa ID y placa en la
    /// carpeta) ni separadores de ruta. Lo usa también la recepción para ubicar la carpeta, así plantilla y lector coinciden.
    /// </summary>
    public static string SegmentoId(string? id) => Seguro(id, MaxSegmento);

    /// <summary>Carpeta <c>ID_placa</c>; sin placa, <c>ID_SINPLACA</c>. La placa es ayuda visual: el lector no la usa.</summary>
    public static string Carpeta(string? id, string? placa)
    {
        var idSeguro = SegmentoId(id);
        if (idSeguro.Length == 0)
            idSeguro = "TRAMITE";
        var placaSegura = Seguro(placa, MaxSegmento).Replace("-", string.Empty, StringComparison.Ordinal);
        return $"{idSeguro}_{(placaSegura.Length == 0 ? SinPlaca : placaSegura)}";
    }

    internal static byte[] ContenidoFaltantes(TramiteFaltantesDto item)
    {
        var sb = new StringBuilder();
        void Linea(string texto = "") => sb.Append(texto).Append("\r\n");

        Linea($"Trámite {item.Id}" + (string.IsNullOrWhiteSpace(item.Placa) ? string.Empty : $" - Placa {item.Placa}"));
        Linea();

        var cargables = item.Faltantes.Where(f => f.CargableEnLote).ToList();
        var pendientes = item.Faltantes.Where(f => !f.CargableEnLote).ToList();

        if (cargables.Count > 0)
        {
            Linea("Guarda en esta carpeta un archivo por cada documento, con el nombre sugerido (PDF, JPG, PNG o WEBP):");
            Linea();
            foreach (var f in cargables)
                Linea($"  {LimpiarLinea(f.SugerenciaNombreArchivo)} - {LimpiarLinea(f.Label)} ({(f.Obligatorio ? "obligatorio" : "opcional")})");
        }
        else
        {
            Linea("Este trámite no tiene documentos por cargar desde la carga masiva.");
        }

        if (pendientes.Count > 0)
        {
            Linea();
            Linea("No los cargues aquí: se completan primero en el trámite.");
            Linea();
            foreach (var f in pendientes)
            {
                var motivo = string.IsNullOrWhiteSpace(f.MotivoNoCargable) ? "Se completa en el trámite." : LimpiarLinea(f.MotivoNoCargable);
                Linea($"  {LimpiarLinea(f.Label)}: {motivo}");
            }
        }

        // UTF-8 con BOM: el Bloc de notas de Windows muestra bien las tildes.
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string LimpiarLinea(string? texto) =>
        new((texto ?? string.Empty).Where(c => !char.IsControl(c)).ToArray());

    private static string Seguro(string? texto, int max)
    {
        var sb = new StringBuilder();
        foreach (var c in (texto ?? string.Empty).Trim().ToUpperInvariant())
        {
            if (c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-')
                sb.Append(c);
            if (sb.Length >= max)
                break;
        }

        return sb.ToString();
    }
}

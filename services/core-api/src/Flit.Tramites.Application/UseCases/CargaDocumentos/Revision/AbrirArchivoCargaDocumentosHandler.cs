using System.Security.Cryptography;
using System.Text;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;

/// <summary>
/// Contenido descifrado de un archivo del lote listo para servirse en línea. El llamador es dueño del <see cref="Contenido"/> y
/// debe liberarlo: es un temporal en disco que se borra al cerrarlo (el contenido nunca se carga entero en memoria).
/// </summary>
/// <param name="Contenido">Stream posicionado al inicio, seguro de leer y con búsqueda (admite rangos).</param>
/// <param name="ContentType">Uno de PDF, JPEG, PNG o WEBP: el tipo REAL que el lote registró y que coincide con los primeros bytes.</param>
/// <param name="NombreArchivo">Nombre ya saneado (sin rutas ni caracteres de control ni comillas).</param>
public sealed record ArchivoParaAbrir(Stream Contenido, string ContentType, string NombreArchivo, IDisposable? Cupo = null) : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await Contenido.DisposeAsync().ConfigureAwait(false);
        Cupo?.Dispose();
    }
}

/// <summary>
/// Épica #14676 (ruta «ver archivo» de la revisión) — abre UN archivo temporal del lote mientras se revisa: lo descifra con la DEK
/// del lote por la MISMA lectura que usan el análisis y la confirmación (<see cref="ICargaDocumentosTemporales.LeerAsync"/>) y deja
/// la traza <see cref="CargaDocumentosAuditEvento.ArchivoAbierto"/> (quién, compañía, lote, archivo y cuándo; sin nombre, placa, VIN
/// ni contenido).
/// <para><b>Quién:</b> solo el dueño del lote en su compañía (misma regla que revisión, confirmar y cancelar; el Super Admin la
/// cumple dentro de la compañía que acota con <c>X-Tenant-Id</c>). Un lote o archivo inexistente, ajeno o de otra compañía responde
/// <c>lote_no_encontrado</c> (404 indistinguible).</para>
/// <para><b>Cuándo:</b> solo con el lote <c>analizando</c> o <c>listo_revision</c> y con el temporal vivo. En cualquier otro estado
/// (confirmando, cargado, cancelado, expirado) o con el temporal purgado: <c>archivo_no_disponible</c> (410).</para>
/// <para><b>Tipo:</b> solo PDF, JPG, PNG y WEBP, y que los primeros bytes coincidan con el tipo registrado; si no,
/// <c>archivo_tipo_no_visible</c> (415).</para>
/// <para>Se descifra a un temporal en disco ANTES de responder: un contenido dañado o alterado se detecta antes de enviar un solo
/// byte (410, nunca un 200 truncado).</para>
/// </summary>
/// <remarks>Uso de ejemplo: <c>var r = await handler.HandleAsync(principal, loteId, archivoId, ct); await using var a = r.Valor; // r.Ok ? a!.Contenido : r.Error</c></remarks>
public sealed class AbrirArchivoCargaDocumentosHandler(
    ICargaDocumentosLoteRepository lotes,
    ICargaDocumentosArchivoLector archivos,
    ICargaDocumentosTemporales temporales,
    IAperturasArchivoGate gate)
{
    private static readonly HashSet<string> TiposVisibles = new(StringComparer.Ordinal)
    {
        CargaDocumentosFormato.Pdf, CargaDocumentosFormato.Jpeg, CargaDocumentosFormato.Png, CargaDocumentosFormato.Webp,
    };

    /// <summary>Estados con temporales vivos que la revisión puede mostrar.</summary>
    internal static bool EstadoAbrible(string estado) =>
        estado is CargaDocumentosLoteEstado.Analizando or CargaDocumentosLoteEstado.ListoRevision;

    public async Task<ResultadoRevision<ArchivoParaAbrir>> HandleAsync(
        CargaDocumentosPrincipal principal, Guid loteId, Guid archivoId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return NoEncontrado();

        var lote = await lotes.ObtenerDelPrincipalAsync(loteId, tenantId, principalKey, ct).ConfigureAwait(false);
        if (lote is null)
            return NoEncontrado();
        var archivo = await archivos.ObtenerParaAbrirAsync(lote.Id, lote.TenantId, archivoId, ct).ConfigureAwait(false);
        if (archivo is null)
            return NoEncontrado();

        if (!EstadoAbrible(lote.Status) || lote.PurgedAt is not null || lote.DekWrapped is null
            || string.IsNullOrWhiteSpace(archivo.StoragePath))
            return NoDisponible();

        if (!TiposVisibles.Contains(archivo.Mimetype))
            return TipoNoVisible();

        // Tope de aperturas simultáneas (por persona y del servicio): el cupo dura hasta que termine de enviarse el archivo.
        var cupo = await gate.TryAcquireAsync(principalKey, ct).ConfigureAwait(false);
        if (cupo is null)
            return new ResultadoRevision<ArchivoParaAbrir>(null, new CargaDocumentosError(
                CargaDocumentosErrores.DemasiadasAperturas, CargaDocumentosErrores.MensajeDemasiadasAperturas));

        // Descifra a un temporal en disco (directorio dedicado, DeleteOnClose): memoria acotada con archivos de 20 MB y contenido
        // validado antes de responder.
        FileStream? temporal = null;
        var entregado = false;
        try
        {
            temporal = CargaDocumentosVerTemporales.Crear();
            try
            {
                if (!await temporales.LeerAsync(lote.DekWrapped, lote.Id, archivo.Id, archivo.StoragePath, temporal, ct).ConfigureAwait(false))
                    return NoDisponible();
            }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
            {
                // Etiqueta inválida o DEK alterada/destruida: el contenido ya no es legible.
                return NoDisponible();
            }

            if (temporal.Length == 0)
                return NoDisponible();

            // El formato REAL debe ser el que se aceptó al recibirlo (misma comprobación del análisis): nunca se sirve otra cosa.
            temporal.Position = 0;
            var cabecera = new byte[CargaDocumentosFormato.BytesCabecera];
            var leidos = await temporal.ReadAtLeastAsync(cabecera, cabecera.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            if (!string.Equals(CargaDocumentosFormato.Detectar(cabecera.AsSpan(0, leidos)), archivo.Mimetype, StringComparison.Ordinal))
                return TipoNoVisible();
            temporal.Position = 0;

            // Habeas Data: la lectura queda registrada ANTES de entregar el contenido. Solo ids (sin nombre, placa, VIN ni contenido).
            await lotes.RegistrarAuditoriaAsync(
                lote.TenantId, lote.Id, CargaDocumentosAuditEvento.ArchivoAbierto, principal.UsuarioId,
                $"{{\"archivoId\":\"{archivo.Id:D}\"}}", ct).ConfigureAwait(false);

            entregado = true;
            return ResultadoRevision<ArchivoParaAbrir>.Exito(
                new ArchivoParaAbrir(temporal, archivo.Mimetype, NombreSeguro(archivo.OriginalName, archivo.Mimetype), cupo));
        }
        finally
        {
            if (!entregado)
            {
                if (temporal is not null)
                    await temporal.DisposeAsync().ConfigureAwait(false);
                cupo.Dispose();
            }
        }
    }

    /// <summary>Nombre apto para <c>Content-Disposition</c>: sin ruta, sin caracteres de control ni comillas/barras; con extensión por tipo si falta.</summary>
    internal static string NombreSeguro(string? original, string contentType)
    {
        var nombre = Path.GetFileName((original ?? string.Empty).Replace('\\', '/'));
        var limpio = new StringBuilder(nombre.Length);
        foreach (var c in nombre)
        {
            if (char.IsControl(c) || c is '"' or '/' or '\\' or ';' or '%' or '<' or '>' or '|' or '*' or '?' or ':')
                continue;
            limpio.Append(c);
        }

        var texto = limpio.ToString().Trim().TrimEnd('.');
        if (texto.Length > 120)
            texto = texto[..120];
        if (string.IsNullOrWhiteSpace(texto))
            texto = "documento";
        return Path.HasExtension(texto) ? texto : texto + Extension(contentType);
    }

    private static string Extension(string contentType) => contentType switch
    {
        CargaDocumentosFormato.Pdf => ".pdf",
        CargaDocumentosFormato.Jpeg => ".jpg",
        CargaDocumentosFormato.Png => ".png",
        CargaDocumentosFormato.Webp => ".webp",
        _ => string.Empty,
    };

    private static ResultadoRevision<ArchivoParaAbrir> NoEncontrado() =>
        new(null, new CargaDocumentosError(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado));

    private static ResultadoRevision<ArchivoParaAbrir> NoDisponible() =>
        new(null, new CargaDocumentosError(CargaDocumentosErrores.ArchivoNoDisponible, CargaDocumentosErrores.MensajeArchivoNoDisponible));

    private static ResultadoRevision<ArchivoParaAbrir> TipoNoVisible() =>
        new(null, new CargaDocumentosError(CargaDocumentosErrores.ArchivoTipoNoVisible, CargaDocumentosErrores.MensajeArchivoTipoNoVisible));
}

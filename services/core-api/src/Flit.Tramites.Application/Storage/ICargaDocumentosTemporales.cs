namespace Flit.Tramites.Application.Storage;

/// <summary>
/// Almacenamiento temporal CIFRADO de los archivos de un lote de carga masiva de documentos (Épica #14676, HU #14997,
/// ADR-0100 §3 y ADR-0070 §D4). Cada lote tiene su propia clave de datos (DEK) que solo se persiste envuelta en
/// <c>carga_documentos_batches.dek_wrapped</c>; destruirla (purga o cancelación) deja ilegible lo guardado.
/// <para>No usa <see cref="IAttachmentStorage"/>: ese es el almacén de los adjuntos definitivos y bufferiza en memoria.</para>
/// </summary>
public interface ICargaDocumentosTemporales
{
    /// <summary>Genera la DEK de un lote nuevo y la devuelve envuelta (valor de <c>dek_wrapped</c>).</summary>
    byte[] GenerarDekEnvuelta();

    /// <summary>
    /// Cifra <paramref name="contenidoEnClaro"/> con la DEK del lote y lo sube. Devuelve el id opaco del almacenamiento
    /// (<c>storage_path</c>) y el tamaño y SHA-256 del archivo CIFRADO. El stream no se cierra.
    /// </summary>
    Task<StoredFile> GuardarAsync(
        byte[] dekEnvuelta, Guid loteId, Guid archivoId, Stream contenidoEnClaro, CancellationToken ct = default);

    /// <summary>
    /// Descifra hacia <paramref name="destinoEnClaro"/> el archivo guardado con <see cref="GuardarAsync"/> (lo usa el worker de
    /// F3). <c>false</c> si el objeto ya no existe. Con la DEK ausente o alterada lanza una excepción de cifrado.
    /// </summary>
    Task<bool> LeerAsync(
        byte[]? dekEnvuelta, Guid loteId, Guid archivoId, string storagePath, Stream destinoEnClaro, CancellationToken ct = default);

    /// <summary>
    /// Borrado BEST-EFFORT de objetos ya subidos que quedaron sin fila en la base (un zip que abortó a mitad, una fila que no se pudo
    /// registrar) o de los de un lote purgado. Hoy el file-manager no expone borrado, así que la garantía real es la clave: todos
    /// los objetos del lote están cifrados con su DEK y destruirla (purga o cancelación) los deja ilegibles, también a los huérfanos.
    /// Nunca lanza: un fallo aquí no debe tumbar la subida ni la purga.
    /// </summary>
    void Descartar(IEnumerable<string> storagePaths);
}

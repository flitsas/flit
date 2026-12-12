using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100 §3) — <see cref="ICargaDocumentosTemporales"/> sobre el cifrado por lote (AES-256-GCM,
/// formato FLZ1, DEK envuelta con Data Protection) y el file-manager que ya usa el lote de consolidados (ADR-0070 §D4). Se
/// reutilizan los dos puertos SIN modificarlos; el archivo cifrado pasa por un temporal en disco (nunca el contenido entero en
/// memoria) que se borra al terminar.
/// <para><b>Número de parte.</b> El cifrador deriva la subclave con (lote, parte). Aquí la «parte» es un entero positivo estable
/// derivado del id del archivo (<see cref="ParteDe"/>): cada archivo cifra con su propia subclave y descifrar necesita el mismo
/// id. Además cada cifrado usa una sal aleatoria nueva, así que la unicidad (clave, nonce) no depende de ese número.</para>
/// <para>El objeto queda en el file-manager con el nombre y la etiqueta del lote de consolidados (<c>lote-…-parte-n.flz</c>,
/// <c>consolidado_lote_parte</c>): es ilegible sin la DEK y no lleva datos del documento. Borrado = destruir la DEK (el
/// file-manager no expone borrado).</para>
/// </summary>
internal sealed class CargaDocumentosTemporales(
    IConsolidadoLoteCipher cifrador,
    IConsolidadoLoteParteStorage almacen) : ICargaDocumentosTemporales
{
    public byte[] GenerarDekEnvuelta() => cifrador.GenerarDekEnvuelta();

    public async Task<StoredFile> GuardarAsync(
        byte[] dekEnvuelta, Guid loteId, Guid archivoId, Stream contenidoEnClaro, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dekEnvuelta);
        ArgumentNullException.ThrowIfNull(contenidoEnClaro);

        var ruta = Path.Combine(Path.GetTempPath(), $"flit-carga-doc-{Guid.NewGuid():N}.flz");
        try
        {
            await using (var cifrado = new FileStream(
                ruta, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await cifrador.CifrarAsync(dekEnvuelta, loteId, ParteDe(archivoId), contenidoEnClaro, cifrado, ct).ConfigureAwait(false);
            }

            return await almacen.SubirAsync(loteId, ParteDe(archivoId), ruta, ct).ConfigureAwait(false);
        }
        finally
        {
            TryBorrar(ruta);
        }
    }

    public async Task<bool> LeerAsync(
        byte[]? dekEnvuelta, Guid loteId, Guid archivoId, string storagePath, Stream destinoEnClaro, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storagePath);
        ArgumentNullException.ThrowIfNull(destinoEnClaro);

        await using var cifrado = await almacen.OpenReadAsync(storagePath, ct).ConfigureAwait(false);
        if (cifrado is null)
            return false;
        await cifrador.DescifrarAsync(dekEnvuelta, loteId, ParteDe(archivoId), cifrado, destinoEnClaro, ct).ConfigureAwait(false);
        return true;
    }

    public void Descartar(IEnumerable<string> storagePaths)
    {
        ArgumentNullException.ThrowIfNull(storagePaths);
        foreach (var ruta in storagePaths.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal))
        {
            try
            {
                almacen.Delete(ruta);
            }
#pragma warning disable CA1031 // Best-effort: la garantía es destruir la DEK, no este borrado.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }
    }

    /// <summary>Entero positivo estable (1..int.MaxValue) derivado del id del archivo.</summary>
    internal static int ParteDe(Guid archivoId)
    {
        Span<byte> bytes = stackalloc byte[16];
        archivoId.TryWriteBytes(bytes, bigEndian: true, out _);
        var valor = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes[12..]) & int.MaxValue;
        return valor == 0 ? 1 : valor;
    }

    private static void TryBorrar(string ruta)
    {
        try
        {
            File.Delete(ruta);
        }
        catch (IOException)
        {
            // Temporal cifrado: el sistema operativo lo limpia; no debe tumbar la subida.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

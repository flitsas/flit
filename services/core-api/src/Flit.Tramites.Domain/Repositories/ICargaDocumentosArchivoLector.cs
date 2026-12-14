using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Épica #14676 (ruta «ver archivo» de la revisión) — lectura de UN archivo temporal del lote para abrirlo. Es el único puerto que
/// devuelve <c>storage_path</c> fuera del worker; acotado por compañía + lote + archivo. NO devuelve <c>ocr_data</c>.
/// </summary>
public interface ICargaDocumentosArchivoLector
{
    /// <summary>
    /// El archivo (sin <c>ocr_data</c>) con su ubicación temporal y tipo registrado, o <c>null</c> si no existe en ese lote y
    /// compañía o es el zip contenedor (no se abre).
    /// </summary>
    Task<CargaDocumentosFile?> ObtenerParaAbrirAsync(Guid loteId, Guid tenantId, Guid archivoId, CancellationToken ct = default);
}

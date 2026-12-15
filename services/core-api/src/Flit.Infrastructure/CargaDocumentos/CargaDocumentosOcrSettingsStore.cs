using Flit.Admin.Application.Plataforma.CargaDocumentosOcr;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Persistencia de <c>admin.carga_documentos_ocr_settings</c> (Épica #14676, HU #15009): fila única global. Sin fila vale el valor por
/// defecto (OCR encendido, zip de 200 MB); la primera escritura la crea.
/// </summary>
internal sealed class CargaDocumentosOcrSettingsStore(FlitDbContext db) : ICargaDocumentosOcrSettingsStore
{
    public async Task<CargaDocumentosOcrSettings> GetAsync(CancellationToken cancellationToken)
    {
        var row = await db.CargaDocumentosOcrSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? CargaDocumentosOcrSettings.Default : ToSettings(row);
    }

    public async Task<CargaDocumentosOcrSettings> SaveAsync(
        bool? enabled, int? maxZipMb, string reason, string actorName, Guid? actorUserId, CancellationToken cancellationToken)
    {
        var row = await db.CargaDocumentosOcrSettings.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            row = new CargaDocumentosOcrSettingsRow
            {
                Id = Guid.CreateVersion7(),
                OcrEnabled = CargaDocumentosOcrCatalog.DefaultOcrEnabled,
                MaxZipMb = CargaDocumentosOcrCatalog.DefaultMaxZipMb,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.CargaDocumentosOcrSettings.Add(row);
        }

        if (enabled is { } e)
            row.OcrEnabled = e;
        if (maxZipMb is { } zip)
            row.MaxZipMb = zip;
        row.Reason = reason;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedBy = actorUserId;
        row.UpdatedByName = actorName;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToSettings(row);
    }

    private static CargaDocumentosOcrSettings ToSettings(CargaDocumentosOcrSettingsRow row) =>
        new(row.OcrEnabled, row.MaxZipMb, row.Reason, row.UpdatedByName, row.UpdatedAt);
}

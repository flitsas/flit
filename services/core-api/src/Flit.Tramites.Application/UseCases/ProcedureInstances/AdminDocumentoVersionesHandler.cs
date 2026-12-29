using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Versión anterior de un documento, para el Super Admin (HU #15252).</summary>
public sealed record VersionAnteriorDto(
    Guid VersionId,
    string Tipo,
    string Nombre,
    string Filename,
    string Mimetype,
    long SizeBytes,
    DateTimeOffset ReplacedAt,
    Guid? ReplacedByUserId,
    string? ReplacedByName,
    string Motivo,
    Guid? ReplacementAttachmentId,
    DateTimeOffset UploadedAt);

public sealed record VersionesAnterioresResponse(IReadOnlyList<VersionAnteriorDto> Versiones);

/// <summary>
/// HU #15252 (ADR-0105) — consulta, vista y descarga de las versiones anteriores. El rol lo exige el endpoint. Todo se
/// busca dentro del trámite y del tenant indicados: un id de otro trámite es <c>not_found</c>.
/// </summary>
public sealed class AdminDocumentoVersionesHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    IDocumentTypeCatalog? documentTypes = null)
{
    public async Task<(VersionesAnterioresResponse? Result, string? Error)> ListarAsync(
        Guid id, Guid tenantId, CancellationToken ct = default)
    {
        var versiones = await LeerAsync(id, tenantId, ct).ConfigureAwait(false);
        if (versiones is null)
            return (null, "not_found");

        var userIds = versiones.Where(v => v.ReplacedBy is not null).Select(v => v.ReplacedBy!.Value).Distinct().ToList();
        var autores = userIds.Count == 0
            ? null
            : await repo.GetUserDisplayNamesAsync(userIds, ct).ConfigureAwait(false);
        var nombres = documentTypes is null || versiones.Count == 0
            ? null
            : await documentTypes.ListNamesAsync(ct).ConfigureAwait(false);

        return (new VersionesAnterioresResponse(versiones
            .OrderByDescending(v => v.ReplacedAt)
            .ThenByDescending(v => v.Id)
            .Select(v => new VersionAnteriorDto(
                v.Id,
                v.Tipo,
                nombres is not null && nombres.TryGetValue(v.Tipo, out var n) && !string.IsNullOrWhiteSpace(n) ? n : v.Tipo,
                v.Filename,
                v.Mimetype,
                v.SizeBytes,
                v.ReplacedAt,
                v.ReplacedBy,
                v.ReplacedBy is { } uid && autores is not null && autores.TryGetValue(uid, out var autor) ? autor : null,
                v.Motivo,
                v.ReplacementAttachmentId,
                v.UploadedAt))
            .ToList()), null);
    }

    public async Task<(AttachmentPreviewUrlResult? Result, string? Error)> PreviewUrlAsync(
        Guid id, Guid tenantId, Guid versionId, CancellationToken ct = default)
    {
        var version = await BuscarAsync(id, tenantId, versionId, ct).ConfigureAwait(false);
        if (version is null)
            return (null, "not_found");

        var url = await storage.GetPresignedViewUrlAsync(version.StoragePath, ct).ConfigureAwait(false);
        return url is null
            ? (null, "storage_unavailable")
            : (new AttachmentPreviewUrlResult(url.Value.Url, url.Value.ExpiresAt, version.Filename), null);
    }

    public async Task<(AttachmentDownload? Result, string? Error)> DescargarAsync(
        Guid id, Guid tenantId, Guid versionId, CancellationToken ct = default)
    {
        var version = await BuscarAsync(id, tenantId, versionId, ct).ConfigureAwait(false);
        if (version is null)
            return (null, "not_found");

        var stream = await storage.OpenReadAsync(version.StoragePath, ct).ConfigureAwait(false);
        return stream is null
            ? (null, "file_missing")
            : (new AttachmentDownload(
                stream,
                string.IsNullOrWhiteSpace(version.Mimetype) ? "application/octet-stream" : version.Mimetype,
                string.IsNullOrWhiteSpace(version.Filename) ? version.Tipo : version.Filename), null);
    }

    private async Task<ProcedureInstanceAttachmentVersion?> BuscarAsync(
        Guid id, Guid tenantId, Guid versionId, CancellationToken ct) =>
        (await LeerAsync(id, tenantId, ct).ConfigureAwait(false))?.FirstOrDefault(v => v.Id == versionId);

    private async Task<IReadOnlyList<ProcedureInstanceAttachmentVersion>?> LeerAsync(
        Guid id, Guid tenantId, CancellationToken ct)
    {
        if (await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct).ConfigureAwait(false) is null)
            return null;
        var datos = await repo.GetVersionesAnterioresAsync(id, tenantId, ct).ConfigureAwait(false);
        return datos?.Versiones ?? [];
    }
}

using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15003 (Épica #14676, ADR-0100 §5.7) — lectura y decisiones de la revisión del lote
/// (<see cref="ICargaDocumentosRevisionRepository"/>). Todo acotado por <c>tenant_id</c> + lote; las decisiones, además, por el
/// dueño (<c>principal_key</c>) y bajo el lock del lote.
/// </summary>
internal sealed partial class CargaDocumentosLoteRepository : ICargaDocumentosRevisionRepository
{
    public async Task<IReadOnlyList<CargaDocumentosFile>> ObtenerArchivosAsync(
        Guid loteId, Guid tenantId, CancellationToken ct = default) =>
        // Sin storage_path ni ocr_data: la revisión no necesita la ubicación temporal ni el JSON crudo (datos personales).
        await db.CargaDocumentosFiles.AsNoTracking()
            .Where(f => f.BatchId == loteId && f.TenantId == tenantId)
            .OrderBy(f => f.OriginalName).ThenBy(f => f.Id)
            .Select(f => new CargaDocumentosFile
            {
                Id = f.Id,
                TenantId = f.TenantId,
                BatchId = f.BatchId,
                TargetInstanceId = f.TargetInstanceId,
                OriginalName = f.OriginalName,
                FolderCode = f.FolderCode,
                Mimetype = f.Mimetype,
                SizeBytes = f.SizeBytes,
                AnalysisStatus = f.AnalysisStatus,
                ProposedDocTipo = f.ProposedDocTipo,
                DocTipoSource = f.DocTipoSource,
                OcrState = f.OcrState,
                OcrOk = f.OcrOk,
                OcrMessage = f.OcrMessage,
                ErrorCode = f.ErrorCode,
                DecisionInclude = f.DecisionInclude,
                DecisionDocTipo = f.DecisionDocTipo,
                DecisionInstanceId = f.DecisionInstanceId,
                DecisionReplace = f.DecisionReplace,
                ConfirmStatus = f.ConfirmStatus,
                CreatedAt = f.CreatedAt,
            })
            .ToListAsync(ct).ConfigureAwait(false);

    public async Task<GuardarDecisionesEstado> GuardarDecisionesAsync(
        Guid loteId,
        Guid tenantId,
        Guid principalKey,
        IReadOnlyList<DecisionArchivoAplicar> decisiones,
        DateTimeOffset ahora,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(decisiones);
        var instante = ahora.ToUniversalTime();
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                // Lock del lote: una decisión no se cruza con la purga ni con la confirmación.
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM tramites.carga_documentos_batches WHERE id = {loteId} AND tenant_id = {tenantId} AND principal_key = {principalKey} FOR UPDATE",
                    ct).ConfigureAwait(false);

                var lote = await db.CargaDocumentosBatches.AsNoTracking()
                    .Where(b => b.Id == loteId && b.TenantId == tenantId && b.PrincipalKey == principalKey)
                    .Select(b => new { b.Status, b.PurgedAt })
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (lote is null)
                    return GuardarDecisionesEstado.LoteNoEncontrado;
                if (lote.Status != CargaDocumentosLoteEstado.ListoRevision)
                {
                    // Un lote cancelado también está purgado, pero no «venció»: solo «expirado» responde lote_expirado.
                    return lote.Status == CargaDocumentosLoteEstado.Expirado
                        ? GuardarDecisionesEstado.LoteExpirado
                        : GuardarDecisionesEstado.LoteNoListo;
                }

                if (lote.PurgedAt is not null)
                    return GuardarDecisionesEstado.LoteExpirado;

                var analizado = CargaDocumentosAnalisisEstado.Analizado;
                foreach (var d in decisiones)
                {
                    var archivoId = d.ArchivoId;
                    var incluir = d.Incluir;
                    var tipo = d.DocTipo;
                    var instancia = d.InstanceId;
                    var reemplazar = d.Reemplazar;
                    await db.CargaDocumentosFiles
                        .Where(f => f.Id == archivoId && f.BatchId == loteId && f.TenantId == tenantId && f.AnalysisStatus == analizado)
                        .ExecuteUpdateAsync(
                            s => s.SetProperty(f => f.DecisionInclude, incluir)
                                .SetProperty(f => f.DecisionDocTipo, tipo)
                                .SetProperty(f => f.DecisionInstanceId, instancia)
                                .SetProperty(f => f.DecisionReplace, reemplazar)
                                .SetProperty(f => f.UpdatedAt, instante),
                            ct).ConfigureAwait(false);
                }

                await db.CargaDocumentosBatches
                    .Where(b => b.Id == loteId && b.TenantId == tenantId)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(b => b.LastActivityAt, instante).SetProperty(b => b.UpdatedAt, instante),
                        ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                return GuardarDecisionesEstado.Guardado;
            }
        }).ConfigureAwait(false);
    }
}

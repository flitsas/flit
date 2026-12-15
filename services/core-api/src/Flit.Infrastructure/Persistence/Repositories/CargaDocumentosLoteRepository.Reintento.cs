using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15004 (Épica #14676, AC «Fallo parcial») — reintento manual de los archivos que fallaron por causa técnica
/// (<see cref="ICargaDocumentosReintentoRepository"/>). Todo acotado por <c>tenant_id</c> + dueño; SQL solo parametrizado.
/// NO escribe en <c>procedure_instance_attachments</c>: el adjuntado lo hace el mismo worker de la confirmación.
/// </summary>
internal sealed partial class CargaDocumentosLoteRepository : ICargaDocumentosReintentoRepository
{
    public async Task<ReintentarLoteResultado> ReintentarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, IReadOnlyCollection<Guid>? archivoIds,
        DateTimeOffset ahora, CancellationToken ct = default)
    {
        var instante = ahora.ToUniversalTime();
        var ids = archivoIds is { Count: > 0 } ? archivoIds.Distinct().ToArray() : null;
        try
        {
            var strategy = db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(() => ReintentarEnTransaccionAsync(loteId, tenantId, principalKey, actorUserId, ids, instante, ct))
                .ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // Carrera: otro lote del principal tomó el cupo entre la comprobación y el cambio de estado.
            return await LoteActivoDeAsync(loteId, principalKey, ct).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == UniqueViolation)
        {
            return await LoteActivoDeAsync(loteId, principalKey, ct).ConfigureAwait(false);
        }
    }

    private async Task<ReintentarLoteResultado> ReintentarEnTransaccionAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, Guid[]? ids, DateTimeOffset instante, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (tx.ConfigureAwait(false))
        {
            // Lock del lote: el reintento no se cruza con la purga, con el cierre ni con otro reintento (doble clic).
            var lote = await db.CargaDocumentosBatches
                .FromSqlInterpolated($"""
                    SELECT * FROM tramites.carga_documentos_batches
                     WHERE id = {loteId} AND tenant_id = {tenantId} AND principal_key = {principalKey}
                       FOR UPDATE
                    """)
                .AsNoTracking()
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (lote is null)
                return new ReintentarLoteResultado(ReintentarLoteEstado.NoEncontrado);
            if (lote.Status == CargaDocumentosLoteEstado.Confirmando)
                return new ReintentarLoteResultado(ReintentarLoteEstado.YaReintentando);
            if (lote.Status == CargaDocumentosLoteEstado.Expirado || lote.PurgedAt is not null)
                return new ReintentarLoteResultado(ReintentarLoteEstado.Expirado);
            if (lote.Status != CargaDocumentosLoteEstado.CompletadoParcial)
                return new ReintentarLoteResultado(ReintentarLoteEstado.NoReintentable);
            // Vencido aunque la purga todavía no lo haya recogido: sin tiempo (o sin clave) no hay temporales que reintentar.
            if (lote.DekWrapped is null || (lote.ExpiresAt is { } vence && vence <= instante))
                return new ReintentarLoteResultado(ReintentarLoteEstado.Expirado);

            var analizado = CargaDocumentosAnalisisEstado.Analizado;
            var fallido = CargaDocumentosConfirmEstado.Fallido;
            var pendiente = CargaDocumentosConfirmEstado.Pendiente;
            var motivos = new[] { CargaDocumentosMotivos.ErrorAlmacenamiento, CargaDocumentosMotivos.ErrorTecnico };

            var elegibles = db.CargaDocumentosFiles
                .Where(f => f.BatchId == loteId && f.TenantId == tenantId && f.AnalysisStatus == analizado
                    && f.ConfirmStatus == fallido && f.ConfirmReasonCode != null && motivos.Contains(f.ConfirmReasonCode)
                    && f.StoragePath != null);
            if (ids is not null)
                elegibles = elegibles.Where(f => ids.Contains(f.Id));

            if (!await elegibles.AnyAsync(ct).ConfigureAwait(false))
                return new ReintentarLoteResultado(ReintentarLoteEstado.NoReintentable);

            // El cupo de «un lote activo por principal»: confirmando es activo y otro lote del dueño pudo nacer tras el cierre de este.
            var activos = CargaDocumentosLoteEstado.Activos.ToArray();
            var otroActivo = await db.CargaDocumentosBatches.AsNoTracking()
                .Where(b => b.PrincipalKey == principalKey && b.Id != loteId && activos.Contains(b.Status))
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (otroActivo is { } ocupa)
                return new ReintentarLoteResultado(ReintentarLoteEstado.LoteActivo, 0, ocupa);

            // Vuelven a la cola: intentos y lease en cero (reintento «con presupuesto completo»). El motivo anterior se CONSERVA mientras
            // el archivo está pendiente: marca de «ya hubo un intento» para que el adjuntado reconozca el adjunto que dejó el anterior.
            var reintentados = await elegibles.ExecuteUpdateAsync(
                s => s.SetProperty(f => f.ConfirmStatus, pendiente)
                    .SetProperty(f => f.Attempts, (short)0)
                    .SetProperty(f => f.LeaseUntil, (DateTimeOffset?)null)
                    .SetProperty(f => f.UpdatedAt, (DateTimeOffset?)instante),
                ct).ConfigureAwait(false);

            await db.CargaDocumentosBatches
                .Where(b => b.Id == loteId && b.TenantId == tenantId)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(b => b.Status, CargaDocumentosLoteEstado.Confirmando)
                        .SetProperty(b => b.FinishedAt, (DateTimeOffset?)null)
                        .SetProperty(b => b.ExpiresAt, (DateTimeOffset?)null)
                        .SetProperty(b => b.LastActivityAt, instante)
                        .SetProperty(b => b.LastClaimedAt, (DateTimeOffset?)null)
                        .SetProperty(b => b.UpdatedAt, (DateTimeOffset?)instante)
                        .SetProperty(b => b.UpdatedBy, actorUserId),
                    ct).ConfigureAwait(false);

            db.CargaDocumentosAudits.Add(new CargaDocumentosAudit
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantId,
                BatchId = loteId,
                Event = CargaDocumentosAuditEvento.LoteConfirmado,
                ActorUserId = actorUserId,
                // Solo contadores: ni nombres de archivo ni contenido.
                Detail = $"{{\"reintento\":true,\"reintentados\":{reintentados},\"archivos\":{lote.FilesCount},\"tramites\":{lote.TotalTramites}}}",
                CreatedAt = instante,
            });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            db.ChangeTracker.Clear();
            return new ReintentarLoteResultado(ReintentarLoteEstado.Reintentado, reintentados);
        }
    }

    private async Task<ReintentarLoteResultado> LoteActivoDeAsync(Guid loteId, Guid principalKey, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var activos = CargaDocumentosLoteEstado.Activos.ToArray();
        var otro = await db.CargaDocumentosBatches.AsNoTracking()
            .Where(b => b.PrincipalKey == principalKey && b.Id != loteId && activos.Contains(b.Status))
            .Select(b => (Guid?)b.Id)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return new ReintentarLoteResultado(ReintentarLoteEstado.LoteActivo, 0, otro);
    }
}

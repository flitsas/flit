using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Flit.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15004 (Épica #14676, ADR-0100 §5.8) — confirmación del lote (<see cref="ICargaDocumentosConfirmacionRepository"/>): la
/// transición a <c>confirmando</c>, la cola de adjuntado por archivo del worker y el cierre del lote. Todo acotado por
/// <c>tenant_id</c> + <c>batch_id</c>; SQL solo parametrizado. NO escribe en <c>procedure_instance_attachments</c>.
/// </summary>
internal sealed partial class CargaDocumentosLoteRepository : ICargaDocumentosConfirmacionRepository
{
    public async Task<ConfirmarLoteEstado> ConfirmarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, int marcados, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var instante = ahora.ToUniversalTime();
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                // Lock del lote: la confirmación no se cruza con una decisión, con la purga ni con otra confirmación (doble clic).
                var lote = await db.CargaDocumentosBatches
                    .FromSqlInterpolated($"""
                        SELECT * FROM tramites.carga_documentos_batches
                         WHERE id = {loteId} AND tenant_id = {tenantId} AND principal_key = {principalKey}
                           FOR UPDATE
                        """)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (lote is null)
                    return ConfirmarLoteEstado.NoEncontrado;
                if (lote.Status is CargaDocumentosLoteEstado.Confirmando or CargaDocumentosLoteEstado.Completado
                    or CargaDocumentosLoteEstado.CompletadoParcial)
                    return ConfirmarLoteEstado.YaConfirmado;
                if (lote.Status == CargaDocumentosLoteEstado.Expirado
                    || (lote.Status == CargaDocumentosLoteEstado.ListoRevision && lote.PurgedAt is not null))
                    return ConfirmarLoteEstado.Expirado;
                if (lote.Status != CargaDocumentosLoteEstado.ListoRevision)
                    return ConfirmarLoteEstado.NoListo;

                var analizado = CargaDocumentosAnalisisEstado.Analizado;
                var pendiente = CargaDocumentosConfirmEstado.Pendiente;
                var omitido = CargaDocumentosConfirmEstado.Omitido;
                var errorTecnico = CargaDocumentosMotivos.ErrorTecnico;

                // Los intentos del análisis no cuentan para el adjuntado.
                await db.CargaDocumentosFiles
                    .Where(f => f.BatchId == loteId && f.TenantId == tenantId && f.AnalysisStatus == analizado
                        && f.ConfirmStatus == pendiente)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(f => f.Attempts, (short)0)
                            .SetProperty(f => f.LeaseUntil, (DateTimeOffset?)null)
                            .SetProperty(f => f.UpdatedAt, instante),
                        ct).ConfigureAwait(false);

                // Lo que no se pudo analizar no se adjunta: queda omitido con el motivo del análisis.
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE tramites.carga_documentos_files
                       SET confirm_status = {omitido}, confirm_reason_code = COALESCE(error_code, {errorTecnico}),
                           lease_until = NULL, updated_at = {instante}
                     WHERE batch_id = {loteId} AND tenant_id = {tenantId}
                       AND analysis_status <> {analizado} AND confirm_status = {pendiente}
                    """, ct).ConfigureAwait(false);

                await db.CargaDocumentosBatches
                    .Where(b => b.Id == loteId && b.TenantId == tenantId)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(b => b.Status, CargaDocumentosLoteEstado.Confirmando)
                            .SetProperty(b => b.ConfirmedAt, (DateTimeOffset?)instante)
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
                    Detail = $"{{\"marcados\":{marcados},\"archivos\":{lote.FilesCount},\"tramites\":{lote.TotalTramites}}}",
                    CreatedAt = instante,
                });
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                return ConfirmarLoteEstado.Confirmado;
            }
        }).ConfigureAwait(false);
    }

    public async Task<ArchivoLoteReclamado?> ReclamarSiguienteConfirmacionAsync(
        string reclamante, int leaseSegundos, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reclamante);
        ArgumentOutOfRangeException.ThrowIfLessThan(leaseSegundos, 1);
        var confirmando = CargaDocumentosLoteEstado.Confirmando;
        var analizado = CargaDocumentosAnalisisEstado.Analizado;
        var pendiente = CargaDocumentosConfirmEstado.Pendiente;

        // Elegible: analizado, pendiente de confirmar, sin lease vigente y sin otro archivo del MISMO trámite en vuelo (o esperando su
        // reintento): dos adjuntos a la vez al mismo trámite chocarían por el token de concurrencia del trámite. «lease_until» en
        // este carril es el reclamo en vuelo o el «no antes de» de un reintento; el análisis lo dejó en NULL.
        var archivos = await db.CargaDocumentosFiles
            .FromSqlInterpolated($"""
                WITH lote AS (
                    SELECT b.id
                      FROM tramites.carga_documentos_batches b
                     WHERE b.status = {confirmando} AND b.purged_at IS NULL
                       AND EXISTS (
                           SELECT 1 FROM tramites.carga_documentos_files r
                            WHERE r.batch_id = b.id AND r.tenant_id = b.tenant_id
                              AND r.analysis_status = {analizado} AND r.confirm_status = {pendiente}
                              AND (r.lease_until IS NULL OR r.lease_until <= now())
                              AND NOT EXISTS (
                                  SELECT 1 FROM tramites.carga_documentos_files o
                                   WHERE o.batch_id = r.batch_id AND o.id <> r.id AND o.confirm_status = {pendiente}
                                     AND o.lease_until > now()
                                     AND COALESCE(o.decision_instance_id, o.target_instance_id) IS NOT NULL
                                     AND COALESCE(o.decision_instance_id, o.target_instance_id)
                                       = COALESCE(r.decision_instance_id, r.target_instance_id)))
                     ORDER BY b.last_claimed_at NULLS FIRST, b.created_at, b.id
                     LIMIT 1
                       FOR UPDATE OF b SKIP LOCKED),
                archivo AS (
                    SELECT f.id
                      FROM tramites.carga_documentos_files f
                      JOIN lote ON f.batch_id = lote.id
                     WHERE f.analysis_status = {analizado} AND f.confirm_status = {pendiente}
                       AND (f.lease_until IS NULL OR f.lease_until <= now())
                       AND NOT EXISTS (
                           SELECT 1 FROM tramites.carga_documentos_files o
                            WHERE o.batch_id = f.batch_id AND o.id <> f.id AND o.confirm_status = {pendiente}
                              AND o.lease_until > now()
                              AND COALESCE(o.decision_instance_id, o.target_instance_id) IS NOT NULL
                              AND COALESCE(o.decision_instance_id, o.target_instance_id)
                                = COALESCE(f.decision_instance_id, f.target_instance_id))
                     ORDER BY f.created_at, f.id
                     LIMIT 1
                       FOR UPDATE OF f SKIP LOCKED),
                reclamado AS (
                    UPDATE tramites.carga_documentos_files f
                       SET attempts = f.attempts + 1,
                           lease_until = now() + make_interval(secs => {leaseSegundos}),
                           updated_at = now()
                      FROM archivo
                     WHERE f.id = archivo.id
                    RETURNING f.*),
                sellado AS (
                    UPDATE tramites.carga_documentos_batches b
                       SET last_claimed_at = now(), updated_at = now()
                      FROM reclamado
                     WHERE b.id = reclamado.batch_id AND b.tenant_id = reclamado.tenant_id
                    RETURNING b.id)
                SELECT reclamado.* FROM reclamado
                """)
            .AsNoTracking()
            .ToListAsync(ct).ConfigureAwait(false);
        if (archivos.Count == 0)
            return null;

        var archivo = archivos[0];
        var lote = await db.CargaDocumentosBatches.AsNoTracking()
            .FirstAsync(b => b.Id == archivo.BatchId && b.TenantId == archivo.TenantId, ct).ConfigureAwait(false);
        return new ArchivoLoteReclamado(lote, archivo);
    }

    public async Task<bool> GuardarConfirmacionAsync(
        Guid tenantId, Guid loteId, Guid archivoId, ResultadoConfirmacionArchivo resultado, DateTimeOffset ahora, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(resultado);
        var instante = ahora.ToUniversalTime();
        var estado = resultado.Estado;
        var motivo = resultado.Motivo;
        var adjunto = resultado.AdjuntoId;
        var pendiente = CargaDocumentosConfirmEstado.Pendiente;

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                var cerrados = await db.CargaDocumentosFiles
                    .Where(f => f.Id == archivoId && f.TenantId == tenantId && f.BatchId == loteId && f.ConfirmStatus == pendiente
                        && db.CargaDocumentosBatches.Any(b => b.Id == loteId && b.TenantId == tenantId
                            && b.Status == CargaDocumentosLoteEstado.Confirmando))
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(f => f.ConfirmStatus, estado)
                            .SetProperty(f => f.ConfirmReasonCode, motivo)
                            .SetProperty(f => f.AttachmentId, adjunto)
                            .SetProperty(f => f.LeaseUntil, (DateTimeOffset?)null)
                            .SetProperty(f => f.UpdatedAt, (DateTimeOffset?)instante),
                        ct).ConfigureAwait(false);
                if (cerrados == 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return false;
                }

                // HU #15066 (Habeas Data) — en el lote de licencias del OT el JSON del OCR (propietario, documento…) solo se guardó para
                // pasarlo ya calculado a la LT individual. En cuanto el archivo queda en estado TERMINAL (adjuntado, omitido o fallido
                // no reintentable) se descarta, conservando solo el veredicto; no espera a la purga. Un fallo reintentable lo conserva
                // porque el reintento lo necesita.
                var terminal = estado != CargaDocumentosConfirmEstado.Fallido || !CargaDocumentosMotivos.EsReintentable(motivo);
                if (terminal)
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"""
                        UPDATE tramites.carga_documentos_files f
                           SET ocr_data = CASE WHEN f.ocr_data ? '_veredicto'
                                               THEN jsonb_build_object('_veredicto', f.ocr_data -> '_veredicto') ELSE NULL END
                         WHERE f.id = {archivoId} AND f.tenant_id = {tenantId} AND f.batch_id = {loteId} AND f.ocr_data IS NOT NULL
                           AND EXISTS (SELECT 1 FROM tramites.carga_documentos_batches b
                                        WHERE b.id = f.batch_id AND b.tenant_id = f.tenant_id AND b.kind = {CargaDocumentosTipoLote.LicenciasOt})
                        """, ct).ConfigureAwait(false);

                if (estado == CargaDocumentosConfirmEstado.Adjuntado)
                    await db.CargaDocumentosBatches.Where(b => b.Id == loteId && b.TenantId == tenantId)
                        .ExecuteUpdateAsync(
                            s => s.SetProperty(b => b.ConfirmedCount, b => b.ConfirmedCount + 1)
                                .SetProperty(b => b.UpdatedAt, (DateTimeOffset?)instante),
                            ct).ConfigureAwait(false);

                await tx.CommitAsync(ct).ConfigureAwait(false);
                return true;
            }
        }).ConfigureAwait(false);
    }

    public async Task<bool> ReprogramarConfirmacionAsync(
        Guid tenantId, Guid loteId, Guid archivoId, DateTimeOffset reintentoEn, CancellationToken ct = default)
    {
        var proximo = reintentoEn.ToUniversalTime();
        var pendiente = CargaDocumentosConfirmEstado.Pendiente;
        var n = await db.CargaDocumentosFiles
            .Where(f => f.Id == archivoId && f.TenantId == tenantId && f.BatchId == loteId && f.ConfirmStatus == pendiente
                && db.CargaDocumentosBatches.Any(b => b.Id == loteId && b.TenantId == tenantId
                    && b.Status == CargaDocumentosLoteEstado.Confirmando))
            .ExecuteUpdateAsync(
                s => s.SetProperty(f => f.LeaseUntil, (DateTimeOffset?)proximo)
                    .SetProperty(f => f.UpdatedAt, (DateTimeOffset?)DateTimeOffset.UtcNow),
                ct).ConfigureAwait(false);
        return n > 0;
    }

    public async Task<IReadOnlyList<LoteConfirmacionCerrado>> CerrarLotesConfirmadosAsync(
        int max, int retencionHoras, DateTimeOffset ahora, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        var confirmando = CargaDocumentosLoteEstado.Confirmando;
        var completado = CargaDocumentosLoteEstado.Completado;
        var parcial = CargaDocumentosLoteEstado.CompletadoParcial;
        var analizado = CargaDocumentosAnalisisEstado.Analizado;
        var pendiente = CargaDocumentosConfirmEstado.Pendiente;
        var fallido = CargaDocumentosConfirmEstado.Fallido;
        var instante = ahora.ToUniversalTime();

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IReadOnlyList<LoteConfirmacionCerrado>>(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                var lotes = await db.CargaDocumentosBatches
                    .FromSqlInterpolated($"""
                        UPDATE tramites.carga_documentos_batches b
                           SET status = CASE WHEN EXISTS (
                                   SELECT 1 FROM tramites.carga_documentos_files f
                                    WHERE f.batch_id = b.id AND f.tenant_id = b.tenant_id AND f.confirm_status = {fallido})
                                   THEN {parcial} ELSE {completado} END,
                               finished_at = {instante},
                               expires_at = {instante} + make_interval(hours => {retencionHoras}),
                               updated_at = {instante}
                         WHERE b.id IN (
                               SELECT x.id FROM tramites.carga_documentos_batches x
                                WHERE x.status = {confirmando} AND x.purged_at IS NULL
                                  AND NOT EXISTS (
                                      SELECT 1 FROM tramites.carga_documentos_files f
                                       WHERE f.batch_id = x.id AND f.tenant_id = x.tenant_id
                                         AND f.analysis_status = {analizado} AND f.confirm_status = {pendiente})
                                ORDER BY x.created_at
                                LIMIT {max}
                                  FOR UPDATE SKIP LOCKED)
                        RETURNING b.*
                        """)
                    .AsNoTracking()
                    .ToListAsync(ct).ConfigureAwait(false);

                var ids = lotes.Select(l => l.Id).ToList();
                var conteos = ids.Count == 0
                    ? []
                    : await db.CargaDocumentosFiles.AsNoTracking()
                        .Where(f => ids.Contains(f.BatchId))
                        .GroupBy(f => new { f.BatchId, f.ConfirmStatus })
                        .Select(g => new { g.Key.BatchId, g.Key.ConfirmStatus, N = g.Count() })
                        .ToListAsync(ct).ConfigureAwait(false);

                var cerrados = new List<LoteConfirmacionCerrado>(lotes.Count);
                foreach (var l in lotes)
                {
                    int De(string estado) => conteos.Where(c => c.BatchId == l.Id && c.ConfirmStatus == estado).Sum(c => c.N);
                    var (adjuntados, fallidos, omitidos) = (
                        De(CargaDocumentosConfirmEstado.Adjuntado), De(CargaDocumentosConfirmEstado.Fallido), De(CargaDocumentosConfirmEstado.Omitido));
                    db.CargaDocumentosAudits.Add(new CargaDocumentosAudit
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = l.TenantId,
                        BatchId = l.Id,
                        Event = CargaDocumentosAuditEvento.LoteFinalizado,
                        ActorUserId = null,
                        // Solo estado y contadores: ni nombres de archivo ni contenido.
                        Detail = $"{{\"estado\":\"{l.Status}\",\"adjuntados\":{adjuntados},\"fallidos\":{fallidos},\"omitidos\":{omitidos}}}",
                        CreatedAt = instante,
                    });
                    cerrados.Add(new LoteConfirmacionCerrado(l.Id, l.TenantId, l.RequestedByUserId, l.Status, adjuntados, fallidos, omitidos));

                    // HU #15006: «lote terminado» en la outbox del bus, en ESTA transacción (un cierre que revierte no notifica). El UPDATE
                    // de arriba solo alcanza lotes en «confirmando», así que cada lote se cierra, y se notifica, una sola vez.
                    bus?.Enqueue(TramitesEventos.CargaDocumentosLoteTerminado, 1, l.TenantId, TramitesEventos.Datos(
                        new LoteConfirmacionCerrado(l.Id, l.TenantId, l.RequestedByUserId, l.Status, adjuntados, fallidos, omitidos), l.PrincipalKey, l.Channel));
                }

                if (bus is not null && ids.Count > 0)
                    await db.CargaDocumentosBatches.Where(b => ids.Contains(b.Id))
                        .ExecuteUpdateAsync(s => s.SetProperty(b => b.ResultNotifiedAt, instante), ct).ConfigureAwait(false);

                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                return cerrados;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AvanceConfirmacionLote> ObtenerAvanceConfirmacionAsync(Guid loteId, Guid tenantId, CancellationToken ct = default)
    {
        var analizado = CargaDocumentosAnalisisEstado.Analizado;
        var pendiente = CargaDocumentosConfirmEstado.Pendiente;
        var conteos = await db.CargaDocumentosFiles.AsNoTracking()
            .Where(f => f.BatchId == loteId && f.TenantId == tenantId && (f.ConfirmStatus != pendiente || f.AnalysisStatus == analizado))
            .GroupBy(f => f.ConfirmStatus)
            .Select(g => new { Estado = g.Key, N = g.Count() })
            .ToListAsync(ct).ConfigureAwait(false);
        int De(string estado) => conteos.Where(c => c.Estado == estado).Sum(c => c.N);
        return new AvanceConfirmacionLote(
            De(CargaDocumentosConfirmEstado.Adjuntado),
            De(CargaDocumentosConfirmEstado.Omitido) + De(CargaDocumentosConfirmEstado.Fallido),
            De(CargaDocumentosConfirmEstado.Pendiente));
    }

    public async Task<IReadOnlyList<AdjuntoVigenteTramite>> ObtenerAdjuntosVigentesAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct = default) =>
        await db.ProcedureInstanceAttachments.AsNoTracking()
            .Where(a => a.ProcedureInstanceId == instanceId && a.TenantId == tenantId && !a.IsHistorico)
            .Select(a => new AdjuntoVigenteTramite(a.Id, a.Tipo, a.Filename, a.SizeBytes, a.Source, a.Provider, a.UploadedAt, a.UploadedBy))
            .ToListAsync(ct).ConfigureAwait(false);
}

using Flit.Infrastructure.CargaDocumentos;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #14997 (Épica #14676, ADR-0100) — <see cref="ICargaDocumentosLoteRepository"/> sobre EF Core. Toda lectura del dueño filtra
/// por <c>tenant_id</c> Y <c>principal_key</c>; el worker de F3 recibirá su propio método con <c>tenant_id</c> explícito. SQL
/// solo parametrizado (interpolación de EF). La unicidad (un lote activo por principal, idempotencia) la impone la base y aquí
/// solo se traduce el 23505.
/// </summary>
internal sealed partial class CargaDocumentosLoteRepository(
    FlitDbContext db, ILogger<CargaDocumentosLoteRepository>? logger = null, Flit.Platform.Sdk.Messaging.IPlatformOutbox? bus = null) : ICargaDocumentosLoteRepository, ICargaDocumentosProcesoRepository
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    internal const string IndiceLoteActivo = "uq_cd_batches_active_per_principal";
    private const string UniqueViolation = "23505";

    public async Task<CargaDocumentosSettings> ObtenerSettingsAsync(CancellationToken ct = default) =>
        await db.CargaDocumentosSettings.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false)
        ?? CargaDocumentosSettings.Default;

    public Task<CargaDocumentosBatch?> ObtenerDelPrincipalAsync(
        Guid loteId, Guid tenantId, Guid principalKey, CancellationToken ct = default) =>
        db.CargaDocumentosBatches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == loteId && b.TenantId == tenantId && b.PrincipalKey == principalKey, ct);

    public Task<CargaDocumentosBatch?> ObtenerActivoAsync(Guid principalKey, CancellationToken ct = default) =>
        db.CargaDocumentosBatches.AsNoTracking()
            .Where(b => b.PrincipalKey == principalKey
                && (b.Status == CargaDocumentosLoteEstado.Subiendo || b.Status == CargaDocumentosLoteEstado.EnCola
                    || b.Status == CargaDocumentosLoteEstado.Analizando || b.Status == CargaDocumentosLoteEstado.ListoRevision
                    || b.Status == CargaDocumentosLoteEstado.Confirmando))
            .OrderByDescending(b => b.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<CargaDocumentosBatch?> ObtenerPorIdempotenciaAsync(
        Guid tenantId, string canal, string clave, CancellationToken ct = default) =>
        db.CargaDocumentosBatches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Channel == canal && b.IdempotencyKey == clave, ct);

    public async Task<IReadOnlyList<CargaDocumentosBatchTramite>> ObtenerTramitesAsync(
        Guid loteId, Guid tenantId, CancellationToken ct = default) =>
        await db.CargaDocumentosBatchTramites.AsNoTracking()
            .Where(t => t.BatchId == loteId && t.TenantId == tenantId)
            .OrderBy(t => t.TramiteCode)
            .ToListAsync(ct).ConfigureAwait(false);

    public async Task<CrearLoteCargaResultado> CrearAsync(NuevoLoteCarga nuevo, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nuevo);

        var lote = new CargaDocumentosBatch
        {
            Id = nuevo.Id,
            TenantId = nuevo.TenantId,
            RequestedByUserId = nuevo.UsuarioId,
            RequestedRoleCode = nuevo.RolCodigo,
            Channel = nuevo.Canal,
            PrincipalType = nuevo.TipoPrincipal,
            PrincipalKey = nuevo.PrincipalKey,
            ConfirmationMode = nuevo.ModoConfirmacion,
            IdempotencyKey = nuevo.IdempotencyKey,
            RequestHash = nuevo.RequestHash,
            Origin = nuevo.Origen,
            Kind = nuevo.Tipo,
            Status = CargaDocumentosLoteEstado.Subiendo,
            OcrApplied = nuevo.OcrAplicado,
            TotalTramites = nuevo.Tramites.Count,
            DekWrapped = nuevo.DekEnvuelta,
            LastActivityAt = nuevo.Ahora,
            CreatedAt = nuevo.Ahora,
            CreatedBy = nuevo.UsuarioId ?? nuevo.PrincipalKey,
        };
        foreach (var t in nuevo.Tramites)
        {
            lote.Tramites.Add(new CargaDocumentosBatchTramite
            {
                Id = Guid.CreateVersion7(),
                TenantId = nuevo.TenantId,
                BatchId = lote.Id,
                ProcedureInstanceId = t.InstanceId,
                TramiteCode = t.TramiteCode,
                Plate = t.Plate,
                ProcedureId = t.ProcedureId,
                Vin = t.Vin,
                RequestedReference = t.RequestedReference,
                CreatedAt = nuevo.Ahora,
            });
        }

        db.CargaDocumentosBatches.Add(lote);
        db.CargaDocumentosAudits.Add(new CargaDocumentosAudit
        {
            Id = Guid.CreateVersion7(),
            TenantId = nuevo.TenantId,
            BatchId = lote.Id,
            Event = CargaDocumentosAuditEvento.LoteCreado,
            ActorUserId = nuevo.UsuarioId,
            // Sin datos personales: solo el modo, el canal y los contadores.
            Detail = $"{{\"canal\":\"{nuevo.Canal}\",\"origen\":\"{nuevo.Origen}\",\"tipo\":\"{nuevo.Tipo}\",\"totalTramites\":{nuevo.Tramites.Count},\"ocrAplicado\":{(nuevo.OcrAplicado ? "true" : "false")}}}",
            CreatedAt = nuevo.Ahora,
        });

        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return new CrearLoteCargaResultado(CrearLoteCargaEstado.Creado, lote);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation } pg)
        {
            db.ChangeTracker.Clear();

            // Carrera de dos envíos con la MISMA clave: el segundo puede chocar con el índice de lote activo antes que con el de
            // idempotencia. Si la clave ya creó un lote, la respuesta correcta es la repetición (o el conflicto), no «lote activo».
            if (nuevo.IdempotencyKey is { } clave
                && await ObtenerPorIdempotenciaAsync(nuevo.TenantId, nuevo.Canal, clave, ct).ConfigureAwait(false) is { } previo)
            {
                return previo.PrincipalKey == nuevo.PrincipalKey
                    && string.Equals(previo.RequestHash, nuevo.RequestHash, StringComparison.Ordinal)
                    ? new CrearLoteCargaResultado(CrearLoteCargaEstado.Repetido, previo)
                    : new CrearLoteCargaResultado(CrearLoteCargaEstado.IdempotenciaConflicto, null);
            }

            if (pg.ConstraintName == IndiceLoteActivo)
            {
                var activo = await ObtenerActivoAsync(nuevo.PrincipalKey, ct).ConfigureAwait(false);
                return new CrearLoteCargaResultado(CrearLoteCargaEstado.LoteActivo, null, activo?.Id);
            }

            throw;
        }
    }

    public async Task<AgregarArchivosResultado> AgregarArchivosAsync(
        Guid loteId,
        Guid tenantId,
        Guid principalKey,
        IReadOnlyList<NuevoArchivoLote> archivos,
        int maxArchivos,
        long maxBytes,
        DateTimeOffset ahora,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(archivos);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                // Lock del lote: dos subidas simultáneas del mismo lote no se pasan del tope juntas.
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM tramites.carga_documentos_batches WHERE id = {loteId} AND tenant_id = {tenantId} AND principal_key = {principalKey} FOR UPDATE",
                    ct).ConfigureAwait(false);

                var lote = await db.CargaDocumentosBatches.AsNoTracking()
                    .Where(b => b.Id == loteId && b.TenantId == tenantId && b.PrincipalKey == principalKey)
                    .Select(b => new { b.Status, b.FilesCount })
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (lote is null)
                    return new AgregarArchivosResultado(AgregarArchivosEstado.LoteNoEncontrado);
                if (lote.Status != CargaDocumentosLoteEstado.Subiendo)
                    return new AgregarArchivosResultado(AgregarArchivosEstado.LoteNoAdmiteArchivos);
                if (lote.FilesCount + archivos.Count > maxArchivos)
                    return new AgregarArchivosResultado(AgregarArchivosEstado.ExcedeTopeArchivos, lote.FilesCount);

                var bytesActuales = await db.CargaDocumentosFiles.AsNoTracking()
                    .Where(f => f.BatchId == loteId && f.TenantId == tenantId)
                    .SumAsync(f => (long?)f.SizeBytes, ct).ConfigureAwait(false) ?? 0L;
                if (bytesActuales + archivos.Sum(a => a.SizeBytes) > maxBytes)
                    return new AgregarArchivosResultado(AgregarArchivosEstado.ExcedeTopeBytes, lote.FilesCount);

                foreach (var a in archivos)
                {
                    db.CargaDocumentosFiles.Add(new CargaDocumentosFile
                    {
                        Id = a.Id,
                        TenantId = tenantId,
                        BatchId = loteId,
                        TargetInstanceId = a.TargetInstanceId,
                        OriginalName = a.OriginalName,
                        FolderCode = a.FolderCode,
                        Mimetype = a.Mimetype,
                        SizeBytes = a.SizeBytes,
                        Sha256 = a.Sha256,
                        StoragePath = a.StoragePath,
                        AnalysisStatus = CargaDocumentosAnalisisEstado.Pendiente,
                        OcrState = CargaDocumentosOcrEstado.SinPrompt,
                        ConfirmStatus = CargaDocumentosConfirmEstado.Pendiente,
                        CreatedAt = ahora,
                    });
                }

                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                var n = archivos.Count;
                await db.CargaDocumentosBatches
                    .Where(b => b.Id == loteId && b.TenantId == tenantId)
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(b => b.FilesCount, b => b.FilesCount + n)
                            .SetProperty(b => b.LastActivityAt, ahora)
                            .SetProperty(b => b.UpdatedAt, ahora),
                        ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                return new AgregarArchivosResultado(AgregarArchivosEstado.Agregado, lote.FilesCount + n);
            }
        }).ConfigureAwait(false);
    }

    public async Task RegistrarAuditoriaAsync(
        Guid tenantId, Guid loteId, string evento, Guid? actorUserId, string? detalleJson, CancellationToken ct = default)
    {
        db.CargaDocumentosAudits.Add(new CargaDocumentosAudit
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            BatchId = loteId,
            Event = evento,
            ActorUserId = actorUserId,
            Detail = detalleJson,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    // ── HU #14999 · expiración y purga de temporales ─────────────────────────────────────────────────────────────────

    private static readonly string[] EstadosNoTerminales =
    [
        CargaDocumentosLoteEstado.Subiendo, CargaDocumentosLoteEstado.EnCola,
        CargaDocumentosLoteEstado.Analizando, CargaDocumentosLoteEstado.ListoRevision,
    ];

    private static readonly string[] EstadosTerminales =
    [
        CargaDocumentosLoteEstado.Completado, CargaDocumentosLoteEstado.CompletadoParcial, CargaDocumentosLoteEstado.Fallido,
        CargaDocumentosLoteEstado.Cancelado, CargaDocumentosLoteEstado.Expirado,
    ];

    public async Task<IReadOnlyList<LotePurgableCarga>> ObtenerPurgablesAsync(
        PoliticaPurgaCarga politica, int max, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(politica);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        var ahora = politica.Ahora.ToUniversalTime();
        var limInactividad = politica.LimiteInactividad.ToUniversalTime();
        var limRetencion = politica.LimiteRetencion.ToUniversalTime();
        var noTerminales = EstadosNoTerminales;
        var terminales = EstadosTerminales;

        // Entre compañías por diseño (el worker no tiene JWT); cada lote se purga luego con SU tenant_id explícito.
        return await db.CargaDocumentosBatches.AsNoTracking()
            .Where(b => b.PurgedAt == null
                && b.Status != CargaDocumentosLoteEstado.Confirmando
                && ((b.ExpiresAt != null && b.ExpiresAt <= ahora)
                    || (noTerminales.Contains(b.Status) && b.LastActivityAt <= limInactividad)
                    || (terminales.Contains(b.Status) && b.ExpiresAt == null
                        && (b.FinishedAt ?? b.UpdatedAt ?? b.LastActivityAt) <= limRetencion)))
            .OrderBy(b => b.CreatedAt)
            .Take(max)
            .Select(b => new LotePurgableCarga(b.Id, b.TenantId))
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public async Task<PurgaLoteCargaResultado> PurgarAsync(
        Guid loteId, Guid tenantId, PoliticaPurgaCarga politica, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(politica);
        var ahora = politica.Ahora.ToUniversalTime();
        var limInactividad = politica.LimiteInactividad.ToUniversalTime();
        var limRetencion = politica.LimiteRetencion.ToUniversalTime();
        var noTerminales = EstadosNoTerminales;
        var terminales = EstadosTerminales;
        var confirmando = CargaDocumentosLoteEstado.Confirmando;

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                // Lock + reevaluación de la vigencia: si volvió a tener actividad o ya se purgó, no se toca.
                var lote = await db.CargaDocumentosBatches
                    .FromSqlInterpolated($"""
                        SELECT * FROM tramites.carga_documentos_batches
                         WHERE id = {loteId} AND tenant_id = {tenantId} AND purged_at IS NULL AND status <> {confirmando}
                           AND ((expires_at IS NOT NULL AND expires_at <= {ahora})
                             OR (status = ANY ({noTerminales}) AND last_activity_at <= {limInactividad})
                             OR (status = ANY ({terminales}) AND expires_at IS NULL
                                 AND COALESCE(finished_at, updated_at, last_activity_at) <= {limRetencion}))
                           FOR UPDATE
                        """)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (lote is null)
                    return PurgaLoteCargaResultado.NoPurgado;

                var motivo = lote.ExpiresAt is { } vence && vence <= ahora || EstadosTerminales.Contains(lote.Status)
                    ? MotivoPurgaCarga.Retencion
                    : MotivoPurgaCarga.Inactividad;
                var resultado = await PurgarCoreAsync(
                    lote, CargaDocumentosLoteEstado.Expirado, CargaDocumentosAuditEvento.LotePurgado, motivo, null, ahora, ct)
                    .ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                LogPurgado(_logger, loteId, motivo);
                return resultado;
            }
        }).ConfigureAwait(false);
    }

    public async Task<CancelarLoteCargaResultado> CancelarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, Guid? actorUserId, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var instante = ahora.ToUniversalTime();
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                var lote = await db.CargaDocumentosBatches
                    .FromSqlInterpolated($"""
                        SELECT * FROM tramites.carga_documentos_batches
                         WHERE id = {loteId} AND tenant_id = {tenantId} AND principal_key = {principalKey}
                           FOR UPDATE
                        """)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (lote is null)
                    return new CancelarLoteCargaResultado(CancelarLoteCargaEstado.NoEncontrado);
                if (lote.Status == CargaDocumentosLoteEstado.Cancelado)
                    return new CancelarLoteCargaResultado(CancelarLoteCargaEstado.YaCancelado);
                if (!EstadosNoTerminales.Contains(lote.Status))
                    return new CancelarLoteCargaResultado(CancelarLoteCargaEstado.NoCancelable);

                var purga = await PurgarCoreAsync(
                    lote, CargaDocumentosLoteEstado.Cancelado, CargaDocumentosAuditEvento.LoteCancelado, MotivoPurgaCarga.Cancelacion,
                    actorUserId, instante, ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                LogPurgado(_logger, loteId, MotivoPurgaCarga.Cancelacion);
                return new CancelarLoteCargaResultado(CancelarLoteCargaEstado.Cancelado, purga);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Borrado criptográfico dentro de la transacción y bajo el lock del lote (el llamador ya lo tiene): destruye la DEK, anula
    /// ubicación y OCR de los archivos (se conservan nombre, tipo, trámite y resultado), cierra el lote y deja la auditoría.
    /// Los archivos que nunca se confirmaron pasan a «descartado» para que el resultado no los muestre como pendientes.
    /// </summary>
    private async Task<PurgaLoteCargaResultado> PurgarCoreAsync(
        CargaDocumentosBatch lote, string estadoSiNoTerminal, string evento, string motivo, Guid? actorUserId,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var rutas = await db.CargaDocumentosFiles.AsNoTracking()
            .Where(f => f.BatchId == lote.Id && f.TenantId == lote.TenantId && f.StoragePath != null)
            .Select(f => f.StoragePath!)
            .ToListAsync(ct).ConfigureAwait(false);

        var pendiente = CargaDocumentosConfirmEstado.Pendiente;
        var descartado = CargaDocumentosConfirmEstado.Descartado;
        var archivos = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE tramites.carga_documentos_files
               SET storage_path = NULL, ocr_data = NULL, ocr_message = NULL,
                   confirm_status = CASE WHEN confirm_status = {pendiente} THEN {descartado} ELSE confirm_status END,
                   updated_at = {ahora}
             WHERE batch_id = {lote.Id} AND tenant_id = {lote.TenantId}
            """, ct).ConfigureAwait(false);

        var terminales = EstadosTerminales;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE tramites.carga_documentos_batches
               SET dek_wrapped = NULL, purged_at = {ahora},
                   status = CASE WHEN status = ANY ({terminales}) THEN status ELSE {estadoSiNoTerminal} END,
                   finished_at = COALESCE(finished_at, {ahora}), expires_at = COALESCE(expires_at, {ahora}),
                   updated_at = {ahora}
             WHERE id = {lote.Id} AND tenant_id = {lote.TenantId}
            """, ct).ConfigureAwait(false);

        db.CargaDocumentosAudits.Add(new CargaDocumentosAudit
        {
            Id = Guid.CreateVersion7(),
            TenantId = lote.TenantId,
            BatchId = lote.Id,
            Event = evento,
            ActorUserId = actorUserId,
            // Solo constantes y contadores: ni nombres de archivo ni contenido.
            Detail = $"{{\"motivo\":\"{motivo}\",\"archivos\":{archivos},\"objetos\":{rutas.Count}}}",
            CreatedAt = ahora,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        var final = EstadosTerminales.Contains(lote.Status) ? lote.Status : estadoSiNoTerminal;
        return new PurgaLoteCargaResultado(true, final, rutas);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Lote de carga {LoteId} purgado (borrado criptográfico, motivo {Motivo}).")]
    private static partial void LogPurgado(ILogger logger, Guid loteId, string motivo);

    // ── Worker de análisis (HU #15001, ICargaDocumentosProcesoRepository) ───────────────────────────────────────────

    public async Task<IniciarLoteCargaEstado> IniciarAsync(
        Guid loteId, Guid tenantId, Guid principalKey, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var lote = await db.CargaDocumentosBatches.AsNoTracking()
            .Where(b => b.Id == loteId && b.TenantId == tenantId && b.PrincipalKey == principalKey)
            .Select(b => new { b.Status, b.FilesCount })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (lote is null)
            return IniciarLoteCargaEstado.LoteNoEncontrado;

        if (lote.Status == CargaDocumentosLoteEstado.Subiendo)
        {
            if (lote.FilesCount <= 0)
                return IniciarLoteCargaEstado.SinArchivos;

            var instante = ahora.ToUniversalTime();
            var cambiados = await db.CargaDocumentosBatches
                .Where(b => b.Id == loteId && b.TenantId == tenantId && b.PrincipalKey == principalKey
                    && b.Status == CargaDocumentosLoteEstado.Subiendo)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(b => b.Status, CargaDocumentosLoteEstado.EnCola)
                        .SetProperty(b => b.LastActivityAt, instante)
                        .SetProperty(b => b.UpdatedAt, instante),
                    ct).ConfigureAwait(false);
            if (cambiados > 0)
                return IniciarLoteCargaEstado.Iniciado;

            // Doble clic o reintento: otra petición lo pasó a la cola entre la lectura y el cambio.
            var actual = await db.CargaDocumentosBatches.AsNoTracking()
                .Where(b => b.Id == loteId && b.TenantId == tenantId).Select(b => b.Status).FirstAsync(ct).ConfigureAwait(false);
            return EsEstadoIniciado(actual) ? IniciarLoteCargaEstado.Iniciado : IniciarLoteCargaEstado.NoAdmite;
        }

        return EsEstadoIniciado(lote.Status) ? IniciarLoteCargaEstado.Iniciado : IniciarLoteCargaEstado.NoAdmite;
    }

    private static bool EsEstadoIniciado(string estado) =>
        estado is CargaDocumentosLoteEstado.EnCola or CargaDocumentosLoteEstado.Analizando
            or CargaDocumentosLoteEstado.ListoRevision or CargaDocumentosLoteEstado.Confirmando;

    public async Task<ArchivoLoteReclamado?> ReclamarSiguienteArchivoAsync(
        string reclamante, int leaseSegundos, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reclamante);
        ArgumentOutOfRangeException.ThrowIfLessThan(leaseSegundos, 1);
        var enCola = CargaDocumentosLoteEstado.EnCola;
        var analizandoLote = CargaDocumentosLoteEstado.Analizando;
        var pendiente = CargaDocumentosAnalisisEstado.Pendiente;
        var analizando = CargaDocumentosAnalisisEstado.Analizando;

        // Reclama entre compañías (es el trabajo del worker); cada archivo se une a SU lote por batch_id Y tenant_id.
        // En «pendiente», lease_until es el «no antes de» de un reintento; en «analizando», el vencimiento del reclamo.
        var archivos = await db.CargaDocumentosFiles
            .FromSqlInterpolated($"""
                WITH lote AS (
                    SELECT b.id
                      FROM tramites.carga_documentos_batches b
                     WHERE b.status IN ({enCola}, {analizandoLote}) AND b.purged_at IS NULL
                       AND EXISTS (
                           SELECT 1 FROM tramites.carga_documentos_files r
                            WHERE r.batch_id = b.id AND r.tenant_id = b.tenant_id
                              AND ((r.analysis_status = {pendiente} AND (r.lease_until IS NULL OR r.lease_until <= now()))
                                OR (r.analysis_status = {analizando} AND r.lease_until < now())))
                     ORDER BY b.last_claimed_at NULLS FIRST, b.created_at, b.id
                     LIMIT 1
                       FOR UPDATE OF b SKIP LOCKED),
                archivo AS (
                    SELECT f.id
                      FROM tramites.carga_documentos_files f
                      JOIN lote ON f.batch_id = lote.id
                     WHERE (f.analysis_status = {pendiente} AND (f.lease_until IS NULL OR f.lease_until <= now()))
                        OR (f.analysis_status = {analizando} AND f.lease_until < now())
                     ORDER BY f.created_at, f.id
                     LIMIT 1
                       FOR UPDATE OF f SKIP LOCKED),
                reclamado AS (
                    UPDATE tramites.carga_documentos_files f
                       SET attempts = CASE WHEN f.analysis_status = {analizando} THEN f.attempts + 1 ELSE f.attempts END,
                           analysis_status = {analizando},
                           lease_until = now() + make_interval(secs => {leaseSegundos}),
                           updated_at = now()
                      FROM archivo
                     WHERE f.id = archivo.id
                    RETURNING f.*),
                sellado AS (
                    UPDATE tramites.carga_documentos_batches b
                       SET last_claimed_at = now(),
                           status = CASE WHEN b.status = {enCola} THEN {analizandoLote} ELSE b.status END,
                           started_at = COALESCE(b.started_at, now()),
                           updated_at = now()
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

    public Task<bool> GuardarAnalisisAsync(
        Guid tenantId, Guid loteId, Guid archivoId, ResultadoAnalisisArchivo resultado, DateTimeOffset ahora, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(resultado);
        var instante = ahora.ToUniversalTime();
        return CerrarArchivoAsync(
            tenantId, loteId, archivoId, esError: false,
            s => s.SetProperty(f => f.AnalysisStatus, CargaDocumentosAnalisisEstado.Analizado)
                .SetProperty(f => f.TargetInstanceId, resultado.TargetInstanceId)
                .SetProperty(f => f.ProposedDocTipo, resultado.DocTipo)
                .SetProperty(f => f.DocTipoSource, resultado.DocTipoSource)
                .SetProperty(f => f.AssignSource, resultado.AssignSource)
                .SetProperty(f => f.ErrorCode, resultado.MotivoCodigo)
                .SetProperty(f => f.OcrState, resultado.OcrState)
                .SetProperty(f => f.OcrOk, resultado.OcrOk)
                .SetProperty(f => f.OcrData, resultado.OcrDataJson)
                .SetProperty(f => f.OcrMessage, resultado.OcrMessage)
                .SetProperty(f => f.LeaseUntil, (DateTimeOffset?)null)
                .SetProperty(f => f.UpdatedAt, instante),
            instante, ct);
    }

    public Task<bool> MarcarErrorAsync(
        Guid tenantId, Guid loteId, Guid archivoId, string codigo, short intentos, DateTimeOffset ahora, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(codigo);
        var instante = ahora.ToUniversalTime();
        return CerrarArchivoAsync(
            tenantId, loteId, archivoId, esError: true,
            s => s.SetProperty(f => f.AnalysisStatus, CargaDocumentosAnalisisEstado.Error)
                .SetProperty(f => f.ErrorCode, codigo)
                .SetProperty(f => f.Attempts, intentos)
                .SetProperty(f => f.LeaseUntil, (DateTimeOffset?)null)
                .SetProperty(f => f.UpdatedAt, instante),
            instante, ct);
    }

    /// <summary>
    /// Cierra el archivo y suma el contador del lote en UNA transacción, solo si el archivo sigue <c>analizando</c> en un lote
    /// activo de ESA compañía. Una segunda ejecución del mismo archivo no cambia nada ni duplica el contador.
    /// </summary>
    private async Task<bool> CerrarArchivoAsync(
        Guid tenantId, Guid loteId, Guid archivoId, bool esError,
        Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<CargaDocumentosFile>> cambios,
        DateTimeOffset instante, CancellationToken ct)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                var cerrados = await db.CargaDocumentosFiles
                    .Where(f => f.Id == archivoId && f.TenantId == tenantId && f.BatchId == loteId
                        && f.AnalysisStatus == CargaDocumentosAnalisisEstado.Analizando
                        && db.CargaDocumentosBatches.Any(b => b.Id == loteId && b.TenantId == tenantId
                            && (b.Status == CargaDocumentosLoteEstado.EnCola || b.Status == CargaDocumentosLoteEstado.Analizando)))
                    .ExecuteUpdateAsync(cambios, ct).ConfigureAwait(false);
                if (cerrados == 0)
                {
                    await tx.RollbackAsync(ct).ConfigureAwait(false);
                    return false;
                }

                var lotes = db.CargaDocumentosBatches.Where(b => b.Id == loteId && b.TenantId == tenantId);
                if (esError)
                    await lotes.ExecuteUpdateAsync(
                        s => s.SetProperty(b => b.ErrorCount, b => b.ErrorCount + 1).SetProperty(b => b.UpdatedAt, instante), ct)
                        .ConfigureAwait(false);
                else
                    await lotes.ExecuteUpdateAsync(
                        s => s.SetProperty(b => b.AnalyzedCount, b => b.AnalyzedCount + 1).SetProperty(b => b.UpdatedAt, instante), ct)
                        .ConfigureAwait(false);

                await tx.CommitAsync(ct).ConfigureAwait(false);
                return true;
            }
        }).ConfigureAwait(false);
    }

    public async Task<bool> ReprogramarAsync(
        Guid tenantId, Guid loteId, Guid archivoId, short intentos, DateTimeOffset reintentoEn, CancellationToken ct = default)
    {
        var instante = DateTimeOffset.UtcNow;
        var proximo = reintentoEn.ToUniversalTime();
        var n = await db.CargaDocumentosFiles
            .Where(f => f.Id == archivoId && f.TenantId == tenantId && f.BatchId == loteId
                && f.AnalysisStatus == CargaDocumentosAnalisisEstado.Analizando
                && db.CargaDocumentosBatches.Any(b => b.Id == loteId && b.TenantId == tenantId
                    && (b.Status == CargaDocumentosLoteEstado.EnCola || b.Status == CargaDocumentosLoteEstado.Analizando)))
            .ExecuteUpdateAsync(
                s => s.SetProperty(f => f.AnalysisStatus, CargaDocumentosAnalisisEstado.Pendiente)
                    .SetProperty(f => f.Attempts, intentos)
                    .SetProperty(f => f.LeaseUntil, (DateTimeOffset?)proximo)
                    .SetProperty(f => f.UpdatedAt, instante),
                ct).ConfigureAwait(false);
        return n > 0;
    }

    public async Task<IReadOnlyList<LoteAnalisisCerrado>> CerrarLotesAnalizadosAsync(
        int max, int retencionHoras, DateTimeOffset ahora, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        var enCola = CargaDocumentosLoteEstado.EnCola;
        var analizandoLote = CargaDocumentosLoteEstado.Analizando;
        var listo = CargaDocumentosLoteEstado.ListoRevision;
        var pendiente = CargaDocumentosAnalisisEstado.Pendiente;
        var analizando = CargaDocumentosAnalisisEstado.Analizando;
        var instante = ahora.ToUniversalTime();

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IReadOnlyList<LoteAnalisisCerrado>>(async () =>
        {
            db.ChangeTracker.Clear();
            var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                var lotes = await db.CargaDocumentosBatches
                    .FromSqlInterpolated($"""
                        UPDATE tramites.carga_documentos_batches b
                           SET status = {listo},
                               ready_at = {instante},
                               -- Sin expires_at: un lote en revisión vence por inactividad (HU #14999); la retención corre al terminar.
                               last_activity_at = {instante},
                               updated_at = {instante}
                         WHERE b.id IN (
                               SELECT x.id FROM tramites.carga_documentos_batches x
                                WHERE x.status IN ({enCola}, {analizandoLote}) AND x.purged_at IS NULL AND x.files_count > 0
                                  AND NOT EXISTS (
                                      SELECT 1 FROM tramites.carga_documentos_files f
                                       WHERE f.batch_id = x.id AND f.tenant_id = x.tenant_id
                                         AND f.analysis_status IN ({pendiente}, {analizando}))
                                ORDER BY x.created_at
                                LIMIT {max}
                                  FOR UPDATE SKIP LOCKED)
                        RETURNING b.*
                        """)
                    .AsNoTracking()
                    .ToListAsync(ct).ConfigureAwait(false);

                foreach (var l in lotes)
                {
                    db.CargaDocumentosAudits.Add(new CargaDocumentosAudit
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = l.TenantId,
                        BatchId = l.Id,
                        Event = CargaDocumentosAuditEvento.AnalisisListo,
                        ActorUserId = null,
                        // Solo contadores: ni nombres de archivo ni contenido OCR.
                        Detail = $"{{\"archivos\":{l.FilesCount},\"analizados\":{l.AnalyzedCount},\"conError\":{l.ErrorCount}}}",
                        CreatedAt = instante,
                    });
                }

                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                return lotes
                    .Select(l => new LoteAnalisisCerrado(l.Id, l.TenantId, l.RequestedByUserId, l.FilesCount, l.AnalyzedCount, l.ErrorCount))
                    .ToList();
            }
        }).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<ProcedureInstanceRef>> ObtenerReferenciasDelLoteAsync(
        Guid loteId, Guid tenantId, CancellationToken ct = default) =>
        // El OT ve trámites de varias compañías cliente: se lee sin RLS pero SOLO el conjunto congelado de ESTE lote y compañía.
        CargaDocumentosLecturaCruzada.EjecutarAsync<IReadOnlyList<ProcedureInstanceRef>>(
            db,
            cruzaTenants: true,
            async () =>
            {
                var filas = await (
                        from bt in db.CargaDocumentosBatchTramites.AsNoTracking()
                        join p in db.ProcedureInstances.AsNoTracking() on bt.ProcedureInstanceId equals p.Id
                        where bt.BatchId == loteId && bt.TenantId == tenantId && p.DeletedAt == null
                        select new { p.Id, p.TenantId, p.ReferenceNumber, p.Plate })
                    .ToListAsync(ct).ConfigureAwait(false);
                return filas.Select(f => new ProcedureInstanceRef(f.Id, f.TenantId, f.ReferenceNumber, f.Plate)).ToList();
            },
            ct);
}

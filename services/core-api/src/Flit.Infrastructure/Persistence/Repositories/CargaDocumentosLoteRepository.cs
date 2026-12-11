using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #14997 (Épica #14676, ADR-0100) — <see cref="ICargaDocumentosLoteRepository"/> sobre EF Core. Toda lectura del dueño filtra
/// por <c>tenant_id</c> Y <c>principal_key</c>; el worker de F3 recibirá su propio método con <c>tenant_id</c> explícito. SQL
/// solo parametrizado (interpolación de EF). La unicidad (un lote activo por principal, idempotencia) la impone la base y aquí
/// solo se traduce el 23505.
/// </summary>
internal sealed class CargaDocumentosLoteRepository(FlitDbContext db) : ICargaDocumentosLoteRepository
{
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
            Detail = $"{{\"canal\":\"{nuevo.Canal}\",\"origen\":\"{nuevo.Origen}\",\"totalTramites\":{nuevo.Tramites.Count},\"ocrAplicado\":{(nuevo.OcrAplicado ? "true" : "false")}}}",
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
}

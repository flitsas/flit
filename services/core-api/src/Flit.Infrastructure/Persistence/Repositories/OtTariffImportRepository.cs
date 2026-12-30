using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Persistencia de importación de plantilla OT (HU #15293).
/// Lecturas con <c>AsNoTracking</c>. No consulta <c>admin.persona_natural_tariffs</c>.
/// </summary>
internal sealed class OtTariffImportRepository : IOtTariffImportRepository
{
    private readonly FlitDbContext _context;

    public OtTariffImportRepository(FlitDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default) =>
        _context.CompanyTariffYears.AsNoTracking().AnyAsync(x => x.Year == year, cancellationToken);

    public async Task<(bool Exists, string? Code)> GetTransitOfficeAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default)
    {
        var office = await _context.TransitOffices.AsNoTracking()
            .Where(x => x.Id == transitOfficeId)
            .Select(x => new { x.Code })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return office is null ? (false, null) : (true, office.Code);
    }

    public async Task<IReadOnlyDictionary<string, Guid>> GetClassIdsByCodeAsync(
        CancellationToken cancellationToken = default) =>
        await _context.VehicleTariffClasses.AsNoTracking()
            .Where(x => x.IsActive)
            .ToDictionaryAsync(x => x.Code, x => x.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlySet<string>> GetTemplateProcedureCodesAsync(
        CancellationToken cancellationToken = default)
    {
        var codes = await _context.OtTariffProcedureCodes.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => x.Code)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return codes.ToHashSet(StringComparer.Ordinal);
    }

    public async Task<IReadOnlyDictionary<string, Guid>> GetActiveProcedureTypeIdsByCodeAsync(
        CancellationToken cancellationToken = default) =>
        await _context.ProcedureTypes.AsNoTracking()
            .Where(x => x.IsActive)
            .ToDictionaryAsync(x => x.Code, x => x.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

    public async Task<OtTariffImportItem> SaveRejectedAsync(
        Guid transitOfficeId,
        short year,
        string filename,
        string title,
        string officeCode,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var entity = NewImport(transitOfficeId, year, filename, title, officeCode, "rejected", actorId);
        _context.TransitOfficeTariffImports.Add(entity);
        await SaveAsync(entity, cancellationToken).ConfigureAwait(false);
        return ToItem(entity, default);
    }

    public async Task<OtTariffImportItem> SavePreviewAsync(
        Guid transitOfficeId,
        short year,
        string filename,
        string title,
        string officeCode,
        IReadOnlyList<OtTariffRowDraft> rows,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var current = await CurrentGrainsAsync(transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        var incoming = rows
            .Select(r => Grain(r.Parsed.TemplateProcedureCode, r.Parsed.Variant, r.VehicleTariffClassId))
            .ToHashSet(StringComparer.Ordinal);

        var inserted = incoming.Count(g => !current.Contains(g));
        var updated = incoming.Count(g => current.Contains(g));
        var retired = current.Count(g => !incoming.Contains(g));
        var import = NewImport(transitOfficeId, year, filename, title, officeCode, "preview", actorId);
        import.RowCount = rows.Count;
        import.InsertedCount = inserted;
        import.UpdatedCount = updated;
        import.RetiredCount = retired;
        _context.TransitOfficeTariffImports.Add(import);

        var now = DateTimeOffset.UtcNow;
        var entities = rows.Select(r => ToEntity(r, import.Id, transitOfficeId, year, actorId, now)).ToList();
        _context.TransitOfficeTariffRows.AddRange(entities);

        await SaveAsync(import, cancellationToken).ConfigureAwait(false);
        return ToItem(import, CountMarks(entities));
    }

    public async Task<OtTariffImportItem?> GetImportAsync(
        Guid transitOfficeId,
        short year,
        Guid importId,
        CancellationToken cancellationToken = default)
    {
        var entity = await _context.TransitOfficeTariffImports.AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Id == importId && x.TransitOfficeId == transitOfficeId && x.TariffYear == year,
                cancellationToken)
            .ConfigureAwait(false);
        if (entity is null)
            return null;

        var marks = await CountMarksAsync([importId], cancellationToken).ConfigureAwait(false);
        return ToItem(entity, marks.GetValueOrDefault(importId));
    }

    public async Task<OtTariffImportItem> ConfirmAsync(
        Guid transitOfficeId,
        short year,
        Guid importId,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        // EnableRetryOnFailure no admite una transacción abierta a mano fuera de la estrategia.
        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            // Un corte transitorio repite este bloque: la base revirtió, pero lo rastreado seguiría como
            // «confirmado» y se respondería 200 sin haber publicado nada. Cada intento relee todo.
            _context.ChangeTracker.Clear();

            await using var tx = await _context.Database.BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            var import = await _context.TransitOfficeTariffImports
                .FirstOrDefaultAsync(
                    x => x.Id == importId && x.TransitOfficeId == transitOfficeId && x.TariffYear == year,
                    cancellationToken)
                .ConfigureAwait(false);
            if (import is null)
                throw new OtTariffImportReferenceException();
            if (import.Status == "confirmed")
            {
                var already = await CountMarksAsync([importId], cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                return ToItem(import, already.GetValueOrDefault(importId));
            }

            if (import.Status != "preview")
                throw new OtTariffImportNotPendingException();

            var previewRows = await _context.TransitOfficeTariffRows
                .Where(x => x.ImportId == importId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (previewRows.Count == 0)
                throw new OtTariffImportEmptyException();

            var incoming = previewRows
                .Select(r => Grain(r.TemplateProcedureCode, r.Variant, r.VehicleTariffClassId))
                .ToHashSet(StringComparer.Ordinal);

            var currentRows = await _context.TransitOfficeTariffRows
                .Where(x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var now = DateTimeOffset.UtcNow;
            var retired = 0;
            var updated = 0;
            foreach (var current in currentRows)
            {
                var grain = Grain(current.TemplateProcedureCode, current.Variant, current.VehicleTariffClassId);
                current.IsCurrent = false;
                current.UpdatedAt = now;
                current.UpdatedBy = actorId;
                if (incoming.Contains(grain))
                    updated++;
                else
                    retired++;
            }

            try
            {
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new OtTariffImportConcurrencyException();
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
            {
                throw TranslateWriteFailure(ex);
            }

            foreach (var row in previewRows)
            {
                row.IsCurrent = true;
                row.UpdatedAt = now;
                row.UpdatedBy = actorId;
            }

            import.Status = "confirmed";
            import.InsertedCount = previewRows.Count - updated;
            import.UpdatedCount = updated;
            import.RetiredCount = retired;
            import.RowCount = previewRows.Count;
            import.ConfirmedAt = now;
            import.ConfirmedBy = actorId;
            import.UpdatedAt = now;
            import.UpdatedBy = actorId;

            try
            {
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new OtTariffImportConcurrencyException();
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
            {
                throw TranslateWriteFailure(ex);
            }

            return ToItem(import, CountMarks(previewRows));
        }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OtTariffImportItem>> ListImportsAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken = default)
    {
        // B7: historial acotado por OT+año; no hay ToListAsync ilimitado.
        var imports = await _context.TransitOfficeTariffImports.AsNoTracking()
            .Where(x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year)
            .OrderByDescending(x => x.CreatedAt)
            .Take(OtTariffTemplateCatalog.MaxImportHistory)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var marks = await CountMarksAsync(imports.Select(x => x.Id).ToList(), cancellationToken).ConfigureAwait(false);
        return imports.Select(x => ToItem(x, marks.GetValueOrDefault(x.Id))).ToList();
    }

    private async Task<HashSet<string>> CurrentGrainsAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken)
    {
        var rows = await _context.TransitOfficeTariffRows.AsNoTracking()
            .Where(x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent)
            .Select(x => new { x.TemplateProcedureCode, x.Variant, x.VehicleTariffClassId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows
            .Select(x => Grain(x.TemplateProcedureCode, x.Variant, x.VehicleTariffClassId))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Conteos de todos los lotes pedidos en una sola consulta agrupada (CR-8).</summary>
    private async Task<Dictionary<Guid, Marks>> CountMarksAsync(
        List<Guid> importIds,
        CancellationToken cancellationToken)
    {
        if (importIds.Count == 0)
            return [];

        var groups = await _context.TransitOfficeTariffRows.AsNoTracking()
            .Where(x => x.ImportId != null && importIds.Contains(x.ImportId.Value))
            .GroupBy(x => x.ImportId!.Value)
            .Select(g => new
            {
                ImportId = g.Key,
                SinTipo = g.Count(x => x.FlitTypeRaw == OtTariffTemplateCatalog.SinTipoActivo),
                Variante = g.Count(x => x.FlitTypeRaw == OtTariffTemplateCatalog.Variante || x.Variant != string.Empty),
                ControlNoOk = g.Count(x => x.ControlStatus != OtTariffTemplateCatalog.ControlOk),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return groups.ToDictionary(x => x.ImportId, x => new Marks(x.SinTipo, x.Variante, x.ControlNoOk));
    }

    private static Marks CountMarks(IReadOnlyList<TransitOfficeTariffRow> rows) =>
        new(
            rows.Count(x => x.FlitTypeRaw == OtTariffTemplateCatalog.SinTipoActivo),
            rows.Count(x => x.FlitTypeRaw == OtTariffTemplateCatalog.Variante || x.Variant.Length > 0),
            rows.Count(x => x.ControlStatus != OtTariffTemplateCatalog.ControlOk));

    private static TransitOfficeTariffImport NewImport(
        Guid transitOfficeId,
        short year,
        string filename,
        string title,
        string officeCode,
        string status,
        Guid? actorId) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            TariffYear = year,
            TransitOfficeId = transitOfficeId,
            SourceFilename = filename,
            SourceTitle = title,
            SourceOfficeCode = officeCode,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = actorId,
        };

    private static TransitOfficeTariffRow ToEntity(
        OtTariffRowDraft draft,
        Guid importId,
        Guid transitOfficeId,
        short year,
        Guid? actorId,
        DateTimeOffset now)
    {
        var parsed = draft.Parsed;
        return new TransitOfficeTariffRow
        {
            Id = Guid.CreateVersion7(),
            TariffYear = year,
            TransitOfficeId = transitOfficeId,
            ImportId = importId,
            TemplateProcedureCode = parsed.TemplateProcedureCode,
            ProcedureName = parsed.ProcedureName,
            Variant = parsed.Variant,
            VehicleTariffClassId = draft.VehicleTariffClassId,
            DocumentName = parsed.DocumentName,
            FlitTypeRaw = parsed.FlitTypeRaw,
            ProcedureTypeId = draft.ProcedureTypeId,
            OrganismRightsCop = parsed.OrganismRightsCop,
            MinistryRightsCop = parsed.MinistryRightsCop,
            RuntRightsCop = parsed.RuntRightsCop,
            CuplCop = parsed.CuplCop,
            LicenseOrPlateCop = parsed.LicenseOrPlateCop,
            PlateSpeciesCop = parsed.PlateSpeciesCop,
            PlateIssueCop = parsed.PlateIssueCop,
            ProvisionalPermitCop = parsed.ProvisionalPermitCop,
            TaxiStickersCop = parsed.TaxiStickersCop,
            OperationCardCop = parsed.OperationCardCop,
            TotalCop = parsed.TotalCop,
            ConceptsSumCop = parsed.ConceptsSumCop,
            ControlStatus = parsed.ControlStatus,
            SourcePage = parsed.SourcePage,
            Observation = parsed.Observation,
            IsCurrent = false,
            CreatedAt = now,
            CreatedBy = actorId,
        };
    }

    private async Task SaveAsync(TransitOfficeTariffImport entity, CancellationToken cancellationToken)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
        {
            _context.Entry(entity).State = EntityState.Detached;
            throw TranslateWriteFailure(ex);
        }
    }

    private static OtTariffImportItem ToItem(TransitOfficeTariffImport entity, Marks marks) =>
        new()
        {
            Id = entity.Id,
            TransitOfficeId = entity.TransitOfficeId,
            Year = entity.TariffYear,
            SourceFilename = entity.SourceFilename,
            SourceTitle = entity.SourceTitle,
            SourceOfficeCode = entity.SourceOfficeCode,
            Status = entity.Status,
            RowCount = entity.RowCount,
            InsertedCount = entity.InsertedCount,
            UpdatedCount = entity.UpdatedCount,
            RetiredCount = entity.RetiredCount,
            SinTipoActivoCount = marks.SinTipo,
            VarianteCount = marks.Variante,
            ControlNoOkCount = marks.ControlNoOk,
            CreatedAt = entity.CreatedAt,
            ConfirmedAt = entity.ConfirmedAt,
        };

    private static string Grain(string code, string variant, Guid classId) =>
        $"{code}\u001f{variant}\u001f{classId}";

    /// <summary>23505 unique / 23503 FK → error de dominio; no llega <see cref="PostgresException"/> al cliente.</summary>
    private static Exception TranslateWriteFailure(DbUpdateException ex) =>
        IsUniqueViolation(ex) ? new OtTariffImportDuplicateException() : new OtTariffImportReferenceException();

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };

    /// <summary>Conteos de un lote; un lote sin filas (rechazado) vale cero en todos.</summary>
    private readonly record struct Marks(int SinTipo, int Variante, int ControlNoOk);
}

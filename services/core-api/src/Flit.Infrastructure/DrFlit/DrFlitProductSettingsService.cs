using System.Text.Json;
using Flit.Admin.Application.Auditing;
using Flit.Admin.Application.Plataforma.DrFlit;
using Flit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.DrFlit;

/// <summary>
/// Interruptor de DR. FLIT por producto (<c>admin.dr_flit_settings_productos</c>, DDL 223, Épica #14791 · HU #14924).
/// <para>
/// Leer no escribe: la tabla puede estar vacía (pruebas, base recién restaurada) y en ese caso el producto está
/// apagado. La versión anterior sembraba la fila en el GET (<c>GetOrSeedRowAsync</c>), y dos peticiones simultáneas
/// del Shell podían chocar en el índice único y dejar un rastro de auditoría por cada lectura.
/// </para>
/// </summary>
internal sealed class DrFlitProductSettingsService(
    FlitDbContext db,
    IAdminAuditWriter auditWriter,
    IAuditContextAccessor auditContext) : IDrFlitProductSettingsService
{
    private const string EntityName = "dr_flit_settings_productos";
    private const string TargetEntityType = "DR_FLIT_SETTINGS_PRODUCTO";

    public async Task<bool> IsUiEnabledAsync(string product, CancellationToken ct = default)
    {
        if (!DrFlitProducts.IsKnown(product))
            return false;

        return await db.DrFlitProductSettings
            .AsNoTracking()
            .Where(r => r.ProductCode == product)
            .Select(r => r.UiEnabled)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DrFlitProductSettingsView>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.DrFlitProductSettings
            .AsNoTracking()
            .ToDictionaryAsync(r => r.ProductCode, StringComparer.Ordinal, ct)
            .ConfigureAwait(false);

        return [.. DrFlitProducts.All.Select(p => rows.TryGetValue(p, out var r)
            ? new DrFlitProductSettingsView(p, r.UiEnabled, r.RowVersion, r.UpdatedAt, r.UpdatedBy)
            : new DrFlitProductSettingsView(p, false, null, null, null))];
    }

    public async Task<(DrFlitProductSettingsWriteStatus Status, DrFlitProductSettingsView? View)> UpdateAsync(
        string product,
        bool uiEnabled,
        long? rowVersion,
        Guid userId,
        CancellationToken ct = default)
    {
        if (!DrFlitProducts.IsKnown(product))
            return (DrFlitProductSettingsWriteStatus.UnknownProduct, null);

        var row = await db.DrFlitProductSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.ProductCode == product, ct)
            .ConfigureAwait(false);
        var before = row?.UiEnabled ?? false;

        int affected;
        if (row is null && rowVersion is not null)
        {
            // Versión de una fila que ya no existe (o nunca existió): conflicto, como una versión vieja.
            affected = 0;
        }
        else if (row is null || rowVersion is null)
        {
            // rowVersion null = «no había fila»: solo se crea. Si ya existe (o la creó otro SuperAdmin en medio),
            // ON CONFLICT no inserta nada y es un 409. La fila nace en 1.
            affected = await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO admin.dr_flit_settings_productos (product_code, ui_enabled, row_version, updated_at, updated_by)
                    VALUES ({product}, {uiEnabled}, 1, now(), {userId})
                    ON CONFLICT (product_code) DO NOTHING
                    """, ct).ConfigureAwait(false);
        }
        else
        {
            // Una sola sentencia condicionada a la versión: dos PUT simultáneos no pueden pisarse. row_version lo
            // sube el trigger tr_dr_flit_settings_productos_row_version.
            affected = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE admin.dr_flit_settings_productos
                   SET ui_enabled = {uiEnabled}, updated_at = now(), updated_by = {userId}
                 WHERE product_code = {product} AND row_version = {rowVersion}
                """, ct).ConfigureAwait(false);
        }

        if (affected == 0)
        {
            await AuditAsync(userId, AuditVocabulary.Results.Failure, "row_version_conflict", row?.Id, product, before, uiEnabled, ct)
                .ConfigureAwait(false);
            return (DrFlitProductSettingsWriteStatus.Conflict, null);
        }

        var saved = await db.DrFlitProductSettings
            .AsNoTracking()
            .SingleAsync(r => r.ProductCode == product, ct)
            .ConfigureAwait(false);
        await AuditAsync(userId, AuditVocabulary.Results.Success, null, saved.Id, product, before, uiEnabled, ct).ConfigureAwait(false);

        return (DrFlitProductSettingsWriteStatus.Ok,
            new DrFlitProductSettingsView(saved.ProductCode, saved.UiEnabled, saved.RowVersion, saved.UpdatedAt, saved.UpdatedBy));
    }

    private Task AuditAsync(
        Guid userId, string result, string? errorCode, Guid? rowId, string product, bool before, bool after, CancellationToken ct) =>
        auditWriter.WriteAsync(
            new AdminAuditEntry(
                TenantId: null,
                TenantType: null,
                AuditVocabulary.Modules.Config,
                EntityName,
                AuditVocabulary.Operations.Update,
                result,
                errorCode,
                ActorUserId: userId,
                TargetEntityType,
                TargetEntityId: rowId,
                auditContext.ClientIp,
                UserAgent: null,
                OldValue: JsonSerializer.Serialize(new { producto = product, uiEnabled = before }),
                NewValue: JsonSerializer.Serialize(new { producto = product, uiEnabled = after })),
            ct);
}

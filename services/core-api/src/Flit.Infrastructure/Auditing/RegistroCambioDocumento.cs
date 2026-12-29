using System.Text.Json;
using Flit.Admin.Application.Auditing;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Auditing;

/// <summary>
/// HU #15253 — línea de Auditoría (módulo Trámites) del cambio de documento del Super Admin. A diferencia de
/// <see cref="IAdminAuditWriter"/> (scope propio, traga errores), usa el MISMO contexto y la misma transacción que el
/// documento: si la línea no se puede escribir, no cambia nada. La hace inalterable el trigger del DDL 228.
/// </summary>
internal sealed class RegistroCambioDocumento(FlitDbContext db) : IRegistroCambioDocumento
{
    public const string TargetEntityType = "PROCEDURE_INSTANCE";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task AnotarAsync(CambioDocumentoAuditado cambio, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cambio);
        var esOrganismo = await db.TransitOfficeProfiles.AsNoTracking()
            .AnyAsync(p => p.TenantId == cambio.TenantId, ct).ConfigureAwait(false);

        db.TenantConfigAuditLogs.Add(new TenantConfigAuditLog
        {
            Id = Guid.CreateVersion7(),
            TenantId = cambio.TenantId,
            TenantType = esOrganismo ? "TRANSIT_OFFICE" : "COMPANY",
            EntityName = CambioDocumentoAuditado.EntityName,
            FieldName = cambio.Documento,
            OldValue = cambio.AnterioresIds.Count == 0
                ? null
                : JsonSerializer.Serialize(new
                {
                    archivo = string.Join(", ", cambio.AnterioresArchivos),
                    attachmentIds = cambio.AnterioresIds,
                }, Json),
            NewValue = JsonSerializer.Serialize(new
            {
                tramite = cambio.Radicado,
                tramiteId = cambio.TramiteId,
                documento = cambio.Documento,
                archivo = cambio.Archivo,
                motivo = cambio.Motivo,
                attachmentId = cambio.AttachmentId,
                consolidadosRetirados = cambio.ConsolidadosRetiradosIds,
            }, Json),
            ChangedAt = cambio.Fecha,
            ChangedBy = cambio.UsuarioId,
            ClientIp = cambio.ClientIp,
            Module = AuditVocabulary.Modules.Tramites,
            Operation = cambio.Operacion,
            Result = AuditVocabulary.Results.Success,
            TargetEntityType = TargetEntityType,
            TargetEntityId = cambio.TramiteId,
        });
    }

    public async Task GuardarAtomicoAsync(Action antesDeGuardar, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(antesDeGuardar);
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null)
        {
            antesDeGuardar();
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return;
        }

        // La estrategia de reintentos exige envolver la transacción, pero NO se reintenta: tras el primer guardado EF ya
        // dio los cambios por aceptados y repetir confirmaría una transacción vacía.
        var intentado = false;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            if (intentado)
                throw new InvalidOperationException("No se pudo guardar el cambio del documento; intente de nuevo.");
            intentado = true;

            await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            antesDeGuardar();
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }
}

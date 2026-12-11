using System.Text.Json;
using Flit.Admin.Application.Auditing;
using Microsoft.Extensions.Logging;

namespace Flit.Admin.Application.Plataforma.CargaDocumentosOcr;

/// <summary>
/// Épica #14676 (HU #15009, ADR-0100) — límites y valores iniciales de la configuración global de la carga masiva de documentos:
/// el interruptor de OCR (encendido por defecto) y el tamaño máximo del zip (200 MB por defecto; entre 20 MB y 1 GB).
/// </summary>
public static class CargaDocumentosOcrCatalog
{
    public const bool DefaultOcrEnabled = true;
    public const int DefaultMaxZipMb = 200;
    public const int MinZipMb = 20;
    public const int MaxZipMb = 1024;
    public const int ReasonMaxLength = 500;
}

/// <summary>Valor vigente. <c>Reason</c>, <c>UpdatedByName</c> y <c>UpdatedAt</c> son del último cambio (nulos si nunca hubo uno).</summary>
public sealed record CargaDocumentosOcrSettings(bool Enabled, int MaxZipMb, string? Reason, string? UpdatedByName, DateTimeOffset? UpdatedAt)
{
    /// <summary>Instalación sin valor guardado: OCR encendido y zip de 200 MB.</summary>
    public static CargaDocumentosOcrSettings Default { get; } =
        new(CargaDocumentosOcrCatalog.DefaultOcrEnabled, CargaDocumentosOcrCatalog.DefaultMaxZipMb, null, null, null);
}

/// <summary>Almacén de la fila única <c>admin.carga_documentos_ocr_settings</c> (lo implementa Infrastructure).</summary>
public interface ICargaDocumentosOcrSettingsStore
{
    /// <summary>El valor vigente; sin fila, <see cref="CargaDocumentosOcrSettings.Default"/>.</summary>
    Task<CargaDocumentosOcrSettings> GetAsync(CancellationToken cancellationToken);

    /// <summary>Aplica solo los valores no nulos (<c>null</c> = no cambia) y deja el motivo y el autor.</summary>
    Task<CargaDocumentosOcrSettings> SaveAsync(bool? enabled, int? maxZipMb, string reason, string actorName, Guid? actorUserId, CancellationToken cancellationToken);
}

public sealed class GetCargaDocumentosOcrHandler(ICargaDocumentosOcrSettingsStore store)
{
    public Task<CargaDocumentosOcrSettings> HandleAsync(CancellationToken cancellationToken) => store.GetAsync(cancellationToken);
}

public sealed record SaveCargaDocumentosOcrCommand(bool? Enabled, int? MaxZipMb, string? Reason, Guid? ActorUserId, string? ActorName);

public enum SaveCargaDocumentosOcrOutcome
{
    Ok,
    Invalid,
}

public sealed record SaveCargaDocumentosOcrResult(
    SaveCargaDocumentosOcrOutcome Outcome,
    CargaDocumentosOcrSettings? Settings,
    IReadOnlyDictionary<string, string[]> Errors)
{
    internal static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();
}

/// <summary>
/// Apaga o enciende el OCR de la carga masiva y/o fija el límite de zip (HU #15009). Valida, guarda y deja el cambio en la auditoría de
/// PLATAFORMA (<c>TenantId = null</c>: ningún historial de empresa lo registra) con quién, cuándo, el motivo y los valores anterior y
/// nuevo. Nada cambia si la validación falla. Mismo patrón que <c>SaveRuntContingencyHandler</c>.
/// </summary>
public sealed partial class SaveCargaDocumentosOcrHandler(
    ICargaDocumentosOcrSettingsStore store,
    IAdminAuditWriter auditWriter,
    ILogger<SaveCargaDocumentosOcrHandler> logger)
{
    public const string ReasonRequiredMessage = "Escribe el motivo del cambio.";
    public const string NothingToChangeMessage = "Indica si el OCR queda encendido o el tamaño máximo del zip.";
    public const string ZipOutOfRangeMessage = "El tamaño máximo del zip debe estar entre 20 MB y 1024 MB (1 GB).";
    public const string EntityName = "carga_documentos_ocr";

    public async Task<SaveCargaDocumentosOcrResult> HandleAsync(SaveCargaDocumentosOcrCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var errors = new Dictionary<string, string[]>();
        if (command.Enabled is null && command.MaxZipMb is null)
            errors["habilitado"] = [NothingToChangeMessage];

        if (command.MaxZipMb is { } zip && (zip < CargaDocumentosOcrCatalog.MinZipMb || zip > CargaDocumentosOcrCatalog.MaxZipMb))
            errors["maxZipMb"] = [ZipOutOfRangeMessage];

        var reason = command.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
            errors["motivo"] = [ReasonRequiredMessage];
        else if (reason.Length > CargaDocumentosOcrCatalog.ReasonMaxLength)
            errors["motivo"] = [$"El motivo admite hasta {CargaDocumentosOcrCatalog.ReasonMaxLength} caracteres."];

        if (errors.Count > 0)
            return new SaveCargaDocumentosOcrResult(SaveCargaDocumentosOcrOutcome.Invalid, null, errors);

        var before = await store.GetAsync(cancellationToken).ConfigureAwait(false);
        var actorName = string.IsNullOrWhiteSpace(command.ActorName) ? "Super Admin FLIT" : command.ActorName.Trim();
        var saved = await store.SaveAsync(command.Enabled, command.MaxZipMb, reason, actorName, command.ActorUserId, cancellationToken).ConfigureAwait(false);

        try
        {
            await auditWriter.WriteAsync(
            new AdminAuditEntry(
                TenantId: null,
                TenantType: null,
                Module: AuditVocabulary.Modules.Config,
                EntityName: EntityName,
                Operation: AuditVocabulary.Operations.Update,
                Result: AuditVocabulary.Results.Success,
                ErrorCode: null,
                ActorUserId: command.ActorUserId,
                TargetEntityType: "CARGA_DOCUMENTOS_OCR",
                TargetEntityId: null,
                ClientIp: null,
                UserAgent: null,
                OldValue: Serialize(before.Enabled, before.MaxZipMb, before.Reason),
                NewValue: Serialize(saved.Enabled, saved.MaxZipMb, reason)),
            cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // El cambio ya está guardado: la auditoría fallida no lo revierte ni rompe la respuesta. Sin el motivo en el log.
            AuditoriaFallida(command.ActorUserId, ex);
        }

        return new SaveCargaDocumentosOcrResult(SaveCargaDocumentosOcrOutcome.Ok, saved, SaveCargaDocumentosOcrResult.NoErrors);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "No se pudo escribir la auditoría de Plataforma del cambio del OCR de la carga masiva (actor={ActorUserId}).")]
    private partial void AuditoriaFallida(Guid? actorUserId, Exception ex);

    private static string Serialize(bool enabled, int maxZipMb, string? reason)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("habilitado", enabled);
            writer.WriteNumber("maxZipMb", maxZipMb);
            writer.WriteString("motivo", reason);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}

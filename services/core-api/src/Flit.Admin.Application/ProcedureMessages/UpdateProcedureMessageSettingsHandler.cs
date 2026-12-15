using System.Text.Json.Nodes;
using Flit.Admin.Application.Auditing;
using Flit.Admin.Domain.ProcedureMessages;

namespace Flit.Admin.Application.ProcedureMessages;

public sealed record UpdateProcedureMessageSettingsRequest(
    IReadOnlyList<string> SuperAdminEmails,
    int MaxCharacters,
    IReadOnlyList<TransitOfficeRecipientUpdate> TransitOffices,
    Guid ActorUserId,
    long? RowVersion = null,
    string? ClientIp = null,
    string? UserAgent = null);

public enum UpdateProcedureMessageSettingsStatus
{
    Ok,
    ValidationError,
    Conflict,
}

public sealed record UpdateProcedureMessageSettingsResult(
    UpdateProcedureMessageSettingsStatus Status,
    ProcedureMessageSettingsSnapshot? Snapshot,
    IReadOnlyList<string> Errors);

/// <summary>
/// Valida, persiste y audita la configuración general del muro de mensajes por trámite (Épica #14775).
/// No registra direcciones de correo en logs de aplicación (Ley 1581).
/// </summary>
public sealed class UpdateProcedureMessageSettingsHandler(
    IProcedureMessageSettingsRepository repository,
    IAdminAuditWriter auditWriter)
{
    public async Task<UpdateProcedureMessageSettingsResult> HandleAsync(
        UpdateProcedureMessageSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<string>();
        if (!ProcedureMessageSettingsRules.IsValidMaxCharacters(request.MaxCharacters))
        {
            errors.Add(
                $"El límite de caracteres debe estar entre {ProcedureMessageSettingsRules.MinMaxCharacters} y {ProcedureMessageSettingsRules.MaxMaxCharacters}.");
        }

        var (normalizedSuperAdmin, saErrors) = ProcedureMessageSettingsRules.NormalizeAndValidateEmails(
            request.SuperAdminEmails,
            "Correos del Super Admin");
        errors.AddRange(saErrors);

        var normalizedOffices = new List<TransitOfficeRecipientUpdate>();
        var seenOffices = new HashSet<Guid>();
        if (request.TransitOffices is not null)
        {
            foreach (var item in request.TransitOffices)
            {
                if (item.TransitOfficeId == Guid.Empty)
                {
                    errors.Add("Identificador de organismo inválido.");
                    continue;
                }

                if (!seenOffices.Add(item.TransitOfficeId))
                {
                    errors.Add("No se permiten organismos duplicados en la solicitud.");
                    continue;
                }

                var (emails, officeErrors) = ProcedureMessageSettingsRules.NormalizeAndValidateEmails(
                    item.Emails,
                    $"Organismo {item.TransitOfficeId}");
                errors.AddRange(officeErrors);
                normalizedOffices.Add(new TransitOfficeRecipientUpdate(item.TransitOfficeId, emails));
            }
        }

        if (errors.Count > 0)
        {
            return new UpdateProcedureMessageSettingsResult(
                UpdateProcedureMessageSettingsStatus.ValidationError,
                null,
                errors);
        }

        if (normalizedOffices.Count > 0)
        {
            var officeIds = normalizedOffices.Select(o => o.TransitOfficeId).ToArray();
            var allExist = await repository.TransitOfficesExistAsync(officeIds, cancellationToken).ConfigureAwait(false);
            if (!allExist)
            {
                return new UpdateProcedureMessageSettingsResult(
                    UpdateProcedureMessageSettingsStatus.ValidationError,
                    null,
                    ["Uno o más organismos indicados no existen en el catálogo."]);
            }
        }

        var saveOutcome = await repository.SaveAsync(
            new SaveProcedureMessageSettingsCommand(
                normalizedSuperAdmin,
                request.MaxCharacters,
                normalizedOffices,
                request.ActorUserId,
                request.RowVersion),
            cancellationToken).ConfigureAwait(false);

        if (saveOutcome.Status == SaveProcedureMessageSettingsStatus.Conflict)
        {
            return new UpdateProcedureMessageSettingsResult(
                UpdateProcedureMessageSettingsStatus.Conflict,
                null,
                ["La configuración fue modificada por otro usuario. Recarga e intenta de nuevo."]);
        }

        // Auditoría sin PII cruda: solo conteos y límite de caracteres.
        var summaryJson = new JsonObject
        {
            ["maxCharacters"] = request.MaxCharacters,
            ["superAdminRecipientsCount"] = normalizedSuperAdmin.Count,
            ["updatedOfficesCount"] = normalizedOffices.Count,
            ["configuredOfficesWithEmailCount"] = normalizedOffices.Count(o => o.Emails.Count > 0),
        }.ToJsonString();

        await auditWriter.WriteAsync(
            new AdminAuditEntry(
                TenantId: null,
                TenantType: null,
                Module: AuditVocabulary.Modules.Config,
                EntityName: "procedure_message_settings",
                Operation: AuditVocabulary.Operations.Update,
                Result: AuditVocabulary.Results.Success,
                ErrorCode: null,
                ActorUserId: request.ActorUserId,
                TargetEntityType: "PROCEDURE_MESSAGE_SETTINGS",
                TargetEntityId: null,
                ClientIp: request.ClientIp,
                UserAgent: request.UserAgent,
                OldValue: null,
                NewValue: summaryJson),
            cancellationToken).ConfigureAwait(false);

        return new UpdateProcedureMessageSettingsResult(
            UpdateProcedureMessageSettingsStatus.Ok,
            saveOutcome.Snapshot,
            []);
    }
}

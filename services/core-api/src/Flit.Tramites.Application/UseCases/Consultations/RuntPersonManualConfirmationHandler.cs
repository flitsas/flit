using System.Globalization;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Services;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Consultations;

/// <summary>
/// Confirmación manual de una persona de la que el RUNT no tiene datos. Solo se acepta si en ESTE
/// trámite la última respuesta del RUNT para ese documento fue «sin datos»; queda como evento con usuario,
/// fecha, documento y nombres, y el gate de actores la cuenta como consulta.
/// </summary>
/// <remarks>
/// Los comparendos se consultan SIEMPRE por documento (aquí no hay flag del RUNT). Si la fuente falla,
/// la confirmación sale igual con <see cref="RuntPersonDto.FinesUnavailable"/>. No se entrega número de
/// paz y salvo: ninguna fuente de comparendos lo da.
/// </remarks>
public sealed class RuntPersonManualConfirmationHandler(
    IProcedureInstanceRepository repo,
    IConsultationTenantOverrideProvider overrideProvider,
    IConsultationProviderRegistry finesRegistry,
    ILogger<RuntPersonManualConfirmationHandler>? logger = null)
{
    public const string NotAllowedError = "manual_confirmation_not_allowed";

    private const int MaxNameLength = 100;
    private const int MaxDocumentTypeLength = 10;
    private const int MaxDocumentNumberLength = 30;

    public async Task<(RuntPersonDto? Result, string? Error)> HandleAsync(
        Guid instanceId,
        Guid tenantId,
        string? documentType,
        string? documentNumber,
        string? nombres,
        string? apellidos,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        var firstName = Normalize(nombres);
        var lastName = Normalize(apellidos);
        if (string.IsNullOrWhiteSpace(documentType) || string.IsNullOrWhiteSpace(documentNumber)
            || documentType.Trim().Length > MaxDocumentTypeLength
            || documentNumber.Trim().Length > MaxDocumentNumberLength
            || !IsValidName(firstName) || !IsValidName(lastName))
        {
            return (null, "invalid_request");
        }

        var instance = await repo.GetByIdAsync(instanceId, tenantId, ct);
        if (instance is null)
            return (null, "instance_not_found");

        var sinDatos = await repo.ListRuntNoDataDocumentKeysAsync(instanceId, tenantId, ct);
        if (!sinDatos.Contains(RuntPersonaConsultada.Key(documentType, documentNumber)))
            return (null, NotAllowedError);

        await repo.AddEventAsync(
            new ProcedureInstanceEvent
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProcedureInstanceId = instanceId,
                Tipo = RuntPersonaConsultada.TipoConfirmadaManual,
                Payload = RuntPersonaConsultada.PayloadConfirmacion(documentType, documentNumber, firstName, lastName),
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = actorUserId,
            },
            ct);
        await repo.SaveChangesAsync(ct);

        var multas = await TryConsultFinesAsync(documentType, documentNumber, instanceId, tenantId, ct);

        return (
            new RuntPersonDto(
                Found: true,
                FullName: $"{firstName} {lastName}",
                FirstName: firstName,
                LastName: lastName,
                DocumentType: documentType,
                DocumentNumber: documentNumber,
                LicenseStatus: null,
                Mode: "manual",
                Source: "MANUAL_CONFIRMATION",
                HasPendingFines: multas?.Status == "warn",
                Fines: multas?.Details,
                FinesUnavailable: multas is null),
            null);
    }

    private async Task<ConsultationCheck?> TryConsultFinesAsync(
        string documentType, string documentNumber, Guid instanceId, Guid tenantId, CancellationToken ct)
    {
        try
        {
            var tenantOverride = await overrideProvider.GetAsync(tenantId, ct);
            var (_, result) = await ConsultaMultasPersona.ConsultarAsync(
                finesRegistry, tenantOverride, documentType, documentNumber, instanceId, tenantId, ct);
            var multas = ConsultaMultasPersona.CheckVerificado(result);
            if (multas is null && logger is not null)
                ManualConfirmationLog.MultasNoVerificadas(logger, instanceId);
            return multas;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (logger is not null)
                ManualConfirmationLog.MultasFallaron(logger, instanceId, ex.GetType().Name);
            return null;
        }
    }

    // Letras de cualquier alfabeto latino (tildes y ñ, también descompuestas), espacio, apóstrofo, guion y punto.
    private static bool IsValidName(string name) =>
        name.Length is > 0 and <= MaxNameLength
        && name.Any(char.IsLetter)
        && name.All(c => char.IsLetter(c)
            || char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark
            || c is ' ' or '\'' or '’' or '-' or '.');

    private static string Normalize(string? value) =>
        string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Trazas de la confirmación manual. Sin documento ni nombres.</summary>
internal static partial class ManualConfirmationLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Confirmación manual del trámite {ProcedureInstanceId}: los comparendos no se pudieron verificar.")]
    public static partial void MultasNoVerificadas(ILogger logger, Guid procedureInstanceId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Confirmación manual del trámite {ProcedureInstanceId}: falló la consulta de comparendos ({Error}).")]
    public static partial void MultasFallaron(ILogger logger, Guid procedureInstanceId, string error);
}

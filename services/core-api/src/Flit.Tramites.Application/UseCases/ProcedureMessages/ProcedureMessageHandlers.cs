using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.ProcedureMessages;

namespace Flit.Tramites.Application.UseCases.ProcedureMessages;

/// <summary>
/// Épica #14775 (HU 2.1; ADR-0102 hilos por canal) — consulta cronológica de UN hilo del muro de un trámite.
/// Normaliza todas las marcas de tiempo a zona horaria Colombia (<c>America/Bogota</c>).
/// </summary>
public sealed class ListProcedureMessagesHandler
{
    private readonly IProcedureMessageRepository _repository;

    public ListProcedureMessagesHandler(IProcedureMessageRepository repository) =>
        _repository = repository;

    public async Task<ProcedureMessageOperationResult<ProcedureMessageThreadResult>> HandleAsync(
        Guid procedureInstanceId,
        string? thread,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default)
    {
        var result = await _repository
            .GetThreadAsync(procedureInstanceId, thread, caller, cancellationToken)
            .ConfigureAwait(false);

        if (result.Status != ProcedureMessageOperationStatus.Ok || result.Value is null)
            return result;

        var localized = result.Value with
        {
            Messages = result.Value.Messages
                .Select(ProcedureMessageLocalization.ToColombiaTime)
                .ToList(),
        };

        return ProcedureMessageOperationResult<ProcedureMessageThreadResult>.Ok(localized);
    }
}

/// <summary>
/// Épica #14775 (HU 2.1) — publicación de un mensaje en el muro del trámite con registro
/// atómico de despacho de correo (pendiente u omitido).
/// </summary>
public sealed class PublishProcedureMessageHandler
{
    private readonly IProcedureMessageRepository _repository;

    public PublishProcedureMessageHandler(IProcedureMessageRepository repository) =>
        _repository = repository;

    public async Task<ProcedureMessageOperationResult<ProcedureMessageItem>> HandleAsync(
        Guid procedureInstanceId,
        string? thread,
        string? rawBody,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default)
    {
        var body = (rawBody ?? string.Empty).Trim();
        if (body.Length == 0)
        {
            return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                ProcedureMessageErrorCodes.EmptyBody,
                "El mensaje no puede estar vacío.");
        }

        var result = await _repository
            .PublishAsync(procedureInstanceId, thread, body, caller, cancellationToken)
            .ConfigureAwait(false);

        if (result.Status != ProcedureMessageOperationStatus.Ok || result.Value is null)
            return result;

        return ProcedureMessageOperationResult<ProcedureMessageItem>.Ok(
            ProcedureMessageLocalization.ToColombiaTime(result.Value));
    }
}

/// <summary>
/// Épica #14775 (HU 2.1) — edición de un mensaje propio preservando su revisión anterior
/// inmutable en <c>tramites.procedure_instance_message_revisions</c> (sin reenvío de correo).
/// </summary>
public sealed class EditProcedureMessageHandler
{
    private readonly IProcedureMessageRepository _repository;

    public EditProcedureMessageHandler(IProcedureMessageRepository repository) =>
        _repository = repository;

    public async Task<ProcedureMessageOperationResult<ProcedureMessageItem>> HandleAsync(
        Guid procedureInstanceId,
        string? thread,
        Guid messageId,
        string? rawBody,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default)
    {
        var body = (rawBody ?? string.Empty).Trim();
        if (body.Length == 0)
        {
            return ProcedureMessageOperationResult<ProcedureMessageItem>.ValidationError(
                ProcedureMessageErrorCodes.EmptyBody,
                "El mensaje editado no puede estar vacío.");
        }

        var result = await _repository
            .EditAsync(procedureInstanceId, thread, messageId, body, caller, cancellationToken)
            .ConfigureAwait(false);

        if (result.Status != ProcedureMessageOperationStatus.Ok || result.Value is null)
            return result;

        return ProcedureMessageOperationResult<ProcedureMessageItem>.Ok(
            ProcedureMessageLocalization.ToColombiaTime(result.Value));
    }
}

internal static class ProcedureMessageLocalization
{
    public static ProcedureMessageItem ToColombiaTime(ProcedureMessageItem item) =>
        item with
        {
            CreatedAt = ColombiaTime.From(item.CreatedAt),
            EditedAt = item.EditedAt.HasValue ? ColombiaTime.From(item.EditedAt.Value) : null,
            Revisions = item.Revisions
                .Select(r => r with
                {
                    PreviousRecordedAt = ColombiaTime.From(r.PreviousRecordedAt),
                    EditedAt = ColombiaTime.From(r.EditedAt),
                })
                .ToList(),
        };
}

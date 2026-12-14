namespace Flit.Tramites.Domain.ProcedureMessages;

/// <summary>
/// Repositorio transaccional del muro de mensajes por trámite (Épica #14775, HU 2.1, ADR-0091).
/// </summary>
public interface IProcedureMessageRepository
{
    Task<ProcedureMessageOperationResult<ProcedureMessageThreadResult>> GetThreadAsync(
        Guid procedureInstanceId,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default);

    Task<ProcedureMessageOperationResult<ProcedureMessageItem>> PublishAsync(
        Guid procedureInstanceId,
        string body,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default);

    Task<ProcedureMessageOperationResult<ProcedureMessageItem>> EditAsync(
        Guid procedureInstanceId,
        Guid messageId,
        string newBody,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default);
}

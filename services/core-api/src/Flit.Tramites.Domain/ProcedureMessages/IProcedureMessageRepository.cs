namespace Flit.Tramites.Domain.ProcedureMessages;

/// <summary>
/// Repositorio transaccional del muro de mensajes por trámite (Épica #14775, ADR-0091 y ADR-0102).
/// El hilo (<see cref="ProcedureMessageThread"/>) es obligatorio en las tres operaciones (SP-2, G1): no existe
/// consulta de mensajes sin hilo, y un hilo inválido o no visible para el viewer responde <c>NotFound</c>.
/// </summary>
public interface IProcedureMessageRepository
{
    Task<ProcedureMessageOperationResult<ProcedureMessageThreadResult>> GetThreadAsync(
        Guid procedureInstanceId,
        string? thread,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default);

    Task<ProcedureMessageOperationResult<ProcedureMessageItem>> PublishAsync(
        Guid procedureInstanceId,
        string? thread,
        string body,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default);

    Task<ProcedureMessageOperationResult<ProcedureMessageItem>> EditAsync(
        Guid procedureInstanceId,
        string? thread,
        Guid messageId,
        string newBody,
        ProcedureMessageCaller caller,
        CancellationToken cancellationToken = default);
}

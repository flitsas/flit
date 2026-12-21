using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;

namespace Flit.Tramites.Application.UseCases.ReturnRequests;

/// <summary>Consulta del estado de la solicitud de devolución de un trámite (HU #15121 GET).</summary>
public sealed record GetReturnRequestQuery(
    Guid ProcedureInstanceId,
    Guid TenantId);

/// <summary>DTO de respuesta para el GET — estado actual de la solicitud (o 404 si no existe).</summary>
public sealed record ReturnRequestDetail(
    Guid Id,
    Guid ProcedureInstanceId,
    string Status,
    string OriginState,
    string RequesterObservations,
    string RequestedByName,
    DateTimeOffset RequestedAt,
    string? DecisionObservations,
    string? DecidedByName,
    DateTimeOffset? DecidedAt);

/// <summary>
/// GET — devuelve la solicitud de devolución del trámite, o <c>null</c> si no existe todavía.
/// El organismo usa este endpoint para saber si ya envió una solicitud y en qué estado está.
/// </summary>
public sealed class GetReturnRequestHandler(
    IProcedureInstanceRepository instanceRepo,
    IProcedureReturnRequestRepository returnRepo)
{
    public async Task<(ReturnRequestDetail? Result, bool NotFound)> HandleAsync(
        GetReturnRequestQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Verificar que el trámite existe y pertenece al tenant
        var instance = await instanceRepo.GetByIdAsync(query.ProcedureInstanceId, query.TenantId, ct)
            .ConfigureAwait(false);
        if (instance is null)
            return (null, NotFound: true);

        var request = await returnRepo.FindByProcedureInstanceIdAsync(query.ProcedureInstanceId, ct)
            .ConfigureAwait(false);
        if (request is null)
            return (null, NotFound: false); // Existe el trámite pero no hay solicitud: 204

        return (new ReturnRequestDetail(
            request.Id,
            request.ProcedureInstanceId,
            request.Status,
            request.OriginState,
            request.RequesterObservations,
            request.RequestedByName,
            request.RequestedAt,
            request.DecisionObservations,
            request.DecidedByName,
            request.DecidedAt), NotFound: false);
    }
}

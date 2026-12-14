using Flit.Admin.Domain.OtClientProcedures;
using Microsoft.AspNetCore.Http;

namespace Flit.Api.Authorization;

/// <summary>
/// HU #14966 (A5, ADR-0099) — traduce a <b>403</b> <c>OT_PROCEDURE_OUT_OF_SCOPE</c> el acceso de un usuario OT a un trámite
/// que existe en su organismo pero es de un cliente fuera de su alcance. El cuerpo NO lleva datos del trámite ni del
/// cliente: solo el código y el mensaje fijo. Lo lanza <c>OtClientProcedureRepository</c> y lo consume la pantalla «Sin
/// alcance» del frontend (HU #14968).
/// </summary>
public sealed class OtProcedureOutOfScopeFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            return await next(context).ConfigureAwait(false);
        }
        catch (OtProcedureOutOfClientScopeException)
        {
            return Results.Json(
                new
                {
                    error = OtProcedureOutOfClientScopeException.Code,
                    message = OtProcedureOutOfClientScopeException.DefaultMessage,
                },
                statusCode: StatusCodes.Status403Forbidden);
        }
    }
}

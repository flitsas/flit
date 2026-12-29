using Flit.Admin.Domain.Companies.MandateSigners;
using Microsoft.AspNetCore.Http;

namespace Flit.Api.Authorization;

/// <summary>
/// HU #13195 (ADR-0066 D1, AC3) — traduce a <b>409 Conflict</b> el rechazo del índice único
/// <c>uq_mandate_signer_companies_one_per_origin</c> (un segundo vínculo activo para la misma compañía,
/// organismo y grupo de origen). Se aplica a los grupos de rutas que crean, editan o reactivan mandatarios,
/// para que ninguna ruta de escritura quede con un 500. El cuerpo no lleva datos personales.
/// HU #13179: también traduce a <b>403</b> <c>compania_asociada_fuera_de_alcance</c> la compañía asociada fuera
/// del alcance del Admin de Compañía.
/// </summary>
public sealed class MandateSignerLinkConflictFilter : IEndpointFilter
{
    public const string ErrorCode = "mandatario_activo_existente";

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
        catch (MandateSignerActiveLinkConflictException ex)
        {
            return Results.Json(
                new { code = ErrorCode, error = ex.Message },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (OrganismMandateSignerExistsException ex)
        {
            // HU #15268 (AC3) — el organismo ya configuró el suyo para esta compañía: no se guardó nada.
            return Results.Json(
                new
                {
                    code = OrganismMandateSignerExistsException.Code,
                    error = ex.Message,
                    transitOffices = ex.TransitOffices.Select(o => new { transitOfficeId = o.Id, name = o.Name }),
                },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (AssociatedCompanyOutOfScopeException ex)
        {
            // HU #13179 (AC2) — el Admin de Compañía envió una compañía asociada que no es su hija: no se guardó nada.
            return Results.Json(
                new { code = AssociatedCompanyOutOfScopeException.Code, error = ex.Message },
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (Flit.Admin.Domain.Companies.TransitOffices.OtClientScopeExceedsActorException ex)
        {
            // Un usuario del OT con alcance 'especificos' intentó vincular compañías fuera de su alcance: no se guardó nada.
            return Results.Json(
                new
                {
                    code = Flit.Admin.Domain.Companies.TransitOffices.OtClientScopeExceedsActorException.Code,
                    error = ex.Message,
                },
                statusCode: StatusCodes.Status403Forbidden);
        }
    }
}

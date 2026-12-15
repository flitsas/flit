using Flit.Tramites.Domain.ProcedureMessages;

namespace Flit.Api.Endpoints;

/// <summary>
/// Épica #14775 (ADR-0091, ADR-0102) — traducción común de los desenlaces del muro a HTTP para los cuatro grupos de rutas
/// (OT, Super Admin, gestor y red). Cuerpo de error: <c>{ code, error }</c>; el 422 de límite agrega <c>maxCharacters</c>
/// (contrato §0 y §4). <see cref="ProcedureMessageOperationStatus.ReadOnly"/> ⇒ 403 <c>hilo_solo_lectura</c>. El 422
/// <c>limite_revisiones_excedido</c> (SP-19) lleva solo <c>{ code, error }</c>.
/// </summary>
internal static class ProcedureMessageHttpResults
{
    /// <summary>Hilo por defecto de las rutas OT y SA (G2): sin <c>thread</c>, el muro de siempre.</summary>
    public static string ThreadOrDefault(string? thread, string defaultThread) => thread ?? defaultThread;

    public static IResult ToListResult(ProcedureMessageOperationResult<ProcedureMessageThreadResult> result) =>
        result.Status switch
        {
            ProcedureMessageOperationStatus.Ok => Results.Ok(result.Value),
            _ => Error(result),
        };

    public static IResult ToPublishResult(
        ProcedureMessageOperationResult<ProcedureMessageItem> result,
        Func<ProcedureMessageItem, string> locationFactory) =>
        result.Status switch
        {
            ProcedureMessageOperationStatus.Ok when result.Value is not null =>
                Results.Created(locationFactory(result.Value), result.Value),
            _ => Error(result),
        };

    public static IResult ToEditResult(ProcedureMessageOperationResult<ProcedureMessageItem> result) =>
        result.Status switch
        {
            ProcedureMessageOperationStatus.Ok => Results.Ok(result.Value),
            _ => Error(result),
        };

    /// <summary>404 del muro sin revelar si el trámite o el hilo existen (SP-3).</summary>
    public static IResult NotFound() =>
        Results.NotFound(new { code = ProcedureMessageErrorCodes.NotFound, error = "Recurso no encontrado." });

    public static IResult Forbidden(string code, string message) =>
        Results.Json(new { code, error = message }, statusCode: StatusCodes.Status403Forbidden);

    private static IResult Error<T>(ProcedureMessageOperationResult<T> result) =>
        result.Status switch
        {
            ProcedureMessageOperationStatus.NotFound =>
                Results.NotFound(new { code = result.ErrorCode, error = result.ErrorMessage }),
            ProcedureMessageOperationStatus.Forbidden or ProcedureMessageOperationStatus.ReadOnly =>
                Forbidden(result.ErrorCode!, result.ErrorMessage ?? string.Empty),
            ProcedureMessageOperationStatus.OrganismoNoAsignado =>
                Results.Conflict(new { code = result.ErrorCode, error = result.ErrorMessage }),
            ProcedureMessageOperationStatus.ValidationError
                when result.ErrorCode == ProcedureMessageErrorCodes.LimiteRevisionesExcedido =>
                Results.UnprocessableEntity(new { code = result.ErrorCode, error = result.ErrorMessage }),
            _ => Results.UnprocessableEntity(new
            {
                code = result.ErrorCode,
                error = result.ErrorMessage,
                maxCharacters = result.MaxCharacters,
            }),
        };
}

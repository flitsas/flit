using System.Globalization;
using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15310 — el Super Admin simula la cotización de un trámite sin crearlo (contrato F6 §3). La gestora va en el
/// cuerpo; <c>X-Tenant-Id</c> no interviene.
/// </summary>
/// <example><c>POST /api/v1/admin/plataforma/quote-simulations { "plate": "ABC123", "procedureTypeId": "…", "companyTenantId": "…" }</c></example>
public static class AdminPlataformaSimuladorCotizacionEndpoints
{
    public static IEndpointRouteBuilder MapAdminPlataformaSimuladorCotizacionEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var grupo = app.MapGroup("/api/v1/admin/plataforma")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");
        grupo.AddEndpointFilter(async (contexto, siguiente) =>
        {
            contexto.HttpContext.Response.Headers.CacheControl = "no-store";
            return await siguiente(contexto);
        });

        // La plantilla debe ser la misma de la ruta de 60 s del gateway, sin barra final.
        grupo.MapPost("/quote-simulations", SimularAsync).WithName("AdminPlataformaQuoteSimulationsCreate");
        return app;
    }

    private static async Task<IResult> SimularAsync(
        SimularCotizacionRequest? request, SimularCotizacionHandler handler, HttpContext http, CancellationToken ct)
    {
        if (!CotizacionActor.TryResolve(http.User, out var actorId))
            return CotizacionActor.Requerido();

        var resultado = await handler.HandleAsync(request, actorId, ct).ConfigureAwait(false);
        if (resultado.Error is not { } error)
            return Results.Ok(resultado.Simulacion);
        if (resultado.Campo is { } campo)
            return Results.Json(new { error, field = campo }, statusCode: Estado(error));
        if (resultado.ReintentarEnSegundos is not { } segundos)
            return Results.Json(new { error }, statusCode: Estado(error));

        http.Response.Headers.RetryAfter = segundos.ToString(CultureInfo.InvariantCulture);
        return Results.Json(new { error, retryAfterSeconds = segundos }, statusCode: StatusCodes.Status429TooManyRequests);
    }

    private static int Estado(string error) => error switch
    {
        CotizacionErrores.CotizacionEnCurso => StatusCodes.Status409Conflict,
        CotizacionErrores.RuntNoDisponible or CotizacionErrores.CotizacionNoHabilitada => StatusCodes.Status503ServiceUnavailable,
        CotizacionErrores.SimulacionRequierePlaca or CotizacionErrores.PlacaInvalida or CotizacionErrores.TipoNoEncontrado
            or CotizacionErrores.TipoInactivo or CotizacionErrores.CompaniaNoEncontrada or CotizacionErrores.CompaniaNoAplica
            or CotizacionErrores.DocumentoInvalido or CotizacionErrores.VendedorNoAplica or CotizacionErrores.VendedorInconsistente
            or CotizacionErrores.MontoInvalido or CotizacionErrores.DocumentoPropietarioRequerido or CotizacionErrores.VehiculoNoEncontrado
            or CotizacionFueraDeRangoException.Codigo => StatusCodes.Status422UnprocessableEntity,
        _ => throw new ArgumentOutOfRangeException(nameof(error)),
    };
}

using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Api.Authorization;
using Flit.Infrastructure.Security;
using Flit.Platform.Sdk.Grpc;
using Microsoft.Extensions.Options;

namespace Flit.Api.Endpoints;

/// <summary>
/// Épica #14780 (IRUC) — <c>POST /api/v1/external/iruc/consultas/{servicio}</c>: el cliente de API de una compañía consulta un
/// servicio de IRUC. Exige el alcance <c>external.iruc.consultas</c> y el claim <c>company_id</c> del pase.
/// <para>
/// La fachada no consulta por su cuenta: reenvía a core-iruc con su token de servicio (<c>platform.iruc.consulta.externa</c>),
/// la compañía del pase y el identificador del cliente. core-iruc descuenta el cupo de esa compañía y registra la consulta
/// como origen <c>api</c> de ese cliente. Los middlewares de <c>/api/v1/external</c> dan el registro de acceso y la cuota por
/// cliente sin código extra.
/// </para>
/// </summary>
public static class ExternalIrucEndpoints
{
    public const string EndpointName = "ExternalIrucConsultaServicio";

    public static IEndpointRouteBuilder MapExternalIrucEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost($"{ExternalClientAuthorization.RoutePrefix}/iruc/consultas/{{servicio}}", ConsultarAsync)
            .RequireAuthorization(ExternalClientAuthorization.IrucConsultasPolicy)
            .WithTags("External")
            .WithName(EndpointName)
            // El contrato del servicio anuncia «pase_vencido» para el 401 (HU #15205).
            .WithMetadata(new ExternalUnauthorizedCode("pase_vencido"));

        return app;
    }

    /// <summary>Registra el cliente HTTP hacia core-iruc. La dirección sale de <c>Iruc:BaseUrl</c>.</summary>
    public static IServiceCollection AddExternalIrucClient(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddHttpClient<IrucConsultaExternaClient>(client =>
        {
            var baseUrl = configuration["Iruc:BaseUrl"];
            if (!string.IsNullOrWhiteSpace(baseUrl))
            {
                client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
            }
        });
        services.AddSingleton(sp => new IrucServiceTokenSource(
            sp.GetRequiredService<IHttpClientFactory>(), configuration, sp.GetRequiredService<TimeProvider>()));
        return services;
    }

    private static async Task<IResult> ConsultarAsync(
        HttpContext context,
        string servicio,
        IrucConsultaExternaClient iruc,
        CancellationToken cancellationToken)
    {
        var compania = context.User.FindFirstValue(ExternalClientAuthorization.CompanyIdClaim);
        var cliente = context.User.FindFirstValue(ExternalJwtTokenIssuer.ClientIdClaim);
        if (!Guid.TryParse(compania, out var tenantId) || string.IsNullOrWhiteSpace(cliente))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Token sin compañía",
                detail: "El token de acceso no está asociado a una compañía.", type: "https://flit.io/problems/external-sin-compania");
        }

        // El cuerpo trae el campo que el servicio define (p. ej. «cedula»); se reenvían todos los campos de texto a IRUC.
        Dictionary<string, JsonElement>? cuerpo;
        try
        {
            cuerpo = await context.Request.ReadFromJsonAsync<Dictionary<string, JsonElement>>(cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Cuerpo inválido",
                detail: "Envía un JSON con el campo que pide el servicio.", type: "https://flit.io/problems/external-cuerpo-invalido");
        }
        var campos = (cuerpo ?? []).Where(kv => kv.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(kv => kv.Key, kv => kv.Value.GetString() ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        // Épica #14780: el pase de la consulta de prueba de FLIT lleva el alcance external.iruc.prueba (sin cupo ni cobro).
        var modoPrueba = context.User.FindAll(ExternalClientAuthorization.ScopeClaim)
            .Any(c => string.Equals(c.Value, Flit.Admin.Domain.Integrations.ExternalScopes.IrucPrueba, StringComparison.Ordinal));
        var resultado = await iruc.ConsultarAsync(servicio, tenantId, cliente.Trim(), campos, modoPrueba, cancellationToken)
            .ConfigureAwait(false);
        if (resultado is null)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "IRUC no disponible",
                detail: "No se pudo consultar IRUC en este momento. Intenta de nuevo.", type: "https://flit.io/problems/iruc-no-disponible");
        }

        return Results.Content(resultado.Cuerpo, "application/json", Encoding.UTF8, resultado.Estado);
    }
}

/// <summary>Respuesta de core-iruc, tal cual para devolverla al cliente de API.</summary>
public sealed record IrucRespuestaExterna(int Estado, string Cuerpo);

/// <summary>
/// Token de servicio para IRUC. Usa su propio cliente (<c>Iruc:ServiceClient</c>, p. ej. <c>svc-api-externa</c>), distinto del de
/// Trámites: así core-iruc sabe que quien llama es la fachada de API y un cambio en Trámites no le afecta.
/// </summary>
public sealed class IrucServiceTokenSource : IDisposable
{
    private readonly ServiceTokenProvider _provider;

    public IrucServiceTokenSource(IHttpClientFactory httpClients, IConfiguration configuration, TimeProvider time)
    {
        var opciones = configuration.GetSection("Iruc:ServiceClient").Get<PlatformServiceClientOptions>() ?? new PlatformServiceClientOptions();
        _provider = new ServiceTokenProvider(httpClients, Options.Create(opciones), time);
    }

    public Task<string> GetTokenAsync(string scope, CancellationToken cancellationToken) =>
        _provider.GetTokenAsync(scope, cancellationToken);

    public void Dispose() => _provider.Dispose();
}

/// <summary>
/// Llama a core-iruc con el token de servicio de la fachada. Devuelve <c>null</c> si IRUC no está configurado o no responde.
/// </summary>
public sealed partial class IrucConsultaExternaClient(HttpClient http, IrucServiceTokenSource tokens, ILogger<IrucConsultaExternaClient> logger)
{
    /// <summary>Alcance del token de servicio. Debe coincidir con <c>PoliticaConsumoExternoIruc.Scope</c> de core-iruc.</summary>
    public const string ServiceScope = "platform.iruc.consulta.externa";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Iruc:BaseUrl no está configurado: la consulta externa de IRUC no se puede atender.")]
    private partial void LogSinBaseUrl();

    [LoggerMessage(Level = LogLevel.Warning, Message = "core-iruc no respondió a la consulta externa.")]
    private partial void LogSinRespuesta(Exception ex);

    public async Task<IrucRespuestaExterna?> ConsultarAsync(
        string servicio, Guid tenantId, string consumidor, IReadOnlyDictionary<string, string> campos, bool modoPrueba, CancellationToken cancellationToken)
    {
        if (http.BaseAddress is null)
        {
            LogSinBaseUrl();
            return null;
        }

        try
        {
            var token = await tokens.GetTokenAsync(ServiceScope, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"/api/v1/iruc/consultas/externa/{Uri.EscapeDataString(servicio)}")
            {
                Content = JsonContent.Create(new { dato = campos.GetValueOrDefault("dato"), campos }),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("x-flit-tenant-id", tenantId.ToString("D"));
            request.Headers.Add("x-flit-consumidor", consumidor);
            if (modoPrueba)
            {
                request.Headers.Add("x-flit-modo-prueba", "true");
            }

            using var respuesta = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new IrucRespuestaExterna((int)respuesta.StatusCode, cuerpo);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException { InnerException: TimeoutException })
        {
            // Identidad o core-iruc no responden, o rechazan el token de servicio: la consulta no se hace y no se descuenta cupo.
            LogSinRespuesta(ex);
            return null;
        }
    }
}

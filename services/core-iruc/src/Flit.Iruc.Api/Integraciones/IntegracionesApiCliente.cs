using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Flit.Platform.Sdk.Grpc;
using Microsoft.Extensions.Logging;

namespace Flit.Iruc.Api.Integraciones;

/// <summary>Respuesta de core-api, tal cual para devolverla al navegador del Super Admin.</summary>
public sealed record RespuestaIntegracion(int Estado, string Cuerpo);

/// <summary>
/// Épica #14780 — gestión de clientes de API de IRUC. core-iruc no guarda nada: reenvía a core-api
/// (<c>/api/v1/service/iruc/...</c>) con su token <c>svc-iruc</c>, y el autor es el Super Admin que ya validó este servicio.
/// </summary>
public interface IIntegracionesApi
{
    Task<RespuestaIntegracion> EnviarAsync(HttpMethod metodo, string ruta, Guid actor, object? cuerpo, CancellationToken ct);
}

/// <summary>
/// Cliente HTTP hacia core-api. Si core-api rechaza el token de servicio (401/403) se responde 502, nunca 401: el navegador
/// interpretaría un 401 como sesión vencida y cerraría la sesión del Super Admin por un problema del servicio.
/// </summary>
internal sealed partial class IntegracionesApiCliente(HttpClient http, ServiceTokenProvider tokens, ILogger<IntegracionesApiCliente> logger)
    : IIntegracionesApi
{
    /// <summary>Scope del token de servicio. Debe coincidir con <c>IrucIntegracionesServicioAuthorization.Scope</c> de core-api.</summary>
    public const string Scope = "platform.iruc.integraciones";

    /// <summary>Encabezado con el Super Admin que actúa. Solo lo acepta core-api desde <c>svc-iruc</c>.</summary>
    public const string ActorHeader = "x-flit-actor-id";

    /// <summary>Dirección base de core-api. Vacía = la gestión de clientes de API no está disponible.</summary>
    public const string ClaveBaseUrl = "Integraciones:CoreApiBaseUrl";

    private static readonly RespuestaIntegracion NoDisponible = new(
        503, "{\"error\":\"IntegracionesNoDisponibles\",\"message\":\"No se pudo gestionar los clientes de API en este momento. Intente de nuevo.\"}");

    private static readonly RespuestaIntegracion ErrorDelServicio = new(
        502, "{\"error\":\"IntegracionesServicio\",\"message\":\"core-api rechazó la gestión de clientes de API. Avise a soporte.\"}");

    [LoggerMessage(Level = LogLevel.Warning, Message = "core-api rechazó el token de servicio de svc-iruc (HTTP {Estado}) en la gestión de clientes de API.")]
    private partial void LogRechazo(int estado);

    [LoggerMessage(Level = LogLevel.Warning, Message = "core-api no respondió a la gestión de clientes de API de IRUC.")]
    private partial void LogSinRespuesta(Exception ex);

    public async Task<RespuestaIntegracion> EnviarAsync(HttpMethod metodo, string ruta, Guid actor, object? cuerpo, CancellationToken ct)
    {
        if (http.BaseAddress is null)
        {
            return NoDisponible;
        }

        try
        {
            var token = await tokens.GetTokenAsync(Scope, ct).ConfigureAwait(false);
            using var request = new HttpRequestMessage(metodo, ruta)
            {
                Content = cuerpo is null ? null : JsonContent.Create(cuerpo),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add(ActorHeader, actor.ToString("D"));

            using var respuesta = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                LogRechazo((int)respuesta.StatusCode);
                return ErrorDelServicio;
            }

            var cuerpoTexto = await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return new RespuestaIntegracion((int)respuesta.StatusCode, cuerpoTexto);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException { InnerException: TimeoutException })
        {
            LogSinRespuesta(ex);
            return NoDisponible;
        }
    }
}

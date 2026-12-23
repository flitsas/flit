using System.Net;
using System.Text;
using System.Text.Json;
using Flit.Tramites.Application.UseCases.Consultations;

namespace Flit.Infrastructure.Consultations.Brain;

/// <summary>
/// Cliente de la API pública de Brain: <c>GET /api/v1/query/{servicio}</c> con <c>X-Api-Key</c>. Lee el sobre
/// <c>{success, data, meta}</c> o <c>{success:false, error:{code, message}}</c> y traduce el error a la clase de fallo
/// que ya usa el Diagnóstico (<see cref="FalloProveedor"/>). Nunca lanza, salvo la cancelación del llamador.
/// </summary>
/// <remarks>
/// Brain responde 502 cuando el proveedor de fondo rechaza las credenciales (<c>UPSTREAM_AUTH_ERROR</c>): por eso la
/// clase sale del código de error de Brain y solo en su defecto del estado HTTP.
/// </remarks>
public sealed class BrainQueryClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<BrainQueryOutcome> QueryAsync(string serviceCode, IReadOnlyDictionary<string, string?> parameters, CancellationToken ct)
    {
        var url = new StringBuilder("api/v1/query/").Append(Uri.EscapeDataString(serviceCode));
        var first = true;
        foreach (var (key, value) in parameters)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            url.Append(first ? '?' : '&').Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
            first = false;
        }

        HttpStatusCode? status = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url.ToString());
            using var response = await http.SendAsync(request, ct);
            status = response.StatusCode;
            var raw = await response.Content.ReadAsStringAsync(ct);
            var traceId = response.Headers.TryGetValues("X-Trace-Id", out var t) ? t.FirstOrDefault() : null;

            BrainEnvelope? body;
            try { body = string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<BrainEnvelope>(raw, Json); }
            catch (JsonException) { body = null; }

            if (response.IsSuccessStatusCode)
            {
                return body is { Success: true }
                    ? BrainQueryOutcome.Ok(body.Data, raw, traceId)
                    : BrainQueryOutcome.Failed(ClasificadorFalloHttp.CuerpoIlegible(status), null, raw, traceId);
            }

            var code = body?.Error?.Code;
            if (code is "NOT_FOUND" or "NO_DATA")
                return BrainQueryOutcome.NoRecords(code, raw, traceId);

            return BrainQueryOutcome.Failed(Classify(code, status.Value), code, raw, traceId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return BrainQueryOutcome.Failed(ClasificadorFalloHttp.Timeout(), null, null, null);
        }
        catch (HttpRequestException)
        {
            return BrainQueryOutcome.Failed(ClasificadorFalloHttp.Red(), null, null, null);
        }
    }

    /// <summary>Código de error de Brain → clase de fallo; sin código conocido, por estado HTTP.</summary>
    internal static FalloProveedor Classify(string? code, HttpStatusCode status)
    {
        var http = (int)status;
        return code switch
        {
            "UPSTREAM_AUTH_ERROR" => new FalloProveedor(ClaseFalloProveedor.Credenciales, http),
            "UPSTREAM_TIMEOUT" => new FalloProveedor(ClaseFalloProveedor.Timeout, http),
            "UPSTREAM_UNREACHABLE" => new FalloProveedor(ClaseFalloProveedor.Red, http),
            "VALIDATION_ERROR" or "UPSTREAM_REJECTED" or "PROVIDER_BUSINESS_ERROR" => new FalloProveedor(ClaseFalloProveedor.Rechazo, http),
            _ => ClasificadorFalloHttp.PorEstado(status),
        };
    }

    private sealed record BrainEnvelope(bool Success, JsonElement? Data, BrainError? Error);

    private sealed record BrainError(string? Code, string? Message);
}

/// <summary>Resultado de una consulta a Brain.</summary>
/// <param name="Data">El objeto <c>data</c> del contrato del servicio (solo si <see cref="Success"/>).</param>
/// <param name="NotFound">Brain no encontró registros (<c>NOT_FOUND</c> / <c>NO_DATA</c>).</param>
/// <param name="Fallo">Clase del fallo cuando ni hay datos ni es «sin registros».</param>
/// <param name="Raw">Cuerpo HTTP de Brain tal cual, para la respuesta cruda.</param>
/// <param name="TraceId">Id de la transacción en Brain (cabecera <c>X-Trace-Id</c>), para cruzar con su bitácora.</param>
public sealed record BrainQueryOutcome(bool Success, bool NotFound, JsonElement? Data, FalloProveedor? Fallo, string? ErrorCode, string? Raw, string? TraceId)
{
    public static BrainQueryOutcome Ok(JsonElement? data, string raw, string? traceId) => new(true, false, data, null, null, raw, traceId);

    public static BrainQueryOutcome NoRecords(string code, string raw, string? traceId) => new(false, true, null, null, code, raw, traceId);

    public static BrainQueryOutcome Failed(FalloProveedor fallo, string? code, string? raw, string? traceId) => new(false, false, null, fallo, code, raw, traceId);
}

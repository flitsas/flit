using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Certifications;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.Consultations;

/// <summary>
/// Proveedor Verifik SIMIT (§3.5 por documento / §3.6 por placa).
/// Despacha por documento si hay documentType+documentNumber en contexto,
/// por placa si hay plate, priorizando documento (cubre al conductor).
/// Mode=mock devuelve JSON canónico con la misma forma del contrato → swap transparente.
/// </summary>
internal sealed class VerifikSimitConsultationProvider(
    HttpClient http,
    IOptions<VerifikOptions> verifikOptions,
    IOptions<ConsultationProviderModeOptions> modeOptions) : IConsultationProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly VerifikOptions _opts = verifikOptions.Value;
    private readonly ConsultationProviderModeOptions _modes = modeOptions.Value;

    public string Key => "verifik_simit";

    public Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct)
    {
        if (ConsultationProviderModeOptions.IsMock(_modes.VerifikSimitMode))
            return Task.FromResult(MockResult());

        return RealConsultAsync(ctx, ct);
    }

    private async Task<ConsultationResult> RealConsultAsync(ConsultationContext ctx, CancellationToken ct)
    {
        var documentType = GetValue(ctx, "owner_document_type") ?? GetValue(ctx, "documentType");
        var documentNumber = GetValue(ctx, "owner_document_number") ?? GetValue(ctx, "documentNumber");
        var plate = GetValue(ctx, "plate");

        string url;

        if (!string.IsNullOrWhiteSpace(documentType) && !string.IsNullOrWhiteSpace(documentNumber))
        {
            url = $"/v2/co/simit/consultar?documentType={Uri.EscapeDataString(documentType)}" +
                  $"&documentNumber={Uri.EscapeDataString(documentNumber)}";
            return await SendAsync(url, RawProviderPayload.PersonSubject, documentNumber, ct);
        }

        if (!string.IsNullOrWhiteSpace(plate))
        {
            url = $"/v2/co/simit/consultar/placa?plate={Uri.EscapeDataString(plate)}";
            return await SendAsync(url, RawProviderPayload.VehicleSubject, plate, ct);
        }

        return InputError("Se requiere documento (tipo+número) o placa para consultar SIMIT");
    }

    private async Task<ConsultationResult> SendAsync(string url, string subjectKind, string subjectKey, CancellationToken ct)
    {
        HttpStatusCode? estado = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(_opts.ApiToken))
                request.Headers.Authorization = new AuthenticationHeaderValue(_opts.AuthScheme, _opts.ApiToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await http.SendAsync(request, ct);
            estado = response.StatusCode;

            // HU #14183: el cuerpo HTTP tal cual, también en el 404 («sin registros»). Sin ese cuerpo
            // no se ve por qué el semáforo quedó verde. 5xx y cuerpo ilegible siguen sin crudo.
            var raw = await response.Content.ReadAsStringAsync(ct);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return NotFound() with { RawPayload = Crudo(subjectKind, subjectKey, raw) };

            if (!response.IsSuccessStatusCode)
                return ProviderUnavailable(ClasificadorFalloHttp.PorEstado(response.StatusCode));

            var payload = JsonSerializer.Deserialize<VerifikSimitResponse>(raw, JsonOptions);
            if (payload is null)
                return ProviderUnavailable(ClasificadorFalloHttp.CuerpoIlegible(response.StatusCode));

            return VerifikSimitResultMapper.Map(payload) with { RawPayload = Crudo(subjectKind, subjectKey, raw) };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return ProviderUnavailable(ClasificadorFalloHttp.Timeout());
        }
        catch (HttpRequestException)
        {
            return ProviderUnavailable(ClasificadorFalloHttp.Red());
        }
        catch (JsonException)
        {
            return ProviderUnavailable(ClasificadorFalloHttp.CuerpoIlegible(estado));
        }
    }

    private static ConsultationResult MockResult()
    {
        // JSON canónico del doc §3.5 — sin multas pendientes (caso limpio para DEV).
        var mock = new VerifikSimitResponse
        {
            Value = new VerifikSimitValueOuter
            {
                Value = new VerifikSimitValueInner
                {
                    Data = new VerifikSimitData
                    {
                        Multas = [],
                        Cursos = [],
                        AcuerdosPago = [],
                        TotalMultasPagar = 0,
                        CantMultasPagar = 0,
                        TotalAcuerdosPagar = 0,
                        CantAcuerdosPagar = 0,
                    },
                },
            },
        };
        return VerifikSimitResultMapper.Map(mock) with { Simulado = true };
    }

    private static ConsultationResult NotFound() =>
        new(Key_, "green",
            [new ConsultationCheck("multas", "Multas SIMIT", "ok", Key_, "Sin registros SIMIT")],
            []);

    /// <summary>El <c>ProviderUnavailable</c> de siempre, con la clase del fallo (resolvedor del Diagnóstico).</summary>
    private static ConsultationResult ProviderUnavailable(FalloProveedor fallo) => ProviderUnavailable() with { Fallo = fallo };

    // No se pudo verificar SIMIT (no-200/timeout/red/respuesta ilegible). Aviso (warn), no bloqueo:
    // el trámite puede seguir; el gestor ve «POR REVISAR» y puede reintentar la consulta después.
    private static ConsultationResult ProviderUnavailable() =>
        new(Key_, "yellow",
            [new ConsultationCheck("provider", "Consulta SIMIT", "warn", Key_,
                "No fue posible verificar la información en SIMIT en este momento. Puedes continuar y reintentar más tarde.")],
            []);

    private static ConsultationResult InputError(string message) =>
        new(Key_, "yellow",
            [new ConsultationCheck("input", "Datos de consulta", "unknown", Key_, message)],
            []);

    private static RawProviderPayload Crudo(string subjectKind, string subjectKey, string raw) =>
        new(Key_, subjectKind, subjectKey, raw, DateTimeOffset.UtcNow);

    private static string? GetValue(ConsultationContext ctx, string key) =>
        ctx.FieldValues.TryGetValue(key, out var v) ? v : null;

    private const string Key_ = "verifik_simit";
}

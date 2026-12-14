namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>
/// Cliente HTTP del proveedor externo: tiempo máximo de 20 s, sin redirecciones y respuesta de hasta 1 MB. Un error de red o
/// de tiempo se devuelve como no exitoso, sin el cuerpo ni la credencial en el resultado.
/// </summary>
public sealed class ProveedorExternoHttp(HttpClient http, ILogger<ProveedorExternoHttp> logger) : IEnvioProveedorExterno
{
    public const string ClienteNombre = "consulta-externa-proveedor";

    private static readonly Action<ILogger, string, Exception?> SinRespuesta =
        LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1301, "ConsultaExternaSinRespuesta"),
            "La consulta externa no obtuvo respuesta del proveedor ({Tipo}).");

    public async Task<RespuestaEnvioExterno> EnviarAsync(HttpRequestMessage peticion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(peticion);
        try
        {
            using var respuesta = await http.SendAsync(peticion, ct).ConfigureAwait(false);
            var codigo = (int)respuesta.StatusCode;
            if (!respuesta.IsSuccessStatusCode)
                return new RespuestaEnvioExterno(false, codigo, string.Empty);
            return new RespuestaEnvioExterno(true, codigo, await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            SinRespuesta(logger, ex.GetType().Name, null);
            return new RespuestaEnvioExterno(false, null, string.Empty);
        }
    }
}

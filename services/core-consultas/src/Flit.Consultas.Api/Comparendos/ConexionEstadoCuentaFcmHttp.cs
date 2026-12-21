using System.Buffers.Text;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flit.Consultas.Grpc.V1;

namespace Flit.Consultas.Api.Comparendos;

internal sealed class ConexionEstadoCuentaFcmHttp(IHttpClientFactory clientes, TimeProvider reloj) : IConexionEstadoCuentaFcm
{
    internal const string HttpClientName = "comparendos-fcm";
    private const string UrlReto = "https://qxcaptcha.fcm.org.co/api.php";
    private const string UrlConsulta = "https://consultasimit.fcm.org.co/simit/microservices/estado-cuenta-simit/estadocuenta/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string? MotivoNoDisponible => null;

    public async Task<ResultadoConexionFcm> ConsultarAsync(SolicitudEstadoCuentaFcm solicitud, CancellationToken ct)
    {
        using var cliente = clientes.CreateClient(HttpClientName);
        using var reto = new HttpRequestMessage(HttpMethod.Post, UrlReto)
        {
            Content = new FormUrlEncodedContent([new("endpoint", "question")]),
        };
        var resultadoReto = await EnviarAsync(cliente, reto, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        if (resultadoReto.TipoError != TipoErrorFuente.Unspecified)
            return resultadoReto;

        string? pregunta;
        try
        {
            var respuesta = JsonSerializer.Deserialize<Reto>(resultadoReto.Cuerpo!, Json);
            pregunta = respuesta?.Error == true ? null : respuesta?.Data?.Question;
        }
        catch (JsonException)
        {
            pregunta = null;
        }

        if (pregunta is not { Length: >= 16 and <= 64 } || !pregunta.All(char.IsAsciiHexDigit))
            return new(null, TipoErrorFuente.RespuestaInvalida, resultadoReto.HttpStatus);

        var prueba = Resolver(pregunta, reloj.GetUtcNow().ToUnixTimeSeconds(), ct);
        if (prueba is null)
            return new(null, TipoErrorFuente.EstadoNoOk);

        var captcha = new { response = "[" + prueba + "]", consumidor = "1" };
        var porPlaca = solicitud.Canal == CanalComparendos.SimitPlaca;
        using var consulta = new HttpRequestMessage(HttpMethod.Post, UrlConsulta + (porPlaca ? "consulta" : "consultaPorInfractor"))
        {
            Content = porPlaca
                ? JsonContent.Create(new { filtro = solicitud.Clave, reCaptchaDTO = captcha })
                : JsonContent.Create(new { placa = (string?)null, idTipoDocumento = 4, numeroDocumento = solicitud.Clave, reCaptchaDTO = captcha }),
        };
        return await EnviarAsync(cliente, consulta, TimeSpan.FromSeconds(porPlaca ? 30 : 180), ct).ConfigureAwait(false);
    }

    private static async Task<ResultadoConexionFcm> EnviarAsync(HttpClient cliente, HttpRequestMessage mensaje, TimeSpan limite, CancellationToken ct)
    {
        using var plazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        plazo.CancelAfter(limite);
        using var respuesta = await cliente.SendAsync(mensaje, plazo.Token).ConfigureAwait(false);
        var estado = (int)respuesta.StatusCode;
        if (!respuesta.IsSuccessStatusCode)
            return new(null, TipoErrorFuente.HttpNoExitoso, estado);

        var cuerpo = await respuesta.Content.ReadAsStringAsync(plazo.Token).ConfigureAwait(false);
        return new(cuerpo, HttpStatus: estado);
    }

    private static string? Resolver(string pregunta, long tiempo, CancellationToken ct)
    {
        // La FCM verifica el SHA-256 del JSON compacto con las propiedades en este orden.
        var prefijo = Encoding.UTF8.GetBytes(FormattableString.Invariant($"{{\"question\":\"{pregunta}\",\"time\":{tiempo},\"nonce\":"));
        Span<byte> candidato = stackalloc byte[prefijo.Length + 9];
        Span<byte> hash = stackalloc byte[32];
        prefijo.CopyTo(candidato);
        for (var nonce = 3; nonce < 50_000_000; nonce += 2)
        {
            ct.ThrowIfCancellationRequested();
            if (!EsPrimo(nonce))
                continue;

            Utf8Formatter.TryFormat(nonce, candidato[prefijo.Length..], out var digitos);
            var fin = prefijo.Length + digitos;
            candidato[fin] = (byte)'}';
            var prueba = candidato[..(fin + 1)];
            SHA256.HashData(prueba, hash);
            if (hash[0] == 0 && hash[1] == 0)
                return Encoding.UTF8.GetString(prueba);
        }

        return null;
    }

    private static bool EsPrimo(int numero)
    {
        for (var divisor = 3; divisor * divisor <= numero; divisor += 2)
        {
            if (numero % divisor == 0)
                return false;
        }

        return true;
    }

    private sealed record Reto(bool? Error, DatosReto? Data);
    private sealed record DatosReto(string? Question);
}

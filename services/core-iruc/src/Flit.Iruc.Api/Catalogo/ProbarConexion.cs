using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>Datos para probar la conexión. Clase con <see cref="ToString"/> propio: un record imprimiría la credencial.</summary>
public sealed class ProbarConexionSolicitud
{
    public string? UrlBase { get; init; }
    public string? TipoAutenticacion { get; init; }
    public string? Credencial { get; init; }

    public override string ToString() => $"ProbarConexionSolicitud({UrlBase})";
}

public enum ResultadoConexionTipo
{
    Conectado,
    CredencialRechazada,
    SinRespuesta,
    RespuestaInesperada,
}

/// <summary>Resultado de la llamada al proveedor. <see cref="Motivo"/> es un texto fijo: nunca trae la credencial ni el cuerpo del proveedor.</summary>
public sealed record ResultadoConexion(ResultadoConexionTipo Tipo, int? EstadoHttp, string Motivo)
{
    public bool Conectado => Tipo == ResultadoConexionTipo.Conectado;
}

/// <summary>Llama al proveedor para comprobar que la credencial sirve. En pruebas se reemplaza por un cliente simulado.</summary>
public interface IProbadorConexion
{
    Task<ResultadoConexion> ProbarAsync(Uri urlBase, TipoAutenticacion tipo, CredencialSecreta? credencial, CancellationToken ct);
}

/// <summary>
/// Cliente HTTP controlado para la prueba (HU #14842): un GET a la URL base con la credencial en el encabezado que
/// corresponde al tipo de autenticación, sin seguir redirecciones (la credencial no debe viajar a otro host), con tiempo
/// máximo y sin devolver ni registrar el cuerpo del proveedor ni la credencial.
/// </summary>
public sealed class ProbadorConexionHttp(HttpClient http, ILogger<ProbadorConexionHttp> logger) : IProbadorConexion
{
    public const string ClienteNombre = "iruc-probador-conexion";

    public async Task<ResultadoConexion> ProbarAsync(Uri urlBase, TipoAutenticacion tipo, CredencialSecreta? credencial, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(urlBase);
        using var peticion = new HttpRequestMessage(HttpMethod.Get, urlBase);
        Aplicar(peticion, tipo, credencial);
        var secreto = credencial?.Revelar();
        try
        {
            using var respuesta = await http.SendAsync(peticion, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var codigo = (int)respuesta.StatusCode;
            return respuesta.StatusCode switch
            {
                >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices =>
                    new ResultadoConexion(ResultadoConexionTipo.Conectado, codigo, "Conexión exitosa con el proveedor."),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                    new ResultadoConexion(ResultadoConexionTipo.CredencialRechazada, codigo, $"El proveedor rechazó la credencial (HTTP {codigo}). Verifíquela e intente de nuevo."),
                _ => new ResultadoConexion(ResultadoConexionTipo.RespuestaInesperada, codigo, $"El proveedor respondió HTTP {codigo}; no se pudo confirmar la conexión."),
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ResultadoConexion(ResultadoConexionTipo.SinRespuesta, null, "El proveedor no respondió a tiempo.");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            logger.ErrorSinSecretos("Prueba de conexión con el proveedor", ex, secreto);
            return new ResultadoConexion(ResultadoConexionTipo.SinRespuesta, null, "No se pudo conectar con el proveedor.");
        }
    }

    internal static void Aplicar(HttpRequestMessage peticion, TipoAutenticacion tipo, CredencialSecreta? credencial)
    {
        if (credencial is null)
            return;
        var valor = credencial.Revelar();
        switch (tipo)
        {
            case TipoAutenticacion.ApiKey:
                peticion.Headers.TryAddWithoutValidation("X-API-Key", valor);
                break;
            case TipoAutenticacion.Bearer:
            case TipoAutenticacion.OAuth2: // se espera un token de acceso ya emitido
                peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", valor);
                break;
            case TipoAutenticacion.Basic:
                peticion.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(valor)));
                break;
            case TipoAutenticacion.Ninguna:
            default:
                break;
        }
    }
}

/// <summary>
/// Evita que la prueba sirva para llegar a la red interna de FLIT (SSRF): el destino resuelto no puede ser loopback, privado,
/// link-local ni de la red de metadatos. Se aplica al conectar, con la IP ya resuelta (así un DNS que cambia no lo salta).
/// </summary>
public static class GuardaDestino
{
    public const string ClavePermitirRedesPrivadas = "Iruc:Proveedores:PermitirRedesPrivadas";

    public static bool EsPublica(IPAddress ip)
    {
        ArgumentNullException.ThrowIfNull(ip);
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.None))
            return false;

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !(ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal);
        }

        var b = ip.GetAddressBytes();
        return !(b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] is >= 64 and <= 127)
            || b[0] == 0
            || b[0] >= 224);
    }

    /// <summary>Handler de producción: sin redirecciones y con la guarda de destino al conectar.</summary>
    public static SocketsHttpHandler CrearHandler(bool permitirRedesPrivadas) => new()
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = async (contexto, ct) =>
        {
            var direcciones = await Dns.GetHostAddressesAsync(contexto.DnsEndPoint.Host, ct).ConfigureAwait(false);
            var permitidas = permitirRedesPrivadas ? direcciones : [.. direcciones.Where(EsPublica)];
            if (permitidas.Length == 0)
                throw new HttpRequestException("El destino no es una dirección pública permitida.");

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(permitidas[0], contexto.DnsEndPoint.Port, ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };
}

public enum ResultadoPruebaTipo
{
    Resultado,
    Invalido,
}

/// <summary>Resultado del caso de uso: o errores de validación por campo, o el resultado de la llamada al proveedor.</summary>
public sealed record ResultadoPrueba(ResultadoPruebaTipo Tipo, ResultadoConexion? Conexion, IReadOnlyDictionary<string, string[]> Errores);

/// <summary>
/// Probar la conexión del proveedor sin guardar nada (HU #14842): valida los datos, llama al proveedor con la credencial
/// recibida y devuelve solo el resultado. La credencial no se guarda, no se devuelve y no se registra.
/// </summary>
public sealed class ProbarConexionHandler(IProbadorConexion probador)
{
    public async Task<ResultadoPrueba> EjecutarAsync(ProbarConexionSolicitud solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var errores = new Dictionary<string, string[]>();

        Uri? url = null;
        if (!Uri.TryCreate(solicitud.UrlBase?.Trim(), UriKind.Absolute, out url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            errores["urlBase"] = ["La URL base debe ser una URL http(s) absoluta."];
        else if (!string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query))
            errores["urlBase"] = ["La URL base no debe incluir usuario, clave ni parámetros: la credencial va en su propio campo."];

        TipoAutenticacion tipo = default;
        if (!Enum.TryParse(solicitud.TipoAutenticacion, ignoreCase: true, out tipo) || !Enum.IsDefined(tipo))
            errores["tipoAutenticacion"] = [$"Tipo de autenticación no válido. Valores: {string.Join(", ", Enum.GetNames<TipoAutenticacion>())}."];
        else if (ReglasCredencial.Motivo(tipo, solicitud.Credencial) is { } motivo)
            errores["credencial"] = [motivo];

        if (errores.Count > 0 || url is null)
            return new ResultadoPrueba(ResultadoPruebaTipo.Invalido, null, errores);

        var credencial = string.IsNullOrWhiteSpace(solicitud.Credencial) ? null : new CredencialSecreta(solicitud.Credencial);
        var conexion = await probador.ProbarAsync(url, tipo, credencial, ct).ConfigureAwait(false);
        return new ResultadoPrueba(ResultadoPruebaTipo.Resultado, conexion, new Dictionary<string, string[]>());
    }
}

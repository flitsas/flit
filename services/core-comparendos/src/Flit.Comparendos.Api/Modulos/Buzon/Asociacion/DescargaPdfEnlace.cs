using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;

namespace Flit.Comparendos.Api.Modulos.Buzon.Asociacion;

/// <summary>Resuelve un host a sus IP (inyectable para las pruebas; en producción, el DNS del sistema).</summary>
public interface IResolutorDns
{
    Task<IPAddress[]> ResolverAsync(string host, CancellationToken ct);
}

public sealed class ResolutorDnsSistema : IResolutorDns
{
    public Task<IPAddress[]> ResolverAsync(string host, CancellationToken ct) => Dns.GetHostAddressesAsync(host, ct);
}

/// <summary>Un PDF bajado de un enlace del cuerpo, ya verificado.</summary>
public sealed record PdfDescargado(string Url, string Nombre, byte[] Contenido);

/// <summary>
/// Segunda vuelta B2 (Medellín): algunos organismos mandan la respuesta como ENLACE de descarga en el cuerpo, no como
/// adjunto. Baja ese PDF con defensas contra SSRF (JULES):
/// <list type="bullet">
/// <item>solo https, sin usuario/contraseña en la URL, puerto 443;</item>
/// <item>el host debe ser un dominio del organismo (o subdominio): lo decide quien llama con los buzones del DP y los
/// dominios del organismo; nunca una IP literal ni localhost;</item>
/// <item>el DNS se resuelve y TODAS las IP deben ser públicas; al conectar se vuelve a resolver y validar (evita el
/// cambio de DNS entre la validación y la conexión) y se conecta a la IP validada;</item>
/// <item>sin proxy y sin seguir redirecciones solo: una redirección se sigue solo si va al MISMO host y por https (máx. 2);</item>
/// <item>tope de 20 MB (se corta la lectura al pasarlo), tiempo corto, y el contenido debe ser un PDF por bytes (%PDF-),
/// sin cifrar (mismo filtro que los adjuntos).</item>
/// </list>
/// Nunca registra la URL completa en logs (puede llevar tokens).
/// </summary>
public sealed partial class DescargaPdfEnlace(HttpClient http, IResolutorDns dns)
{
    public const string ClienteHttp = "buzon-pdf-enlace";
    public const int MaxEnlaces = 3;
    public const int MaxRedirecciones = 2;
    public static readonly TimeSpan Tiempo = TimeSpan.FromSeconds(20);

    /// <summary>Enlaces https candidatos del cuerpo (los primeros <see cref="MaxEnlaces"/> distintos).</summary>
    public static IReadOnlyList<Uri> Enlaces(string? cuerpo) =>
        EnlaceHttps().Matches(cuerpo ?? string.Empty).Select(m => m.Value.TrimEnd('.', ',', ';', ')', ']', '>'))
            .Distinct(StringComparer.Ordinal)
            .Select(v => Uri.TryCreate(v, UriKind.Absolute, out var u) ? u : null).OfType<Uri>()
            .Take(MaxEnlaces).ToList();

    /// <summary>Por qué una URL no se puede bajar (null = la forma es aceptable; falta validar el DNS).</summary>
    public static string? MotivoUrl(Uri url, IReadOnlyCollection<string> dominiosPermitidos)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(dominiosPermitidos);
        if (url.Scheme != Uri.UriSchemeHttps)
            return "solo https";
        if (!string.IsNullOrEmpty(url.UserInfo))
            return "la URL trae credenciales";
        if (!url.IsDefaultPort)
            return "puerto no permitido";
        if (url.HostNameType is not UriHostNameType.Dns)
            return "el host es una IP";
        var host = url.IdnHost.TrimEnd('.').ToLowerInvariant();
        if (host is "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith(".local", StringComparison.Ordinal) || host.EndsWith(".internal", StringComparison.Ordinal))
            return "host local";
        if (!dominiosPermitidos.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal)))
            return "el host no es del organismo";
        return null;
    }

    /// <summary>True si la IP es enrutable en internet (no privada, local, reservada ni de enlace).</summary>
    public static bool EsPublica(IPAddress ip)
    {
        ArgumentNullException.ThrowIfNull(ip);
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip))
            return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224                 // 0/8, privada, loopback, multicast y reservadas
                     || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)                        // 100.64/10 (CGNAT)
                     || (b[0] == 169 && b[1] == 254)                                      // enlace local / metadatos de nube
                     || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                     || (b[0] == 192 && b[1] == 168)
                     || (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2))            // 192.0.0/24, TEST-NET-1
                     || (b[0] == 198 && (b[1] == 18 || b[1] == 19))                       // 198.18/15
                     || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                     || (b[0] == 203 && b[1] == 0 && b[2] == 113));
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.Equals(IPAddress.IPv6None) || ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal)
                return false;
            var b = ip.GetAddressBytes();
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) // 2001:db8::/32 documentación
                return false;
            if (b[0] == 0x00 || b[0] == 0x01 || (b[0] == 0x20 && b[1] == 0x02) || (b[0] == 0x00 && b[1] == 0x64)) // ::/8, 100::/8, 6to4, 64:ff9b
                return false;
            return true;
        }

        return false;
    }

    /// <summary>Resuelve y exige que todas las IP sean públicas. Devuelve las IP o null.</summary>
    public async Task<IPAddress[]?> IpsPublicasAsync(string host, CancellationToken ct)
    {
        IPAddress[] ips;
        try
        {
            ips = await dns.ResolverAsync(host, ct).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return null;
        }

        return ips.Length > 0 && ips.All(EsPublica) ? ips : null;
    }

    /// <summary>
    /// Baja el primer enlace válido del cuerpo que sea un PDF. Devuelve null si ninguno lo es (y por qué, sin la URL).
    /// </summary>
    public async Task<(PdfDescargado? Pdf, string? Motivo)> BajarAsync(string? cuerpo, IReadOnlyCollection<string> dominiosPermitidos, CancellationToken ct)
    {
        string? motivo = "el cuerpo no trae enlaces https";
        foreach (var url in Enlaces(cuerpo))
        {
            var (pdf, m) = await BajarUnoAsync(url, dominiosPermitidos, ct).ConfigureAwait(false);
            if (pdf is not null)
                return (pdf, null);
            motivo = m;
        }

        return (null, motivo);
    }

    private async Task<(PdfDescargado? Pdf, string? Motivo)> BajarUnoAsync(Uri url, IReadOnlyCollection<string> dominiosPermitidos, CancellationToken ct)
    {
        var actual = url;
        for (var salto = 0; salto <= MaxRedirecciones; salto++)
        {
            if (MotivoUrl(actual, dominiosPermitidos) is { } m)
                return (null, m);
            if (await IpsPublicasAsync(actual.IdnHost, ct).ConfigureAwait(false) is null)
                return (null, "el host no resuelve a una IP pública");

            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(Tiempo);
            try
            {
                using var pedido = new HttpRequestMessage(HttpMethod.Get, actual);
                pedido.Headers.Accept.ParseAdd("application/pdf");
                using var resp = await http.SendAsync(pedido, HttpCompletionOption.ResponseHeadersRead, limite.Token).ConfigureAwait(false);
                if ((int)resp.StatusCode is >= 300 and < 400)
                {
                    if (resp.Headers.Location is not { } loc)
                        return (null, "redirección sin destino");
                    var siguiente = loc.IsAbsoluteUri ? loc : new Uri(actual, loc);
                    if (!string.Equals(siguiente.IdnHost, actual.IdnHost, StringComparison.OrdinalIgnoreCase) || siguiente.Scheme != Uri.UriSchemeHttps)
                        return (null, "redirección a otro host");
                    actual = siguiente;
                    continue;
                }

                if (!resp.IsSuccessStatusCode)
                    return (null, $"el servidor respondió {(int)resp.StatusCode}");
                if (resp.Content.Headers.ContentLength is > FiltroAdjuntos.MaximoBytes)
                    return (null, "el PDF pasa de 20 MB");
                await using var flujo = await resp.Content.ReadAsStreamAsync(limite.Token).ConfigureAwait(false);
                using var memoria = new MemoryStream();
                var buffer = new byte[81920];
                int leidos;
                while ((leidos = await flujo.ReadAsync(buffer, limite.Token).ConfigureAwait(false)) > 0)
                {
                    if (memoria.Length + leidos > FiltroAdjuntos.MaximoBytes)
                        return (null, "el PDF pasa de 20 MB");
                    memoria.Write(buffer, 0, leidos);
                }

                var bytes = memoria.ToArray();
                if (FiltroAdjuntos.MotivoContenido(bytes) is { } motivoContenido)
                    return (null, motivoContenido);
                var nombre = FiltroAdjuntos.NombreSeguro(Path.GetFileName(actual.AbsolutePath) is { Length: > 0 } n ? n : "respuesta.pdf");
                if (!nombre.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                    nombre += ".pdf";
                return (new PdfDescargado($"{actual.Scheme}://{actual.IdnHost}{actual.AbsolutePath}", nombre, bytes), null);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return (null, "el servidor no respondió a tiempo");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                return (null, "no se pudo conectar");
            }
        }

        return (null, "demasiadas redirecciones");
    }

    /// <summary>
    /// Manejador de producción: sin proxy, sin redirecciones automáticas y con una conexión que vuelve a resolver y validar
    /// las IP del host en el momento de conectar (el DNS no puede cambiar a una IP interna entre la validación y la conexión).
    /// </summary>
    public static SocketsHttpHandler Manejador(IResolutorDns dns) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        MaxResponseHeadersLength = 64,
        ConnectCallback = async (contexto, ct) =>
        {
            var ips = await dns.ResolverAsync(contexto.DnsEndPoint.Host, ct).ConfigureAwait(false);
            if (ips.Length == 0 || !ips.All(EsPublica))
                throw new HttpRequestException("El host no resuelve a una IP pública.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(ips[0], contexto.DnsEndPoint.Port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    [GeneratedRegex(@"https://[^\s<>""'\]\)\|]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EnlaceHttps();
}

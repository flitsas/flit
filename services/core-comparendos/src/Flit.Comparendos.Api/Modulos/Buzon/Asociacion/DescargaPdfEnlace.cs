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
/// HU #15049: a qué hosts se puede llegar al bajar un enlace.
/// <list type="bullet">
/// <item><see cref="Dominios"/>: dominios del organismo (y sus subdominios): destino válido.</item>
/// <item><see cref="HostsDescarga"/>: servidores de descarga APRENDIDOS para el organismo (host exacto, origen «DESCARGA»): destino válido.</item>
/// <item><see cref="Rastreadores"/>: rastreadores de clics (y subdominios): SOLO salto intermedio; su respuesta solo vale si es una redirección.</item>
/// </list>
/// </summary>
public sealed record HostsPermitidos(IReadOnlyCollection<string> Dominios, IReadOnlyCollection<string> HostsDescarga, IReadOnlyCollection<string> Rastreadores)
{
    public static HostsPermitidos SoloDominios(IReadOnlyCollection<string> dominios) => new(dominios, [], []);
}

/// <summary>
/// Resultado de bajar los enlaces de un cuerpo. <see cref="HostNoConfiable"/>: el host al que redirigía un rastreador o el
/// propio organismo y que NO se siguió por no ser confiable (lo que el superadmin enseña al asignar a mano). Sin la URL.
/// </summary>
public sealed record ResultadoEnlace(PdfDescargado? Pdf, string? Motivo, string? HostNoConfiable)
{
    public void Deconstruct(out PdfDescargado? pdf, out string? motivo) => (pdf, motivo) = (Pdf, Motivo);
}

/// <summary>
/// Segunda vuelta B2 (Medellín): algunos organismos mandan la respuesta como ENLACE de descarga en el cuerpo, no como
/// adjunto. Baja ese PDF con defensas contra SSRF (JULES):
/// <list type="bullet">
/// <item>solo https, sin usuario/contraseña en la URL, puerto 443;</item>
/// <item>el host debe ser un dominio del organismo (o subdominio): lo decide quien llama con los buzones del DP y los
/// dominios del organismo; nunca una IP literal ni localhost;</item>
/// <item>el DNS se resuelve y TODAS las IP deben ser públicas; al conectar se vuelve a resolver y validar (evita el
/// cambio de DNS entre la validación y la conexión) y se conecta a la IP validada;</item>
/// <item>sin proxy y sin seguir redirecciones solas: cada salto se valida antes de pedirlo (máx. 3). HU #15049: se sigue
/// una redirección solo si el destino es un dominio del organismo, un servidor de descarga APRENDIDO para él (host exacto)
/// o un rastreador de clics conocido; un rastreador solo vale como salto intermedio (si responde con contenido, no se lee);</item>
/// <item>tope de 20 MB (se corta la lectura al pasarlo), tiempo corto, y el contenido debe ser un PDF por bytes (%PDF-),
/// sin cifrar (mismo filtro que los adjuntos).</item>
/// </list>
/// Nunca registra la URL completa en logs (puede llevar tokens).
/// </summary>
public sealed partial class DescargaPdfEnlace(HttpClient http, IResolutorDns dns)
{
    public const string ClienteHttp = "buzon-pdf-enlace";
    public const int MaxEnlaces = 3;
    public const int MaxRedirecciones = 3;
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
        ArgumentNullException.ThrowIfNull(dominiosPermitidos);
        if (MotivoForma(url) is { } m)
            return m;
        return Clasificar(url, HostsPermitidos.SoloDominios(dominiosPermitidos)) == TipoHost.Ajeno ? "el host no es del organismo" : null;
    }

    /// <summary>Qué papel puede tener un host en la descarga.</summary>
    public enum TipoHost
    {
        Ajeno,
        Destino,
        Rastreador,
    }

    /// <summary>Destino = dominio del organismo (o subdominio) o servidor de descarga aprendido (host exacto); rastreador = salto intermedio.</summary>
    public static TipoHost Clasificar(Uri url, HostsPermitidos permitidos)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(permitidos);
        var host = Host(url);
        if (permitidos.Dominios.Any(d => EsDeDominio(host, d)) || permitidos.HostsDescarga.Any(h => string.Equals(host, h.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)))
            return TipoHost.Destino;
        return permitidos.Rastreadores.Any(r => EsDeDominio(host, r)) ? TipoHost.Rastreador : TipoHost.Ajeno;
    }

    /// <summary>Host normalizado (punycode, minúsculas, sin punto final).</summary>
    public static string Host(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.IdnHost.TrimEnd('.').ToLowerInvariant();
    }

    private static bool EsDeDominio(string host, string dominio)
    {
        var d = dominio.TrimEnd('.').ToLowerInvariant();
        return d.Length > 0 && (host == d || host.EndsWith("." + d, StringComparison.Ordinal));
    }

    /// <summary>Forma de la URL, sin mirar el host: https, sin credenciales, puerto 443, nombre DNS y no local.</summary>
    public static string? MotivoForma(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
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
    public Task<ResultadoEnlace> BajarAsync(string? cuerpo, IReadOnlyCollection<string> dominiosPermitidos, CancellationToken ct) =>
        BajarAsync(cuerpo, HostsPermitidos.SoloDominios(dominiosPermitidos), ct);

    /// <summary>
    /// HU #15049: como <see cref="BajarAsync(string?, IReadOnlyCollection{string}, CancellationToken)"/>, con servidores de
    /// descarga aprendidos y rastreadores como salto intermedio. Si un enlace termina en un host no confiable, lo devuelve en
    /// <see cref="ResultadoEnlace.HostNoConfiable"/> (sin pedirlo).
    /// </summary>
    public async Task<ResultadoEnlace> BajarAsync(string? cuerpo, HostsPermitidos permitidos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(permitidos);
        string? motivo = "el cuerpo no trae enlaces https";
        string? hostNoConfiable = null;
        foreach (var url in Enlaces(cuerpo))
        {
            var r = await BajarUnoAsync(url, permitidos, ct).ConfigureAwait(false);
            if (r.Pdf is not null)
                return r;
            motivo = r.Motivo;
            hostNoConfiable ??= r.HostNoConfiable;
        }

        return new(null, motivo, hostNoConfiable);
    }

    private async Task<ResultadoEnlace> BajarUnoAsync(Uri url, HostsPermitidos permitidos, CancellationToken ct)
    {
        var actual = url;
        if (MotivoForma(actual) is { } forma)
            return new(null, forma, null);
        if (Clasificar(actual, permitidos) == TipoHost.Ajeno)
            return new(null, "el host no es del organismo", null);
        for (var salto = 0; salto <= MaxRedirecciones; salto++)
        {
            var tipo = Clasificar(actual, permitidos);
            if (await IpsPublicasAsync(actual.IdnHost, ct).ConfigureAwait(false) is null)
                return new(null, "el host no resuelve a una IP pública", null);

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
                        return new(null, "redirección sin destino", null);
                    var siguiente = loc.IsAbsoluteUri ? loc : new Uri(actual, loc);
                    if (MotivoForma(siguiente) is { } motivoSalto)
                        return new(null, $"redirección no permitida: {motivoSalto}", null);
                    if (Clasificar(siguiente, permitidos) == TipoHost.Ajeno)
                        // No se pide: se anota el host para que el superadmin, al asignar a mano, lo enseñe como servidor de descarga.
                        return new(null, "redirección a otro host", Host(siguiente));
                    actual = siguiente;
                    continue;
                }

                if (tipo != TipoHost.Destino)
                    return new(null, "un rastreador de clics no puede ser el destino", null);
                if (!resp.IsSuccessStatusCode)
                    return new(null, $"el servidor respondió {(int)resp.StatusCode}", null);
                if (resp.Content.Headers.ContentLength is > FiltroAdjuntos.MaximoBytes)
                    return new(null, "el PDF pasa de 20 MB", null);
                await using var flujo = await resp.Content.ReadAsStreamAsync(limite.Token).ConfigureAwait(false);
                using var memoria = new MemoryStream();
                var buffer = new byte[81920];
                int leidos;
                while ((leidos = await flujo.ReadAsync(buffer, limite.Token).ConfigureAwait(false)) > 0)
                {
                    if (memoria.Length + leidos > FiltroAdjuntos.MaximoBytes)
                        return new(null, "el PDF pasa de 20 MB", null);
                    memoria.Write(buffer, 0, leidos);
                }

                var bytes = memoria.ToArray();
                if (FiltroAdjuntos.MotivoContenido(bytes) is { } motivoContenido)
                    return new(null, motivoContenido, null);
                var nombre = FiltroAdjuntos.NombreSeguro(Path.GetFileName(actual.AbsolutePath) is { Length: > 0 } n ? n : "respuesta.pdf");
                if (!nombre.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                    nombre += ".pdf";
                return new(new PdfDescargado($"{actual.Scheme}://{actual.IdnHost}{actual.AbsolutePath}", nombre, bytes), null, null);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return new(null, "el servidor no respondió a tiempo", null);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                return new(null, "no se pudo conectar", null);
            }
        }

        return new(null, "demasiadas redirecciones", null);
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

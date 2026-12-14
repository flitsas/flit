using System.Net;
using System.Net.Sockets;

namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>
/// Evita que la consulta externa llegue a la red interna de FLIT (SSRF): el destino resuelto no puede ser loopback, privado,
/// link-local ni de metadatos. Se aplica al conectar, con la IP ya resuelta. Mismo criterio que la prueba de conexión de IRUC.
/// </summary>
public static class GuardaDestinoExterno
{
    public const string ClavePermitirRedesPrivadas = "Consultas:ConsultaExterna:PermitirRedesPrivadas";

    public static bool EsPublica(IPAddress ip)
    {
        ArgumentNullException.ThrowIfNull(ip);
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.None))
            return false;

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return !(ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal);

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

using System.Text.RegularExpressions;
using Flit.Tramites.Application.UseCases.ProcedureInstances;

namespace Flit.Api.Visor;

/// <summary>
/// Bug #14912 — arma la URL absoluta del visor de documentos
/// (<c>{base pública}/api/v1/visor-documento/{ticket}/{nombre}</c>).
/// <para>
/// Base pública, en este orden: (1) <c>VisorDocumento:PublicBaseUrl</c> si está configurada (solo el origen, p. ej.
/// <c>https://api.dev.flitsas.online</c>); (2) la petición: host de <c>X-Forwarded-Host</c> (lo fija YARP en el Gateway con el
/// <c>Host</c> original, así que lo que ve el navegador) o, sin él, el <c>Host</c> directo. El esquema es <c>https</c> salvo en
/// loopback (el Gateway ve <c>http</c> detrás del nginx del borde, así que <c>X-Forwarded-Proto</c> puede mentir hacia abajo,
/// nunca hacia un host ajeno). El host se valida (nombre DNS o IP con puerto opcional); si no es válido no se emite URL.
/// </para>
/// </summary>
internal sealed partial class VisorDocumentoLinkFactory(
    IVisorDocumentoTicketProtector tickets,
    IHttpContextAccessor accessor,
    IConfiguration configuration) : IVisorDocumentoLinkFactory
{
    public const string RutaBase = "/api/v1/visor-documento";

    public string? Create(VisorDocumentoTicket ticket, string filename)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var origen = ResolverOrigen();
        if (origen is null || string.IsNullOrWhiteSpace(filename))
            return null;

        return $"{origen}{RutaBase}/{tickets.Issue(ticket)}/{Uri.EscapeDataString(filename)}";
    }

    private string? ResolverOrigen()
    {
        var configurada = configuration["VisorDocumento:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configurada))
        {
            return Uri.TryCreate(configurada.Trim(), UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https"
                ? uri.GetLeftPart(UriPartial.Authority)
                : null;
        }

        var request = accessor.HttpContext?.Request;
        if (request is null)
            return null;

        var host = PrimerValor(request.Headers["X-Forwarded-Host"]) ?? request.Host.Value;
        if (string.IsNullOrWhiteSpace(host) || !HostValido().IsMatch(host))
            return null;

        var nombre = host.Split(':')[0];
        var local = nombre is "localhost" or "127.0.0.1" or "[::1]";
        var esquema = local ? (request.Scheme == "https" ? "https" : "http") : "https";
        return $"{esquema}://{host}";
    }

    private static string? PrimerValor(Microsoft.Extensions.Primitives.StringValues valores)
    {
        var primero = valores.ToString().Split(',')[0].Trim();
        return primero.Length == 0 ? null : primero;
    }

    [GeneratedRegex(@"^(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*(?::\d{1,5})?$|^\[[0-9A-Fa-f:]+\](?::\d{1,5})?$")]
    private static partial Regex HostValido();
}

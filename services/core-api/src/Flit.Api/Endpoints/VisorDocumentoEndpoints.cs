using System.Text;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.RateLimiting;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints;

/// <summary>
/// Bug #14912 — <c>GET /api/v1/visor-documento/{ticket}/{nombre}</c>: entrega el PDF del consolidado / consolidado maestro por
/// una URL propia de vida corta. El visor PDF del navegador vuelve a pedir esa URL al «Descargar»/«Imprimir» SIN el header
/// Bearer, por eso es anónimo: la credencial es el ticket (cifrado, vence a los 5 minutos, apunta a UN adjunto). El tenant sale
/// del ticket y se fija con el mismo mecanismo del Admin OT (<see cref="IOtClientProcedureRepository.ExecuteInClientTenantScopeAsync{T}"/>),
/// sin abrir lectura entre empresas. El segmento <c>{nombre}</c> se ignora (solo se ve en la barra): el nombre real lo calcula el servidor.
/// Ticket inválido/alterado/vencido, adjunto inexistente o que no aplica → 404 <c>text/plain</c> genérico.
/// </summary>
internal static class VisorDocumentoEndpoints
{
    internal const string NoDisponible = "El documento ya no está disponible. Vuelve a abrirlo desde FLIT.";

    internal static IEndpointRouteBuilder MapVisorDocumentoEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/visor-documento/{ticket}/{nombre}", GetAsync)
            .WithName("GetVisorDocumento")
            .WithSummary("Entrega el PDF del consolidado por un ticket de vida corta (anónimo)")
            .AllowAnonymous()
            .RequireRateLimiting(VisorDocumentoRateLimit.PolicyName);
        return app;
    }

    private static async Task<IResult> GetAsync(
        string ticket,
        string nombre,
        HttpContext http,
        IVisorDocumentoTicketProtector tickets,
        IOtClientProcedureRepository repository,
        VisorDocumentoHandler handler,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        _ = nombre; // solo cosmético: el nombre sale del servidor.
        AplicarCabecerasSeguras(http.Response);

        var data = tickets.TryRead(ticket);
        if (data is null)
            return NoEncontrado();

        var (download, error) = await repository.ExecuteInClientTenantScopeAsync(
            data.TenantId,
            () => handler.HandleAsync(data, ct),
            ct).ConfigureAwait(false);
        if (error is not null || download is null)
            return NoEncontrado();

        // Rastro (sin ticket ni URL): quién lo pidió no se sabe —es anónimo—, sí qué documento y desde qué IP.
        Servido(loggerFactory.CreateLogger("Flit.Api.VisorDocumento"),
            data.TenantId, data.InstanceId, data.AttachmentId, http.Connection.RemoteIpAddress?.ToString(), null);

        http.Response.Headers.ContentDisposition = ContentDisposition(download.Filename);
        return Results.Stream(download.Content, "application/pdf", enableRangeProcessing: download.Content.CanSeek);
    }

    private static readonly Action<ILogger, Guid, Guid, Guid, string?, Exception?> Servido =
        LoggerMessage.Define<Guid, Guid, Guid, string?>(
            LogLevel.Information,
            new EventId(14912, "VisorDocumentoServido"),
            "Visor de documento servido. Tenant={TenantId} Instance={InstanceId} Attachment={AttachmentId} Ip={Ip}");

    private static IResult NoEncontrado() =>
        Results.Text(NoDisponible, "text/plain; charset=utf-8", Encoding.UTF8, StatusCodes.Status404NotFound);

    private static void AplicarCabecerasSeguras(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store, private";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["X-Robots-Tag"] = "noindex";
    }

    /// <summary><c>inline; filename="&lt;ascii&gt;"; filename*=UTF-8''&lt;utf8 escapado&gt;</c> (RFC 6266 / 8187).</summary>
    internal static string ContentDisposition(string filename)
    {
        var ascii = new StringBuilder(filename.Length);
        foreach (var c in filename)
            ascii.Append(c is >= ' ' and <= '~' && c is not '"' and not '\\' and not '%' ? c : '_');

        var utf8 = Uri.EscapeDataString(filename)
            .Replace("'", "%27", StringComparison.Ordinal)
            .Replace("(", "%28", StringComparison.Ordinal)
            .Replace(")", "%29", StringComparison.Ordinal)
            .Replace("*", "%2A", StringComparison.Ordinal);
        return $"inline; filename=\"{ascii}\"; filename*=UTF-8''{utf8}";
    }
}

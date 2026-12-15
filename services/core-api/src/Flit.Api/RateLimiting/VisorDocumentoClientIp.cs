namespace Flit.Api.RateLimiting;

/// <summary>
/// Bug #14912 (M-2) — IP del cliente del visor anónimo, a prueba de <c>X-Forwarded-For</c> falsificado.
/// <para>
/// <c>PublicBrandingRateLimit.ResolvePartitionKey</c> toma el PRIMER hop de <c>X-Forwarded-For</c>, que es justo el que escribe
/// el cliente (nginx agrega con <c>$proxy_add_x_forwarded_for</c> y YARP agrega con su transform por defecto): cambiando ese
/// valor en cada petición se esquiva el límite. Aquí se cuenta DESDE LA DERECHA, donde solo escriben nuestros proxies:
/// la última entrada es la IP que vio el Gateway (nginx) y la anterior la IP que vio nginx (el cliente real).
/// <c>VisorDocumento:TrustedProxyHops</c> (1 por defecto) = proxies que hay entre el cliente y el Gateway, sin contar al propio
/// Gateway. Sin cabecera (acceso directo) se usa la IP de la conexión.
/// </para>
/// </summary>
internal static class VisorDocumentoClientIp
{
    internal const int DefaultTrustedProxyHops = 1;

    internal static string Resolve(HttpContext context, int trustedProxyHops)
    {
        var entries = context.Request.Headers["X-Forwarded-For"].ToString()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 0)
            return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        // [..., cliente, nginx(visto por el gateway)]: el cliente real queda a (hops + 1) posiciones del final.
        var index = Math.Max(0, entries.Length - 1 - Math.Max(0, trustedProxyHops));
        return entries[index];
    }

    internal static string Resolve(HttpContext context) =>
        Resolve(context, context.RequestServices.GetRequiredService<IConfiguration>()
            .GetValue("VisorDocumento:TrustedProxyHops", DefaultTrustedProxyHops));
}

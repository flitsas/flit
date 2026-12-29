using System.Net;
using Flit.Api.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace Flit.Api.Authorization;

/// <summary>
/// HU #15253 — IP confiable del cliente para Auditoría: se cuenta desde la derecha de <c>X-Forwarded-For</c> (lo que
/// escriben nuestros proxies), no el primer salto, que lo escribe el cliente. Misma regla y misma configuración de saltos
/// que el visor (<see cref="VisorDocumentoClientIp"/>). Null si no hay una IP válida.
/// </summary>
internal static class TrustedClientIp
{
    internal static string? Resolve(HttpContext context) =>
        IPAddress.TryParse(VisorDocumentoClientIp.Resolve(context), out var ip) ? ip.ToString() : null;
}

namespace Flit.Comparendos.Api.Plataforma;

/// <summary>
/// Cabeceras de toda descarga de un PDF de tracking (Feature B, REX): <c>Cache-Control: no-store</c>, <c>Pragma: no-cache</c> y
/// <c>X-Content-Type-Options: nosniff</c>, antes de ejecutar el endpoint. Portado de core-impuestos (<c>Plataforma/DescargaSegura.cs</c>)
/// sin referenciar ese servicio; los PDF de ICT, Impuestos y Diagnóstico llevan las mismas.
/// </summary>
/// <example>
/// <code>
/// api.MapGet("/mensajes/{id:guid}/pdf", Pdf).RequirePermiso(Permisos.MensajesVer).DescargaSegura();
/// </code>
/// </example>
internal static class DescargaSeguraFiltro
{
    public static TBuilder DescargaSegura<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(static (contexto, siguiente) =>
        {
            var cabeceras = contexto.HttpContext.Response.Headers;
            cabeceras.CacheControl = "no-store";
            cabeceras.Pragma = "no-cache";
            cabeceras.XContentTypeOptions = "nosniff";
            return siguiente(contexto);
        });
}

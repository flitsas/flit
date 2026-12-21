using System.Security.Claims;
using Flit.Admin.Application.Plataforma.DrFlit;
using Flit.Modules.Security.Application.Products;

namespace Flit.Api.Endpoints;

/// <summary>
/// Épica #14791 · HU #14923 — de qué producto de la suite viene la petición a <c>/api/v1/dr-flit</c>.
/// <para>
/// El producto sale del token, nunca del body ni de un header:
/// <list type="bullet">
///   <item>Token del servidor OIDC del hub (cualquier producto): trae el claim <c>product</c> y un único <c>aud</c>
///   igual a él (<c>OidcPrincipalFactory</c>). Debe ser un producto de <see cref="DrFlitProducts"/>.</item>
///   <item>JWT de siempre de Trámites: se reconoce por el EMISOR (<c>Jwt:Issuer</c>), no por el <c>aud</c>, porque
///   los tokens de servicio también traen <c>aud</c>. Vale <c>tramites</c>.</item>
///   <item>Cualquier otro (token de servicio, varios <c>aud</c> de producto, Caja): no es un usuario de un producto
///   con DR. FLIT y no entra.</item>
/// </list>
/// </para>
/// </summary>
internal static class DrFlitCallerProduct
{
    public const string ProductClaim = "product";
    /// <summary>Clave en <c>HttpContext.Items</c>. Interna para que las pruebas unitarias de los delegates la fijen.</summary>
    internal const string ItemKey = "dr-flit.product";

    /// <summary>Producto del token o <c>null</c> si el token no es de un usuario de un producto con DR. FLIT.</summary>
    public static string? Resolve(ClaimsPrincipal user, string? legacyIssuer)
    {
        ArgumentNullException.ThrowIfNull(user);

        var declared = user.FindAll(ProductClaim).Select(c => c.Value).ToArray();
        if (declared.Length > 0)
        {
            if (declared.Length != 1 || !DrFlitProducts.IsKnown(declared[0]))
                return null;

            var productAudiences = user.FindAll("aud")
                .Select(c => c.Value)
                .Where(a => ProductCodes.All.Contains(a, StringComparer.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return productAudiences.Length == 1 && string.Equals(productAudiences[0], declared[0], StringComparison.Ordinal)
                ? declared[0]
                : null;
        }

        var issuer = user.FindFirstValue("iss");
        return !string.IsNullOrEmpty(legacyIssuer) && string.Equals(issuer, legacyIssuer, StringComparison.Ordinal)
            ? DrFlitProducts.Tramites
            : null;
    }

    /// <summary>Lo resuelve una vez por petición (desde <c>Jwt:Issuer</c>) y lo guarda en <c>HttpContext.Items</c>.</summary>
    public static string? ResolveFor(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (httpContext.Items.TryGetValue(ItemKey, out var cached) && cached is string product)
            return product;

        var issuer = httpContext.RequestServices.GetService<IConfiguration>()?["Jwt:Issuer"];
        var resolved = Resolve(httpContext.User, issuer);
        if (resolved is not null)
            httpContext.Items[ItemKey] = resolved;
        return resolved;
    }

    /// <summary>
    /// Producto ya resuelto por <see cref="DrFlitProductFilter"/> (o por <see cref="ResolveFor"/>). Sin él lanza: una ruta
    /// nueva que olvide el filtro falla a la vista en vez de quedar tratada como Trámites (revisión de REX).
    /// </summary>
    public static string Current(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return httpContext.Items.TryGetValue(ItemKey, out var cached) && cached is string product
            ? product
            : throw new InvalidOperationException(
                "La ruta de DR. FLIT no resolvió el producto del token: falta DrFlitProductFilter en su mapeo.");
    }

    /// <summary>
    /// <c>product</c> opcional del body (chat y casos; obligatorio en <c>/session</c>): si viene, debe ser un producto
    /// conocido e igual al del token. Devuelve el motivo del 400 o <c>null</c>.
    /// </summary>
    public static string? ValidateBodyProduct(string? bodyProduct, string tokenProduct)
    {
        if (bodyProduct is null)
            return null;
        if (!DrFlitProducts.IsKnown(bodyProduct))
            return "El producto no es válido.";
        return string.Equals(bodyProduct, tokenProduct, StringComparison.Ordinal)
            ? null
            : "El producto no coincide con la sesión.";
    }
}

/// <summary>
/// Épica #14791 · HU #14923/#14924 — el interruptor por producto se aplica en el servidor, no solo ocultando el
/// botón: con DR. FLIT apagado para el producto del token, chat, casos, adjuntos, consentimiento y sesión responden
/// 403 <c>dr_flit_disabled</c> sin llamar al modelo ni a Azure DevOps y sin consumir cupo. Va ANTES del filtro de
/// consentimiento. Un token que no es de un usuario de producto con DR. FLIT recibe 403 <c>dr_flit_product_not_allowed</c>.
/// </summary>
internal sealed class DrFlitProductFilter(IDrFlitProductSettingsService settings) : IEndpointFilter
{
    public const string DisabledCode = "dr_flit_disabled";
    public const string NotAllowedCode = "dr_flit_product_not_allowed";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var product = DrFlitCallerProduct.ResolveFor(context.HttpContext);
        if (product is null)
            return NotAllowed();

        if (!await settings.IsUiEnabledAsync(product, context.HttpContext.RequestAborted).ConfigureAwait(false))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "DR. FLIT no está disponible",
                detail: "El asistente no está habilitado en este producto.",
                extensions: new Dictionary<string, object?> { ["code"] = DisabledCode, ["product"] = product });
        }

        return await next(context).ConfigureAwait(false);
    }

    internal static IResult NotAllowed() => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Forbidden",
        detail: "Esta sesión no puede usar el asistente.",
        extensions: new Dictionary<string, object?> { ["code"] = NotAllowedCode });
}

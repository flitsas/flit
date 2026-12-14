using System.Security.Claims;
using Flit.Platform.Sdk.Authentication;

namespace Flit.Iruc.Api.Seguridad;

/// <summary>
/// Épica #14780 — consulta de IRUC por API. Solo la fachada de core-api (<c>/api/v1/external/iruc/*</c>) llama a esta ruta,
/// con su token de servicio y el alcance <see cref="Scope"/>. Quien consume es el cliente de API, que la fachada identifica
/// desde su pase; core-iruc confía en ese dato porque el token de servicio solo lo tiene la fachada.
/// </summary>
public static class PoliticaConsumoExternoIruc
{
    public const string Nombre = "iruc.consumo-externo";

    /// <summary>Alcance del token de servicio que puede consultar por API.</summary>
    public const string Scope = "platform.iruc.consulta.externa";

    /// <summary>Compañía del pase del cliente de API (la fachada la copia del claim <c>company_id</c>).</summary>
    public const string HeaderCompania = "x-flit-tenant-id";

    /// <summary>Identificador del cliente de API que consulta (la fachada lo copia del claim <c>client_id</c>).</summary>
    public const string HeaderConsumidor = "x-flit-consumidor";

    public static bool Cumple(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return PlatformPrincipal.IsService(user) && PlatformPrincipal.HasScope(user, Scope);
    }
}

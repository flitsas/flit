namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14994, ADR-0100) — perfil con el que el principal opera la carga masiva de documentos. Decide qué
/// universo de trámites ve: el del listado propio (<see cref="Gestor"/>), el de la compañía que el Super Admin eligió
/// (<see cref="SuperAdmin"/>) o el de la bandeja del organismo de tránsito acotada por su alcance de clientes
/// (<see cref="Ot"/>).
/// </summary>
public enum CargaDocumentosPerfil
{
    Gestor = 0,
    SuperAdmin = 1,
    Ot = 2,
}

/// <summary>Canales de entrada del servicio. Hoy solo el listado de Trámites; los demás se agregan con su propio alcance.</summary>
public static class CargaDocumentosCanales
{
    /// <summary>Listado de <c>/tramites</c> (valor del catálogo de canales, DDL 172).</summary>
    public const string Tramites = "tramites";

    /// <summary>Principal de tipo usuario (JWT).</summary>
    public const string PrincipalUsuario = "usuario";
}

/// <summary>
/// Épica #14676 (HU #14994, ADR-0100 §17) — quién consulta o carga, con el alcance PROPIO de su canal. Lo arma el servidor
/// desde el token y el middleware de tenant, nunca el cuerpo de la petición. El servicio no depende de la UI: el mismo
/// principal lo puede construir mañana una integración o un buzón con su propia identidad y su propio alcance.
/// </summary>
/// <param name="Canal">Canal de entrada (<see cref="CargaDocumentosCanales"/>). Un canal sin alcance resuelve cero trámites.</param>
/// <param name="TipoPrincipal">Tipo de principal (<see cref="CargaDocumentosCanales.PrincipalUsuario"/> hoy).</param>
/// <param name="Clave">Identificador estable del principal (el <c>sub</c> del usuario).</param>
/// <param name="UsuarioId">Usuario del token; <c>null</c> en canales sin usuario.</param>
/// <param name="Perfil">Perfil del usuario ante la carga masiva.</param>
/// <param name="TenantId">
/// Compañía del token (Gestor), compañía que el Super Admin eligió con <c>X-Tenant-Id</c> (<c>null</c> = ninguna elegida), o
/// tenant del organismo de tránsito (OT).
/// </param>
/// <param name="OtTransitOfficeId">Solo OT: organismo que el Super Admin eligió; <c>null</c> = el del perfil del tenant OT.</param>
public sealed record CargaDocumentosPrincipal(
    string Canal,
    string TipoPrincipal,
    string Clave,
    Guid? UsuarioId,
    CargaDocumentosPerfil Perfil,
    Guid? TenantId,
    Guid? OtTransitOfficeId = null)
{
    /// <summary>Principal del listado de Trámites para un usuario autenticado.</summary>
    public static CargaDocumentosPrincipal DeUsuario(
        Guid usuarioId, CargaDocumentosPerfil perfil, Guid? tenantId, Guid? otTransitOfficeId = null) =>
        new(
            CargaDocumentosCanales.Tramites,
            CargaDocumentosCanales.PrincipalUsuario,
            usuarioId.ToString("D"),
            usuarioId,
            perfil,
            tenantId,
            otTransitOfficeId);
}

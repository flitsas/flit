namespace Flit.Api.Identity;

/// <summary>Constantes del servidor OIDC del hub (FLIT Suite A-05, HU #12990).</summary>
public static class OidcDefaults
{
    /// <summary>Esquema de la sesión del hub: la abre el login del hub y la lee <c>/connect/authorize</c>.</summary>
    public const string HubSessionScheme = "FlitHubSession";

    /// <summary>Cookie de la sesión del hub. <c>HttpOnly</c>, <c>SameSite=Lax</c> y sin <c>Domain</c> (contrato §8).</summary>
    public const string HubSessionCookie = "flit_hub";

    /// <summary>
    /// Scopes de servicio (contrato §3) y el servicio que atiende cada uno, que es el <c>aud</c> del token (contrato v1.3,
    /// Epic #13316, HU #13333). Un token con scopes de varios servicios lleva todas sus audiencias.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ServiceScopeAudiences = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["platform.manifest"] = ServiceAudiences.Plataforma,
        ["platform.me.read"] = ServiceAudiences.Plataforma,
        ["platform.identidad.read"] = ServiceAudiences.Plataforma,
        // GDC B2-1/B2-4: listado global de empresas con un producto encendido (EmpresasService). Solo para el servicio que lo pide.
        ["platform.identidad.empresas"] = ServiceAudiences.Plataforma,
        // ADR-0092: entrega de la API key del impuesto a svc-consultas.
        ["platform.identidad.credenciales.impuesto"] = ServiceAudiences.Plataforma,
        // HU #14694 (ADR-0093): datos del alta en el proveedor, copia de la llave de Diagnóstico al aprovisionar y reporte del
        // estado de aprovisionamiento. Los atiende core-identity (solo svc-impuestos).
        ["platform.identidad.empresas.alta"] = ServiceAudiences.Plataforma,
        ["platform.identidad.credenciales.impuesto.copia"] = ServiceAudiences.Plataforma,
        // HU #14694 (M04b, D-ALTA-IDEM): reemplazo de la llave de Diagnóstico cuando el alta del proveedor la rota.
        ["platform.identidad.credenciales.impuesto.actualizar"] = ServiceAudiences.Plataforma,
        // HU #14711: secreto del webhook del impuesto para svc-consultas (verifica los avisos del proveedor).
        ["platform.identidad.credenciales.impuesto.webhook"] = ServiceAudiences.Plataforma,
        ["platform.aprovisionamiento.reportar"] = ServiceAudiences.Plataforma,
        ["platform.consultas"] = ServiceAudiences.Consultas,
        // HU #13344: configuración de consultas por empresa (la escribe la administración de FLIT).
        ["platform.consultas.admin"] = ServiceAudiences.Consultas,
        // Épica #14780: consulta de IRUC por API, solo la fachada de core-api (svc-api-externa) llama a core-iruc con ella.
        ["platform.iruc.consulta.externa"] = ServiceAudiences.Iruc,
        // Épica #14780: core-iruc gestiona los clientes de API de IRUC (svc-iruc) llamando a core-api con su token.
        ["platform.iruc.integraciones"] = ServiceAudiences.Tramites,
        ["platform.notificaciones.send"] = ServiceAudiences.Notificaciones,
        // HU #13357: administración de mensajes muertos de Notificaciones (la usa la consola del SuperAdmin).
        ["platform.notificaciones.admin"] = ServiceAudiences.Notificaciones,
        ["platform.tramites.ict"] = ServiceAudiences.Tramites,
        // HU #13459: catálogos de la plataforma por gRPC (organismos de tránsito para la réplica de Comparendos).
        ["platform.tramites.catalogos"] = ServiceAudiences.Tramites,
        // HU #14033 (Épica #14021): fachada gRPC del portal de persona natural (identidad, requisitos, cotización y estado).
        ["platform.tramites.persona_natural"] = ServiceAudiences.Tramites,
        // ADR-0084 (Punto 4): creación de borradores de trámite desde Diagnóstico Vehicular (solo svc-diagnostico).
        ["platform.tramites.derivacion"] = ServiceAudiences.Tramites,
        // ADR-0089 (HU #14587): usuarios de Diagnóstico gestionados desde el producto; los atiende core-api (solo svc-diagnostico).
        ["platform.usuarios.diagnostico"] = ServiceAudiences.Tramites,
        ["platform.usuarios.diagnostico.conteos"] = ServiceAudiences.Tramites,
        // HU #14694: usuarios de Impuestos gestionados desde el producto; los atiende core-api (solo svc-impuestos).
        ["platform.usuarios.impuestos"] = ServiceAudiences.Tramites,
        ["platform.usuarios.impuestos.conteos"] = ServiceAudiences.Tramites,
        // ADR-0091: configuración de IA y llave sellada del redactor de Diagnóstico; la atiende core-api (solo svc-diagnostico).
        ["platform.ia.diagnostico"] = ServiceAudiences.Tramites,
        // HU #14050 (Épica #14021): lectura por pull de las solicitudes radicadas en core-personanatural (la usa core-api, svc-tramites).
        ["platform.personanatural.leer"] = ServiceAudiences.PersonaNatural,
        // HU #14461 (Épica #14210, ADR-0082): administración del cobro en caja desde el hub del OT (la usa core-api, svc-tramites).
        ["platform.personanatural.caja"] = ServiceAudiences.PersonaNatural,
        // ADR-0094 (HU #14761, Épica #12553): métricas por NIT de comparendos para el dashboard de Trámites; las atiende core-comparendos (la usa core-api, svc-tramites).
        ["platform.comparendos.metricas"] = ServiceAudiences.Comparendos,
        // ADR-0102 (F5): comparendos por placa para Flotas (riesgo, recobro, conductores, PESV); los atiende core-comparendos (solo svc-flotas).
        ["platform.comparendos.placas"] = ServiceAudiences.Comparendos,
        // ADR-0094 (HU #14778, Épica #12553): el SuperAdmin de Trámites administra NITs y agenda de consultas de Comparendos; las atiende core-comparendos (la usa core-api, svc-tramites).
        ["platform.comparendos.admin"] = ServiceAudiences.Comparendos,
        // HU #14959 (D4, D5 y D8): ImpuestosService de core-impuestos, contactos de liquidación de la compañía (solo svc-diagnostico).
        ["platform.impuestos"] = ServiceAudiences.Impuestos,
        // ADR-0102 (F5): situación del impuesto por placa para Flotas; la atiende core-impuestos (solo svc-flotas).
        ["platform.impuestos.placas"] = ServiceAudiences.Impuestos,
    };

    /// <summary>Prefijo de los clientes de servicio (contrato §3, <c>svc-&lt;código&gt;</c>): su <c>sub</c> en el token.</summary>
    public const string ServiceClientPrefix = "svc-";

    /// <summary>Scopes de servicio (contrato §3).</summary>
    public static readonly string[] ServiceScopes = [.. ServiceScopeAudiences.Keys];

    /// <summary>
    /// Audiencias de un token de servicio con estos scopes, sin repetir y en orden. Un scope que no es de servicio no
    /// aporta audiencia; si ninguno la aporta, <c>plataforma</c> (el comportamiento de antes del contrato v1.3).
    /// </summary>
    public static IReadOnlyList<string> AudiencesForServiceScopes(IEnumerable<string> scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        var audiences = scopes
            .Select(s => ServiceScopeAudiences.TryGetValue(s, out var aud) ? aud : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        return audiences.Count > 0 ? audiences : [ServiceAudiences.Plataforma];
    }

    // Claims propios de la sesión del hub.
    public const string TenantIdClaim = "tenant_id";
    public const string DomainClaim = "dom";
    public const string SuperAdminClaim = "is_super_admin";

    /// <summary>Autorizaciones OIDC abiertas desde esta sesión del hub (A-13): se revocan al cerrarla.</summary>
    public const string AuthorizationClaim = "oidc_authz";

    /// <summary>
    /// Origen de cada producto que abrió sesión desde esta sesión del hub (sale de su <c>redirect_uri</c> validado). Al
    /// cerrar sesión se le pide a cada uno que borre su cookie (front-channel logout, HU #13004).
    /// </summary>
    public const string RelyingPartyClaim = "oidc_rp";
}

/// <summary>
/// Audiencia (<c>aud</c>) de los tokens de servicio: el código del servicio que recibe la llamada (contrato v1.3 §3).
/// <c>plataforma</c> es Identidad, que también atiende los endpoints de plataforma.
/// </summary>
public static class ServiceAudiences
{
    public const string Plataforma = "plataforma";
    public const string Consultas = "consultas";
    public const string Notificaciones = "notificaciones";
    public const string Tramites = "tramites";

    /// <summary>core-comparendos (Gestión de Comparendos). Mismo código que <c>ServicioSettings.Codigo</c> del servicio.</summary>
    public const string Comparendos = "comparendos";

    /// <summary>core-personanatural (portal de persona natural, ADR-0075). Mismo código que <c>ServicioSettings.Codigo</c> del servicio.</summary>
    public const string PersonaNatural = "personanatural";

    /// <summary>core-impuestos (Impuestos vehiculares, HU #14694/#14959). Mismo código que <c>ServicioSettings.Codigo</c> del servicio.</summary>
    public const string Impuestos = "impuestos";

    /// <summary>core-iruc (IRUC). Mismo código que <c>Platform:Auth:Audience</c> de ese servicio.</summary>
    public const string Iruc = "iruc";

    /// <summary>core-flotas (Flotas, ADR-0102). Mismo código que <c>ServicioSettings.Codigo</c> del servicio.</summary>
    public const string Flotas = "flotas";
}

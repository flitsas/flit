namespace Flit.Admin.Domain.Companies.TransitOffices;

/// <summary>
/// Alcance de compañías cliente del USUARIO en curso dentro de un organismo de tránsito (OT).
///
/// <para>Es la única definición de «qué compañías cliente puede ver este usuario del OT». La consumen los
/// puntos centrales de visibilidad (bandeja, contadores, detalle y acciones, métricas, consultas, reportes del
/// portal, lotes de consolidados, mandatarios) para intersecar su universo, de modo que no queden copias
/// desincronizadas de la regla.</para>
///
/// <para>Contrato: <c>null</c> = sin restricción (modo <c>todos</c>, ausencia de fila, SuperAdmin actuando sobre el
/// organismo, procesos sin usuario HTTP como integraciones por API key o jobs). Un <see cref="OtClientRestriction"/> =
/// recorte: <c>Specific</c> (solo esas compañías; vacía = ve nada, falla cerrado) o <c>ExceptReserved</c> (todo menos las
/// reservadas por otros usuarios, ADR-0099). Cada consumidor lo aplica a su propio universo; el resolver no conoce el convenio.</para>
/// </summary>
public interface IOtUserClientScopeResolver
{
    /// <summary>
    /// Recorte de compañías del usuario en curso en <paramref name="transitOfficeId"/>, o <c>null</c> si no hay
    /// restricción.
    /// </summary>
    Task<OtClientRestriction?> GetRestrictionAsync(Guid transitOfficeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Igual que <see cref="GetRestrictionAsync"/> pero para un usuario EXPLÍCITO, sin depender de la petición HTTP. Es
    /// lo que deben usar los procesos en segundo plano que actúan en nombre de un usuario (p. ej. los lotes de
    /// consolidados: <c>SolicitanteId</c>), donde el resolver por petición devolvería «sin restricción». Lee el estado
    /// actual de la base (sin caché). <c>null</c> = sin restricción.
    /// </summary>
    Task<OtClientRestriction?> GetRestrictionForUserAsync(
        Guid userId, Guid transitOfficeId, CancellationToken cancellationToken = default);
}

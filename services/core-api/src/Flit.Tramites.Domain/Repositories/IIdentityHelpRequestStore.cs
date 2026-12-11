namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Un envío de solicitud de ayuda del cliente (Épica #14777). <see cref="Novedad"/> ya viene recortada y validada;
/// <see cref="Paso"/> es de la lista cerrada o null. Nunca lleva documento, imágenes ni token.
/// </summary>
public sealed record IdentityHelpRegistration(
    Guid TenantId,
    Guid ValidationId,
    Guid? ProcedureInstanceId,
    string Novedad,
    string? Paso,
    string? Ip,
    DateTimeOffset Now);

/// <summary>Resultado de registrar el envío: la cabecera (estable por validación) y si ya existía (reenvío).</summary>
public sealed record IdentityHelpRegistered(Guid RequestId, int? TicketId, bool Reenvio);

/// <summary>
/// Persistencia de la solicitud de ayuda de la captura manual (cabecera por validación + detalle por envío). Las tablas se
/// acceden con SQL parametrizado en infraestructura. Registrar solo ENCOLA: el despacho (correo a soporte, ticket) es de un
/// proceso en segundo plano, nunca de la petición.
/// </summary>
public interface IIdentityHelpRequestStore
{
    /// <summary>Envíos de esa validación desde <paramref name="since"/> (tope por validación).</summary>
    Task<int> CountEntriesSinceAsync(Guid validationId, DateTimeOffset since, CancellationToken ct = default);

    /// <summary>
    /// Crea la cabecera si no existe (una por validación; idempotente ante concurrencia) y agrega el detalle, en una sola
    /// transacción. <see cref="IdentityHelpRegistered.Reenvio"/> = la cabecera ya existía.
    /// </summary>
    Task<IdentityHelpRegistered> RegisterAsync(IdentityHelpRegistration registration, CancellationToken ct = default);
}

using Flit.Tramites.Domain.Entities;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Conciliaciones de un trámite con la factura del organismo (HU #15312). Todo filtra por empresa y trámite: la RLS de
/// estas tablas no obliga al dueño (SG-11). No escribe en el trámite, en sus datos comerciales ni en la cotización.
/// </summary>
public interface IProcedureInstanceQuoteReconciliationRepository
{
    /// <summary>La vigente primero y luego la más reciente. Null si el trámite no existe para la empresa.</summary>
    Task<ConciliacionesDelTramite?> GetHistoryAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct);

    /// <summary>
    /// Registra la factura como conciliación vigente y conserva la anterior. Con el trámite bloqueado comprueba, en este
    /// orden, estado, cotización, organismo y conciliación. Si algo falla no cambia nada. Repetir la llamada con el
    /// mismo id no la duplica.
    /// </summary>
    /// <returns>El historial se lee en la misma transacción y solo viene si quedó guardada.</returns>
    Task<(ConciliacionGuardado Resultado, ConciliacionesDelTramite? Historial)> SaveAsync(FacturaDelOrganismo factura, CancellationToken ct);
}

/// <param name="CotizacionEsperada">La vigente que vio quien registra.</param>
/// <param name="ConciliacionEsperada">La vigente que vio quien registra; null si no vio ninguna.</param>
public sealed record FacturaDelOrganismo(
    Guid Id,
    Guid TenantId,
    Guid ProcedureInstanceId,
    Guid? CotizacionEsperada,
    Guid? ConciliacionEsperada,
    long ValorCop,
    Guid ActorId,
    DateTimeOffset RegistradaEn);

public enum ConciliacionGuardado
{
    Guardada,
    TramiteNoEncontrado,
    SoloAprobado,
    CotizacionAusente,
    OrganismoNoDisponible,

    /// <summary>La cotización o la conciliación vigente ya no es la esperada, o un bloqueo no cedió.</summary>
    Conflicto,
}

/// <param name="Estado">Estado del trámite al leer.</param>
/// <param name="Cotizacion">La vigente; null si nunca se cotizó.</param>
public sealed record ConciliacionesDelTramite(
    string Estado, CotizacionConciliable? Cotizacion, IReadOnlyList<ConciliacionRegistrada> Historial);

/// <param name="OrganismoCop">Null si el rubro organismo salió No disponible.</param>
public sealed record CotizacionConciliable(Guid Id, DateTimeOffset CotizadaEn, long? OrganismoCop);

/// <param name="Autor">Nombre de quien la registró; null si no se encuentra o es su correo.</param>
public sealed record ConciliacionRegistrada(ProcedureInstanceQuoteReconciliation Datos, string? Autor);

using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Cotizaciones guardadas de los trámites (HU #15304 a #15306). Todo método exige la empresa y filtra por ella: la RLS
/// de estas tablas no obliga al dueño (SF-6). No escribe en el trámite ni en sus datos comerciales.
/// </summary>
public interface IProcedureInstanceQuoteRepository
{
    /// <summary>Id de la vigente; null si el trámite no tiene o no es de la empresa.</summary>
    Task<Guid?> FindCurrentIdAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct);

    /// <summary>La vigente con rubros y comparendos. Null si el trámite no existe para la empresa.</summary>
    Task<CotizacionDelTramite?> GetCurrentAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct);

    /// <summary>
    /// Guarda <paramref name="nueva"/> como vigente y conserva la anterior como historial. Con el trámite bloqueado
    /// vuelve a comprobar que sigue en borrador, que la vigente es la esperada y que los datos cotizados no cambiaron.
    /// Si algo falla no cambia nada. Repetir la llamada con el mismo id no la duplica.
    /// </summary>
    /// <param name="vigenteEsperada">La que vio quien cotiza; null si no había.</param>
    /// <param name="conservaLosDatos">Recibe el trámite releído, con tipo, campos, actores y datos comerciales.</param>
    Task<CotizacionGuardado> SaveAsync(
        ProcedureInstanceQuote nueva,
        Guid? vigenteEsperada,
        Func<ProcedureInstance, bool> conservaLosDatos,
        CancellationToken ct);
}

public enum CotizacionGuardado
{
    Guardada,
    TramiteNoEncontrado,
    FueraDeBorrador,

    /// <summary>Otra cotización, un cambio en los datos o un bloqueo que no cedió.</summary>
    Conflicto,
}

/// <param name="Estado">Estado del trámite al leer.</param>
/// <param name="Vigente">Null si nunca se cotizó.</param>
/// <param name="Organismo">Nombre actual del catálogo; no se guarda con la cotización.</param>
/// <param name="Clase">Igual que <paramref name="Organismo"/>.</param>
/// <param name="Conciliacion">La vigente, sea o no de esta cotización (HU #15312); null si no hay.</param>
public sealed record CotizacionDelTramite(
    string Estado,
    ProcedureInstanceQuote? Vigente,
    string? Organismo,
    CotizacionMatrizClase? Clase,
    ProcedureInstanceQuoteReconciliation? Conciliacion = null);

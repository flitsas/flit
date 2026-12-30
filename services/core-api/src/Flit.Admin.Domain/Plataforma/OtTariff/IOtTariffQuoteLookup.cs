namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>
/// Lookup interno de la fila base cotizable del tarifario OT (HU #15294).
/// El motor F4a consume este puerto; no cotiza variantes, SIN TIPO ACTIVO ni TOTAL ≤ 0.
/// </summary>
public interface IOtTariffQuoteLookup
{
    /// <summary>
    /// Fila vigente con <c>procedure_type_id</c> del tipo activo de la instancia,
    /// misma clase canónica, <c>variant = ''</c> y <c>total_cop &gt; 0</c>.
    /// Null si no hay monto cotizable (el consumidor marca No disponible).
    /// </summary>
    Task<OtTariffQuoteMatch?> FindQuotableAsync(
        Guid transitOfficeId,
        short year,
        Guid procedureTypeId,
        Guid vehicleTariffClassId,
        CancellationToken cancellationToken = default);
}

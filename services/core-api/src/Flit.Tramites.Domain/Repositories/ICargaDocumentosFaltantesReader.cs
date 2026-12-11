using Flit.Tramites.Domain.Entities;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Épica #14676 (HU #14992) — un trámite con TODO lo que la consulta de faltantes necesita leer: la instancia con su tipo,
/// actores, valores de campo, participantes y adjuntos, y sus decisiones de prenda VIGENTES (0 a 2).
/// </summary>
public sealed record TramiteParaFaltantes(
    ProcedureInstance Instancia,
    IReadOnlyList<ProcedureInstancePrenda> PrendasVigentes);

/// <summary>
/// Épica #14676 (HU #14992, ADR-0100) — lectura en BLOQUE y de solo lectura del grafo de hasta 100 trámites: un número
/// constante de consultas (no proporcional a los trámites). Solo lee los que vienen en <c>refs</c>, ya resueltos como
/// visibles y editables para el principal; acota por id y por tenant de cada referencia.
/// </summary>
public interface ICargaDocumentosFaltantesReader
{
    /// <param name="refs">Trámites ya visibles y elegibles para el principal.</param>
    /// <param name="cruzaTenants"><c>true</c> solo para el OT (varias compañías cliente): lectura sin RLS acotada a <paramref name="refs"/>.</param>
    Task<IReadOnlyList<TramiteParaFaltantes>> LeerAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs,
        bool cruzaTenants,
        CancellationToken ct = default);
}

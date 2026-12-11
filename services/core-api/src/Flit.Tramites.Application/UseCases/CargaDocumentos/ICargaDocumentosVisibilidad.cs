using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14994, ADR-0100 §7) — ÚNICA regla de «qué trámites puede tocar este principal» en la carga masiva de
/// documentos. La consumen la consulta de faltantes, la creación del lote y el worker (revalidación al confirmar), para que
/// los tres perfiles se comporten igual y sin fugas.
/// <para>No tiene lógica de visibilidad propia: compone los resolvers de selección ya existentes (listado de Trámites, Super
/// Admin con compañía elegida, bandeja del OT con su alcance de clientes) y les suma una defensa por tenant.</para>
/// </summary>
public interface ICargaDocumentosVisibilidad
{
    /// <summary>
    /// De los <paramref name="ids"/> pedidos, los que el principal VE. Un id inexistente, de otra compañía o fuera del alcance
    /// de clientes del OT simplemente no aparece: quien llama no puede distinguir una causa de otra.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceRef>> ResolverVisiblesAsync(
        CargaDocumentosPrincipal principal,
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default);
}

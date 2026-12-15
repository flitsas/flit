namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Épica #14676 (HU #14993) — búsqueda de trámites por ID legible (número de radicado) o por placa, SIEMPRE dentro de UNA
/// compañía. No hay búsqueda global: quien llama pasa el tenant del principal y después filtra el resultado con la
/// visibilidad del perfil, de modo que un candidato fuera de alcance se informa como «no encontrado».
/// </summary>
public interface ICargaDocumentosReferenciaReader
{
    /// <param name="tenantId">Compañía del principal.</param>
    /// <param name="ids">Números de radicado ya normalizados (mayúsculas, sin espacios en los extremos).</param>
    /// <param name="placas">Placas ya normalizadas (mayúsculas, sin espacios ni guiones).</param>
    Task<IReadOnlyList<ProcedureInstanceRef>> BuscarAsync(
        Guid tenantId,
        IReadOnlyCollection<string> ids,
        IReadOnlyCollection<string> placas,
        CancellationToken ct = default);
}

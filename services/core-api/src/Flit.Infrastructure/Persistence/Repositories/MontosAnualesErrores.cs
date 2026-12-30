using Flit.Admin.Domain.Plataforma.MontosAnuales;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Traduce los fallos al guardar un lote de montos por año. Devuelve null si el fallo no es de los esperados, y
/// entonces se propaga: un corte transitorio debe llegar a la estrategia de reintentos.
/// </summary>
internal static class MontosAnualesErrores
{
    /// <summary>
    /// Si dos personas cargan a la vez el mismo monto, PostgreSQL rechaza el segundo, pero EF no siempre dice qué
    /// elemento del lote fue. Se repite una vez: la relectura ya ve la fila ajena y el conflicto sale con su posición.
    /// </summary>
    public static async Task GuardarAsync(Func<Task> guardar)
    {
        try
        {
            await guardar().ConfigureAwait(false);
        }
        catch (MontoAnualConcurrencyException ex) when (ex.ItemIndex is null)
        {
            await guardar().ConfigureAwait(false);
        }
    }

    public static Exception? Traducir(
        DbUpdateException ex,
        IReadOnlyDictionary<object, int> indices,
        string indiceVigente,
        IReadOnlyDictionary<string, MontoAnualReferencia> referencias)
    {
        int? indice = ex.Entries.Count == 1 && indices.TryGetValue(ex.Entries[0].Entity, out var i) ? i : null;
        if (ex is DbUpdateConcurrencyException)
            return new MontoAnualConcurrencyException(indice);

        return ex.InnerException switch
        {
            PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg when pg.ConstraintName == indiceVigente =>
                new MontoAnualConcurrencyException(indice),
            PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation, ConstraintName: { } fk }
                when referencias.TryGetValue(fk, out var referencia) => new MontoAnualReferenceException(referencia, indice),
            _ => null,
        };
    }
}

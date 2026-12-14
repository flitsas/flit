using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Épica #14915: hasta dónde se leyó el buzón (fila única <c>buzon_estado</c>). s5 usa <see cref="UltimaLecturaAsync"/> para
/// llenar <c>UltimaLecturaBuzon</c> y <see cref="IBuzonCorreo.Conectado"/> para <c>BuzonConectado</c>.
/// </summary>
public interface IEstadoBuzon
{
    /// <summary>Hora de la última lectura que terminó bien; null si nunca se ha leído.</summary>
    Task<DateTimeOffset?> UltimaLecturaAsync(CancellationToken ct);
}

public sealed class EstadoBuzon(ComparendosDb db) : IEstadoBuzon
{
    public async Task<DateTimeOffset?> UltimaLecturaAsync(CancellationToken ct) =>
        await db.BuzonEstado.AsNoTracking().Where(e => e.Id == 1).Select(e => e.UltimaLecturaEn).FirstOrDefaultAsync(ct).ConfigureAwait(false);

    /// <summary>La fila única, creada si no existe (queda en el contexto; la confirma el SaveChanges de quien llama).</summary>
    internal static async Task<BuzonEstado> FilaAsync(ComparendosDb db, CancellationToken ct)
    {
        var fila = await db.BuzonEstado.FirstOrDefaultAsync(e => e.Id == 1, ct).ConfigureAwait(false);
        if (fila is not null)
            return fila;
        fila = new BuzonEstado { Id = 1 };
        db.BuzonEstado.Add(fila);
        return fila;
    }
}

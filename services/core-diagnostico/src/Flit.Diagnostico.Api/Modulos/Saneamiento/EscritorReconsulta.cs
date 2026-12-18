using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Saneamiento;

/// <summary>
/// Escritura de la reconsulta después del alta (HU #14810, ADR-0095; SP-2, SP-5, SP-6). Sin SQL crudo: todo pasa por EF con el filtro
/// global de la empresa del contexto y además con <c>tenant_id</c> explícito.
/// <list type="number">
/// <item><see cref="BloquearAsync"/> toma, en el orden canónico cabecera → vehículo, el bloqueo de fila con un UPDATE que no cambia nada.
/// Quien escribe la reconsulta lo toma ANTES de leer el saneamiento: dos personas de la misma consulta, el DELETE de la compañía y las
/// escrituras del backoffice (que también bloquean cabecera → vehículo antes de releer) quedan en fila y ninguna calcula sobre un estado
/// viejo.</item>
/// <item><see cref="EscribirAsync"/> reemplaza el jsonb solo si sigue siendo el que se leyó (compare-and-set). 0 filas = otro lo cambió:
/// quien llama descarta sin lanzar.</item>
/// </list>
/// Nunca se mezcla con un <c>SaveChanges</c> del mismo saneamiento seguido en la misma transacción. Los logs no llevan el jsonb.
/// </summary>
/// <example>
/// <code>
/// await EscritorReconsulta.BloquearAsync(db, tenant, diagnosticoId, vehiculoId, ct);
/// var leido = ...; // leer después del bloqueo
/// if (await EscritorReconsulta.EscribirAsync(db, tenant, saneamientoId, diagnosticoId, vehiculoId, leido, nuevo, ct) == 0)
///     return; // descartar
/// </code>
/// </example>
internal static class EscritorReconsulta
{
    /// <summary>Bloquea cabecera y vehículo hasta el fin de la transacción (sin cambiar valores). Lanza si no son de la empresa.</summary>
    public static async Task BloquearAsync(DiagnosticoDb db, Guid tenant, Guid diagnosticoId, Guid vehiculoId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var cabeceras = await db.Set<CabeceraDiagnostico>().Where(c => c.TenantId == tenant && c.Id == diagnosticoId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.VersionTablero, c => c.VersionTablero), ct).ConfigureAwait(false);
        var vehiculos = await db.Set<VehiculoDiagnostico>().Where(v => v.TenantId == tenant && v.Id == vehiculoId && v.DiagnosticoId == diagnosticoId)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.VersionTablero, v => v.VersionTablero), ct).ConfigureAwait(false);
        if (cabeceras != 1 || vehiculos != 1)
            throw new InvalidOperationException("El vehículo de la reconsulta no pertenece al lote en la empresa del contexto.");
    }

    /// <summary>
    /// Reemplaza la reconsulta del saneamiento por <paramref name="nuevo"/> si sigue valiendo <paramref name="leido"/>; devuelve las filas
    /// escritas (0 o 1). Exige el saneamiento de esa empresa, lote y vehículo.
    /// </summary>
    public static Task<int> EscribirAsync(
        DiagnosticoDb db, Guid tenant, Guid saneamientoId, Guid diagnosticoId, Guid vehiculoId, string leido, string nuevo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(leido);
        ArgumentException.ThrowIfNullOrWhiteSpace(nuevo);
        return db.Set<Saneamiento>()
            .Where(s => s.TenantId == tenant && s.Id == saneamientoId && s.DiagnosticoId == diagnosticoId && s.VehiculoId == vehiculoId && s.Reconsulta == leido)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Reconsulta, nuevo), ct);
    }
}

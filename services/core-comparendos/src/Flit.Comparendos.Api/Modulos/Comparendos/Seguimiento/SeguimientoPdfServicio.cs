using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;

/// <summary>
/// Lee el seguimiento de UN comparendo con el mismo acceso que la pantalla (<see cref="AccesoComparendo.ParaLeerAsync"/>: otra
/// empresa o un comparendo inexistente es 404; el SuperAdmin lee todo y la lectura queda anotada) y entrega el PDF. Si el
/// comparendo supera el tope de eventos o de cambios falla con <see cref="SeguimientoDemasiadoGrandeException"/>: nunca un PDF parcial.
/// </summary>
public sealed class SeguimientoPdfServicio(AccesoComparendo acceso, ComparendosDb db, ISeguimientoPdfGenerador generador, Reloj reloj)
{
    public async Task<(byte[] Pdf, string Numero)> GenerarAsync(Guid id, CancellationToken ct)
    {
        var datos = await LeerAsync(id, ct).ConfigureAwait(false);
        var contenido = SeguimientoPdfConstructor.Construir(datos);
        return (generador.Generar(contenido, reloj.Ahora), datos.Numero);
    }

    internal async Task<SeguimientoDatos> LeerAsync(Guid id, CancellationToken ct)
    {
        var c = await acceso.ParaLeerAsync(id, ct).ConfigureAwait(false);

        if (await ConsultasSeguimiento.ContarEventosAsync(db, id, ct).ConfigureAwait(false) > ConsultasSeguimiento.TopeEventosPdf)
            throw new SeguimientoDemasiadoGrandeException("El comparendo supera el tope de eventos del PDF.");
        if (await ConsultasSeguimiento.ContarCambiosAsync(db, id, ct).ConfigureAwait(false) > ConsultasSeguimiento.TopeCambios)
            throw new SeguimientoDemasiadoGrandeException("El comparendo supera el tope de cambios del PDF.");

        var organismo = c.OrganismoTransitoId is { } otId
            ? await db.OrganismosTransito.AsNoTracking().Where(o => o.Id == otId).Select(o => new { o.Nombre, o.Municipio }).FirstOrDefaultAsync(ct).ConfigureAwait(false)
            : null;
        var empresa = c.IdentificacionMonitoreadaId is { } nitId
            ? await db.IdentificacionesMonitoreadas.AsNoTracking().Where(n => n.Id == nitId).Select(n => n.NombreTitular).FirstOrDefaultAsync(ct).ConfigureAwait(false)
            : null;
        var sentido = await db.DerechosPeticion.AsNoTracking().Where(d => d.ComparendoId == id).Select(d => d.RespuestaSentido).FirstOrDefaultAsync(ct).ConfigureAwait(false);

        return new SeguimientoDatos(
            c.Numero,
            c.Placa,
            c.FechaImposicion,
            organismo is null ? null : string.IsNullOrWhiteSpace(organismo.Municipio) ? organismo.Nombre : $"{organismo.Nombre} · {organismo.Municipio}",
            ConsultaBandeja.EstadoProceso(c, sentido),
            empresa,
            await ConsultasSeguimiento.EventosAsync(db, id, null, recientesPrimero: false, ct, incluirDatos: false).ConfigureAwait(false),
            await ConsultasSeguimiento.CambiosAsync(db, id, recientesPrimero: false, ConsultasSeguimiento.TopeCambios, ct).ConfigureAwait(false),
            await ConsultasSeguimiento.ConductoresAsync(db, id, recientesPrimero: false, ct).ConfigureAwait(false),
            await ConsultasSeguimiento.IntentosAsync(db, id, recientesPrimero: false, ct).ConfigureAwait(false));
    }
}

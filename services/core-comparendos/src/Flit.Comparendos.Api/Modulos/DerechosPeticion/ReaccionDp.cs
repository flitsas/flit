using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>El DP pasa a ENVIADO cuando la plataforma acepta su correo, o a ENVÍO FALLIDO si falla del todo (§4.4).</summary>
internal sealed class ReaccionDp(ComparendosDb db, Timeline timeline, CalendarioService calendario, Reloj reloj) : IReaccionCorreo
{
    public async Task AlTerminarAsync(ComunicacionSaliente comunicacion, ResultadoEnvioCorreo resultado, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(comunicacion);
        if (comunicacion.Tipo != TipoComunicacion.DpOt)
            return;
        var dp = await db.DerechosPeticion.FirstOrDefaultAsync(d => (d.ComunicacionIds.Contains(comunicacion.Id) || d.ComunicacionId == comunicacion.Id) && d.Estado == EstadoDp.Enviando, ct).ConfigureAwait(false);
        if (dp is null)
            return;

        // Un OT con varios correos: se decide cuando todos terminaron. Enviado si al menos un buzón del OT lo recibió
        // (el radicado llegó); envío fallido solo si fallaron todos, así el reintento nunca duplica a quien ya lo tiene.
        var otras = dp.ComunicacionIds.Where(x => x != comunicacion.Id).ToList();
        var estados = await db.Comunicaciones.AsNoTracking().Where(x => otras.Contains(x.Id)).Select(x => new { x.Destinatarios, x.Estado }).ToListAsync(ct).ConfigureAwait(false);
        if (estados.Any(x => x.Estado == EstadoComunicacion.Pendiente))
            return;
        var algunaEnviada = comunicacion.Estado is EstadoComunicacion.Enviado or EstadoComunicacion.Entregado or EstadoComunicacion.Abierto
            || estados.Any(x => x.Estado is EstadoComunicacion.Enviado or EstadoComunicacion.Entregado or EstadoComunicacion.Abierto);
        var fallidas = estados.Count(x => x.Estado is EstadoComunicacion.Fallido or EstadoComunicacion.Rebotado)
            + (comunicacion.Estado is EstadoComunicacion.Fallido or EstadoComunicacion.Rebotado ? 1 : 0);
        var c = await db.Comparendos.FirstAsync(x => x.Id == dp.ComparendoId, ct).ConfigureAwait(false);
        if (algunaEnviada)
        {
            var plazo = await db.Tipologias.Where(t => t.Id == dp.TipologiaId).Select(t => t.PlazoRespuestaOtDiasHabiles).FirstAsync(ct).ConfigureAwait(false);
            dp.Estado = EstadoDp.Enviado;
            dp.FechaRadicacion = reloj.Hoy;
            dp.FechaLimiteRespuestaOt = (await calendario.ActualAsync(ct).ConfigureAwait(false)).SumarHabiles(reloj.Hoy, plazo);
            if (c.EstadoGestion == EstadoGestion.SinGestion)
                c.EstadoGestion = EstadoGestion.DpEnviado;
            timeline.Agregar(c, TipoEventoTimeline.DpEnviado,
                $"Derecho de petición {dp.Radicado} enviado a {string.Join(", ", dp.CorreosDestino)}.{(fallidas > 0 ? $" {fallidas} de {dp.ComunicacionIds.Count} buzones del organismo no lo recibieron (ver el Centro de Mensajes)." : string.Empty)}",
                Actor.Sistema, new { dp.Radicado, destinatarios = dp.CorreosDestino }, "derecho_peticion", dp.Id);
        }
        else
        {
            dp.Estado = EstadoDp.EnvioFallido;
            timeline.Agregar(c, TipoEventoTimeline.DpEnvioFallido, $"No se pudo enviar el derecho de petición {dp.Radicado}: {resultado.Mensaje ?? resultado.Resultado}. Se puede reintentar con el mismo radicado.",
                Actor.Sistema, null, "derecho_peticion", dp.Id);
        }

        await ReflejarEnLoteAsync(dp, resultado, ct).ConfigureAwait(false);
    }

    /// <summary>§6.17: el ítem del lote sigue el resultado real del correo al OT (también si un reintento lo arregla después).</summary>
    private async Task ReflejarEnLoteAsync(DerechoPeticion dp, ResultadoEnvioCorreo resultado, CancellationToken ct)
    {
        if (dp.LoteId is not { } loteId)
            return;
        var item = await db.LoteDpItems.FirstOrDefaultAsync(i => i.LoteId == loteId && i.DerechoPeticionId == dp.Id, ct).ConfigureAwait(false);
        var lote = await db.LotesDp.FirstOrDefaultAsync(l => l.Id == loteId, ct).ConfigureAwait(false);
        if (item is null || lote is null)
            return;
        if (dp.Estado == EstadoDp.EnvioFallido && item.Estado == EstadoItemLote.Enviado)
        {
            (item.Estado, item.Motivo) = (EstadoItemLote.Fallido, $"El correo al OT falló: {resultado.Mensaje ?? resultado.Resultado}");
            (lote.Enviados, lote.Fallidos) = (lote.Enviados - 1, lote.Fallidos + 1);
        }
        else if (dp.Estado == EstadoDp.Enviado && item.Estado == EstadoItemLote.Fallido)
        {
            (item.Estado, item.Motivo) = (EstadoItemLote.Enviado, null);
            (lote.Enviados, lote.Fallidos) = (lote.Enviados + 1, lote.Fallidos - 1);
        }

        if (lote.Estado != EstadoLoteDp.EnCurso)
            lote.Estado = lote.Fallidos > 0 ? EstadoLoteDp.CompletadoConErrores : EstadoLoteDp.Completado;
    }
}

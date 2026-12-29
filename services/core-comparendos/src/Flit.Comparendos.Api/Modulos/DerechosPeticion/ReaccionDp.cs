using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>El DP pasa a ENVIADO cuando la plataforma acepta su correo, o a ENVÍO FALLIDO si falla del todo (§4.4).</summary>
internal sealed class ReaccionDp(ComparendosDb db, Timeline timeline, CalendarioService calendario, Reloj reloj, EstadosCarta estados, EstadosInsistencia insistencias) : IReaccionCorreo
{
    public async Task AlTerminarAsync(ComunicacionSaliente comunicacion, ResultadoEnvioCorreo resultado, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(comunicacion);
        if (comunicacion is { Tipo: TipoComunicacion.InsistenciaDpOt, TenantId: { } empresa, CartaId: { } suCarta, CartaInsistenciaId: { } insistencia })
        {
            await insistencias.TerminoCorreoAsync(empresa, suCarta, insistencia, comunicacion, ct).ConfigureAwait(false);
            return;
        }

        if (comunicacion.Tipo != TipoComunicacion.DpOt)
            return;
        if (comunicacion is { CartaId: { } cartaId, TenantId: { } tenantId })
        {
            await DeCartaAsync(tenantId, cartaId, comunicacion, ct).ConfigureAwait(false);
            return;
        }

        var dp = await db.DerechosPeticion.FirstOrDefaultAsync(d => (d.ComunicacionIds.Contains(comunicacion.Id) || d.ComunicacionId == comunicacion.Id) && d.Estado == EstadoDp.Enviando, ct).ConfigureAwait(false);
        if (dp is null)
            return;

        // Un OT con varios correos: se decide cuando todos terminaron. Enviado si al menos un buzón del OT lo recibió
        // (el radicado llegó); envío fallido solo si fallaron todos, así el reintento nunca duplica a quien ya lo tiene.
        var otras = dp.ComunicacionIds.Where(x => x != comunicacion.Id).ToList();
        var estados = await db.Comunicaciones.AsNoTracking().Where(x => otras.Contains(x.Id)).Select(x => new { x.Estado, x.EnviadoEn }).ToListAsync(ct).ConfigureAwait(false);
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
            // Desde que salió el primero que le llegó, aunque se anote otro día.
            var salio = estados.Append(new { comunicacion.Estado, comunicacion.EnviadoEn })
                .Where(x => x.Estado is EstadoComunicacion.Enviado or EstadoComunicacion.Entregado or EstadoComunicacion.Abierto).Min(x => x.EnviadoEn) ?? reloj.Ahora;
            var recibido = ColombiaTime.DayOf(salio);
            dp.Estado = EstadoDp.Enviado;
            dp.FechaRadicacion = recibido;
            dp.FechaLimiteRespuestaOt = (await calendario.ActualAsync(ct).ConfigureAwait(false)).SumarHabiles(recibido, plazo);
            if (c.EstadoGestion == EstadoGestion.SinGestion)
                c.EstadoGestion = EstadoGestion.DpEnviado;
            timeline.Agregar(c, TipoEventoTimeline.DpEnviado,
                $"Derecho de petición {dp.Radicado} enviado a {string.Join(", ", dp.CorreosDestino)}.{(fallidas > 0 ? $" {fallidas} de {dp.ComunicacionIds.Count} buzones del organismo no lo recibieron (ver el Centro de Mensajes)." : string.Empty)}",
                Actor.Sistema, new { dp.Radicado, destinatarios = dp.CorreosDestino }, "derecho_peticion", dp.Id, salio);
        }
        else
        {
            dp.Estado = EstadoDp.EnvioFallido;
            timeline.Agregar(c, TipoEventoTimeline.DpEnvioFallido, $"No se pudo enviar el derecho de petición {dp.Radicado}: {resultado.Mensaje ?? resultado.Resultado}. Se puede reintentar con el mismo radicado.",
                Actor.Sistema, null, "derecho_peticion", dp.Id);
        }

        await ReflejarEnLoteAsync(dp, resultado.Mensaje ?? resultado.Resultado, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// DP 2.0: la carta sigue a los correos de su último intento, y con ella todos sus comparendos. Solo deciden los buzones del organismo:
    /// que lleguen las copias no quiere decir que el organismo la tenga.
    /// </summary>
    private async Task DeCartaAsync(Guid tenantId, Guid cartaId, ComunicacionSaliente comunicacion, CancellationToken ct)
    {
        // El candado de la carta va antes de mirar los demás correos: si dos terminan a la vez, el segundo espera y ya ve cómo quedó el
        // primero. Sin él, cada uno vería al otro pendiente y la carta se quedaría «Enviando».
        if (await estados.AbrirAsync(tenantId, cartaId, ct, conSusFilas: true).ConfigureAwait(false) is not { Renglones.Count: > 0 } x)
            return;
        // Desde el Centro de Mensajes se puede reintentar un correo suelto: si llega, una carta fallida queda enviada.
        if (x.Carta.Estado is not (EstadoCartaDp.Enviando or EstadoCartaDp.EnvioFallido or EstadoCartaDp.Enviada))
            return;
        var deEsteIntento = x.Renglones[0].Dp.ComunicacionIds;
        if (!deEsteIntento.Contains(comunicacion.Id))
            return;

        var destino = x.Carta.CorreosDestino.Select(c => c.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool DelOrganismo(string destinatarios) => ServicioCorreo.Para(destinatarios).Any(destino.Contains);
        static bool Recibido(EstadoComunicacion estado) => estado is EstadoComunicacion.Enviado or EstadoComunicacion.Entregado or EstadoComunicacion.Abierto;
        // Fallida, solo la rescata un correo al organismo que alguien volvió a enviar: si rebotó, que salga una copia no dice nada.
        if (x.Carta.Estado == EstadoCartaDp.EnvioFallido && !(DelOrganismo(comunicacion.Destinatarios) && Recibido(comunicacion.Estado)))
            return;

        var correos = (await db.Comunicaciones.AsNoTracking().Where(m => deEsteIntento.Contains(m.Id) && m.Id != comunicacion.Id).Select(m => new { m.Destinatarios, m.Estado, m.EnviadoEn }).ToListAsync(ct).ConfigureAwait(false))
            .Append(new { comunicacion.Destinatarios, comunicacion.Estado, comunicacion.EnviadoEn })
            .Where(m => DelOrganismo(m.Destinatarios)).ToList();
        if (x.Carta.Estado == EstadoCartaDp.Enviada)
        {
            // Rebotó el que la dejó enviada mientras este seguía en cola, y este tampoco salió: no la tiene nadie. Con radicado sí la recibió.
            if (x.Carta.RadicadoOrganismo is null && DelOrganismo(comunicacion.Destinatarios) && correos.TrueForAll(m => EstadosCarta.NoLlego(m.Estado))
                && await estados.RebotadaAsync(tenantId, cartaId, string.Join(", ", x.Carta.CorreosDestino), EstadosCarta.RebotoONoSalio, reloj.Ahora, ct).ConfigureAwait(false) is not null)
                foreach (var (dp, _) in x.Renglones)
                    await ReflejarEnLoteAsync(dp, x.Carta.MotivoFallo, ct).ConfigureAwait(false);
            return;
        }

        // Una fallida no espera a los demás: este ya le llegó. Si los esperara y fallaran, nadie volvería a mirar que llegó y saldría dos veces.
        if (x.Carta.Estado == EstadoCartaDp.Enviando && correos.Any(m => m.Estado == EstadoComunicacion.Pendiente))
            return;
        var recibidos = correos.Count(m => Recibido(m.Estado));
        var fallidos = correos.Count(m => EstadosCarta.NoLlego(m.Estado));
        if (recibidos > 0)
        {
            var (radicado, destinos) = (x.Carta.Radicado, x.Carta.CorreosDestino);
            // La tiene desde que salió el primero que le llegó, aunque se anote otro día.
            var salio = correos.Where(m => Recibido(m.Estado)).Min(m => m.EnviadoEn) ?? reloj.Ahora;
            await estados.EnviadaAsync(x, ColombiaTime.DayOf(salio), TipoEventoTimeline.DpEnviado,
                $"Derecho de petición {radicado} enviado a {string.Join(", ", destinos)}{(x.Carta.Total > 1 ? $", en una carta con {x.Carta.Total} comparendos" : string.Empty)}."
                + (fallidos > 0 ? $" {fallidos} de {correos.Count} buzones del organismo no lo recibieron (ver el Centro de Mensajes)." : string.Empty),
                Actor.Sistema, new { radicado, destinatarios = destinos }, ct, salio: salio).ConfigureAwait(false);
        }
        else
        {
            // El detalle técnico de cada correo queda en el Centro de Mensajes.
            estados.EnvioFallido(x, correos.All(m => m.Estado == EstadoComunicacion.Rebotado)
                ? "El correo rebotó: revisa la dirección del organismo" : "El correo no le llegó a ningún buzón del organismo (ver el Centro de Mensajes)",
                fallo: new FalloDeCorreo(deEsteIntento));
        }

        foreach (var (dp, _) in x.Renglones)
            await ReflejarEnLoteAsync(dp, x.Carta.MotivoFallo, ct).ConfigureAwait(false);
    }

    /// <summary>§6.17: el ítem del lote sigue el resultado real del correo al OT (también si un reintento lo arregla después).</summary>
    private async Task ReflejarEnLoteAsync(DerechoPeticion dp, string? motivo, CancellationToken ct)
    {
        if (dp.LoteId is not { } loteId)
            return;
        var item = await db.LoteDpItems.FirstOrDefaultAsync(i => i.LoteId == loteId && i.DerechoPeticionId == dp.Id, ct).ConfigureAwait(false);
        var lote = await db.LotesDp.FirstOrDefaultAsync(l => l.Id == loteId, ct).ConfigureAwait(false);
        if (item is null || lote is null)
            return;
        if (dp.Estado == EstadoDp.EnvioFallido && item.Estado == EstadoItemLote.Enviado)
        {
            (item.Estado, item.Motivo) = (EstadoItemLote.Fallido, $"El correo al OT falló: {motivo}");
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

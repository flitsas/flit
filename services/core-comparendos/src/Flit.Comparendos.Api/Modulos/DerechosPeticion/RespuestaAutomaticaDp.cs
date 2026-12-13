using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>
/// Frente 2 (éxito honesto, HU #15030): las transiciones de la respuesta automática por desaparición. Desaparecer deja el
/// DP «favorable por confirmar»; la confirmación lo vuelve favorable; reaparecer o registrar un pago lo devuelve a
/// «esperando respuesta», esté por confirmar o confirmado. Lo que registró una persona nunca se toca aquí.
/// </summary>
public static class RespuestaAutomaticaDp
{
    /// <summary>La respuesta vigente la dedujo el sistema (por confirmar o confirmada), no la registró una persona.</summary>
    public static bool EsAutomatica(DerechoPeticion dp)
    {
        ArgumentNullException.ThrowIfNull(dp);
        return dp.Estado == EstadoDp.Respondido && dp.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion;
    }

    /// <summary>Excepción de la regla 1: con pago o traslado aceptado, que desaparezca no dice nada del DP.</summary>
    public static bool ImpideFavorable(Comparendo c, bool tienePago)
    {
        ArgumentNullException.ThrowIfNull(c);
        return c.Pagado || tienePago || c.EstadoCambioContraventor == EstadoCambioContraventor.AceptadoOt;
    }

    /// <summary>Desaparece de todas las fuentes con el DP enviado: queda favorable por confirmar (no suma ahorro todavía).</summary>
    public static void MarcarPorConfirmar(Comparendo c, DerechoPeticion dp, DateOnly hoy, DateTimeOffset ahora, Timeline timeline)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(dp);
        ArgumentNullException.ThrowIfNull(timeline);
        dp.Estado = EstadoDp.Respondido;
        dp.RespuestaSentido = SentidoRespuestaOt.FavorablePorConfirmar;
        dp.RespuestaOrigen = OrigenRespuestaOt.AutomaticaDesaparicion;
        dp.RespuestaFecha = hoy;
        dp.RespuestaRegistradaEn = ahora;
        (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
        c.EstadoGestion = EstadoGestion.RespuestaOt;
        timeline.Agregar(c, TipoEventoTimeline.DpFavorablePorConfirmar,
            $"Dejó de aparecer en la fuente con el DP {dp.Radicado} enviado: queda favorable por confirmar. Su valor no cuenta como ahorro todavía.",
            Actor.Sistema, relacionadoTipo: "derecho_peticion", relacionadoId: dp.Id);
    }

    /// <summary>Confirma un favorable por confirmar (el trabajo de confirmación o una gestora).</summary>
    public static void Confirmar(Comparendo c, DerechoPeticion dp, string motivo, Actor actor, DateTimeOffset ahora, Timeline timeline)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(dp);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(timeline);
        dp.RespuestaSentido = SentidoRespuestaOt.Favorable;
        dp.ConfirmadaEn = ahora;
        dp.ConfirmadaPor = actor.UsuarioId;
        dp.ConfirmacionMotivo = motivo.Length > 200 ? motivo[..200] : motivo;
        timeline.Agregar(c, TipoEventoTimeline.DpConfirmado,
            $"El DP {dp.Radicado} quedó favorable confirmado: {dp.ConfirmacionMotivo}", actor, relacionadoTipo: "derecho_peticion", relacionadoId: dp.Id);
    }

    /// <summary>
    /// Reaparece o se paga: si la respuesta es automática, el DP vuelve a esperar la respuesta del organismo. Devuelve
    /// <c>true</c> si revirtió algo.
    /// </summary>
    public static bool Revertir(Comparendo c, DerechoPeticion dp, TipoEventoTimeline evento, Actor actor, Timeline timeline)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(dp);
        ArgumentNullException.ThrowIfNull(timeline);
        if (!EsAutomatica(dp))
            return false;

        var estaba = dp.RespuestaSentido == SentidoRespuestaOt.Favorable ? "favorable confirmado" : "favorable por confirmar";
        dp.Estado = EstadoDp.Enviado;
        (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaFecha, dp.RespuestaRegistradaEn, dp.RespuestaRegistradaPor) = (null, null, null, null, null);
        (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
        c.EstadoGestion = EstadoGestion.DpEnviado;
        var porque = evento == TipoEventoTimeline.DpRevertidoPago
            ? "se registró un pago: lo pagado no cuenta como ahorro"
            : "el comparendo volvió a aparecer en la fuente";
        timeline.Agregar(c, evento,
            $"El DP {dp.Radicado} estaba {estaba}, pero {porque}. Vuelve a esperar la respuesta del organismo.",
            actor, relacionadoTipo: "derecho_peticion", relacionadoId: dp.Id);
        return true;
    }
}

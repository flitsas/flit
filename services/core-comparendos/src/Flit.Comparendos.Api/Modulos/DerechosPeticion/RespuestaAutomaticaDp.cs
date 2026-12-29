using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Textos;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>
/// Frente 2 (éxito honesto, HU #15030): las transiciones de la respuesta automática por desaparición. Desaparecer deja el
/// DP «favorable por confirmar»; la confirmación lo vuelve favorable; reaparecer o registrar un pago lo devuelve a
/// «esperando respuesta», esté por confirmar o confirmado. Lo que registró una persona nunca se toca aquí.
/// DP 2.0: una respuesta sin fondo sí se tapa al desaparecer, porque el DP seguía esperando; al revertir, vuelve.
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

    /// <summary>
    /// La fuente dice que hay un pago en marcha (contrato §4, s2 → s1): referencia de pago, liquidación impresa, curso o un
    /// estado de pago o de cartera afirmativo. Vacío o negativo («sin pago», «no pagado», «pendiente») no cuenta.
    /// </summary>
    public static bool HayPagoEnCurso(Comparendo c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!string.IsNullOrWhiteSpace(c.ReferenciaPago) || c.LiquidacionImpresa == true || c.PoseeCurso == true)
            return true;
        return Afirmativo(c.EstadoPago) || Afirmativo(c.EstadoCartera);
    }

    /// <summary>«Pagado», «en proceso» o «acuerdo de pago»; las negaciones se revisan antes («NO PAGADO» contiene «PAGAD»).</summary>
    private static bool Afirmativo(string? texto)
    {
        var t = TextoNormalizado.De(texto);
        if (t.Length == 0 || t.Contains("SIN ", StringComparison.Ordinal) || t.StartsWith("NO ", StringComparison.Ordinal)
            || t.Contains(" NO ", StringComparison.Ordinal) || t.Contains("PENDIENTE", StringComparison.Ordinal))
            return false;
        return t.Contains("PAGAD", StringComparison.Ordinal) || t.Contains("PROCESO", StringComparison.Ordinal) || t.Contains("ACUERDO", StringComparison.Ordinal);
    }

    /// <summary>En cobro coactivo según cualquiera de las señales de la fuente.</summary>
    public static bool EnCobroCoactivo(Comparendo c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return c.EnCobroCoactivo || Ingesta.Reconciliador.EsCobroCoactivo(c);
    }

    /// <summary>Desaparece de todas las fuentes con el DP enviado: queda favorable por confirmar (no suma ahorro todavía).</summary>
    /// <param name="salio">Qué día dejó de aparecer, si se anota después.</param>
    public static void MarcarPorConfirmar(Comparendo c, DerechoPeticion dp, DateOnly hoy, DateTimeOffset ahora, Timeline timeline, DateOnly? salio = null)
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
            $"Dejó de aparecer en la fuente {(salio is { } dia ? $"el {dia:yyyy-MM-dd}, " : string.Empty)}con el DP {dp.Radicado} enviado: queda favorable por confirmar. Su valor no cuenta como ahorro todavía.",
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
        // El archivo de la respuesta solo lo pone una persona: si está, el organismo ya había contestado sin resolver.
        if (dp.RespuestaArchivoId is not null)
            ServicioDp.RecuperarSinFondo(c, dp, timeline, 0);

        var porque = evento switch
        {
            TipoEventoTimeline.DpRevertidoPago => "se registró un pago: lo pagado no cuenta como ahorro",
            TipoEventoTimeline.DpRevertidoTraslado => "el organismo aceptó el cambio de contraventor: no cuenta como ahorro",
            _ => "el comparendo volvió a aparecer en la fuente",
        };
        timeline.Agregar(c, evento,
            $"El DP {dp.Radicado} estaba {estaba}, pero {porque}. Vuelve a esperar la respuesta {(dp.RespuestaSentido is null ? "del organismo" : "de fondo del organismo")}.",
            actor, relacionadoTipo: "derecho_peticion", relacionadoId: dp.Id);
        return true;
    }
}

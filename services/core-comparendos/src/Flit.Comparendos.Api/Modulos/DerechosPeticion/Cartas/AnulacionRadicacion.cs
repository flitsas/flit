using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>
/// DP 2.0: cuándo se puede anular una radicación que una persona registró mal, en la carta y en la insistencia. La ficha (para ofrecerlo) y
/// la acción preguntan aquí, así que el botón no ofrece lo que va a fallar.
/// <list type="bullet">
/// <item>No se puede si el organismo contestó, aunque nadie haya registrado todavía su correo: eso prueba que la recibió.</item>
/// <item>No se puede con un favorable confirmado: anularla se lo llevaría, y anular una confirmación pide su propio permiso.</item>
/// <item>Sí se puede si un comparendo solo dejó de aparecer en la fuente: eso no es una respuesta del organismo.</item>
/// </list>
/// </summary>
public sealed class AnulacionRadicacion(ComparendosDb db, Timeline timeline)
{
    /// <param name="dps">Todos los de la carta.</param>
    /// <returns>Por qué no se puede; null = se puede.</returns>
    internal async Task<ReglaException?> ImpedimentoAsync(CartaDp carta, IReadOnlyCollection<DerechoPeticion> dps, CancellationToken ct)
    {
        if (!EstadosCarta.RadicadaAMano(carta))
            return ReglaException.Conflicto("RADICACION_NO_ANULABLE", "Solo se anula la radicación que registró una persona, mientras la carta esté enviada.");
        if (dps.Any(Confirmado))
            return ReglaException.Conflicto("CARTA_CON_RESPUESTA", "Esta carta ya tiene un favorable confirmado. Anula primero la confirmación.");
        if (dps.Any(EstadosCarta.Contestado))
            return ReglaException.Conflicto("CARTA_CON_RESPUESTA", "Esta carta ya tiene una respuesta registrada. Si está mal, anula primero la respuesta.");
        if (await db.CartaDpInsistencias.AnyAsync(i => i.TenantId == carta.TenantId && i.CartaId == carta.Id && i.Estado != EstadoCartaDp.Descartada, ct).ConfigureAwait(false))
            return ReglaException.Conflicto("CARTA_CON_INSISTENCIA", "Ya se insistió sobre esta carta con esa radicación: no se puede anular.");
        return await Recibidos(carta, dps).AnyAsync(m => m.Clasificacion != ClasificacionCorreo.AcuseEntrega, ct).ConfigureAwait(false) ? CartaConCorreo() : null;
    }

    /// <param name="suyos">Los comparendos por los que se insistió, no todos los de la carta.</param>
    /// <returns>Por qué no se puede; null = se puede.</returns>
    internal async Task<ReglaException?> ImpedimentoAsync(CartaDpInsistencia i, IReadOnlyCollection<DerechoPeticion> suyos, CancellationToken ct)
    {
        if (!EstadosCarta.RadicadaAMano(i))
            return ReglaException.Conflicto("RADICACION_NO_ANULABLE", "Solo se anula la radicación que registró una persona, mientras la insistencia esté enviada.");
        // Solo se insiste por lo que espera respuesta: si está confirmado, se confirmó después.
        if (suyos.Any(Confirmado))
            return ReglaException.Conflicto("INSISTENCIA_CON_RESPUESTA", "Un comparendo de esta insistencia ya tiene su favorable confirmado. Anula primero la confirmación.");
        if (suyos.Any(d => ContestadoDespues(i, d)))
            return ReglaException.Conflicto("INSISTENCIA_CON_RESPUESTA", "Ya hay una respuesta registrada después de esta insistencia. Si está mal, anula primero la respuesta.");
        if (await EstadosInsistencia.HayOtraDespuesAsync(db, i, ct).ConfigureAwait(false))
            return ReglaException.Conflicto("INSISTENCIA_CON_OTRA", "Ya se insistió otra vez con esa radicación: no se puede anular.");
        return await EscribieronAsync(i, ct).ConfigureAwait(false) ? InsistenciaConCorreo() : null;
    }

    /// <summary>Los correos que se le asociaron a la carta o a alguno de sus comparendos, también los avisos del servidor de correo.</summary>
    internal IQueryable<CorreoEntrante> Recibidos(CartaDp carta, IEnumerable<DerechoPeticion> dps)
    {
        var suyos = dps.Select(d => d.Id).ToList();
        return db.CorreosEntrantes.Where(m => m.TenantId == carta.TenantId && (m.CartaId == carta.Id || (m.DerechoPeticionId != null && suyos.Contains(m.DerechoPeticionId.Value))));
    }

    /// <summary>Hay un correo del organismo sobre esta insistencia. Los avisos del servidor de correo no cuentan: no prueban que la recibió.</summary>
    internal Task<bool> EscribieronAsync(CartaDpInsistencia i, CancellationToken ct) =>
        db.CorreosEntrantes.AnyAsync(m => m.TenantId == i.TenantId && m.CartaInsistenciaId == i.Id && m.Clasificacion != ClasificacionCorreo.AcuseEntrega, ct);

    internal static ReglaException CartaConCorreo() => ReglaException.Conflicto("CARTA_CON_RESPUESTA",
        "Hay un correo del organismo asociado a esta carta: puede que sí la haya recibido. Si no es de esta carta, quítale la asociación y vuelve a intentarlo.");

    internal static ReglaException InsistenciaConCorreo() => ReglaException.Conflicto("INSISTENCIA_CON_RESPUESTA",
        "Hay un correo del organismo asociado a esta insistencia: puede que sí la haya recibido. Si no es de esta insistencia, quítale la asociación y vuelve a intentarlo.");

    private static bool Confirmado(DerechoPeticion dp) => dp.ConfirmadaEn is not null;

    /// <summary>
    /// Alguien registró una respuesta del organismo después de insistir. La respuesta sin fondo que el comparendo ya traía no contesta la
    /// insistencia, y que deje de aparecer en la fuente tampoco: eso cambia la fecha de la respuesta, pero conserva el documento de antes.
    /// </summary>
    private bool ContestadoDespues(CartaDpInsistencia i, DerechoPeticion dp) =>
        dp.RespuestaRegistradaEn >= i.CreadoEn && EstadosCarta.Contestado(dp)
        && (dp.RespuestaOrigen == OrigenRespuestaOt.Operador || timeline.RespuestasSinAnular(dp).Any(r => r?.En >= i.CreadoEn));
}

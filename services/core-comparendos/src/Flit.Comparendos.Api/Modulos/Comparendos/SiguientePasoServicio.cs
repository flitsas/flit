using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Operacion;
using Flit.Comparendos.Domain.Plazos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Comparendos;

/// <summary>
/// Frente 4: arma los hechos de un comparendo para el <see cref="CalculadorSiguientePaso"/> y resuelve, en lote, qué
/// comparendos tienen un correo del organismo listo para confirmar. El detalle y la bandeja pasan por aquí: nunca dicen
/// cosas distintas.
/// </summary>
public static class SiguientePasoServicio
{
    /// <summary>Datos del DP que la bandeja ya trae en su consulta (el detalle los toma de la entidad).</summary>
    public sealed record DatosDp(EstadoDp Estado, OrigenRespuestaOt? RespuestaOrigen, SentidoRespuestaOt? RespuestaSentido, DateOnly? FechaLimiteRespuestaOt);

    /// <summary>El conductor, ya resuelto: la bandeja no carga la relación, así que se proyecta en su consulta.</summary>
    public sealed record DatosConductor(bool Existe, string? Correo);

    public static PasoSugerido Calcular(Comparendo c, SituacionLegal s, DatosDp? dp, DatosConductor conductor, DateOnly? fechaPago, bool correoConfirmable, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(conductor);
        var hechos = new HechosSiguientePaso(
            c.Activo, c.Pagado, fechaPago, c.EnCobroCoactivo, s,
            conductor.Existe, !string.IsNullOrWhiteSpace(conductor.Correo), c.NotificadoFisicamente,
            c.EstadoNotificacionConductor, c.EstadoCambioContraventor,
            dp is null ? null : new HechosDp(dp.Estado, dp.RespuestaSentido, ServicioDp.AdmiteRespuesta(dp.Estado, dp.RespuestaOrigen), dp.FechaLimiteRespuestaOt),
            correoConfirmable);
        return CalculadorSiguientePaso.Calcular(hechos, hoy);
    }

    /// <summary>
    /// Ids (de entre los dados) con un correo asociado a su DP, de la misma empresa, con adjunto y que sea la respuesta del
    /// organismo: «respuesta de fondo», u «otro» con un sentido sugerido (misma regla que <c>puedeConfirmarDesdeCorreo</c>
    /// de lib/buzon.ts). DP 2.0: si el correo solo dice de qué carta es, cuenta para todos sus comparendos. El correo cuyo PDF ya quedó
    /// registrado en alguno de los comparendos de la carta no cuenta: ya lo revisó una persona.
    /// Una sola consulta por lote, sin N+1; siempre cruzada con la empresa del comparendo.
    /// </summary>
    public static async Task<HashSet<Guid>> ConConfirmableAsync(ComparendosDb db, IReadOnlyCollection<Guid> comparendoIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(comparendoIds);
        if (comparendoIds.Count == 0)
            return [];
        var ids = await (from k in db.CorreosEntrantes.AsNoTracking()
                         from d in db.DerechosPeticion.AsNoTracking()
                         join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
                         where comparendoIds.Contains(d.ComparendoId)
                             && k.TenantId == c.TenantId && d.TenantId == c.TenantId
                             && (k.DerechoPeticionId == d.Id || (k.DerechoPeticionId == null && k.CartaId != null && k.CartaId == d.CartaId))
                             && k.Estado == EstadoCorreoEntrante.Asociado
                             && (k.Clasificacion == ClasificacionCorreo.RespuestaFondo
                                 || (k.Clasificacion == ClasificacionCorreo.Otro
                                     && (k.SentidoSugerido == SentidoRespuestaOt.Favorable || k.SentidoSugerido == SentidoRespuestaOt.Desfavorable || k.SentidoSugerido == SentidoRespuestaOt.SinFondo)))
                             && db.CorreoEntranteAdjuntos.Any(a => a.CorreoId == k.Id)
                             && !db.CorreoEntranteAdjuntos.Any(a => a.CorreoId == k.Id
                                 && db.DerechosPeticion.Any(o => (o.Id == d.Id || (o.CartaId != null && o.CartaId == d.CartaId)) && o.RespuestaArchivoId == a.ArchivoId))
                         select c.Id).Distinct().ToListAsync(ct).ConfigureAwait(false);
        return [.. ids];
    }
}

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
    /// Ids (de entre los dados) con un correo asociado a su DP, de la misma empresa, con adjunto y que sea una respuesta del
    /// organismo <see cref="SinRegistrar">sin registrar</see> (misma regla que <c>puedeConfirmarDesdeCorreo</c> de lib/buzon.ts).
    /// DP 2.0: si el correo solo dice de qué carta es, cuenta para todos sus comparendos.
    /// Dos consultas por lote, sin N+1; siempre cruzadas con la empresa del comparendo.
    /// </summary>
    public static async Task<HashSet<Guid>> ConConfirmableAsync(ComparendosDb db, IReadOnlyCollection<Guid> comparendoIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(comparendoIds);
        if (comparendoIds.Count == 0)
            return [];
        var dps = await (from d in db.DerechosPeticion.AsNoTracking()
                         join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
                         where comparendoIds.Contains(d.ComparendoId) && d.TenantId == c.TenantId
                         select new { d.Id, d.CartaId, d.ComparendoId, d.TenantId }).ToListAsync(ct).ConfigureAwait(false);
        if (dps.Count == 0)
            return [];
        // Con los ids ya leídos entra por los índices del correo. En una sola consulta, Postgres revisa todos los correos de la empresa.
        var (suyos, cartas) = (dps.Select(d => d.Id).ToList(), dps.Where(d => d.CartaId != null).Select(d => d.CartaId!.Value).Distinct().ToList());
        var correos = await SinRegistrar(db)
            .Where(k => ((k.DerechoPeticionId != null && suyos.Contains(k.DerechoPeticionId.Value)) || (k.CartaId != null && cartas.Contains(k.CartaId.Value)))
                && db.CorreoEntranteAdjuntos.Any(a => a.CorreoId == k.Id))
            .Select(k => new { k.TenantId, k.DerechoPeticionId, k.CartaId }).Distinct().ToListAsync(ct).ConfigureAwait(false);
        var deUno = correos.Where(k => k.DerechoPeticionId != null).Select(k => (k.TenantId, k.DerechoPeticionId)).ToHashSet();
        var deCarta = correos.Where(k => k.DerechoPeticionId == null).Select(k => (k.TenantId, k.CartaId)).ToHashSet();
        return [.. dps.Where(d => deUno.Contains((d.TenantId, d.Id)) || (d.CartaId != null && deCarta.Contains((d.TenantId, d.CartaId)))).Select(d => d.ComparendoId)];
    }

    /// <summary>
    /// Los correos asociados que son la respuesta del organismo («respuesta de fondo», u «otro» con un sentido sugerido) y que nadie ha
    /// registrado. Es la misma regla para el siguiente paso, la lista de cartas y el freno de la insistencia.
    /// </summary>
    /// <remarks>
    /// Con PDF, queda registrado cuando una persona registra una respuesta con ese archivo en su derecho de petición o en otro de la misma
    /// carta, aunque después la reemplace otra; si la anula, hay que volver a leerlo. Sin PDF (contestaron en el cuerpo), cuando registra una
    /// respuesta después de que el correo se asoció.
    /// </remarks>
    internal static IQueryable<CorreoEntrante> SinRegistrar(ComparendosDb db) =>
        db.CorreosEntrantes.AsNoTracking().Where(k => k.Estado == EstadoCorreoEntrante.Asociado
            && (k.Clasificacion == ClasificacionCorreo.RespuestaFondo
                || (k.Clasificacion == ClasificacionCorreo.Otro
                    && (k.SentidoSugerido == SentidoRespuestaOt.Favorable || k.SentidoSugerido == SentidoRespuestaOt.Desfavorable || k.SentidoSugerido == SentidoRespuestaOt.SinFondo)))
            // El suyo y los de su carta se buscan por separado, cada uno por su índice. En un solo «o», Postgres cruza cada correo con todos
            // los derechos de petición de la empresa.
            && !db.DerechosPeticion.Where(d => d.TenantId == k.TenantId && d.Id == k.DerechoPeticionId)
                .Concat(db.DerechosPeticion.Where(d => d.TenantId == k.TenantId && d.CartaId != null && d.CartaId == k.CartaId))
                .Any(d => db.CorreoEntranteAdjuntos.Any(a => a.CorreoId == k.Id)
                    ? db.CorreoEntranteAdjuntos.Any(a => a.CorreoId == k.Id && (d.RespuestaArchivoId == a.ArchivoId
                        // Lo que anota ServicioDp.AplicarRespuesta, y lo que anota ServicioDp.AnularRespuestaAsync.
                        || db.Timeline.Any(r => r.ComparendoId == d.ComparendoId && r.RelacionadoId == d.Id && r.Tipo == TipoEventoTimeline.DpRespuestaRegistrada
                            && EF.Functions.JsonContains(r.Datos!, "{\"archivoId\":\"" + a.ArchivoId.ToString() + "\"}")
                            && !db.Timeline.Any(x => x.ComparendoId == d.ComparendoId && x.RelacionadoId == d.Id && x.Tipo == TipoEventoTimeline.DpRespuestaAnulada && x.OcurridoEn >= r.OcurridoEn
                                && EF.Functions.JsonContains(x.Datos!, "{\"anterior\":{\"archivoId\":\"" + a.ArchivoId.ToString() + "\"}}")))))
                    : d.RespuestaOrigen == OrigenRespuestaOt.Operador && d.RespuestaRegistradaEn > k.AsociadoEn));

    /// <summary>
    /// Los que pueden ser una respuesta. No lo son los avisos del servidor de correo ni los acuses de radicación; pero «se remite respuesta al
    /// radicado…» también llega como acuse, así que con un PDF, o un enlace al PDF, solo cuenta como acuse si al leerlo lo era.
    /// </summary>
    internal static IQueryable<CorreoEntrante> PuedenResponder(ComparendosDb db, IQueryable<CorreoEntrante> correos) => correos.AsNoTracking()
        .Where(c => c.Clasificacion != ClasificacionCorreo.AcuseEntrega && (c.Clasificacion != ClasificacionCorreo.AcuseRadicacion
            || (!EF.Functions.JsonContains(c.DatosExtraidos, "{\"lectura\":{\"tipo\":\"AcuseRadicacion\"}}")
                && (db.CorreoEntranteAdjuntos.Any(a => a.CorreoId == c.Id)
                    || (EF.Functions.JsonExists(c.DatosExtraidos, "hostDescarga") && !EF.Functions.JsonContains(c.DatosExtraidos, "{\"hostDescarga\":null}"))))));

    /// <summary>Los asociados que FLIT no reconoció como respuesta y podrían serlo. Mientras haya uno, la insistencia automática no sale.</summary>
    internal static IQueryable<CorreoEntrante> SinReconocer(ComparendosDb db) => PuedenResponder(db, db.CorreosEntrantes).Where(k => k.Estado == EstadoCorreoEntrante.Asociado
        && (k.Clasificacion == ClasificacionCorreo.Otro || k.Clasificacion == ClasificacionCorreo.SinClasificar || k.Clasificacion == ClasificacionCorreo.AcuseRadicacion));

    /// <summary>
    /// De los <see cref="SinReconocer">no reconocidos</see>, los que nadie ha leído todavía. Se da por leído cuando, después de que el correo se
    /// asoció, una persona registra una respuesta de esa carta o decide insistir. Solo avisa: a diferencia de <see cref="SinRegistrar"/>, no
    /// impide insistir a mano.
    /// </summary>
    internal static IQueryable<CorreoEntrante> PorLeer(ComparendosDb db) => SinReconocer(db).Where(k => k.CartaId != null
        && !db.DerechosPeticion.Any(d => d.TenantId == k.TenantId && d.CartaId == k.CartaId && d.RespuestaOrigen == OrigenRespuestaOt.Operador && d.RespuestaRegistradaEn > k.AsociadoEn)
        && !db.CartaDpInsistencias.Any(i => i.TenantId == k.TenantId && i.CartaId == k.CartaId && !i.EnvioAutomatico && i.Estado != EstadoCartaDp.Descartada && i.CreadoEn > k.AsociadoEn));
}

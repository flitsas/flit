using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>La respuesta del organismo: registrarla y anularla.</summary>
public sealed partial class ServicioDp
{
    /// <summary>
    /// Respuesta del OT (HU #13490): radicado del OT, fecha, sentido y PDF obligatorios (S-24); una vez registrada por una
    /// persona no se edita [Excel J10]: solo un administrador la anula, con motivo (HU #15207, <see cref="AnularRespuesta"/>).
    /// Frente 2 (HU #15031): sí reemplaza a la respuesta automática por desaparición (por confirmar o confirmada), que nunca
    /// es la respuesta del organismo. DP 2.0: «sin respuesta de fondo» deja el DP esperando y también se reemplaza cuando llega otra.
    /// </summary>
    /// <param name="archivoId">Un PDF ya guardado, de la misma empresa: el que subió una persona (<see cref="SubirRespuestaAsync"/>) o el adjunto del correo del organismo (Épica #14915).</param>
    public async Task RegistrarRespuestaAsync(Comparendo c, DerechoPeticion dp, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido, Guid archivoId, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(dp);
        ValidarRespuesta(dp, radicadoOt, fecha, sentido, await RadicadoDesdeAsync(dp, ct).ConfigureAwait(false));
        await ExigirPdfAsync(c.TenantId, archivoId, ct).ConfigureAwait(false);
        AplicarRespuesta(c, dp, radicadoOt, fecha, sentido, archivoId, actor);
    }

    /// <summary>
    /// Sube el PDF de la respuesta y devuelve su id. Va antes de tomar candados: el almacén puede tardar un minuto, y mientras tanto nadie
    /// más podría tocar el comparendo. Revisa primero lo demás, porque un PDF subido no se puede borrar.
    /// </summary>
    internal async Task<Guid> SubirRespuestaAsync(Guid tenantId, Guid comparendoId, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido, IFormFile? pdf, Actor actor, CancellationToken ct)
    {
        var dp = await db.DerechosPeticion.AsNoTracking().FirstOrDefaultAsync(d => d.ComparendoId == comparendoId && d.TenantId == tenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El derecho de petición");
        ValidarRespuesta(dp, radicadoOt, fecha, sentido, await RadicadoDesdeAsync(dp, ct).ConfigureAwait(false));
        if (pdf is null)
            throw new ReglaException("PDF_REQUERIDO", "Adjunta el PDF de la respuesta del organismo.");
        var archivoId = await archivos.SubirAsync(tenantId, "respuesta_ot", pdf, ["application/pdf"], ct, actor.UsuarioId).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return archivoId;
    }

    /// <summary>El archivo ya guardado es un PDF de esa empresa.</summary>
    internal async Task ExigirPdfAsync(Guid tenantId, Guid archivoId, CancellationToken ct)
    {
        var archivo = await db.Archivos.AsNoTracking().Where(a => a.Id == archivoId).Select(a => new { a.TenantId, a.ContentType }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (archivo is null || archivo.TenantId != tenantId)
            throw new ReglaException("PDF_REQUERIDO", "El PDF de la respuesta no está disponible para este comparendo.");
        if (!string.Equals(archivo.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
            throw new ReglaException("PDF_REQUERIDO", "La respuesta del organismo debe ser un PDF.");
    }

    /// <summary>
    /// Desde cuándo pudo contestar el organismo: la fecha de la carta. La del comparendo se mueve al insistir, y la respuesta a la carta
    /// original puede ser de antes.
    /// </summary>
    private async Task<DateOnly?> RadicadoDesdeAsync(DerechoPeticion dp, CancellationToken ct) =>
        (dp.CartaId is { } carta ? await db.CartasDp.AsNoTracking().Where(x => x.Id == carta && x.TenantId == dp.TenantId).Select(x => x.FechaRadicacion).FirstOrDefaultAsync(ct).ConfigureAwait(false) : null)
        ?? dp.FechaRadicacion;

    /// <summary>Se puede registrar la respuesta del organismo: DP enviado, o respondido solo por la regla automática.</summary>
    public static bool PuedeRegistrarRespuesta(DerechoPeticion dp)
    {
        ArgumentNullException.ThrowIfNull(dp);
        return AdmiteRespuesta(dp.Estado, dp.RespuestaOrigen);
    }

    /// <summary>La misma regla sobre los dos campos que la deciden (la bandeja no carga el DP entero).</summary>
    public static bool AdmiteRespuesta(EstadoDp estado, OrigenRespuestaOt? origen) =>
        estado == EstadoDp.Enviado || (estado == EstadoDp.Respondido && origen == OrigenRespuestaOt.AutomaticaDesaparicion);

    /// <summary>El único mensaje del sentido, venga del formulario, de la carta o del buzón.</summary>
    internal static ReglaException SentidoInvalido() => new("SENTIDO_INVALIDO", "El sentido es Favorable, Desfavorable o Sin respuesta de fondo.");

    /// <param name="desde">Cuándo se radicó: antes de ese día no pudo contestar.</param>
    internal void ValidarRespuesta(DerechoPeticion dp, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido, DateOnly? desde)
    {
        if (sentido is not (SentidoRespuestaOt.Favorable or SentidoRespuestaOt.Desfavorable or SentidoRespuestaOt.SinFondo))
            throw SentidoInvalido();
        if (dp.Estado == EstadoDp.Respondido && !RespuestaAutomaticaDp.EsAutomatica(dp))
            throw ReglaException.Conflicto("RESPUESTA_REGISTRADA", "La respuesta del organismo ya está registrada y no se puede modificar.");
        if (!PuedeRegistrarRespuesta(dp))
            throw ReglaException.Conflicto("DP_NO_ENVIADO", "El derecho de petición todavía no fue enviado al organismo.");
        if (string.IsNullOrWhiteSpace(radicadoOt) || radicadoOt.Trim().Length > 60)
            throw new ReglaException("RADICADO_OT_REQUERIDO", "Escribe el radicado de la respuesta del organismo (hasta 60 caracteres).");
        if (fecha > reloj.Hoy || (desde is { } d && fecha < d))
            throw new ReglaException("FECHA_INVALIDA", "La fecha de respuesta debe estar entre la radicación y hoy.");
    }

    internal void AplicarRespuesta(Comparendo c, DerechoPeticion dp, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido, Guid archivoId, Actor actor)
    {
        var reemplaza = RespuestaAutomaticaDp.EsAutomatica(dp) ? " Reemplaza a la respuesta automática por desaparición."
            : dp.RespuestaSentido == SentidoRespuestaOt.SinFondo ? $" Reemplaza a la anterior, que no resolvía de fondo (radicado {dp.RespuestaRadicadoOt}, {dp.RespuestaFecha:yyyy-MM-dd})." : string.Empty;
        // Sin fondo no cierra: el organismo sigue debiendo la respuesta y el plazo no se mueve.
        var sinFondo = sentido == SentidoRespuestaOt.SinFondo;
        dp.RespuestaArchivoId = archivoId;
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRadicadoOt, dp.RespuestaFecha) = (sinFondo ? EstadoDp.Enviado : EstadoDp.Respondido, sentido, OrigenRespuestaOt.Operador, radicadoOt.Trim(), fecha);
        (dp.RespuestaRegistradaPor, dp.RespuestaRegistradaEn) = (actor.UsuarioId, reloj.Ahora);
        (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
        c.EstadoGestion = EstadoGestion.RespuestaOt;
        timeline.Agregar(c, TipoEventoTimeline.DpRespuestaRegistrada,
            $"Respuesta del organismo al DP {dp.Radicado}: {EnTexto(sentido)} (radicado {radicadoOt.Trim()}, {fecha:yyyy-MM-dd})."
            + reemplaza + (sinFondo ? " Sigue esperando la respuesta de fondo." : string.Empty),
            actor, new RespuestaAnotada(sentido.ToString(), fecha, radicadoOt.Trim(), archivoId), "derecho_peticion", dp.Id);
    }

    /// <summary>Vuelve a la respuesta sin fondo que otra había reemplazado: el organismo sí contestó, aunque no resolvió. Si no era de esas, no hace nada.</summary>
    /// <param name="cual">0 = la última registrada; 1 = la de antes.</param>
    internal static void RecuperarSinFondo(Comparendo c, DerechoPeticion dp, Timeline timeline, int cual)
    {
        var registradas = timeline.RespuestasSinAnular(dp);
        if (registradas.Count <= cual || registradas[cual] is not { Respuesta: { Sentido: nameof(SentidoRespuestaOt.SinFondo) } r } anterior)
            return;
        (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRadicadoOt, dp.RespuestaFecha, dp.RespuestaArchivoId) = (SentidoRespuestaOt.SinFondo, OrigenRespuestaOt.Operador, r.RadicadoOt, r.Fecha, r.ArchivoId);
        (dp.RespuestaRegistradaEn, dp.RespuestaRegistradaPor) = (anterior.En, anterior.Por);
        // Si después se insistió, lo último que pasó es la insistencia y no esa respuesta.
        c.EstadoGestion = timeline.SeInsistioDespues(dp, anterior.En) ? EstadoGestion.DpEnviado : EstadoGestion.RespuestaOt;
    }

    private static string EnTexto(SentidoRespuestaOt? sentido) => sentido switch
    {
        SentidoRespuestaOt.Favorable => "FAVORABLE",
        SentidoRespuestaOt.SinFondo => "SIN RESPUESTA DE FONDO",
        _ => "DESFAVORABLE",
    };

    /// <summary>HU #15207: hay una respuesta del organismo registrada por una persona (la única que se anula así).</summary>
    public static bool PuedeAnularRespuesta(DerechoPeticion dp)
    {
        ArgumentNullException.ThrowIfNull(dp);
        return dp.RespuestaOrigen == OrigenRespuestaOt.Operador && (dp.Estado == EstadoDp.Respondido || (dp.Estado == EstadoDp.Enviado && dp.RespuestaSentido == SentidoRespuestaOt.SinFondo));
    }

    /// <summary>HU #15207: el favorable automático quedó confirmado (por el sistema o a mano).</summary>
    public static bool PuedeAnularConfirmacion(DerechoPeticion dp)
    {
        ArgumentNullException.ThrowIfNull(dp);
        return RespuestaAutomaticaDp.EsAutomatica(dp) && dp.RespuestaSentido == SentidoRespuestaOt.Favorable && dp.ConfirmadaEn is not null;
    }

    /// <summary>
    /// HU #15207: un administrador anula la respuesta del organismo mal registrada. El DP vuelve a Enviado, con la respuesta sin
    /// fondo que esta había reemplazado, si la hubo; si el comparendo ya no aparece en ninguna fuente (y no está pagado ni
    /// trasladado) queda favorable por confirmar con el contador en 0, como si acabara de desaparecer. El PDF se conserva y el
    /// radicado del organismo no se toca. Llamar con el comparendo y el DP bloqueados; el que llama guarda.
    /// </summary>
    public async Task AnularRespuestaAsync(Comparendo c, DerechoPeticion dp, string motivo, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(dp);
        if (!PuedeAnularRespuesta(dp))
            throw ReglaException.Conflicto("NADA_QUE_ANULAR", "El derecho de petición no tiene una respuesta del organismo registrada para anular.");

        var anterior = new
        {
            estado = dp.Estado.ToString(), sentido = dp.RespuestaSentido?.ToString(), origen = dp.RespuestaOrigen?.ToString(),
            radicadoOt = dp.RespuestaRadicadoOt, fecha = dp.RespuestaFecha, archivoId = dp.RespuestaArchivoId,
            registradaEn = dp.RespuestaRegistradaEn, registradaPor = dp.RespuestaRegistradaPor,
        };
        var sentido = EnTexto(dp.RespuestaSentido);
        dp.Estado = EstadoDp.Enviado;
        (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRadicadoOt, dp.RespuestaFecha, dp.RespuestaArchivoId) = (null, null, null, null, null);
        (dp.RespuestaRegistradaEn, dp.RespuestaRegistradaPor) = (null, null);
        (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
        c.EstadoGestion = EstadoGestion.DpEnviado;
        RecuperarSinFondo(c, dp, timeline, 1);

        auditoria.Registrar(c.TenantId, "derecho_peticion", dp.Id, "anular_respuesta",
            new CambioCampo("estado", anterior.estado, EstadoDp.Enviado.ToString()), new CambioCampo("respuestaSentido", anterior.sentido, dp.RespuestaSentido?.ToString()),
            new CambioCampo("respuestaOrigen", anterior.origen, dp.RespuestaOrigen?.ToString()), new CambioCampo("respuestaRadicadoOt", anterior.radicadoOt, dp.RespuestaRadicadoOt),
            new CambioCampo("respuestaFecha", anterior.fecha, dp.RespuestaFecha), new CambioCampo("respuestaArchivoId", anterior.archivoId, dp.RespuestaArchivoId),
            new CambioCampo("respuestaRegistradaEn", anterior.registradaEn, dp.RespuestaRegistradaEn), new CambioCampo("respuestaRegistradaPor", anterior.registradaPor, dp.RespuestaRegistradaPor),
            new CambioCampo("motivo", null, motivo));
        timeline.Agregar(c, TipoEventoTimeline.DpRespuestaAnulada,
            $"Se anuló la respuesta del organismo al DP {dp.Radicado} ({sentido}, radicado {anterior.radicadoOt}, {anterior.fecha:yyyy-MM-dd}): {motivo}. "
            + (dp.RespuestaSentido is null ? "Vuelve a esperar la respuesta del organismo." : $"Vuelve a la anterior, que no resolvía de fondo (radicado {dp.RespuestaRadicadoOt}, {dp.RespuestaFecha:yyyy-MM-dd})."),
            actor, new { motivo, anterior }, "derecho_peticion", dp.Id);

        await RetomarDesaparicionAsync(c, dp, ct).ConfigureAwait(false);
    }

    /// <summary>Si ya no aparece en ninguna fuente, la regla automática lo habría dejado favorable por confirmar: se retoma desde cero.</summary>
    private async Task RetomarDesaparicionAsync(Comparendo c, DerechoPeticion dp, CancellationToken ct)
    {
        // FOR SHARE (JULES): si la reconciliación lo está marcando presente, se espera a que termine y se lee lo nuevo.
        var fuentes = await db.Database.SqlQuery<bool>($"""
            SELECT f.presente AS "Value" FROM comparendos.comparendo_fuente f
            WHERE f.comparendo_id = {c.Id} AND f.tenant_id = {c.TenantId} FOR SHARE
            """).ToListAsync(ct).ConfigureAwait(false);
        if (fuentes.Count > 0 && !fuentes.Contains(true)
            && !RespuestaAutomaticaDp.ImpideFavorable(c, await db.Pagos.AnyAsync(p => p.ComparendoId == c.Id, ct).ConfigureAwait(false)))
            RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, reloj.Hoy, reloj.Ahora, timeline);
    }

    /// <summary>
    /// HU #15207: un administrador anula la confirmación del favorable automático. Vuelve a favorable por confirmar y el
    /// conteo arranca ahora (<c>RespuestaRegistradaEn</c>): si no, el confirmador lo reconfirmaría con las consultas viejas.
    /// </summary>
    public void AnularConfirmacion(Comparendo c, DerechoPeticion dp, string motivo, Actor actor)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(dp);
        if (!PuedeAnularConfirmacion(dp))
            throw ReglaException.Conflicto("NADA_QUE_ANULAR", "El derecho de petición no tiene un favorable confirmado para anular.");

        var anterior = new
        {
            sentido = dp.RespuestaSentido?.ToString(), confirmadaEn = dp.ConfirmadaEn, confirmadaPor = dp.ConfirmadaPor,
            confirmacionMotivo = dp.ConfirmacionMotivo, registradaEn = dp.RespuestaRegistradaEn,
        };
        var ahora = reloj.Ahora;
        dp.RespuestaSentido = SentidoRespuestaOt.FavorablePorConfirmar;
        (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
        dp.RespuestaRegistradaEn = ahora;

        auditoria.Registrar(c.TenantId, "derecho_peticion", dp.Id, "anular_confirmacion",
            new CambioCampo("respuestaSentido", anterior.sentido, nameof(SentidoRespuestaOt.FavorablePorConfirmar)),
            new CambioCampo("confirmadaEn", anterior.confirmadaEn, null), new CambioCampo("confirmadaPor", anterior.confirmadaPor, null),
            new CambioCampo("confirmacionMotivo", anterior.confirmacionMotivo, null), new CambioCampo("respuestaRegistradaEn", anterior.registradaEn, ahora),
            new CambioCampo("motivo", null, motivo));
        timeline.Agregar(c, TipoEventoTimeline.DpConfirmacionAnulada,
            $"Se anuló la confirmación del favorable del DP {dp.Radicado}: {motivo}. Vuelve a favorable por confirmar y el conteo de consultas empieza de nuevo. Su valor no cuenta como ahorro todavía.",
            actor, new { motivo, anterior }, "derecho_peticion", dp.Id);
    }
}

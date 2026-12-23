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
    /// es la respuesta del organismo.
    /// </summary>
    public async Task RegistrarRespuestaAsync(Comparendo c, DerechoPeticion dp, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido, IFormFile? pdf, Actor actor, CancellationToken ct)
    {
        ValidarRespuesta(c, dp, radicadoOt, fecha, sentido);
        if (pdf is null)
            throw new ReglaException("PDF_REQUERIDO", "Adjunta el PDF de la respuesta del organismo.");
        var archivoId = await archivos.SubirAsync(c.TenantId, "respuesta_ot", pdf, ["application/pdf"], ct, actor.UsuarioId).ConfigureAwait(false);
        AplicarRespuesta(c, dp, radicadoOt, fecha, sentido, archivoId, actor);
    }

    /// <summary>
    /// Épica #14915 (para la asociación por correo): la misma respuesta, pero con un PDF ya guardado (el adjunto del correo
    /// del organismo). El archivo debe ser un PDF de la misma empresa del comparendo; mismas validaciones y reglas.
    /// </summary>
    public async Task RegistrarRespuestaAsync(Comparendo c, DerechoPeticion dp, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido, Guid archivoId, Actor actor, CancellationToken ct)
    {
        ValidarRespuesta(c, dp, radicadoOt, fecha, sentido);
        var archivo = await db.Archivos.AsNoTracking().Where(a => a.Id == archivoId).Select(a => new { a.TenantId, a.ContentType }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (archivo is null || archivo.TenantId != c.TenantId)
            throw new ReglaException("PDF_REQUERIDO", "El PDF de la respuesta no está disponible para este comparendo.");
        if (!string.Equals(archivo.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
            throw new ReglaException("PDF_REQUERIDO", "La respuesta del organismo debe ser un PDF.");
        AplicarRespuesta(c, dp, radicadoOt, fecha, sentido, archivoId, actor);
    }

    /// <summary>Se puede registrar la respuesta del organismo: DP enviado, o respondido solo por la regla automática.</summary>
    public static bool PuedeRegistrarRespuesta(DerechoPeticion dp)
    {
        ArgumentNullException.ThrowIfNull(dp);
        return AdmiteRespuesta(dp.Estado, dp.RespuestaOrigen);
    }

    /// <summary>La misma regla sobre los dos campos que la deciden (la bandeja no carga el DP entero).</summary>
    public static bool AdmiteRespuesta(EstadoDp estado, OrigenRespuestaOt? origen) =>
        estado == EstadoDp.Enviado || (estado == EstadoDp.Respondido && origen == OrigenRespuestaOt.AutomaticaDesaparicion);

    private void ValidarRespuesta(Comparendo c, DerechoPeticion dp, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(dp);
        if (sentido is not (SentidoRespuestaOt.Favorable or SentidoRespuestaOt.Desfavorable))
            throw new ReglaException("SENTIDO_INVALIDO", "El sentido es Favorable o Desfavorable.");
        if (!RespuestaAutomaticaDp.EsAutomatica(dp) && (dp.RespuestaSentido is not null || dp.Estado == EstadoDp.Respondido))
            throw ReglaException.Conflicto("RESPUESTA_REGISTRADA", "La respuesta del organismo ya está registrada y no se puede modificar.");
        if (!PuedeRegistrarRespuesta(dp))
            throw ReglaException.Conflicto("DP_NO_ENVIADO", "El derecho de petición todavía no fue enviado al organismo.");
        if (string.IsNullOrWhiteSpace(radicadoOt) || radicadoOt.Trim().Length > 60)
            throw new ReglaException("RADICADO_OT_REQUERIDO", "Escribe el radicado de la respuesta del organismo (hasta 60 caracteres).");
        if (fecha > reloj.Hoy || (dp.FechaRadicacion is { } r && fecha < r))
            throw new ReglaException("FECHA_INVALIDA", "La fecha de respuesta debe estar entre la radicación y hoy.");
    }

    private void AplicarRespuesta(Comparendo c, DerechoPeticion dp, string radicadoOt, DateOnly fecha, SentidoRespuestaOt sentido, Guid archivoId, Actor actor)
    {
        var reemplaza = RespuestaAutomaticaDp.EsAutomatica(dp);
        dp.RespuestaArchivoId = archivoId;
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRadicadoOt, dp.RespuestaFecha) = (EstadoDp.Respondido, sentido, OrigenRespuestaOt.Operador, radicadoOt.Trim(), fecha);
        (dp.RespuestaRegistradaPor, dp.RespuestaRegistradaEn) = (actor.UsuarioId, reloj.Ahora);
        (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
        c.EstadoGestion = EstadoGestion.RespuestaOt;
        timeline.Agregar(c, TipoEventoTimeline.DpRespuestaRegistrada,
            $"Respuesta del organismo al DP {dp.Radicado}: {(sentido == SentidoRespuestaOt.Favorable ? "FAVORABLE" : "DESFAVORABLE")} (radicado {radicadoOt.Trim()}, {fecha:yyyy-MM-dd})."
            + (reemplaza ? " Reemplaza a la respuesta automática por desaparición." : string.Empty),
            actor, null, "derecho_peticion", dp.Id);
    }

    /// <summary>HU #15207: hay una respuesta del organismo registrada por una persona (la única que se anula así).</summary>
    public static bool PuedeAnularRespuesta(DerechoPeticion dp)
    {
        ArgumentNullException.ThrowIfNull(dp);
        return dp.Estado == EstadoDp.Respondido && dp.RespuestaOrigen == OrigenRespuestaOt.Operador;
    }

    /// <summary>HU #15207: el favorable automático quedó confirmado (por el sistema o a mano).</summary>
    public static bool PuedeAnularConfirmacion(DerechoPeticion dp)
    {
        ArgumentNullException.ThrowIfNull(dp);
        return RespuestaAutomaticaDp.EsAutomatica(dp) && dp.RespuestaSentido == SentidoRespuestaOt.Favorable && dp.ConfirmadaEn is not null;
    }

    /// <summary>
    /// HU #15207: un administrador anula la respuesta del organismo mal registrada. El DP vuelve a Enviado; si el comparendo
    /// ya no aparece en ninguna fuente (y no está pagado ni trasladado) queda favorable por confirmar con el contador en 0,
    /// como si acabara de desaparecer. El PDF se conserva y el radicado del organismo no se toca. Llamar con el comparendo y
    /// el DP bloqueados; el que llama guarda.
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
        dp.Estado = EstadoDp.Enviado;
        (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRadicadoOt, dp.RespuestaFecha, dp.RespuestaArchivoId) = (null, null, null, null, null);
        (dp.RespuestaRegistradaEn, dp.RespuestaRegistradaPor) = (null, null);
        (dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo) = (null, null, null);
        c.EstadoGestion = EstadoGestion.DpEnviado;

        auditoria.Registrar(c.TenantId, "derecho_peticion", dp.Id, "anular_respuesta",
            new CambioCampo("estado", anterior.estado, EstadoDp.Enviado.ToString()), new CambioCampo("respuestaSentido", anterior.sentido, null),
            new CambioCampo("respuestaOrigen", anterior.origen, null), new CambioCampo("respuestaRadicadoOt", anterior.radicadoOt, null),
            new CambioCampo("respuestaFecha", anterior.fecha, null), new CambioCampo("respuestaArchivoId", anterior.archivoId, null),
            new CambioCampo("respuestaRegistradaEn", anterior.registradaEn, null), new CambioCampo("respuestaRegistradaPor", anterior.registradaPor, null),
            new CambioCampo("motivo", null, motivo));
        var sentido = anterior.sentido == nameof(SentidoRespuestaOt.Favorable) ? "FAVORABLE" : "DESFAVORABLE";
        timeline.Agregar(c, TipoEventoTimeline.DpRespuestaAnulada,
            $"Se anuló la respuesta del organismo al DP {dp.Radicado} ({sentido}, radicado {anterior.radicadoOt}, {anterior.fecha:yyyy-MM-dd}): {motivo}. Vuelve a esperar la respuesta del organismo.",
            actor, new { motivo, anterior }, "derecho_peticion", dp.Id);

        // Si ya no aparece en ninguna fuente, la regla automática lo habría dejado por confirmar: se retoma desde cero.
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

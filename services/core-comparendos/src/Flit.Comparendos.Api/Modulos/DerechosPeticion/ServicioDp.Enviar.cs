using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>Enviar, reintentar y marcar el rebote del correo al organismo.</summary>
public sealed partial class ServicioDp
{
    /// <summary>
    /// Envía el DP (RN-142): radicado, PDF definitivo con la versión vigente, correo al OT con los anexos y el DP en
    /// ENVIANDO; pasa a ENVIADO cuando la plataforma acepta el correo (<see cref="ReaccionDp"/>). Sin representante
    /// cuando se exige: no se envía, queda en el timeline y se alerta a la empresa (RN-137).
    /// </summary>
    public async Task<DerechoPeticion> EnviarAsync(Comparendo c, Guid tipologiaId, Actor actor, Guid? loteId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(actor);
        var p = await PrepararAsync(c, tipologiaId, loteId is not null, reintento: false, ct).ConfigureAwait(false);
        if (p.Bloqueos.Count > 0)
        {
            if (p.Bloqueos.Any(b => b.Codigo == "SIN_REPRESENTANTE_LEGAL"))
                await BloqueoSinRepresentanteAsync([c], actor, ct).ConfigureAwait(false);
            throw new ReglaException(p.Bloqueos[0].Codigo, p.Bloqueos[0].Mensaje);
        }

        var radicado = await AsignarRadicadoAsync(p.Tipologia, ct).ConfigureAwait(false);
        var (pdf, versionId, _) = await DocumentoAsync(c, p, radicado, vistaPrevia: false, ct).ConfigureAwait(false);
        var documentoId = await archivos.GuardarAsync(c.TenantId, "derecho_peticion", $"{radicado}.pdf", "application/pdf", pdf, ct, actor.UsuarioId).ConfigureAwait(false);
        var dp = new DerechoPeticion
        {
            Id = Guid.CreateVersion7(),
            TenantId = c.TenantId,
            ComparendoId = c.Id,
            TipologiaId = p.Tipologia.Id,
            PlantillaVersionId = versionId,
            Radicado = radicado,
            OrganismoTransitoId = p.Organismo!.Id,
            CorreosDestino = [.. p.Organismo.CorreosRadicacion],
            RepresentanteLegalId = p.Representante?.Id,
            PeticionarioSnapshot = JsonSerializer.Serialize(new
            {
                peticionario = c.NombreInfractor,
                documento = c.NumeroDocumentoInfractor,
                representante = p.Representante?.Nombres,
                cargo = p.Representante?.Cargo,
            }, Json),
            EstadoLegalAlRadicar = p.EstadoLegal.ToString(),
            ValorAlRadicar = c.ValorTotal,
            DocumentoArchivoId = documentoId,
            LoteId = loteId,
            EnviadoPor = actor.UsuarioId ?? Guid.Empty,
            EnvioAutomatico = actor.Tipo == ActorTipo.Scheduler,
            CreadoEn = reloj.Ahora,
            CreadoPor = actor.UsuarioId,
        };
        db.DerechosPeticion.Add(dp);
        dp.ComunicacionIds = await CorreoAlOtAsync(c, dp, p, pdf, actor, ct).ConfigureAwait(false);
        dp.ComunicacionId = dp.ComunicacionIds[0];
        c.TieneDp = true;
        c.Gestionado = true;
        return dp;
    }

    /// <summary>
    /// Ronda 7 de s7 (autorizado por la coordinadora): el buzón recibió un REBOTE del correo de este DP (el organismo no lo
    /// recibió). Solo si el DP está Enviado y sin respuesta (ni automática ni de una persona): pasa a envío fallido con el
    /// evento <see cref="TipoEventoTimeline.DpEnvioFallido"/>, para que la gestora lo reintente como cualquier envío fallido.
    /// Devuelve false (y no toca nada) en cualquier otro caso. No guarda.
    /// </summary>
    /// <param name="motivo">Texto NEUTRO para el cliente (código SMTP + explicación, sin nombres de servidores).</param>
    /// <param name="recibidoEn">Cuándo llegó el rebote: si es anterior al último envío del DP (REX: un reenvío ya salió), no se toca.</param>
    public async Task<bool> MarcarReboteAsync(DerechoPeticion dp, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dp);
        if (dp.CartaId is { } cartaId)
            return await MarcarReboteAsync(dp.TenantId, cartaId, destinatario, motivo, recibidoEn, ct).ConfigureAwait(false);
        if (dp.Estado != EstadoDp.Enviado || dp.RespuestaOrigen is not null)
            return false;
        var ids = dp.ComunicacionIds;
        var ultimoEnvio = ids.Count == 0 ? null : await db.Comunicaciones.AsNoTracking().Where(x => ids.Contains(x.Id))
            .MaxAsync(x => (DateTimeOffset?)(x.EnviadoEn ?? x.CreadoEn), ct).ConfigureAwait(false);
        if (ultimoEnvio is { } ue && recibidoEn <= ue)
            return false;
        var c = await db.Comparendos.FirstAsync(x => x.Id == dp.ComparendoId, ct).ConfigureAwait(false);
        dp.Estado = EstadoDp.EnvioFallido;
        if (c.EstadoGestion == EstadoGestion.DpEnviado)
            c.EstadoGestion = EstadoGestion.SinGestion;
        timeline.Agregar(c, TipoEventoTimeline.DpEnvioFallido,
            $"El correo del DP {dp.Radicado} no le llegó al organismo ({destinatario}): {motivo}. Revisa el correo de radicación y reenvíalo.",
            Actor.Sistema, new { dp.Radicado, destinatario, origen = "rebote" }, "derecho_peticion", dp.Id);
        await ReboteEnLoteAsync(dp, motivo, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>DP 2.0: rebotó el correo de una carta. Falla entera, con todos sus comparendos. No guarda.</summary>
    internal async Task<bool> MarcarReboteAsync(Guid tenantId, Guid cartaId, string destinatario, string motivo, DateTimeOffset recibidoEn, CancellationToken ct)
    {
        if (await estadosCarta.RebotadaAsync(tenantId, cartaId, destinatario, motivo, recibidoEn, ct).ConfigureAwait(false) is not { } x)
            return false;
        foreach (var (dp, _) in x.Renglones)
            await ReboteEnLoteAsync(dp, motivo, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>GIA: el ítem del lote sigue a la ficha, igual que cuando falla el envío (ReaccionDp.ReflejarEnLoteAsync).</summary>
    private async Task ReboteEnLoteAsync(DerechoPeticion dp, string motivo, CancellationToken ct)
    {
        if (dp.LoteId is { } loteId
            && await db.LoteDpItems.FirstOrDefaultAsync(i => i.LoteId == loteId && i.DerechoPeticionId == dp.Id, ct).ConfigureAwait(false) is { Estado: EstadoItemLote.Enviado } item
            && await db.LotesDp.FirstOrDefaultAsync(l => l.Id == loteId, ct).ConfigureAwait(false) is { } lote)
        {
            (item.Estado, item.Motivo) = (EstadoItemLote.Fallido, $"El correo al OT rebotó: {motivo}");
            (lote.Enviados, lote.Fallidos) = (lote.Enviados - 1, lote.Fallidos + 1);
        }
    }

    /// <summary>Reintenta un DP con envío fallido: mismo radicado y PDF; vuelve a validar los bloqueos salvo «ya tiene DP» (S-30).</summary>
    public async Task ReintentarAsync(Comparendo c, DerechoPeticion dp, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dp);
        if (dp.Estado != EstadoDp.EnvioFallido)
            throw ReglaException.Conflicto("DP_NO_REINTENTABLE", "Solo se reintenta un derecho de petición cuyo envío falló.");
        // Este camino es el del envío de a uno: una carta con argumentos se reintenta entera, desde la carta.
        if (dp.TipologiaId is not { } tipologiaId || dp.DocumentoArchivoId is not { } documentoId)
            throw ReglaException.Conflicto("DP_NO_REINTENTABLE", "Este derecho de petición va en una carta: reinténtalo desde la carta.");
        var p = await PrepararAsync(c, tipologiaId, masivo: false, reintento: true, ct).ConfigureAwait(false);
        if (p.Bloqueos.Count > 0)
            throw new ReglaException(p.Bloqueos[0].Codigo, p.Bloqueos[0].Mensaje);
        var pdf = (await archivos.LeerAsync(documentoId, ct).ConfigureAwait(false))?.Contenido ?? throw ReglaException.NoEncontrado("El documento del DP");
        var correos = await CorreoAlOtAsync(c, dp, p, pdf, actor, ct).ConfigureAwait(false);
        // DP 2.0: los que ya existían tienen su carta; las dos filas cambian juntas.
        if (dp.CartaId is { } cartaId && await estadosCarta.AbrirAsync(dp.TenantId, cartaId, ct).ConfigureAwait(false) is { } carta)
        {
            Cartas.EstadosCarta.Enviando(carta, correos);
            return;
        }

        dp.Estado = EstadoDp.Enviando;
        dp.ComunicacionIds = correos;
        dp.ComunicacionId = correos[0];
    }

    private async Task<List<Guid>> CorreoAlOtAsync(Comparendo c, DerechoPeticion dp, PreparacionDp p, byte[] pdf, Actor actor, CancellationToken ct)
    {
        var cuerpo = await CuerpoAlOtAsync(c, p, dp.Radicado, ct).ConfigureAwait(false);
        var adjuntos = new List<AdjuntoCorreo> { new($"{dp.Radicado}.pdf", "application/pdf", pdf, dp.DocumentoArchivoId) };
        foreach (var (nombre, archivoId) in p.Anexos)
        {
            if (await archivos.LeerAsync(archivoId, ct).ConfigureAwait(false) is { } leido)
                adjuntos.Add(new AdjuntoCorreo($"{nombre}{Path.GetExtension(leido.Archivo.NombreOriginal)}", leido.Archivo.ContentType, leido.Contenido, archivoId));
        }

        var enviados = await correo.RegistrarAsync(new CorreoNuevo
        {
            TenantId = c.TenantId,
            ComparendoId = c.Id,
            CartaId = dp.CartaId,
            Tipo = TipoComunicacion.DpOt,
            Plantilla = "comparendos.dp_ot",
            PlantillaVersionId = cuerpo.VersionId,
            Para = dp.CorreosDestino.Select(x => new Destinatario(x, p.Organismo?.Nombre)).ToList(),
            Cc = EmpresasEndpoints.CopiasPara(p.Config.Cc, TipoComunicacion.DpOt),
            Bcc = EmpresasEndpoints.CopiasPara(p.Config.Bcc, TipoComunicacion.DpOt),
            Asunto = cuerpo.Asunto!,
            Html = cuerpo.Html,
            Adjuntos = adjuntos,
            Canal = p.Config.CanalCorreo,
            RemitenteNombre = p.Config.RemitenteNombre ?? p.Config.EmpresaNombre,
            CreadoPor = actor.UsuarioId,
        }, ct).ConfigureAwait(false);
        return [.. enviados.Select(e => e.Id)];
    }

    /// <summary>
    /// Timeline DP_BLOQUEADO_SIN_RL y alerta a la empresa, como máximo una por día (S-12): a sus correos de alerta
    /// operativa o, si no configuró ninguno, a los usuarios que pueden gestionar representantes (Identidad).
    /// </summary>
    /// <param name="comparendos">De la misma empresa; al menos uno.</param>
    internal async Task BloqueoSinRepresentanteAsync(IReadOnlyList<Comparendo> comparendos, Actor actor, CancellationToken ct)
    {
        foreach (var x in comparendos)
            timeline.Agregar(x, TipoEventoTimeline.DpBloqueadoSinRl, "No se envió el derecho de petición: la empresa exige representante legal y no hay uno con permiso para firmar.", actor);
        var c = comparendos[0];
        var config = await capacidades.DeAsync(c.TenantId, ct).ConfigureAwait(false);
        var inicio = new DateTimeOffset(reloj.Hoy.ToDateTime(TimeOnly.MinValue), Domain.Tiempo.ColombiaTime.Offset).ToUniversalTime();
        if (await db.Comunicaciones.AnyAsync(x => x.TenantId == c.TenantId && x.Tipo == TipoComunicacion.AlertaSinRepresentante && x.CreadoEn >= inicio, ct).ConfigureAwait(false))
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return;
        }

        var para = config.CorreosAlertaOperativa.Count > 0
            ? config.CorreosAlertaOperativa.Select(x => new Destinatario(x)).ToList()
            : (await usuarios.ConPermisoAsync(c.TenantId, Permisos.RepresentantesGestionar, ct).ConfigureAwait(false)).Select(u => new Destinatario(u.Correo, u.Nombre)).ToList();
        if (para.Count == 0)
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return;
        }

        var valores = await contexto.DeAsync(c, null, ct).ConfigureAwait(false);
        var armado = await plantillas.ArmarAsync(config.ConjuntoPlantillas, TipoPlantilla.CorreoAlertaSinRl, null, valores, ct).ConfigureAwait(false);
        await correo.RegistrarAsync(new CorreoNuevo
        {
            TenantId = c.TenantId,
            ComparendoId = c.Id,
            Tipo = TipoComunicacion.AlertaSinRepresentante,
            Plantilla = "comparendos.alerta_sin_representante",
            PlantillaVersionId = armado.VersionId,
            Para = para,
            Asunto = armado.Asunto ?? "Falta el representante legal",
            Html = armado.Html,
            Canal = CanalCorreo.FlitSmtp,
        }, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}

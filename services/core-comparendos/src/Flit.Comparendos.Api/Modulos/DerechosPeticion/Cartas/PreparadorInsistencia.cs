using System.Globalization;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>Una insistencia lista para enviarse, con todo lo que se guarda al crearla.</summary>
internal sealed record InsistenciaPreparada(
    CartaDp Carta, short Numero, IReadOnlyList<RenglonAbierto> Renglones, CanalOrganismo Canal, RepresentanteLegal? Representante, PeticionarioCongelado Peticionario, DatosInsistencia Datos,
    Guid? TextoVersionId, IReadOnlyList<AnexoDto> Anexos, IReadOnlyList<Bloqueo> Bloqueos, IReadOnlyList<string> Advertencias);

/// <summary>
/// DP 2.0 (pieza S1.6): con qué saldría la insistencia de una carta. No guarda nada ni reserva radicado. Es un escrito nuevo: el texto, el
/// membrete, quién firma y a dónde se manda son los de hoy; lo que dice de la petición es lo que dijo la carta.
/// </summary>
public sealed class PreparadorInsistencia(
    ComparendosDb db, PreparadorCartas cartas, CanalesDp canales, Capacidades capacidades, ResolutorRepresentante resolutor, ITextosDp textos, LecturaCartas lectura, ServicioDp servicio, CalendarioService calendario,
    Reloj reloj)
{
    public const string RadicadoVistaPrevia = "IDP-XXXXXXXXXXXX-XXX";

    /// <summary>Así la nombra el escrito.</summary>
    public const string Constancia = "Constancia de su presentación";

    public async Task<PreparacionInsistenciaDto> PrepararAsync(Guid tenantId, Guid cartaId, PedidoPrepararInsistencia pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var p = await ArmarAsync(tenantId, cartaId, pedido.ComparendoIds, ct).ConfigureAwait(false);
        return new PreparacionInsistenciaDto(
            p.Numero, p.Canal.Canal.ToString(), p.Canal.EnlacePortal, p.Canal.Instrucciones, p.Canal.Destino, p.Canal.Copia, p.Datos.VencioEl, p.Datos.HabilesVencidos,
            [.. p.Renglones.Select(r => LecturaCartas.Renglon(r.Dp, r.Comparendo, p.Carta))], p.Bloqueos, p.Advertencias);
    }

    /// <summary>Lo que necesita el compositor, con el radicado enmascarado y los mismos datos que se guardarían al enviarla.</summary>
    public async Task<SolicitudInsistencia> VistaPreviaAsync(Guid tenantId, Guid cartaId, PedidoPrepararInsistencia pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var p = await ArmarAsync(tenantId, cartaId, pedido.ComparendoIds, ct).ConfigureAwait(false);
        var solicitud = await SolicitudAsync(p.Carta, RadicadoVistaPrevia, p.Numero, p.Peticionario, p.Datos, p.Anexos, ct).ConfigureAwait(false);
        return solicitud with { Original = solicitud.Original with { VistaPrevia = true } };
    }

    /// <summary>La insistencia ya creada, con el texto y el membrete con que se creó.</summary>
    internal async Task<SolicitudInsistencia> SolicitudAsync(CartaDp carta, CartaDpInsistencia i, CancellationToken ct)
    {
        var solicitud = await SolicitudAsync(carta, i.Radicado, i.Numero, DatosCongelados.Leer<PeticionarioCongelado>(i.PeticionarioSnapshot), DatosCongelados.Leer<DatosInsistencia>(i.DatosDocumento!),
            DatosCongelados.Leer<List<AnexoDto>>(i.Anexos), ct).ConfigureAwait(false);
        return solicitud with { Original = solicitud.Original with { TextoVersionId = i.TextoVersionId, Marca = new MarcaCongelada(i.MembreteId) } };
    }

    private async Task<SolicitudInsistencia> SolicitudAsync(CartaDp carta, string radicado, short numero, PeticionarioCongelado p, DatosInsistencia d, IReadOnlyList<AnexoDto> anexos, CancellationToken ct) => new(
        await cartas.SolicitudAsync(carta.TenantId, carta.Radicado, p, d.Carta, anexos, ct).ConfigureAwait(false),
        radicado, numero, d.Fecha, d.Canal, d.RadicadaEl, d.RadicadoOrganismo, d.VencioEl, d.HabilesVencidos, d.SinFondo, d.TotalCarta, d.ConAnexo, d.EnEstudio);

    internal async Task<InsistenciaPreparada> ArmarAsync(Guid tenantId, Guid cartaId, IReadOnlyList<Guid>? pedidos, CancellationToken ct)
    {
        if (pedidos?.Count > PreparadorCartas.MaximoSeleccion)
            throw new ReglaException("SELECCION_INVALIDA", $"Selecciona hasta {PreparadorCartas.MaximoSeleccion} comparendos.");
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cartaId && c.TenantId == tenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
        var abiertos = await RenglonesAsync(tenantId, cartaId, ct).ConfigureAwait(false);
        var elegidos = Elegir(carta, await EnCursoAsync(tenantId, cartaId, ct).ConfigureAwait(false), abiertos, pedidos, reloj.Hoy);

        var config = await capacidades.DeAsync(tenantId, ct).ConfigureAwait(false);
        var canal = (await canales.DeAsync([carta.OrganismoTransitoId], ct).ConfigureAwait(false))[carta.OrganismoTransitoId];
        var texto = await textos.VigenteAsync(tenantId, ct).ConfigureAwait(false);
        // Firma quien hoy representa al propietario que hizo la petición, aunque el vehículo ya sea de otro.
        var rl = (await resolutor.PropietariosAsync(tenantId, config.EmpresaNit, ParaFirmar.DerechoPeticion, ct).ConfigureAwait(false)).De(carta.PropietarioDocumento).Representante;
        var datosCarta = carta.DatosDocumento is null ? null : DatosCongelados.Leer<DatosDocumentoCarta>(carta.DatosDocumento);
        var (nombre, documento) = await PropietarioAsync(carta, datosCarta is not null, elegidos[0].Comparendo, config, ct).ConfigureAwait(false);

        var pesos = await PesosAsync(carta, rl, ct).ConfigureAwait(false);
        var (delRepresentante, advertencias) = servicio.AnexosDe(rl, PreparadorCartas.Adjuntos, pesos.ContainsKey);
        List<AnexoDto> anexos = [.. delRepresentante.Select(a => new AnexoDto(ServicioDp.EtiquetaAnexo(a.Nombre), a.ArchivoId))];
        if (carta.SoporteRadicacionArchivoId is { } soporte && pesos.ContainsKey(soporte))
            anexos.Insert(0, new AnexoDto(Constancia, soporte));
        var laCarta = carta.DocumentoArchivoId is { } pdf && pesos.TryGetValue(pdf, out var peso) ? peso : (long?)null;
        var correoRespuesta = servicio.CorreoDeRespuesta(config, rl);

        List<Bloqueo> bloqueos = [];
        void Si(bool condicion, string codigo, string mensaje)
        {
            if (condicion)
                bloqueos.Add(new Bloqueo(codigo, mensaje));
        }

        if (await lectura.PorConfirmarAsync(tenantId, cartaId, ct).ConfigureAwait(false))
            bloqueos.Add(PorRegistrar);
        Si(texto is null, "SIN_TEXTO_APROBADO", "No hay un texto aprobado para los derechos de petición.");
        Si(rl is null && config.RequiereRepresentanteLegal, "SIN_REPRESENTANTE_LEGAL", "No hay un representante legal activo del propietario con permiso para firmar derechos de petición.");
        Si((rl is not null || !config.RequiereRepresentanteLegal) && string.IsNullOrWhiteSpace(correoRespuesta), "SIN_CORREO_RESPUESTA",
            "No hay un correo para recibir la respuesta del organismo: configura el de la empresa o el del representante legal.");
        Si(nombre is null, "SIN_NOMBRE_PROPIETARIO", $"No sabemos el nombre del propietario con NIT {documento}: agrégalo en los NITs vigilados.");
        Si(laCarta is null, "SIN_DOCUMENTO_CARTA", "No encontramos el PDF de la carta original, que tiene que ir con la insistencia.");
        bloqueos.AddRange(PreparadorCartas.DelCorreo(canal, (laCarta ?? 0) + anexos.Sum(a => pesos[a.ArchivoId]), "La carta original y los anexos"));

        var enEstudio = await EstadosInsistencia.EnEstudioAsync(db, tenantId, cartaId, elegidos.Select(r => r.Dp), ct).ConfigureAwait(false);
        if (enEstudio is { } dijo)
            advertencias = [$"El organismo escribió el {dijo.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} que está en estudio o que amplió el plazo. Lee ese correo: si amplió el plazo, espera a la nueva fecha.", .. advertencias];
        var radicadaEl = RadicadaEl(carta);
        if (await HayCorreoSinAsociarAsync(abiertos, radicadaEl, ct).ConfigureAwait(false))
            advertencias = ["Llegó un correo del organismo que podría ser la respuesta de esta carta y todavía no está asociado. Pide que lo revisen antes de insistir.", .. advertencias];
        advertencias = [.. advertencias, .. PreparadorCartas.DelCanal(canal), .. DeLosQueNoVan(carta, abiertos, reloj.Hoy)];
        if (canal.Canal != CanalRadicacionDp.Correo)
            advertencias = [.. advertencias, $"Al radicarla, adjunta también el PDF de la carta {carta.Radicado}: la insistencia dice que va de nuevo."];

        var destinatario = new DestinatarioCarta(canal.Nombre, canal.Organismo.Municipio, canal.Direccion, canal.CorreoEnLaCarta);
        // De una carta anterior a DP 2.0 no se guardó el detalle: sus comparendos van con lo que se sabe hoy y el valor que tenían.
        var filas = datosCarta is null
            ? [.. elegidos.Select(r => PreparadorCartas.Renglon(r.Comparendo, r.Dp.Orden, r.Dp.ValorAlRadicar, []))]
            : datosCarta.Renglones.Where(f => elegidos.Exists(r => r.Comparendo.Id == f.ComparendoId)).ToList();
        var vencioEl = carta.FechaLimiteRespuestaOt ?? elegidos.Min(r => r.Dp.FechaLimiteRespuestaOt)!.Value;
        var datos = new DatosInsistencia(
            new DatosDocumentoCarta(datosCarta?.Fecha ?? radicadaEl, destinatario, datosCarta?.Flota, filas),
            reloj.Hoy, NombreCanal(carta.Canal), radicadaEl, carta.RadicadoOrganismo, vencioEl, (await calendario.ActualAsync(ct).ConfigureAwait(false)).HabilesTranscurridos(vencioEl, reloj.Hoy),
            EstadosInsistencia.SinFondo(elegidos.Select(r => r.Dp)), carta.Total, ConAnexo: datosCarta is not null && carta.TipologiaId is null, Correos: [], enEstudio);
        var peticionario = new PeticionarioCongelado(nombre ?? string.Empty, documento, rl?.Nombres, rl?.NumeroDocumento, rl?.Cargo, correoRespuesta ?? string.Empty, rl?.DireccionNotificacion, rl?.CiudadNotificacion, rl?.FirmaArchivoId);
        var ultima = await db.CartaDpInsistencias.Where(i => i.TenantId == tenantId && i.CartaId == cartaId).MaxAsync(i => (short?)i.Numero, ct).ConfigureAwait(false) ?? 0;
        return new InsistenciaPreparada(carta, (short)(ultima + 1), elegidos, canal, rl, peticionario, datos, texto?.VersionId, anexos, bloqueos, advertencias);
    }

    private async Task<List<RenglonAbierto>> RenglonesAsync(Guid tenantId, Guid cartaId, CancellationToken ct) =>
        [.. (await (from d in db.DerechosPeticion.AsNoTracking()
                    join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
                    where d.TenantId == tenantId && d.CartaId == cartaId && c.TenantId == tenantId
                    orderby d.Orden
                    select new { d, c }).ToListAsync(ct).ConfigureAwait(false)).Select(x => new RenglonAbierto(x.d, x.c))];

    /// <summary>
    /// Lo que una persona tiene que leer antes de insistir. A ella se le advierte y decide; el envío automático no puede decidir, así que no
    /// insiste. Vacío = no hay nada por leer.
    /// </summary>
    internal async Task<string?> PorLeerAsync(CartaDp carta, CancellationToken ct)
    {
        var renglones = await RenglonesAsync(carta.TenantId, carta.Id, ct).ConfigureAwait(false);
        if (await lectura.PorConfirmarAsync(carta.TenantId, carta.Id, ct).ConfigureAwait(false))
            return PorRegistrar.Mensaje;
        if (await EstadosInsistencia.EnEstudioAsync(db, carta.TenantId, carta.Id, renglones.Select(r => r.Dp), ct).ConfigureAwait(false) is not null)
            return "El organismo escribió que está en estudio o que amplió el plazo: lee ese correo y decide si insistes.";
        if (await PuedenResponder(db.CorreosEntrantes).AnyAsync(c => c.TenantId == carta.TenantId && c.CartaId == carta.Id && c.Estado == EstadoCorreoEntrante.Asociado
            && (c.Clasificacion == ClasificacionCorreo.Otro || c.Clasificacion == ClasificacionCorreo.SinClasificar || c.Clasificacion == ClasificacionCorreo.AcuseRadicacion), ct).ConfigureAwait(false))
            return "Llegó un correo del organismo que FLIT no reconoció como respuesta: léelo y decide si insistes.";
        // Contestó la carta entera en un correo: con la respuesta de un comparendo registrada ya no queda «por registrar», pero puede hablar de los demás.
        if (renglones.Exists(r => LecturaCartas.EsperaRespuesta(r.Dp) && r.Dp.RespuestaSentido is null && LecturaCartas.SinPlazo(r.Comparendo, carta.FechaRadicacion) is null)
            && await db.CorreosEntrantes.AnyAsync(c => c.TenantId == carta.TenantId && c.CartaId == carta.Id && c.DerechoPeticionId == null && c.Estado == EstadoCorreoEntrante.Asociado
                && c.Clasificacion == ClasificacionCorreo.RespuestaFondo, ct).ConfigureAwait(false))
            return "El organismo contestó esta carta y hay comparendos sin su respuesta registrada: regístrala o, si no los menciona, insiste desde la ficha de la carta.";
        return await HayCorreoSinAsociarAsync(renglones, RadicadaEl(carta), ct).ConfigureAwait(false) || await EscribioSinAsociarAsync(carta, ct).ConfigureAwait(false)
            ? "Llegó un correo del organismo que podría ser la respuesta y todavía no está asociado: pide que lo revisen antes de insistir."
            : null;
    }

    /// <summary>Lo mismo cuando su correo está por salir. Vacío = puede salir, o la decidió una persona.</summary>
    internal async Task<string?> PorLeerSiEsAutomaticaAsync(Guid tenantId, Guid insistenciaId, CancellationToken ct) =>
        await (from i in db.CartaDpInsistencias.AsNoTracking()
               join c in db.CartasDp.AsNoTracking() on i.CartaId equals c.Id
               where i.Id == insistenciaId && i.TenantId == tenantId && i.EnvioAutomatico
               select c).FirstOrDefaultAsync(ct).ConfigureAwait(false) is { } carta ? await PorLeerAsync(carta, ct).ConfigureAwait(false) : null;

    /// <summary>
    /// Desde que se radicó la carta, el organismo mandó un correo que sigue sin dueño aunque no se sepa de qué trata: el que llegó hace un
    /// momento o el que no se pudo leer no tienen candidatos, y pueden ser la respuesta.
    /// </summary>
    private async Task<bool> EscribioSinAsociarAsync(CartaDp carta, CancellationToken ct)
    {
        var desde = Desde(RadicadaEl(carta));
        var remitentes = await PuedenResponder(db.CorreosEntrantes)
            .Where(c => (c.Estado == EstadoCorreoEntrante.Pendiente || c.Estado == EstadoCorreoEntrante.SinAsociar) && c.RecibidoEn >= desde)
            .Select(c => c.Remitente).Distinct().ToListAsync(ct).ConfigureAwait(false);
        if (remitentes.Count == 0)
            return false;
        var suyos = carta.CorreosDestino.Concat(carta.CorreosCopia).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dominios = suyos.Select(AsociadorRespuesta.Dominio).OfType<string>().Concat(await db.OrganismosTransitoDominio.AsNoTracking()
            .Where(o => o.OrganismoTransitoId == carta.OrganismoTransitoId && o.Origen != AsociadorRespuesta.OrigenDescarga).Select(o => o.Dominio).ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        dominios.ExceptWith(AsociadorRespuesta.DominiosGenericos);
        return remitentes.Any(r => suyos.Contains(r.Trim()) || (AsociadorRespuesta.Dominio(r) is { } d && dominios.Contains(d)));
    }

    /// <summary>
    /// Los que pueden ser una respuesta. No lo son los avisos del servidor de correo ni los acuses de radicación; pero «se remite respuesta al
    /// radicado…» también llega como acuse, así que con un PDF, o un enlace al PDF, solo cuenta como acuse si al leerlo lo era.
    /// </summary>
    private IQueryable<CorreoEntrante> PuedenResponder(IQueryable<CorreoEntrante> correos) => correos.AsNoTracking()
        .Where(c => c.Clasificacion != ClasificacionCorreo.AcuseEntrega && (c.Clasificacion != ClasificacionCorreo.AcuseRadicacion
            || (!EF.Functions.JsonContains(c.DatosExtraidos, "{\"lectura\":{\"tipo\":\"AcuseRadicacion\"}}")
                && (db.CorreoEntranteAdjuntos.Any(a => a.CorreoId == c.Id)
                    || (EF.Functions.JsonExists(c.DatosExtraidos, "hostDescarga") && !EF.Functions.JsonContains(c.DatosExtraidos, "{\"hostDescarga\":null}"))))));

    private static DateTimeOffset Desde(DateOnly dia) => new DateTimeOffset(dia.ToDateTime(TimeOnly.MinValue), ColombiaTime.Offset).ToUniversalTime();

    /// <summary>El día en que el organismo tuvo la carta.</summary>
    private static DateOnly RadicadaEl(CartaDp carta) => carta.FechaRadicacion ?? ColombiaTime.DayOf(carta.EnviadaEn ?? carta.CreadoEn);

    /// <summary>
    /// El buzón recibió, desde que se radicó la carta, un correo que no supo de quién es y que podría ser de ella. Todavía no es de ninguna
    /// empresa: de aquí no sale nada suyo, solo que existe.
    /// </summary>
    /// <param name="renglones">Todos los de la carta: el candidato es uno por carta, no necesariamente uno por el que se insiste.</param>
    private Task<bool> HayCorreoSinAsociarAsync(IEnumerable<RenglonAbierto> renglones, DateOnly radicadaEl, CancellationToken ct)
    {
        var desde = Desde(radicadaEl);
        var suyos = renglones.Select(r => r.Dp.Id.ToString()).ToArray();
        return PuedenResponder(db.CorreosEntrantes.FromSql($"SELECT * FROM comparendos.correo_entrante WHERE datos_extraidos -> 'candidatos' ?| {suyos}"))
            .AnyAsync(c => c.Estado == EstadoCorreoEntrante.SinAsociar && c.RecibidoEn >= desde, ct);
    }

    /// <summary>Hay una respuesta del organismo sin registrar, y el escrito afirma que no contestó.</summary>
    internal static readonly Bloqueo PorRegistrar = new("RESPUESTA_POR_REGISTRAR", "Llegó una respuesta del organismo y nadie la ha registrado. Regístrala antes de insistir.");

    /// <summary>Una insistencia que todavía no le llega al organismo: hay que terminarla o descartarla antes de armar otra.</summary>
    internal Task<bool> EnCursoAsync(Guid tenantId, Guid cartaId, CancellationToken ct) =>
        db.CartaDpInsistencias.AnyAsync(i => i.TenantId == tenantId && i.CartaId == cartaId && i.Estado != EstadoCartaDp.Enviada && i.Estado != EstadoCartaDp.Descartada, ct);

    /// <summary>Por cuáles comparendos se insiste. Es la misma regla al preparar y, con el candado puesto, al enviar.</summary>
    /// <param name="pedidos">Exactamente esos o ninguno. Vacío = todos los que esperan con el plazo vencido, menos los que ya no tienen plazo que vigilar (<see cref="MotivoSinPlazo"/>).</param>
    internal static List<RenglonAbierto> Elegir(CartaDp carta, bool enCurso, IReadOnlyList<RenglonAbierto> renglones, IReadOnlyList<Guid>? pedidos, DateOnly hoy)
    {
        if (carta.Estado != EstadoCartaDp.Enviada)
            throw ReglaException.Conflicto("CARTA_NO_ENVIADA", "Solo se insiste en una carta que ya le llegó al organismo.");
        if (enCurso)
            throw ReglaException.Conflicto("INSISTENCIA_EN_CURSO", "Esta carta ya tiene una insistencia sin terminar. Envíala o descártala antes de armar otra.");
        bool Vencio(RenglonAbierto r) => Vencido(r, hoy);
        MotivoSinPlazo? SinPlazo(RenglonAbierto r) => LecturaCartas.SinPlazo(r.Comparendo, carta.FechaRadicacion);
        if (pedidos is not { Count: > 0 })
        {
            var esperan = renglones.Where(r => LecturaCartas.EsperaRespuesta(r.Dp)).ToList();
            if (esperan.Count == 0)
                throw ReglaException.Conflicto("SIN_PENDIENTES", "Ningún comparendo de esta carta espera respuesta del organismo.");
            var siguen = esperan.Where(r => SinPlazo(r) is null).ToList();
            if (siguen.Count == 0)
            {
                var motivos = esperan.Select(r => SinPlazo(r)!.Value).ToList();
                throw ReglaException.Conflicto(CodigoDe(motivos.Max()), $"Los comparendos de esta carta que esperan respuesta {PorQueNoVan(motivos, varios: true)}: no se insiste por ellos.");
            }

            return siguen.Where(Vencio).ToList() is { Count: > 0 } vencidos ? vencidos : throw SinVencer(siguen[0]);
        }

        var elegidos = renglones.Where(r => pedidos.Contains(r.Comparendo.Id)).ToList();
        if (elegidos.Count != pedidos.Distinct().Count())
            throw ReglaException.NoEncontrado("Uno de los comparendos de la carta");
        if (elegidos.Find(r => !LecturaCartas.EsperaRespuesta(r.Dp)) is { } contestado)
            throw ReglaException.Conflicto("COMPARENDO_YA_CONTESTADO", $"El comparendo {contestado.Comparendo.Numero} ya no espera respuesta del organismo. Quítalo de la insistencia.");
        if (elegidos.Where(r => SinPlazo(r) is not null).MinBy(SinPlazo) is { } fuera)
            throw ReglaException.Conflicto(CodigoDe(SinPlazo(fuera)!.Value), $"El comparendo {fuera.Comparendo.Numero} {PorQueNoVan([SinPlazo(fuera)!.Value])}. Quítalo de la insistencia.");
        return elegidos.Find(r => !Vencio(r)) is { } vigente ? throw SinVencer(vigente) : elegidos;
    }

    private static bool Vencido(RenglonAbierto r, DateOnly hoy) => r.Dp.FechaLimiteRespuestaOt < hoy;

    private static ReglaException SinVencer(RenglonAbierto r) => ReglaException.Conflicto("PLAZO_SIN_VENCER",
        $"El organismo tiene hasta el {r.Dp.FechaLimiteRespuestaOt:yyyy-MM-dd} para contestar por el comparendo {r.Comparendo.Numero}. Todavía no se puede insistir.");

    /// <summary>Cómo se presentó la carta, para «por {canal}».</summary>
    private static string NombreCanal(CanalRadicacionDp canal) => canal switch
    {
        CanalRadicacionDp.Correo => "Correo electrónico",
        CanalRadicacionDp.Portal => "El portal web de la entidad",
        CanalRadicacionDp.Presencial => "Ventanilla",
        _ => "Correo certificado",
    };

    /// <summary>Por los que se habría insistido si tuvieran un plazo que vigilar.</summary>
    private static IEnumerable<string> DeLosQueNoVan(CartaDp carta, List<RenglonAbierto> renglones, DateOnly hoy) =>
        from r in renglones
        where LecturaCartas.EsperaRespuesta(r.Dp) && Vencido(r, hoy)
        let motivo = LecturaCartas.SinPlazo(r.Comparendo, carta.FechaRadicacion)
        where motivo is not null
        group r by motivo.Value into g
        orderby g.Key
        select $"{(g.Count() == 1 ? $"El comparendo {g.First().Comparendo.Numero} queda" : $"{g.Count()} comparendos quedan")} fuera: {PorQueNoVan([.. g.Select(_ => g.Key)])}.";

    private static string CodigoDe(MotivoSinPlazo motivo) => motivo switch
    {
        MotivoSinPlazo.Pagado => "COMPARENDO_PAGADO",
        MotivoSinPlazo.Inactivado => "COMPARENDO_INACTIVADO",
        _ => "COMPARENDO_SALIO_ANTES",
    };

    /// <summary>«está marcado como pagado»; de varios, «se inactivaron a mano o están marcados como pagados».</summary>
    /// <param name="motivos">Uno por comparendo.</param>
    /// <param name="varios">En plural aunque sea uno.</param>
    internal static string PorQueNoVan(IReadOnlyCollection<MotivoSinPlazo> motivos, bool varios = false)
    {
        var uno = motivos.Count == 1 && !varios;
        return string.Join(" o ", motivos.Distinct().OrderDescending().Select(m => m switch
        {
            MotivoSinPlazo.Pagado => uno ? "está marcado como pagado" : "están marcados como pagados",
            MotivoSinPlazo.Inactivado => uno ? "se inactivó a mano" : "se inactivaron a mano",
            _ => uno ? "dejó de aparecer antes de que el organismo recibiera la carta" : "dejaron de aparecer antes de que el organismo recibiera la carta",
        }));
    }

    /// <summary>Quien hizo la petición, tal como salió. Las cartas anteriores no lo guardaron así: se busca como en una carta nueva.</summary>
    private async Task<(string? Nombre, string Documento)> PropietarioAsync(CartaDp carta, bool congelado, Comparendo comparendo, ConfiguracionEmpresa config, CancellationToken ct)
    {
        if (congelado)
        {
            var p = DatosCongelados.Leer<PeticionarioCongelado>(carta.PeticionarioSnapshot);
            return (p.Nombre, p.Documento);
        }

        var suyo = (await PreparadorCartas.PropietariosAsync(db, carta.TenantId, [carta.PropietarioDocumento], config, ct).ConfigureAwait(false))[carta.PropietarioDocumento];
        string?[] posibles = [suyo.Titular, carta.PropietarioNombre, suyo.NombreEmpresa];
        return (posibles.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)), PreparadorCartas.EsNit(comparendo) ? Nit.ConDigito(carta.PropietarioDocumento) ?? carta.PropietarioDocumento : carta.PropietarioDocumento);
    }

    /// <summary>Lo que pesa cada archivo que puede ir con la insistencia. El que no aparece ya no está guardado.</summary>
    private async Task<Dictionary<Guid, long>> PesosAsync(CartaDp carta, RepresentanteLegal? rl, CancellationToken ct)
    {
        var ids = new[] { carta.DocumentoArchivoId, carta.SoporteRadicacionArchivoId, rl?.CedulaArchivoId, rl?.CertificadoArchivoId, rl?.EscrituraArchivoId }.OfType<Guid>().ToList();
        return await db.Archivos.AsNoTracking().Where(a => a.TenantId == carta.TenantId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.TamanoBytes, ct).ConfigureAwait(false);
    }
}

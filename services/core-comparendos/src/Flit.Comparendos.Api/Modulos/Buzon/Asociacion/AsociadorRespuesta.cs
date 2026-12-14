using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Buzon.Asociacion;

/// <summary>Una pista y de dónde salió (texto del correo o lectura del adjunto). El valor ya viene normalizado.</summary>
public sealed record Pista(MetodoAsociacionCorreo Metodo, string Valor, string Origen);

/// <summary>Opciones de la asociación (sección <c>Comparendos:Buzon:Asociacion</c>).</summary>
public sealed class OpcionesAsociacion
{
    public const string Seccion = "Comparendos:Buzon:Asociacion";

    /// <summary>Días desde el envío del DP en que una pista débil (placa, documento, remitente) todavía cuenta.</summary>
    public int VentanaDias { get; set; } = 180;

    /// <summary>Intentos de lectura con falla técnica antes de dejar el correo sin asociar.</summary>
    public int MaxIntentos { get; set; } = 3;

    /// <summary>Adjuntos PDF que se leen por correo (cada uno es una llamada).</summary>
    public int MaxAdjuntosLeidos { get; set; } = 2;

    public const long MaxBytesAdjunto = 20L * 1024 * 1024;

    /// <summary>
    /// HU #15049: rastreadores de clics (dominio y subdominios) que se aceptan SOLO como salto intermedio de un enlace de
    /// descarga (p. ej. el de los correos de Medellín). Nunca son destino ni se aprenden.
    /// </summary>
    public List<string> Rastreadores { get; set; } = ["awstrack.me"];
}

/// <summary>Qué haría la asociación con un correo (HU #15048): lo usan la asociación real y el modo ensayo.</summary>
public enum DecisionAsociacion
{
    /// <summary>Tráfico ajeno a los DP: se descarta sin leer.</summary>
    Descartar,
    Asociar,
    SinAsociar,

    /// <summary>La lectura del adjunto falló por algo técnico: se reintenta.</summary>
    FallaTecnica,
}

/// <summary>Un PDF del correo para la lectura (ya en memoria).</summary>
public sealed record PdfParaLeer(string Nombre, byte[] Contenido, string Sha256);

/// <summary>
/// HU #15048: resultado de evaluar un correo SIN escribir nada. <see cref="PistasValidadas"/> son las que coincidieron en
/// la base; <see cref="PistasSinCoincidencia"/> solo cuenta las demás (pueden ser cédulas o números sueltos).
/// </summary>
public sealed record EvaluacionCorreo(
    DecisionAsociacion Decision,
    Guid? DerechoPeticionId,
    MetodoAsociacionCorreo? Metodo,
    decimal? Confianza,
    LecturaRespuestaDp? Lectura,
    IReadOnlyList<Pista> PistasValidadas,
    int PistasSinCoincidencia,
    IReadOnlyCollection<Guid> Candidatos,
    string? Motivo,
    string? RadicadoOrganismoAcuse,
    int PdfsLeidos,
    PdfDescargado? PdfEnlace,
    string? MotivoEnlace,
    string? HostDescargaNoConfiable)
{
    /// <summary>Ronda 7: el acuse es un rebote (no entrega) del correo de un DP.</summary>
    public bool Rebote { get; init; }

    /// <summary>Ronda 7: al aplicar, el DP pasa a envío fallido (rebote de TODOS sus buzones, DP Enviado y sin respuesta).</summary>
    public bool RebotePasaAEnvioFallido { get; init; }

    /// <summary>Ronda 7: buzón del organismo que no recibió el DP (de sus CorreosDestino) y motivo corto del servidor.</summary>
    public string? DestinatarioFallido { get; init; }

    public string? MotivoRebote { get; init; }

    /// <summary>REX (ronda 8): detalle técnico del servidor (solo en los datos extraídos, nunca al cliente).</summary>
    public string? MotivoTecnico { get; init; }

    /// <summary>Ronda 7: qué pasa con el DP por el acuse (para el ensayo y el registro), sin datos personales.</summary>
    public string? NotaAcuse { get; init; }
}

/// <summary>
/// HU #15039: asocia un correo del buzón a su DP. Cascada de pistas: radicado del organismo → radicado del DP → número de
/// comparendo → placa → documento del peticionario → remitente (dominio del organismo) dentro de la ventana desde el envío.
/// Reglas de seguridad (JULES): toda pista se valida contra la base; la empresa sale SIEMPRE del DP encontrado (nunca de la
/// lectura ni del correo); con 0 o más de un candidato, dos empresas o pistas que se contradicen, queda sin asociar con el
/// motivo y los candidatos; una lectura fuera del esquema deja el correo sin asociar.
/// </summary>
public sealed partial class AsociadorRespuesta(
    ComparendosDb db,
    ILectorRespuestaDp lector,
    RegistroArchivos archivos,
    Timeline timeline,
    Reloj reloj,
    Microsoft.Extensions.Options.IOptions<OpcionesAsociacion> opciones,
    ILogger<AsociadorRespuesta> logger,
    DescargaPdfEnlace? descargaEnlace = null,
    OpcionesBuzon? opcionesBuzon = null,
    DerechosPeticion.ServicioDp? servicioDp = null) : IAsociadorRespuesta
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);

    /// <summary>Orden de la cascada (de la pista más fuerte a la más débil).</summary>
    public static readonly MetodoAsociacionCorreo[] Cascada =
    [
        MetodoAsociacionCorreo.RadicadoOrganismo, MetodoAsociacionCorreo.RadicadoDp, MetodoAsociacionCorreo.NumeroComparendo,
        MetodoAsociacionCorreo.Placa, MetodoAsociacionCorreo.DocumentoPeticionario, MetodoAsociacionCorreo.RemitenteYFecha,
    ];

    public static decimal ConfianzaBase(MetodoAsociacionCorreo m) => m switch
    {
        MetodoAsociacionCorreo.RadicadoOrganismo => 0.97m,
        MetodoAsociacionCorreo.RadicadoDp => 0.97m,
        MetodoAsociacionCorreo.NumeroComparendo => 0.9m,
        MetodoAsociacionCorreo.Placa => 0.75m,
        MetodoAsociacionCorreo.DocumentoPeticionario => 0.7m,
        MetodoAsociacionCorreo.RemitenteYFecha => 0.5m,
        _ => 1m,
    };

    public async Task<ResultadoAsociacion> AsociarAsync(Guid correoId, CancellationToken ct)
    {
        var correo = await db.CorreosEntrantes.FirstOrDefaultAsync(x => x.Id == correoId, ct).ConfigureAwait(false);
        if (correo is null)
            return new(EstadoCorreoEntrante.SinAsociar, null, null, null, null, "El correo no existe.");
        if (correo.Estado != EstadoCorreoEntrante.Pendiente)
            return Resultado(correo, null);

        // Los PDF ya guardados (se cargan solo si hay lector; si no, basta saber que existen para no bajar el enlace).
        var adjuntos = await db.CorreoEntranteAdjuntos.AsNoTracking().Where(a => a.CorreoId == correo.Id && a.ContentType == "application/pdf")
            .OrderBy(a => a.Id).ToListAsync(ct).ConfigureAwait(false);
        var pdfs = new List<PdfParaLeer>();
        if (lector.Disponible && correo.Clasificacion != ClasificacionCorreo.Ruido)
        {
            foreach (var a in adjuntos.Take(opciones.Value.MaxAdjuntosLeidos).Where(a => a.TamanoBytes <= OpcionesAsociacion.MaxBytesAdjunto))
            {
                if (await archivos.LeerAsync(a.ArchivoId, ct).ConfigureAwait(false) is { } l)
                    pdfs.Add(new PdfParaLeer(a.Nombre, l.Contenido, a.Sha256));
            }
        }

        var e = await EvaluarAsync(correo, pdfs, adjuntos.Count > 0, ct).ConfigureAwait(false);

        // El PDF bajado del enlace queda como adjunto (sin empresa) aunque la decisión sea otra: no se vuelve a bajar.
        if (e.PdfEnlace is { } pdf)
            await GuardarPdfEnlaceAsync(correo, pdf, null, ct).ConfigureAwait(false);

        switch (e.Decision)
        {
            case DecisionAsociacion.Descartar:
                // Tráfico ajeno a los DP: ni lectura ni bandeja del superadmin.
                correo.Estado = EstadoCorreoEntrante.Descartado;
                correo.DatosExtraidos = Datos([], null, null, e.Motivo, []);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                return Resultado(correo, e.Motivo);
            case DecisionAsociacion.FallaTecnica:
                return await FallaTecnicaAsync(correo, e.Motivo ?? "La lectura del adjunto falló.", ct).ConfigureAwait(false);
            case DecisionAsociacion.SinAsociar:
                return await SinAsociarAsync(correo, e.PistasValidadas, e.Lectura, e.Motivo!, e.Candidatos.ToHashSet(), ct, e.HostDescargaNoConfiable).ConfigureAwait(false);
        }

        var dp = await db.DerechosPeticion.FirstAsync(d => d.Id == e.DerechoPeticionId, ct).ConfigureAwait(false);
        if (correo.Clasificacion is ClasificacionCorreo.SinClasificar or ClasificacionCorreo.Otro && e.Lectura is not null)
            correo.Clasificacion = Clasificacion(e.Lectura.Tipo);
        correo.SentidoSugerido = e.Lectura?.SentidoSugerido;
        // El acuse (con remitente ya verificado) guarda el radicado del organismo; queda anotado para revertirlo al desasociar.
        var radOrg = dp.RadicadoOrganismo is null ? e.RadicadoOrganismoAcuse : null;
        if (radOrg is not null)
            dp.RadicadoOrganismo = radOrg;
        correo.DatosExtraidos = Datos(e.PistasValidadas, e.Lectura, null, e.NotaAcuse, [], radOrg, detalleTecnico: e.MotivoTecnico);
        await AplicarAsociacionAsync(correo, dp, e.Metodo!.Value, e.Confianza!.Value, Actor.Sistema, ct).ConfigureAwait(false);
        // Ronda 7: el rebote de todos los buzones de un DP enviado y sin respuesta lo deja en envío fallido (ServicioDp
        // vuelve a comprobar el estado con la fila con seguimiento).
        if (e.RebotePasaAEnvioFallido && servicioDp is not null)
            await servicioDp.MarcarReboteAsync(dp, e.DestinatarioFallido ?? "buzón del organismo", e.MotivoRebote ?? "el buzón del organismo no existe o rechazó el correo", correo.RecibidoEn, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        LogAsociado(logger, correo.Id, dp.Id, e.Metodo.Value, e.Confianza.Value);
        return Resultado(correo, null);
    }

    /// <summary>
    /// HU #15048: decide qué haría la asociación con el correo SIN escribir nada (ni base ni almacén): solo lee la base, lee
    /// los PDF dados con el lector y, si el correo no trae PDF, baja el del enlace a memoria. La usan <see cref="AsociarAsync"/>
    /// (que luego aplica) y el modo ensayo. <paramref name="correo"/> puede no existir en la base.
    /// </summary>
    /// <param name="maxLecturas">Ronda 6 (ensayo): cuántas llamadas al lector se permiten para este correo; 0 = no se lee. Null = las de siempre.</param>
    public async Task<EvaluacionCorreo> EvaluarAsync(CorreoEntrante correo, IReadOnlyList<PdfParaLeer> pdfs, bool tieneAdjuntosPdf, CancellationToken ct, bool bajarEnlace = true, int? maxLecturas = null)
    {
        ArgumentNullException.ThrowIfNull(correo);
        ArgumentNullException.ThrowIfNull(pdfs);
        if (correo.Clasificacion == ClasificacionCorreo.Ruido)
            return Evaluacion(DecisionAsociacion.Descartar, "Correo ajeno a los derechos de petición.");
        if (correo.Clasificacion == ClasificacionCorreo.AcuseEntrega)
            return await EvaluarAcuseAsync(correo, ct).ConfigureAwait(false); // ronda 7: nunca va al lector

        // 1. Pistas del texto (deterministas) y del adjunto (lectura con esquema cerrado).
        var pistas = PistasDelTexto(correo);
        var leer = pdfs.ToList();
        PdfDescargado? pdfEnlace = null;
        string? motivoEnlace = null, hostNoConfiable = null;
        if (!tieneAdjuntosPdf && pdfs.Count == 0 && bajarEnlace)
        {
            (pdfEnlace, motivoEnlace, hostNoConfiable) = await PdfPorEnlaceAsync(correo, pistas, ct).ConfigureAwait(false);
            if (pdfEnlace is not null)
                leer.Add(new PdfParaLeer(pdfEnlace.Nombre, pdfEnlace.Contenido, Lectura.FiltroAdjuntos.Sha256(pdfEnlace.Contenido)));
        }

        var lecturas = new List<ResultadoLecturaRespuesta>();
        var leidos = 0;
        if (lector.Disponible && maxLecturas is not <= 0)
        {
            foreach (var pdf in leer.Take(Math.Min(opciones.Value.MaxAdjuntosLeidos, maxLecturas ?? int.MaxValue)))
            {
                if (pdf.Contenido.LongLength > OpcionesAsociacion.MaxBytesAdjunto || !LectorRespuestaDp.EsPdf(pdf.Contenido))
                    continue;
                leidos++;
                var r = await lector.LeerAsync(new EntradaLecturaRespuesta(correo.Id, correo.Remitente, correo.Asunto, correo.Cuerpo, pdf.Contenido, pdf.Sha256), ct).ConfigureAwait(false);
                if (r.Tecnico)
                    return Evaluacion(DecisionAsociacion.FallaTecnica, r.Motivo ?? "La lectura del adjunto falló.") with
                    {
                        PdfsLeidos = leidos, PdfEnlace = pdfEnlace, MotivoEnlace = motivoEnlace, HostDescargaNoConfiable = hostNoConfiable,
                    };
                if (r.FueraDeEsquema)
                    return Evaluacion(DecisionAsociacion.SinAsociar, $"La lectura del adjunto no es confiable: {r.Motivo}") with
                    {
                        PdfsLeidos = leidos, PdfEnlace = pdfEnlace, MotivoEnlace = motivoEnlace, HostDescargaNoConfiable = hostNoConfiable,
                    };
                if (!r.Exitosa)
                    continue; // PDF ilegible: siguen valiendo las pistas del asunto y el cuerpo.
                lecturas.Add(r);
                pistas.AddRange(PistasDeLectura(r.Lectura!));
            }
        }

        var lectura = lecturas.Select(l => l.Lectura!).FirstOrDefault(l => l.Tipo != TipoRespuestaLeida.Otro) ?? lecturas.FirstOrDefault()?.Lectura;
        pistas = pistas.DistinctBy(p => (p.Metodo, p.Valor)).ToList();

        // 2. Cada pista contra la base. La primera de la cascada con candidatos decide; las demás no pueden contradecirla.
        var candidatosPorPista = new Dictionary<Pista, HashSet<Guid>>();
        foreach (var p in pistas)
            candidatosPorPista[p] = await CandidatosAsync(p, correo.RecibidoEn, ct).ConfigureAwait(false);
        var remitente = new Pista(MetodoAsociacionCorreo.RemitenteYFecha, Dominio(correo.Remitente) ?? string.Empty, "remitente");
        if (remitente.Valor.Length > 0 && !EsProbador(correo.Remitente))
            candidatosPorPista[remitente] = await CandidatosPorRemitenteAsync(remitente.Valor, correo.RecibidoEn, ct).ConfigureAwait(false);

        // En DatosExtraidos solo quedan las pistas que coincidieron en la base (JULES: ni cédulas ni números sueltos del cuerpo).
        var validadas = candidatosPorPista.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).ToList();
        var sinCoincidencia = pistas.Count(p => !validadas.Contains(p));
        EvaluacionCorreo Fin(DecisionAsociacion d, string? motivo, IReadOnlyCollection<Guid> candidatos) =>
            new(d, null, null, null, lectura, validadas, sinCoincidencia, candidatos, motivo, null, leidos, pdfEnlace, motivoEnlace, hostNoConfiable);

        foreach (var metodo in Cascada)
        {
            var delMetodo = candidatosPorPista.Where(kv => kv.Key.Metodo == metodo && kv.Value.Count > 0).ToList();
            if (delMetodo.Count == 0)
                continue;
            var union = delMetodo.SelectMany(kv => kv.Value).ToHashSet();
            if (union.Count > 1)
                return Fin(DecisionAsociacion.SinAsociar, $"Hay más de un derecho de petición posible por {Texto(metodo)}.", union);
            var elegido = union.Single();
            // Contradicciones: una pista con candidatos que no incluyen al elegido (el remitente no cuenta: es la más débil).
            var contradicen = candidatosPorPista.Where(kv => kv.Key.Metodo != MetodoAsociacionCorreo.RemitenteYFecha && kv.Value.Count > 0 && !kv.Value.Contains(elegido)).ToList();
            if (contradicen.Count > 0)
                return Fin(DecisionAsociacion.SinAsociar, "Las pistas del correo apuntan a derechos de petición distintos.", contradicen.SelectMany(kv => kv.Value).Append(elegido).ToHashSet());

            // JULES: la asociación automática exige (a) un dato del DP en el correo, no solo el remitente, y (b) que el
            // remitente sea del dominio de un buzón al que se envió ESE DP. Si no, decide el superadmin con el candidato.
            var dp = await db.DerechosPeticion.AsNoTracking().FirstAsync(d => d.Id == elegido, ct).ConfigureAwait(false);
            // F0e (JULES): si el servidor dice que el remitente NO pasó DMARC, nada que dependa del remitente se hace solo.
            if (ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) == Dmarc.Falla)
                return Fin(DecisionAsociacion.SinAsociar, MotivoRemitenteNoVerificado, [elegido]);
            if (metodo == MetodoAsociacionCorreo.RemitenteYFecha)
                return Fin(DecisionAsociacion.SinAsociar, "Solo coincide el remitente: el correo no cita ningún dato del derecho de petición.", [elegido]);
            if (!await RemitenteVerificadoAsync(correo.Remitente, dp, ct).ConfigureAwait(false))
                return Fin(DecisionAsociacion.SinAsociar, "El remitente no es un buzón del organismo al que se envió el derecho de petición.", [elegido]);

            var corroboran = candidatosPorPista.Count(kv => kv.Key.Metodo != metodo && kv.Value.Contains(elegido));
            var confianza = Math.Min(0.99m, ConfianzaBase(metodo) + (0.05m * corroboran));
            var acuse = correo.Clasificacion == ClasificacionCorreo.AcuseRadicacion || lectura?.Tipo == TipoRespuestaLeida.AcuseRadicacion;
            return Fin(DecisionAsociacion.Asociar, null, [elegido]) with
            {
                DerechoPeticionId = elegido, Metodo = metodo, Confianza = confianza,
                RadicadoOrganismoAcuse = acuse ? RadicadoOrganismoDelAcuse(pistas) : null,
            };
        }

        return Fin(DecisionAsociacion.SinAsociar, "Ninguna pista del correo coincide con un derecho de petición enviado.", []);
    }

    public const string MotivoAcuseAjeno = "Acuse o rebote ajeno a los derechos de petición";

    /// <summary>
    /// Ronda 7: un acuse de entrega (rebote, confirmación de entrega o de lectura) se asocia SIN IA y solo si cita el radicado
    /// de un DP (asunto o texto, incluido el mensaje original) Y uno de los buzones a los que se envió ese DP aparece en el
    /// texto. JULES: así un rebote falso no puede forzar el reenvío de un DP sin conocer su radicado y su destinatario. Si no
    /// corresponde a ningún DP, se descarta (no va a la bandeja del superadmin).
    /// </summary>
    private async Task<EvaluacionCorreo> EvaluarAcuseAsync(CorreoEntrante correo, CancellationToken ct)
    {
        try
        {
            return await EvaluarAcuseSinProtegerAsync(correo, ct).ConfigureAwait(false);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            // JULES: un texto armado para colgar las expresiones no reintenta sin fin: se descarta.
            return Evaluacion(DecisionAsociacion.Descartar, $"{MotivoAcuseAjeno}.");
        }
    }

    private async Task<EvaluacionCorreo> EvaluarAcuseSinProtegerAsync(CorreoEntrante correo, CancellationToken ct)
    {
        var texto = $"{correo.Asunto}\n{correo.Cuerpo}";
        var radicados = PistasDeTexto.Extraer(texto).RadicadosDp;
        var correos = AcusesEntrega.Correos(texto);
        var rebote = AcusesEntrega.EsRebote(correo.Asunto, correo.Cuerpo);
        var fallidos = rebote ? AcusesEntrega.DestinatariosFallidos(correo.Cuerpo) : [];
        var coinciden = new List<(DerechoPeticion Dp, List<string> Destinos)>();
        if (radicados.Count > 0)
        {
            foreach (var dp in await db.DerechosPeticion.AsNoTracking().Where(d => radicados.Contains(d.Radicado)).Take(10).ToListAsync(ct).ConfigureAwait(false))
            {
                var destinos = dp.CorreosDestino.Select(c => c.Trim().ToLowerInvariant()).Where(correos.Contains).ToList();
                if (destinos.Count > 0)
                    coinciden.Add((dp, destinos));
            }
        }

        if (coinciden.Count == 0)
            return Evaluacion(DecisionAsociacion.Descartar, $"{MotivoAcuseAjeno}.");
        if (coinciden.Count > 1)
            return Evaluacion(DecisionAsociacion.SinAsociar, "El acuse cita más de un derecho de petición.") with { Candidatos = coinciden.Select(x => x.Dp.Id).ToList() };

        var (elegido, citados) = coinciden[0];
        // REX (ronda 8): un acuse que no viene de un servidor de correo ni de un remitente verificado (DMARC) no pasa solo a la
        // empresa: queda para el superadmin con el candidato (y sus PDF siguen sin empresa).
        if (!AcusesEntrega.RemitenteDeServidor(correo.Remitente) && ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) != Dmarc.Pasa)
            return Evaluacion(DecisionAsociacion.SinAsociar, "Acuse de un remitente no verificado: lo revisa el superadmin.") with { Candidatos = [elegido.Id] };
        var pista = new Pista(MetodoAsociacionCorreo.RadicadoDp, elegido.Radicado, "texto");
        var destinosDp = elegido.CorreosDestino.Select(c => c.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var rebotados = fallidos.Where(destinosDp.Contains).ToList();
        var esReboteDelDp = rebote && rebotados.Count > 0;
        // Envío fallido solo si rebotaron TODOS los buzones del DP (como el envío: fallido solo si fallaron todos), el DP está
        // Enviado y sin respuesta, y el servidor no dijo que el remitente falló DMARC.
        var todos = esReboteDelDp && destinosDp.All(rebotados.Contains);
        // JULES: además, quien envía el rebote debe ser una cuenta de servidor (mailer-daemon, postmaster…).
        var deServidor = AcusesEntrega.RemitenteDeServidor(correo.Remitente);
        // REX (ronda 8): un rebote que llega ANTES del último envío (o reenvío) del DP es de un envío anterior: no lo toca.
        var ultimoEnvio = await UltimoEnvioAsync(elegido, ct).ConfigureAwait(false);
        var tardio = ultimoEnvio is { } ue && correo.RecibidoEn <= ue;
        var pasa = todos && deServidor && !tardio && elegido.Estado == EstadoDp.Enviado && elegido.RespuestaOrigen is null
                   && ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) != Dmarc.Falla;
        var motivo = esReboteDelDp ? AcusesEntrega.MotivoCliente(correo.Cuerpo) : null;
        var nota = !esReboteDelDp ? "Confirmación de entrega o de lectura: el DP no cambia."
            : pasa ? "Rebote: el DP pasa a envío fallido para reenviarlo."
            : !todos ? $"Rebote de {rebotados.Count} de {destinosDp.Count} buzones del organismo: el DP llegó a los demás y no cambia."
            : elegido.Estado != EstadoDp.Enviado || elegido.RespuestaOrigen is not null ? "Rebote de un DP que ya tiene respuesta o no está enviado: solo se asocia."
            : tardio ? "Rebote de un envío anterior al último: el DP no cambia."
            : !deServidor ? "Rebote que no viene de un servidor de correo: solo se asocia."
            : "Rebote con remitente no verificado: solo se asocia.";
        return new EvaluacionCorreo(DecisionAsociacion.Asociar, elegido.Id, MetodoAsociacionCorreo.RadicadoDp, ConfianzaBase(MetodoAsociacionCorreo.RadicadoDp),
            null, [pista], 0, [elegido.Id], null, null, 0, null, null, null)
        {
            Rebote = esReboteDelDp,
            RebotePasaAEnvioFallido = pasa,
            DestinatarioFallido = esReboteDelDp ? string.Join(", ", rebotados) : citados[0],
            MotivoRebote = motivo,
            MotivoTecnico = esReboteDelDp ? AcusesEntrega.MotivoCorto(correo.Cuerpo) : null,
            NotaAcuse = nota,
        };
    }

    /// <summary>Cuándo salió el último correo (envío o reenvío) del DP al organismo; null si no se sabe.</summary>
    private async Task<DateTimeOffset?> UltimoEnvioAsync(DerechoPeticion dp, CancellationToken ct)
    {
        if (dp.ComunicacionIds.Count == 0)
            return null;
        var ids = dp.ComunicacionIds;
        return await db.Comunicaciones.AsNoTracking().Where(c => ids.Contains(c.Id))
            .MaxAsync(c => (DateTimeOffset?)(c.EnviadoEn ?? c.CreadoEn), ct).ConfigureAwait(false);
    }

    private static EvaluacionCorreo Evaluacion(DecisionAsociacion decision, string motivo) =>
        new(decision, null, null, null, null, [], 0, [], motivo, null, 0, null, null, null);

    /// <summary>
    /// Deja el correo (y sus archivos) con la empresa del DP. La usan la asociación automática y la asignación manual del
    /// superadmin. No guarda: la confirma el SaveChanges de quien llama.
    /// </summary>
    public async Task AplicarAsociacionAsync(CorreoEntrante correo, DerechoPeticion dp, MetodoAsociacionCorreo metodo, decimal confianza, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        ArgumentNullException.ThrowIfNull(dp);
        ArgumentNullException.ThrowIfNull(actor);
        (correo.Estado, correo.TenantId, correo.DerechoPeticionId, correo.ComparendoId) = (EstadoCorreoEntrante.Asociado, dp.TenantId, dp.Id, dp.ComparendoId);
        (correo.MetodoAsociacion, correo.Confianza, correo.AsociadoEn, correo.AsociadoPor) = (metodo, confianza, reloj.Ahora, actor.UsuarioId);
        correo.UltimoError = null;
        var ids = await db.CorreoEntranteAdjuntos.Where(a => a.CorreoId == correo.Id).Select(a => a.ArchivoId).ToListAsync(ct).ConfigureAwait(false);
        foreach (var a in await db.Archivos.Where(a => ids.Contains(a.Id)).ToListAsync(ct).ConfigureAwait(false))
            a.TenantId = dp.TenantId;
        var c = await db.Comparendos.FirstAsync(x => x.Id == dp.ComparendoId, ct).ConfigureAwait(false);
        timeline.Agregar(c, TipoEventoTimeline.CorreoOrganismoAsociado,
            $"Llegó un correo del organismo ({TextoClasificacion(correo.Clasificacion)}) y quedó asociado al DP {dp.Radicado} {(metodo == MetodoAsociacionCorreo.Manual ? "a mano" : $"por {Texto(metodo)}")}.",
            actor, new { correoId = correo.Id, metodo = metodo.ToString(), confianza }, "correo_entrante", correo.Id);
    }

    /// <summary>
    /// Borra los dominios APRENDIDOS y los servidores de descarga (DESCARGA) aprendidos con este correo (desasociar = la
    /// asignación estuvo mal). Los MANUAL no se tocan.
    /// Devuelve los dominios borrados para auditarlos. No guarda.
    /// </summary>
    public async Task<IReadOnlyList<OrganismoTransitoDominio>> OlvidarDominiosAprendidosAsync(Guid correoId, CancellationToken ct)
    {
        var filas = await db.OrganismosTransitoDominio.Where(o => o.CorreoEntranteId == correoId && (o.Origen == OrigenAprendido || o.Origen == OrigenDescarga)).ToListAsync(ct).ConfigureAwait(false);
        db.OrganismosTransitoDominio.RemoveRange(filas);
        return filas;
    }

    /// <summary>
    /// Quita la asociación: el correo vuelve a sin asociar, sin empresa, y sus archivos también. Si este correo guardó el
    /// radicado del organismo en el DP (acuse), se revierte. No guarda.
    /// </summary>
    public async Task QuitarAsociacionAsync(CorreoEntrante correo, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        if (RadicadoGuardado(correo.DatosExtraidos) is { } guardado && correo.DerechoPeticionId is { } dpId)
        {
            var dp = await db.DerechosPeticion.FirstOrDefaultAsync(d => d.Id == dpId, ct).ConfigureAwait(false);
            if (dp?.RadicadoOrganismo == guardado)
                dp.RadicadoOrganismo = null;
        }

        (correo.Estado, correo.TenantId, correo.DerechoPeticionId, correo.ComparendoId) = (EstadoCorreoEntrante.SinAsociar, null, null, null);
        (correo.MetodoAsociacion, correo.Confianza, correo.AsociadoEn, correo.AsociadoPor, correo.SentidoSugerido) = (null, null, null, null, null);
        correo.DatosExtraidos = ConMotivo(correo.DatosExtraidos, motivo);
        var ids = await db.CorreoEntranteAdjuntos.Where(a => a.CorreoId == correo.Id).Select(a => a.ArchivoId).ToListAsync(ct).ConfigureAwait(false);
        foreach (var a in await db.Archivos.Where(a => ids.Contains(a.Id)).ToListAsync(ct).ConfigureAwait(false))
            a.TenantId = null;
    }

    // ---------------- pistas ----------------

    private static List<Pista> PistasDelTexto(CorreoEntrante correo)
    {
        var p = PistasDeTexto.Extraer($"{correo.Asunto}\n{correo.Cuerpo}");
        var lista = new List<Pista>();
        lista.AddRange(p.RadicadosOrganismo.Select(v => new Pista(MetodoAsociacionCorreo.RadicadoOrganismo, v, "texto")));
        lista.AddRange(p.RadicadosDp.Select(v => new Pista(MetodoAsociacionCorreo.RadicadoDp, v, "texto")));
        lista.AddRange(p.Placas.Select(v => new Pista(MetodoAsociacionCorreo.Placa, v, "texto")));
        foreach (var n in p.NumerosLargos)
        {
            if (NumeroComparendo.Normalizar(n) is { } num)
                lista.Add(new Pista(MetodoAsociacionCorreo.NumeroComparendo, num, "texto"));
            if (n.Length is >= 5 and <= 15)
                lista.Add(new Pista(MetodoAsociacionCorreo.DocumentoPeticionario, n, "texto"));
        }

        return lista;
    }

    private static IEnumerable<Pista> PistasDeLectura(LecturaRespuestaDp l)
    {
        if (l.RadicadoOrganismo is { } a)
            yield return new(MetodoAsociacionCorreo.RadicadoOrganismo, a, "adjunto");
        if (l.RadicadoDp is { } b)
            yield return new(MetodoAsociacionCorreo.RadicadoDp, b, "adjunto");
        if (NumeroComparendo.Normalizar(l.NumeroComparendo) is { } c)
            yield return new(MetodoAsociacionCorreo.NumeroComparendo, c, "adjunto");
        if (l.Placa is { } d)
            yield return new(MetodoAsociacionCorreo.Placa, d, "adjunto");
        if (l.DocumentoPeticionario is { } e)
            yield return new(MetodoAsociacionCorreo.DocumentoPeticionario, e, "adjunto");
    }

    /// <summary>El radicado que asignó el organismo: el leído del adjunto o, si el texto trae uno solo, ese.</summary>
    private static string? RadicadoOrganismoDelAcuse(List<Pista> pistas)
    {
        var delAdjunto = pistas.Where(p => p.Metodo == MetodoAsociacionCorreo.RadicadoOrganismo && p.Origen == "adjunto").Select(p => p.Valor).Distinct().ToList();
        if (delAdjunto.Count == 1)
            return delAdjunto[0];
        var delTexto = pistas.Where(p => p.Metodo == MetodoAsociacionCorreo.RadicadoOrganismo).Select(p => p.Valor).Distinct().ToList();
        return delAdjunto.Count == 0 && delTexto.Count == 1 && delTexto[0].Length <= 60 ? delTexto[0] : null;
    }

    /// <summary>DP que corresponden a una pista. Las fuertes valen con cualquier estado ya enviado; las débiles solo con el DP esperando respuesta y dentro de la ventana.</summary>
    private async Task<HashSet<Guid>> CandidatosAsync(Pista p, DateTimeOffset recibido, CancellationToken ct)
    {
        var dia = DateOnly.FromDateTime(recibido.ToOffset(Colombia).DateTime);
        var desde = dia.AddDays(-opciones.Value.VentanaDias);
        var enviados = db.DerechosPeticion.AsNoTracking().Where(d => d.FechaRadicacion != null && d.FechaRadicacion <= dia);
        // «Esperando» = sin respuesta real del organismo: enviado, o con la respuesta automática por desaparición (por
        // confirmar o confirmada), que el correo del organismo viene justo a confirmar o reemplazar.
        var esperando = enviados.Where(d => d.FechaRadicacion >= desde
            && (d.Estado == EstadoDp.Enviado || d.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion));
        IQueryable<Guid> q = p.Metodo switch
        {
            MetodoAsociacionCorreo.RadicadoOrganismo => enviados.Where(d => d.RadicadoOrganismo == p.Valor).Select(d => d.Id),
            MetodoAsociacionCorreo.RadicadoDp => enviados.Where(d => d.Radicado == p.Valor).Select(d => d.Id),
            MetodoAsociacionCorreo.NumeroComparendo => from d in enviados join c in db.Comparendos on d.ComparendoId equals c.Id where c.NumeroNormalizado == p.Valor select d.Id,
            MetodoAsociacionCorreo.Placa => from d in esperando join c in db.Comparendos on d.ComparendoId equals c.Id where c.Placa == p.Valor select d.Id,
            MetodoAsociacionCorreo.DocumentoPeticionario => from d in esperando join c in db.Comparendos on d.ComparendoId equals c.Id where c.NumeroDocumentoInfractor == p.Valor select d.Id,
            _ => Enumerable.Empty<Guid>().AsQueryable(),
        };
        return (await q.Take(200).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
    }

    /// <summary>DP sin respuesta real del organismo (enviado o con respuesta automática), dentro de la ventana, enviados a un buzón del mismo dominio que el remitente.</summary>
    private async Task<HashSet<Guid>> CandidatosPorRemitenteAsync(string dominio, DateTimeOffset recibido, CancellationToken ct)
    {
        if (DominiosGenericos.Contains(dominio))
            return [];
        var dia = DateOnly.FromDateTime(recibido.ToOffset(Colombia).DateTime);
        var desde = dia.AddDays(-opciones.Value.VentanaDias);
        var organismos = await db.OrganismosTransitoDominio.AsNoTracking().Where(o => o.Dominio == dominio && o.Origen != OrigenDescarga).Select(o => o.OrganismoTransitoId).ToListAsync(ct).ConfigureAwait(false);
        var filas = await db.DerechosPeticion.AsNoTracking()
            .Where(d => (d.Estado == EstadoDp.Enviado || d.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion)
                && d.FechaRadicacion != null && d.FechaRadicacion <= dia && d.FechaRadicacion >= desde)
            .Select(d => new { d.Id, d.CorreosDestino, d.OrganismoTransitoId }).Take(5000).ToListAsync(ct).ConfigureAwait(false);
        return filas.Where(f => organismos.Contains(f.OrganismoTransitoId) || f.CorreosDestino.Any(c => Dominio(c) == dominio)).Select(f => f.Id).ToHashSet();
    }

    /// <summary>
    /// Correo gratuito y dominios propios: nunca cuentan como «dominio del organismo» (cualquiera tiene una cuenta ahí), ni se
    /// aprenden. Con uno de estos, el remitente solo vale si es EXACTAMENTE un buzón al que se envió el DP.
    /// </summary>
    public static readonly HashSet<string> DominiosGenericos = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "hotmail.com", "hotmail.es", "outlook.com", "outlook.es", "live.com", "live.com.co", "msn.com",
        "yahoo.com", "yahoo.es", "yahoo.com.co", "ymail.com", "icloud.com", "me.com", "mac.com", "aol.com", "protonmail.com", "proton.me",
        "gmx.com", "zoho.com", "mail.com", "yandex.com", "flitsas.com", "flitsas.io",
        // Proveedores de internet de Colombia: dan buzones a cualquiera.
        "une.net.co", "etb.net.co", "telmex.net.co", "claro.net.co", "emcali.net.co", "epm.net.co", "tigo.com.co", "movistar.com.co",
    };

    /// <summary>Resultado DMARC del remitente según el servidor de correo (columna <c>autenticacion_remitente</c>).</summary>
    public enum Dmarc
    {
        /// <summary>Sin dato (simulado, el servidor no lo mandó, dmarc=none/temperror…): se asocia como antes, sin aprender solo.</summary>
        Desconocido,
        Pasa,
        Falla,
    }

    /// <summary>
    /// Sobre la PRIMERA cabecera Authentication-Results (la que puso nuestro servidor; s3 guarda solo esa):
    /// «dmarc=pass»/«dmarc=bestguesspass» con <c>header.from</c> igual al dominio del remitente (o padre de él) → pasa;
    /// un pass de otro dominio o «dmarc=fail» → falla; sin dmarc (o none/temperror…) → desconocido.
    /// </summary>
    public static Dmarc ResultadoDmarc(string? autenticacion, string? remitente)
    {
        var m = DmarcRegex().Match(autenticacion ?? string.Empty);
        if (!m.Success)
            return Dmarc.Desconocido;
        switch (m.Groups[1].Value.ToLowerInvariant())
        {
            case "fail":
                return Dmarc.Falla;
            case "pass" or "bestguesspass":
                var from = HeaderFromRegex().Match(autenticacion!);
                var host = Host(remitente);
                if (!from.Success || host is null)
                    return Dmarc.Falla;
                var d = from.Groups[1].Value.TrimEnd('.').ToLowerInvariant();
                return host == d || host.EndsWith("." + d, StringComparison.Ordinal) ? Dmarc.Pasa : Dmarc.Falla;
            default:
                return Dmarc.Desconocido;
        }
    }

    /// <summary>Host completo del remitente («x@correo.medellin.gov.co» → «correo.medellin.gov.co»).</summary>
    private static string? Host(string? correo)
    {
        var s = (correo ?? string.Empty).Trim().Trim('<', '>');
        var arroba = s.LastIndexOf('@');
        return arroba < 0 || arroba == s.Length - 1 ? null : s[(arroba + 1)..].Trim().TrimEnd('>', '.').ToLowerInvariant();
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\bdmarc\s*=\s*([a-z]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex DmarcRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"\bheader\.from\s*=\s*([a-z0-9\.\-]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex HeaderFromRegex();

    public const string MotivoRemitenteNoVerificado = "No se pudo verificar el remitente.";

    /// <summary>Valores de <see cref="CorreoSinAsociarDto.AprendizajeDominio"/>.</summary>
    public static class Aprendizaje
    {
        /// <summary>.gov.co con dmarc=pass: se aprende al asignar, sin preguntar.</summary>
        public const string Automatico = "automatico";

        /// <summary>Verificado y no genérico: se ofrece la casilla «Confiar en este dominio para el organismo».</summary>
        public const string Opcional = "opcional";

        /// <summary>Genérico, sin dominio o sin dmarc=pass: nunca se aprende.</summary>
        public const string No = "no";
    }

    /// <summary>La regla ÚNICA de aprendizaje de dominios (la usa el DTO y <see cref="AprenderDominioAsync"/>).</summary>
    public static string AprendizajeDominio(string? remitente, string? autenticacion)
    {
        if (Dominio(remitente) is not { } dominio || DominiosGenericos.Contains(dominio) || dominio.Length > 253 || ResultadoDmarc(autenticacion, remitente) != Dmarc.Pasa)
            return Aprendizaje.No;
        return EsDominioPublico(dominio) ? Aprendizaje.Automatico : Aprendizaje.Opcional;
    }

    /// <summary>Dominios de entidades públicas colombianas: se pueden aprender sin confirmación explícita.</summary>
    public static bool EsDominioPublico(string dominio) => dominio.EndsWith(".gov.co", StringComparison.Ordinal);

    /// <summary>Dominios del organismo de un DP: los de sus buzones de destino más los registrados para el organismo.</summary>
    public async Task<HashSet<string>> DominiosDelDpAsync(DerechoPeticion dp, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dp);
        var dominios = dp.CorreosDestino.Select(Dominio).OfType<string>().ToHashSet(StringComparer.Ordinal);
        // Un servidor de descarga (DESCARGA) NO es un dominio del organismo: no verifica remitentes ni candidatos.
        dominios.UnionWith(await db.OrganismosTransitoDominio.AsNoTracking().Where(o => o.OrganismoTransitoId == dp.OrganismoTransitoId && o.Origen != OrigenDescarga)
            .Select(o => o.Dominio).ToListAsync(ct).ConfigureAwait(false));
        dominios.ExceptWith(DominiosGenericos);
        return dominios;
    }

    /// <summary>
    /// El remitente es del organismo del DP: su dominio está entre los del organismo; con correo gratuito, solo si es
    /// exactamente uno de los buzones de destino.
    /// </summary>
    public async Task<bool> RemitenteVerificadoAsync(string? remitente, DerechoPeticion dp, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dp);
        if (Dominio(remitente) is not { } dominio)
            return false;
        // QA/DEV (SoloRemitentes): un probador vale como del organismo solo si es EXACTAMENTE un buzón de destino del DP.
        if (DominiosGenericos.Contains(dominio) || EsProbador(remitente))
            return dp.CorreosDestino.Any(c => string.Equals(c.Trim(), remitente!.Trim().Trim('<', '>'), StringComparison.OrdinalIgnoreCase));
        return (await DominiosDelDpAsync(dp, ct).ConfigureAwait(false)).Contains(dominio);
    }

    /// <summary>
    /// Segunda vuelta B1: al asignar a mano, el dominio del remitente queda APRENDIDO para el organismo del DP (si no es
    /// gratuito ni propio y no estaba). JULES: solo *.gov.co se aprende sin más; cualquier otro dominio exige que el
    /// superadmin lo confirme (<paramref name="confirmado"/>). Devuelve el dominio aprendido o null. No guarda.
    /// </summary>
    public async Task<string?> AprenderDominioAsync(CorreoEntrante correo, DerechoPeticion dp, Guid? usuario, bool confirmado, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        ArgumentNullException.ThrowIfNull(dp);
        // F0e: aprender exige dmarc=pass; .gov.co se aprende solo, otro dominio solo confirmado; genérico nunca.
        var regla = AprendizajeDominio(correo.Remitente, correo.AutenticacionRemitente);
        // Un probador (QA/DEV) nunca enseña dominios.
        if (EsProbador(correo.Remitente) || regla == Aprendizaje.No || (regla == Aprendizaje.Opcional && !confirmado) || Dominio(correo.Remitente) is not { } dominio)
            return null;
        if ((await DominiosDelDpAsync(dp, ct).ConfigureAwait(false)).Contains(dominio))
            return null;
        db.OrganismosTransitoDominio.Add(new OrganismoTransitoDominio
        {
            Id = Guid.CreateVersion7(), OrganismoTransitoId = dp.OrganismoTransitoId, Dominio = dominio, Origen = OrigenAprendido, CorreoEntranteId = correo.Id,
            CreadoEn = reloj.Ahora, CreadoPor = usuario,
        });
        return dominio;
    }

    /// <summary>El remitente es uno de los probadores de <see cref="OpcionesBuzon.SoloRemitentes"/> (QA/DEV).</summary>
    private bool EsProbador(string? remitente) => opcionesBuzon is { Restringido: true } o && o.EsRemitentePermitido(remitente);

    public const string OrigenAprendido = "APRENDIDO";

    /// <summary>HU #15049: servidor de descarga del organismo (host exacto), aprendido al asignar a mano. No es dominio de remitente.</summary>
    public const string OrigenDescarga = "DESCARGA";

    /// <summary>Servicios de archivos y correo de uso general: nunca se aprenden como servidor de descarga de un organismo.</summary>
    public static readonly HashSet<string> HostsNoAprendibles = new(StringComparer.OrdinalIgnoreCase)
    {
        "google.com", "googleusercontent.com", "googleapis.com", "dropbox.com", "dropboxusercontent.com", "1drv.ms", "live.com",
        "sharepoint.com", "onedrive.com", "wetransfer.com", "we.tl", "box.com", "mega.nz", "mediafire.com", "icloud.com",
        "github.com", "githubusercontent.com", "amazonaws.com", "cloudfront.net", "azurewebsites.net", "blob.core.windows.net",
        "bit.ly", "tinyurl.com", "t.co", "flitsas.com", "flitsas.io",
    };

    /// <summary>
    /// Segunda vuelta B2 + HU #15049: si el correo no trae PDF y el cuerpo trae un enlace de descarga a un dominio del
    /// organismo (o a un servidor de descarga aprendido, pasando o no por un rastreador) de algún DP candidato (por remitente
    /// o por las pistas del texto), lo baja a MEMORIA con <see cref="DescargaPdfEnlace"/>. Quien llama decide si lo guarda.
    /// </summary>
    private async Task<(PdfDescargado? Pdf, string? Motivo, string? HostNoConfiable)> PdfPorEnlaceAsync(CorreoEntrante correo, List<Pista> pistas, CancellationToken ct)
    {
        if (descargaEnlace is null || string.IsNullOrWhiteSpace(correo.Cuerpo) || DescargaPdfEnlace.Enlaces(correo.Cuerpo).Count == 0)
            return (null, null, null);
        var candidatos = new HashSet<Guid>();
        if (Dominio(correo.Remitente) is { } dom && !DominiosGenericos.Contains(dom) && !EsProbador(correo.Remitente) && ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) != Dmarc.Falla)
            candidatos.UnionWith(await CandidatosPorRemitenteAsync(dom, correo.RecibidoEn, ct).ConfigureAwait(false));
        foreach (var p in pistas)
            candidatos.UnionWith(await CandidatosAsync(p, correo.RecibidoEn, ct).ConfigureAwait(false));
        if (candidatos.Count == 0 || candidatos.Count > 50)
            return (null, candidatos.Count == 0 ? "ningún DP candidato para validar el enlace" : "demasiados DP candidatos para validar el enlace", null);
        var dps = await db.DerechosPeticion.AsNoTracking().Where(d => candidatos.Contains(d.Id)).ToListAsync(ct).ConfigureAwait(false);
        var permitidos = await HostsPermitidosAsync(dps, ct).ConfigureAwait(false);
        if (permitidos.Dominios.Count == 0 && permitidos.HostsDescarga.Count == 0)
            return (null, "el organismo no tiene dominios registrados", null);
        var r = await descargaEnlace.BajarAsync(correo.Cuerpo, permitidos, ct).ConfigureAwait(false);
        return (r.Pdf, r.Motivo, r.HostNoConfiable);
    }

    /// <summary>Dominios del organismo, servidores de descarga aprendidos y rastreadores, para los DP dados.</summary>
    private async Task<HostsPermitidos> HostsPermitidosAsync(IReadOnlyCollection<DerechoPeticion> dps, CancellationToken ct)
    {
        var dominios = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dp in dps)
            dominios.UnionWith(await DominiosDelDpAsync(dp, ct).ConfigureAwait(false));
        var organismos = dps.Select(d => d.OrganismoTransitoId).Distinct().ToList();
        var descarga = await db.OrganismosTransitoDominio.AsNoTracking().Where(o => organismos.Contains(o.OrganismoTransitoId) && o.Origen == OrigenDescarga)
            .Select(o => o.Dominio).ToListAsync(ct).ConfigureAwait(false);
        return new HostsPermitidos(dominios, descarga, opciones.Value.Rastreadores);
    }

    /// <summary>Guarda el PDF del enlace como adjunto del correo (sin empresa salvo que se indique). Guarda en la base.</summary>
    private async Task GuardarPdfEnlaceAsync(CorreoEntrante correo, PdfDescargado pdf, Guid? tenantId, CancellationToken ct)
    {
        var archivoId = await archivos.GuardarAsync(tenantId, "buzon", pdf.Nombre, "application/pdf", pdf.Contenido, ct).ConfigureAwait(false);
        db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto
        {
            Id = Guid.CreateVersion7(), CorreoId = correo.Id, ArchivoId = archivoId, Nombre = pdf.Nombre, ContentType = "application/pdf",
            TamanoBytes = pdf.Contenido.LongLength, Sha256 = Lectura.FiltroAdjuntos.Sha256(pdf.Contenido),
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>¿Se puede aprender este host como servidor de descarga? Nombre DNS válido, no rastreador, no servicio general.</summary>
    public bool HostAprendible(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253 || !Uri.TryCreate($"https://{host}/", UriKind.Absolute, out var u)
            || DescargaPdfEnlace.MotivoForma(u) is not null || !host.Contains('.', StringComparison.Ordinal))
            return false;
        var h = DescargaPdfEnlace.Host(u);
        bool De(string d) => h == d || h.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
        return !opciones.Value.Rastreadores.Any(De) && !HostsNoAprendibles.Any(De) && !DominiosGenericos.Any(De);
    }

    /// <summary>
    /// HU #15049: al asignar a mano un correo cuyo enlace de PDF terminó en un host no confiable, ese host queda como
    /// servidor de DESCARGA del organismo del DP (host exacto) y se intenta bajar el PDF de inmediato. Exige remitente sin
    /// DMARC fallido y: del organismo del DP, o *.gov.co verificado, o verificado no genérico CON la confirmación del
    /// superadmin (<paramref name="confirmado"/>, la misma casilla de «Confiar en este dominio»; JULES: un rastreador es un
    /// redirector abierto, así que un tercero con DMARC en regla no puede enseñar su servidor sin que alguien lo confirme).
    /// Devuelve el host aprendido o null. Guarda el adjunto si lo baja (con la empresa del DP); la fila del dominio la confirma
    /// el SaveChanges de quien llama.
    /// </summary>
    public async Task<string?> AprenderServidorDescargaAsync(CorreoEntrante correo, DerechoPeticion dp, Guid? usuario, bool confirmado, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        ArgumentNullException.ThrowIfNull(dp);
        if (HostDescargaPendiente(correo.DatosExtraidos) is not { } host || !HostAprendible(host) || EsProbador(correo.Remitente))
            return null;
        var dmarc = ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente);
        if (dmarc == Dmarc.Falla)
            return null;
        if (!await RemitenteVerificadoAsync(correo.Remitente, dp, ct).ConfigureAwait(false))
        {
            var regla = AprendizajeDominio(correo.Remitente, correo.AutenticacionRemitente);
            if (regla == Aprendizaje.No || (regla == Aprendizaje.Opcional && !confirmado))
                return null;
        }
        host = host.ToLowerInvariant();
        var existe = await db.OrganismosTransitoDominio.AnyAsync(o => o.OrganismoTransitoId == dp.OrganismoTransitoId && o.Dominio == host, ct).ConfigureAwait(false);
        if (!existe)
        {
            db.OrganismosTransitoDominio.Add(new OrganismoTransitoDominio
            {
                Id = Guid.CreateVersion7(), OrganismoTransitoId = dp.OrganismoTransitoId, Dominio = host, Origen = OrigenDescarga, CorreoEntranteId = correo.Id,
                CreadoEn = reloj.Ahora, CreadoPor = usuario,
            });
        }

        // Con el servidor ya confiable, el PDF del correo se baja ahora (si no tenía).
        if (descargaEnlace is not null && !await db.CorreoEntranteAdjuntos.AnyAsync(a => a.CorreoId == correo.Id && a.ContentType == "application/pdf", ct).ConfigureAwait(false))
        {
            var permitidos = await HostsPermitidosAsync([dp], ct).ConfigureAwait(false);
            permitidos = permitidos with { HostsDescarga = permitidos.HostsDescarga.Append(host).Distinct().ToList() };
            var r = await descargaEnlace.BajarAsync(correo.Cuerpo, permitidos, ct).ConfigureAwait(false);
            if (r.Pdf is { } pdf)
                await GuardarPdfEnlaceAsync(correo, pdf, dp.TenantId, ct).ConfigureAwait(false);
        }

        return existe ? null : host;
    }

    /// <summary>El host no confiable al que llevaba el enlace del correo (anotado al evaluar), o null.</summary>
    public static string? HostDescargaPendiente(string? datos)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(datos) ? "{}" : datos);
            return doc.RootElement.TryGetProperty("hostDescarga", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Dominio de la organización: «notificacion.gedo@medellin.gov.co» → «medellin.gov.co»; «x@mail.itagui.gov.co» → «itagui.gov.co».</summary>
    public static string? Dominio(string? correo)
    {
        if (string.IsNullOrWhiteSpace(correo))
            return null;
        var s = correo.Trim().Trim('<', '>');
        var arroba = s.LastIndexOf('@');
        if (arroba < 0 || arroba == s.Length - 1)
            return null;
        var partes = s[(arroba + 1)..].Trim().TrimEnd('>', '.').ToLowerInvariant().Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length < 2)
            return null;
        var largo = partes.Length >= 3 && partes[^1] == "co" && partes[^2] is "gov" or "com" or "edu" or "org" or "net" or "mil" ? 3 : 2;
        return string.Join('.', partes[^Math.Min(largo, partes.Length)..]);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Correo {CorreoId} asociado al DP {DpId} por {Metodo} (confianza {Confianza}).")]
    private static partial void LogAsociado(ILogger logger, Guid correoId, Guid dpId, MetodoAsociacionCorreo metodo, decimal confianza);

    // Sin el cuerpo ni las pistas: solo el motivo (texto fijo nuestro) y cuántos candidatos hubo.
    [LoggerMessage(Level = LogLevel.Information, Message = "Correo {CorreoId} sin asociar: {Motivo} ({Candidatos} candidatos).")]
    private static partial void LogSinAsociar(ILogger logger, Guid correoId, string motivo, int candidatos);

    // ---------------- resultados ----------------

    private async Task<ResultadoAsociacion> SinAsociarAsync(CorreoEntrante correo, IReadOnlyList<Pista> pistas, LecturaRespuestaDp? lectura, string motivo, HashSet<Guid> candidatos, CancellationToken ct, string? hostDescarga = null)
    {
        correo.Estado = EstadoCorreoEntrante.SinAsociar;
        correo.TenantId = null;
        correo.SentidoSugerido = null;
        if (correo.Clasificacion is ClasificacionCorreo.SinClasificar && lectura is not null)
            correo.Clasificacion = Clasificacion(lectura.Tipo);
        correo.DatosExtraidos = Datos(pistas, lectura, null, motivo, candidatos, hostDescarga: hostDescarga);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        LogSinAsociar(logger, correo.Id, motivo, candidatos.Count);
        return Resultado(correo, motivo);
    }

    private async Task<ResultadoAsociacion> FallaTecnicaAsync(CorreoEntrante correo, string mensaje, CancellationToken ct)
    {
        correo.Intentos++;
        correo.UltimoError = mensaje.Length > 500 ? mensaje[..500] : mensaje;
        if (correo.Intentos >= opciones.Value.MaxIntentos)
            return await SinAsociarAsync(correo, [], null, $"No se pudo leer el adjunto tras {correo.Intentos} intentos.", [], ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        // Sigue Pendiente: el trabajo de lectura del buzón lo vuelve a intentar.
        return Resultado(correo, mensaje);
    }

    private static ResultadoAsociacion Resultado(CorreoEntrante c, string? motivo) =>
        new(c.Estado, c.DerechoPeticionId, c.MetodoAsociacion, c.Confianza, c.SentidoSugerido, motivo ?? MotivoGuardado(c.DatosExtraidos));

    /// <summary>
    /// Lo extraído, en JSON. El documento del peticionario se guarda enmascarado (solo los 4 últimos dígitos): los datos
    /// extraídos no deben replicar cédulas completas.
    /// </summary>
    public static string Datos(IEnumerable<Pista> pistas, LecturaRespuestaDp? lectura, string? modelo, string? motivo, IReadOnlyCollection<Guid> candidatos, string? radicadoOrganismoGuardado = null, string? hostDescarga = null, string? detalleTecnico = null) =>
        JsonSerializer.Serialize(new
        {
            version = PromptLecturaRespuesta.Version,
            pistas = pistas.Select(p => new { metodo = p.Metodo.ToString(), valor = p.Metodo == MetodoAsociacionCorreo.DocumentoPeticionario ? Enmascarar(p.Valor) : p.Valor, origen = p.Origen }),
            lectura = lectura is null ? null : new
            {
                tipo = lectura.Tipo.ToString(), sentidoSugerido = lectura.SentidoSugerido?.ToString(), fechaRespuesta = lectura.FechaRespuesta,
                lectura.RadicadoOrganismo, lectura.RadicadoDp, lectura.NumeroComparendo, lectura.Placa,
                documentoPeticionario = lectura.DocumentoPeticionario is { } d ? Enmascarar(d) : null,
            },
            modelo,
            motivo,
            candidatos,
            radicadoOrganismoGuardado,
            hostDescarga,
            detalleTecnico,
        }, Json);

    private static string? RadicadoGuardado(string? datos)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(datos) ? "{}" : datos);
            return doc.RootElement.TryGetProperty("radicadoOrganismoGuardado", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static IReadOnlyList<Guid> Candidatos(string? datos)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(datos) ? "{}" : datos);
            return doc.RootElement.TryGetProperty("candidatos", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String && x.TryGetGuid(out _)).Select(x => x.GetGuid()).ToList()
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string? MotivoGuardado(string? datos)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(datos) ? "{}" : datos);
            return doc.RootElement.TryGetProperty("motivo", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ConMotivo(string? datos, string motivo)
    {
        var mapa = new Dictionary<string, object?>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(datos) ? "{}" : datos);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject())
                    mapa[p.Name] = p.Value.Clone();
        }
        catch (JsonException)
        {
        }

        mapa["motivo"] = motivo;
        mapa["candidatos"] = Array.Empty<Guid>();
        mapa["radicadoOrganismoGuardado"] = null;
        return JsonSerializer.Serialize(mapa, Json);
    }

    public static string Enmascarar(string v) => v.Length <= 4 ? new string('*', v.Length) : $"{new string('*', v.Length - 4)}{v[^4..]}";

    private static ClasificacionCorreo Clasificacion(TipoRespuestaLeida t) => t switch
    {
        TipoRespuestaLeida.AcuseRadicacion => ClasificacionCorreo.AcuseRadicacion,
        TipoRespuestaLeida.EnEstudio => ClasificacionCorreo.EnEstudio,
        TipoRespuestaLeida.Fondo => ClasificacionCorreo.RespuestaFondo,
        _ => ClasificacionCorreo.Otro,
    };

    public static string Texto(MetodoAsociacionCorreo m) => m switch
    {
        MetodoAsociacionCorreo.RadicadoOrganismo => "el radicado del organismo",
        MetodoAsociacionCorreo.RadicadoDp => "el radicado del DP",
        MetodoAsociacionCorreo.NumeroComparendo => "el número de comparendo",
        MetodoAsociacionCorreo.Placa => "la placa",
        MetodoAsociacionCorreo.DocumentoPeticionario => "el documento del peticionario",
        MetodoAsociacionCorreo.RemitenteYFecha => "el remitente y la fecha",
        _ => "asignación manual",
    };

    private static string TextoClasificacion(ClasificacionCorreo c) => c switch
    {
        ClasificacionCorreo.AcuseEntrega => "acuse de entrega",
        ClasificacionCorreo.AcuseRadicacion => "acuse de radicación",
        ClasificacionCorreo.EnEstudio => "en estudio",
        ClasificacionCorreo.RespuestaFondo => "respuesta de fondo",
        _ => "otro",
    };
}

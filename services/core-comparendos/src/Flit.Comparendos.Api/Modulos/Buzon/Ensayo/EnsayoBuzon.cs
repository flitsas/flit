using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Buzon.Ensayo;

/// <summary>Parámetros del ensayo (línea de comandos).</summary>
/// <param name="SinEnlaces">
/// Ronda 5: por defecto NO se piden los enlaces del cuerpo (un GET al enlace cuenta como clic en el rastreador de quien envió);
/// <c>--con-enlaces</c> los activa.
/// </param>
/// <param name="PerfilNoDeseado">Ronda 4: perfil del correo no deseado (solo dominios y conteos; no cambia qué se lee).</param>
/// <param name="SinPdf">Ronda 6: no llama al lector de IA (solo clasificación, ruido y pistas del texto).</param>
/// <param name="MaxLecturasIa">Ronda 6: tope de llamadas al lector en todo el ensayo; al llegar, lo que falta se evalúa sin IA.</param>
public sealed record OpcionesEnsayo(int Dias = 7, int MaxCorreos = 300, bool SinEnlaces = true, bool PerfilNoDeseado = false, bool SinPdf = false, int MaxLecturasIa = 50);

/// <summary>Un dominio de remitente y cuántos correos.</summary>
public sealed record DominioConteo(string Dominio, int Correos);

/// <summary>
/// Ronda 4: perfil del correo no deseado en la ventana, para decidir si se lee. Solo dominios y conteos: sin direcciones,
/// asuntos, cuerpos ni adjuntos. DMARC no se mide (pedir las cabeceras de miles de correos no es barato).
/// </summary>
public sealed record PerfilNoDeseado(int Total, bool Truncado, int GovCo, int DeOrganismosConocidos, int DominiosDistintos, IReadOnlyList<DominioConteo> TopDominios, string? Nota);

/// <summary>Un adjunto tal como lo trataría la lectura: nombre recortado y si pasaría el filtro.</summary>
public sealed record AdjuntoEnsayo(string Nombre, long TamanoBytes, bool PdfValido, string? Motivo);

/// <summary>Cuántos correos de la ventana hay en una carpeta del buzón (las excluidas solo se cuentan).</summary>
public sealed record CarpetaEnsayo(string Nombre, int Correos, bool Excluida);

/// <summary>Un candidato con lo justo para reconocerlo.</summary>
public sealed record CandidatoEnsayo(Guid DerechoPeticionId, string RadicadoDp, string Empresa, string? Placa, string? Organismo);

/// <summary>Lo que la lectura y la asociación harían con un correo. Sin cuerpo completo ni documentos.</summary>
public sealed record CorreoEnsayo(
    DateTimeOffset RecibidoEn,
    string Remitente,
    string Asunto,
    string? Extracto,
    string? Carpeta,
    string Clasificacion,
    bool Ruido,
    string? YaGuardado,
    string Dmarc,
    string? DominioRemitente,
    string AprendizajeDominio,
    bool? RemitenteDelOrganismo,
    IReadOnlyList<AdjuntoEnsayo> Adjuntos,
    IReadOnlyList<string> HostsEnlaces,
    string? PdfEnlace,
    string? MotivoEnlace,
    string? ServidorDescargaPorAprender,
    int PdfsLeidos,
    string? LecturaTipo,
    IReadOnlyList<string> PistasValidadas,
    int PistasSinCoincidencia,
    IReadOnlyList<CandidatoEnsayo> Candidatos,
    string Decision,
    string? Metodo,
    decimal? Confianza,
    string? Motivo,
    string? SentidoSugerido)
{
    /// <summary>Ronda 6: por qué no se leyó el PDF con IA aunque lo tenía («tope de lecturas» o «--sin-pdf»); null si no aplica.</summary>
    public string? LecturaOmitida { get; init; }
}

/// <summary>El reporte completo del ensayo.</summary>
public sealed record ReporteEnsayo(
    DateTimeOffset GeneradoEn,
    string Origen,
    string Buzon,
    int Dias,
    bool LectorDisponible,
    bool BaseEnSoloLectura,
    int Leidos,
    bool Truncado,
    int OmitidosPorRestriccion,
    IReadOnlyList<CarpetaEnsayo> PorCarpeta,
    IReadOnlyDictionary<string, int> PorDecision,
    IReadOnlyList<CorreoEnsayo> Correos)
{
    public PerfilNoDeseado? PerfilNoDeseado { get; init; }

    /// <summary>Ronda 6: llamadas al lector de IA hechas en el ensayo.</summary>
    public int LecturasIa { get; init; }

    /// <summary>Ronda 6: correos que llegaron a la lectura (al menos una llamada).</summary>
    public int CorreosLeidosConIa { get; init; }

    /// <summary>Ronda 6: correos con PDF que se evaluaron sin IA porque se llegó al tope.</summary>
    public int SinIaPorTope { get; init; }

    /// <summary>Ronda 6: «sí», «no (--sin-pdf)» o «no (sin llave)».</summary>
    public string LecturaPdf { get; init; } = string.Empty;

    public int MaxLecturasIa { get; init; }

    public double DuracionSegundos { get; init; }

    /// <summary>Ronda 5: carpetas que fallaron a mitad (diagnóstico sin datos del correo).</summary>
    public IReadOnlyList<string> Fallas { get; init; } = [];
}

/// <summary>
/// HU #15048: la lectura del buzón en modo «qué haría». Lee los correos (solo GET al buzón), los clasifica, filtra el ruido,
/// baja los adjuntos A MEMORIA, verifica el remitente, lee los PDF con el lector (si hay llave) y corre la cascada de
/// asociación con <see cref="AsociadorRespuesta.EvaluarAsync"/>, que no escribe. No guarda correos, archivos ni cursor: todo
/// corre dentro de una transacción de SOLO LECTURA que se revierte al final (si algo intentara escribir, la base lo rechaza).
/// El reporte no lleva cuerpos completos: extractos recortados, correos personales y números largos enmascarados.
/// </summary>
public sealed partial class EnsayoBuzon(
    ComparendosDb db,
    IBuzonCorreo buzon,
    IClasificadorCorreo clasificador,
    AsociadorRespuesta asociador,
    ILectorRespuestaDp lector,
    Reloj reloj,
    OpcionesBuzon? opcionesBuzon = null)
{
    public const int MaxExtracto = 240;

    public async Task<ReporteEnsayo> EjecutarAsync(OpcionesEnsayo opciones, string origen, string direccionBuzon, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(opciones);
        var estrategia = db.Database.CreateExecutionStrategy();
        return await estrategia.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var soloLectura = db.Database.IsNpgsql();
            if (soloLectura)
                await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct).ConfigureAwait(false);
            try
            {
                return await LeerYEvaluarAsync(opciones, origen, direccionBuzon, soloLectura, ct).ConfigureAwait(false);
            }
            finally
            {
                db.ChangeTracker.Clear();
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    private int _lecturasIa;
    private int _correosConIa;
    private int _sinIaPorTope;

    private async Task<ReporteEnsayo> LeerYEvaluarAsync(OpcionesEnsayo opciones, string origen, string direccionBuzon, bool soloLectura, CancellationToken ct)
    {
        var reloj0 = System.Diagnostics.Stopwatch.GetTimestamp();
        (_lecturasIa, _correosConIa, _sinIaPorTope) = (0, 0, 0);
        var lectura = await buzon.LeerNuevosAsync(null, ct).ConfigureAwait(false);
        var mensajes = lectura.MensajesUnicos();
        // JULES: en modo restringido (QA/DEV) lo que no es de un probador ni aparece en el reporte: solo se cuenta.
        var omitidos = 0;
        if (opcionesBuzon is { Restringido: true } restringido)
        {
            omitidos = mensajes.Count(m => !restringido.EsRemitentePermitido(m.Remitente));
            mensajes = mensajes.Where(m => restringido.EsRemitentePermitido(m.Remitente)).ToList();
        }

        // Ronda 3: dónde cae el correo. JULES: después del filtro de QA (los nombres de carpeta son texto libre del buzón);
        // en modo restringido las excluidas tampoco se listan.
        var porCarpeta = mensajes.GroupBy(m => m.Carpeta ?? "(sin dato)", StringComparer.Ordinal)
            .Select(g => new CarpetaEnsayo(g.Key, g.Count(), false))
            .Concat(opcionesBuzon is { Restringido: true } ? Enumerable.Empty<CarpetaEnsayo>() : lectura.Excluidos.Select(kv => new CarpetaEnsayo(kv.Key, kv.Value, true)))
            .OrderByDescending(c => c.Correos).ThenBy(c => c.Nombre, StringComparer.Ordinal).ToList();

        var truncado = lectura.Pendiente || mensajes.Count > opciones.MaxCorreos;
        mensajes = mensajes.OrderByDescending(m => m.RecibidoEn).Take(Math.Max(1, opciones.MaxCorreos)).ToList();
        var ids = mensajes.Select(m => Recortar(m.MessageId.Trim(), 998)).ToList();
        var guardados = await db.CorreosEntrantes.AsNoTracking().Where(c => ids.Contains(c.MessageId))
            .Select(c => new { c.MessageId, c.Estado }).ToDictionaryAsync(c => c.MessageId, c => c.Estado.ToString(), StringComparer.Ordinal, ct).ConfigureAwait(false);

        var correos = new List<CorreoEnsayo>();
        foreach (var m in mensajes)
        {
            ct.ThrowIfCancellationRequested();
            correos.Add(await EvaluarMensajeAsync(m, guardados.GetValueOrDefault(Recortar(m.MessageId.Trim(), 998)), opciones, ct).ConfigureAwait(false));
        }

        var perfil = opciones.PerfilNoDeseado ? await PerfilNoDeseadoAsync(opciones.Dias, ct).ConfigureAwait(false) : null;
        var porDecision = correos.GroupBy(c => c.Decision).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return new ReporteEnsayo(reloj.Ahora, origen, direccionBuzon, opciones.Dias, lector.Disponible, soloLectura, correos.Count, truncado, omitidos, porCarpeta, porDecision, correos)
        {
            PerfilNoDeseado = perfil,
            Fallas = lectura.Fallas,
            LecturasIa = _lecturasIa,
            CorreosLeidosConIa = _correosConIa,
            SinIaPorTope = _sinIaPorTope,
            MaxLecturasIa = opciones.MaxLecturasIa,
            LecturaPdf = !lector.Disponible ? "no (sin llave)" : opciones.SinPdf ? "no (--sin-pdf)" : "sí",
            DuracionSegundos = Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(reloj0).TotalSeconds, 1),
        };
    }

    private async Task<CorreoEnsayo> EvaluarMensajeAsync(MensajeBuzon m, string? yaGuardado, OpcionesEnsayo opciones, CancellationToken ct)
    {
        var clasificacion = await clasificador.ClasificarAsync(m, ct).ConfigureAwait(false);
        var dmarc = AsociadorRespuesta.ResultadoDmarc(m.AutenticacionRemitente, m.Remitente);
        var dominio = AsociadorRespuesta.Dominio(m.Remitente);
        var aprendizaje = AsociadorRespuesta.AprendizajeDominio(m.Remitente, m.AutenticacionRemitente);
        var hosts = DescargaPdfEnlace.Enlaces(m.Cuerpo).Select(DescargaPdfEnlace.Host).Distinct(StringComparer.Ordinal).ToList();
        if (clasificacion == ClasificacionCorreo.Ruido)
        {
            // Lo mismo que la lectura real: ni el correo ni sus adjuntos se tocan.
            return new CorreoEnsayo(m.RecibidoEn, Remitente(m.Remitente), Privado(m.Asunto, 120) ?? string.Empty, null, Privado(m.Carpeta, 60), clasificacion.ToString(), true, yaGuardado,
                dmarc.ToString(), dominio, aprendizaje, null, [], hosts, null, null, null, 0, null, [], 0, [], "Ruido (no se guardaría)", null, null,
                "Correo ajeno a los derechos de petición (V1 o remitente propio).", null);
        }

        var (adjuntos, pdfs) = await AdjuntosAsync(m, ct).ConfigureAwait(false);
        var correo = new CorreoEntrante
        {
            Id = Guid.CreateVersion7(),
            MessageId = Recortar(m.MessageId.Trim(), 998),
            Remitente = Recortar(m.Remitente ?? string.Empty, 254),
            Asunto = Recortar(m.Asunto ?? string.Empty, 300),
            RecibidoEn = m.RecibidoEn.ToUniversalTime(),
            Cuerpo = m.Cuerpo is null ? null : Recortar(m.Cuerpo, LecturaBuzonDp.MaximoCuerpo),
            Clasificacion = clasificacion,
            AutenticacionRemitente = m.AutenticacionRemitente is { } a ? Recortar(a, 1000) : null,
            Estado = EstadoCorreoEntrante.Pendiente,
            CreadoEn = reloj.Ahora,
        };
        // Ronda 6: lecturas de IA con tope (y ninguna con --sin-pdf). El PDF se baja igual a memoria (para el filtro y el reporte).
        var restantes = opciones.SinPdf ? 0 : Math.Max(0, opciones.MaxLecturasIa - _lecturasIa);
        var e = await asociador.EvaluarAsync(correo, pdfs, pdfs.Count > 0, ct, bajarEnlace: !opciones.SinEnlaces, maxLecturas: restantes).ConfigureAwait(false);
        _lecturasIa += e.PdfsLeidos;
        if (e.PdfsLeidos > 0)
            _correosConIa++;
        string? omitida = null;
        if (lector.Disponible && e.PdfsLeidos == 0 && (pdfs.Count > 0 || e.PdfEnlace is not null))
        {
            omitida = opciones.SinPdf ? "--sin-pdf" : restantes == 0 ? "tope de lecturas" : null;
            if (omitida == "tope de lecturas")
                _sinIaPorTope++;
        }

        var candidatos = await CandidatosAsync(e.Candidatos, ct).ConfigureAwait(false);
        bool? delOrganismo = null;
        if ((e.DerechoPeticionId ?? e.Candidatos.FirstOrDefault()) is { } dpId && dpId != Guid.Empty
            && await db.DerechosPeticion.AsNoTracking().FirstOrDefaultAsync(d => d.Id == dpId, ct).ConfigureAwait(false) is { } dp)
            delOrganismo = await asociador.RemitenteVerificadoAsync(m.Remitente, dp, ct).ConfigureAwait(false);

        var decision = e.Decision switch
        {
            DecisionAsociacion.Asociar => $"Asociaría al DP {candidatos.FirstOrDefault(c => c.DerechoPeticionId == e.DerechoPeticionId)?.RadicadoDp ?? e.DerechoPeticionId.ToString()} por {AsociadorRespuesta.Texto(e.Metodo!.Value)}"
                + (e.NotaAcuse is { } nota ? $" · {nota}" : string.Empty)
                + (e.RebotePasaAEnvioFallido && e.MotivoRebote is { } mr ? $" ({Privado(mr, 120)})" : string.Empty),
            DecisionAsociacion.SinAsociar => "Sin asociar (bandeja del superadmin)",
            DecisionAsociacion.FallaTecnica => "Falla técnica (se reintentaría)",
            _ => "Descartaría (no va a la bandeja del superadmin)",
        };
        return new CorreoEnsayo(
            m.RecibidoEn, Remitente(m.Remitente), Privado(m.Asunto, 120) ?? string.Empty, Privado(m.Cuerpo, MaxExtracto), Privado(m.Carpeta, 60), clasificacion.ToString(), false, yaGuardado,
            dmarc.ToString(), dominio, aprendizaje, delOrganismo, adjuntos, hosts, Privado(e.PdfEnlace?.Nombre, 80), e.MotivoEnlace, e.HostDescargaNoConfiable, e.PdfsLeidos,
            e.Lectura?.Tipo.ToString(),
            e.PistasValidadas.Select(p => $"{p.Metodo}: {(p.Metodo == MetodoAsociacionCorreo.DocumentoPeticionario ? AsociadorRespuesta.Enmascarar(p.Valor) : p.Valor)} ({p.Origen})").ToList(),
            e.PistasSinCoincidencia, candidatos, decision, e.Metodo?.ToString(), e.Confianza,
            e.Motivo,
            e.Lectura?.SentidoSugerido?.ToString())
        {
            LecturaOmitida = omitida,
        };
    }

    public const int MaxPaginasPerfil = 40; // 40 × 500 = 20.000 correos

    /// <summary>Ronda 4: recorre el correo no deseado de la ventana pidiendo solo remitente y fecha.</summary>
    private async Task<PerfilNoDeseado> PerfilNoDeseadoAsync(int dias, CancellationToken ct)
    {
        if (buzon is not BuzonGraph graph)
            return new PerfilNoDeseado(0, false, 0, 0, 0, [], "Solo con el buzón real (las muestras no tienen correo no deseado).");
        var (total, remitentes, truncado, falla) = await graph.RemitentesDeCarpetaAsync("junkemail", reloj.Ahora.AddDays(-Math.Max(1, dias)), MaxPaginasPerfil, ct).ConfigureAwait(false);
        var conocidos = await DominiosConocidosAsync(ct).ConfigureAwait(false);
        var dominios = remitentes.Select(r => AsociadorRespuesta.Dominio(r) ?? "(sin remitente)").ToList();
        var top = dominios.GroupBy(d => d, StringComparer.Ordinal).Select(g => new DominioConteo(g.Key, g.Count()))
            .OrderByDescending(d => d.Correos).ThenBy(d => d.Dominio, StringComparer.Ordinal).ToList();
        return new PerfilNoDeseado(total, truncado, dominios.Count(d => AsociadorRespuesta.EsDominioPublico(d)), dominios.Count(conocidos.Contains),
            top.Count, top.Take(20).ToList(),
            falla is null ? "DMARC no medido." : $"DMARC no medido. El perfil se cortó a mitad ({falla}): los números son de lo que alcanzó a leer.");
    }

    /// <summary>Dominios de organismos ya conocidos: correos de radicación de los organismos y dominios registrados (no servidores de descarga).</summary>
    private async Task<HashSet<string>> DominiosConocidosAsync(CancellationToken ct)
    {
        var conocidos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var correos in await db.OrganismosTransito.AsNoTracking().Select(o => o.CorreosRadicacion).ToListAsync(ct).ConfigureAwait(false))
            conocidos.UnionWith(correos.Select(AsociadorRespuesta.Dominio).OfType<string>());
        conocidos.UnionWith(await db.OrganismosTransitoDominio.AsNoTracking().Where(o => o.Origen != AsociadorRespuesta.OrigenDescarga).Select(o => o.Dominio).ToListAsync(ct).ConfigureAwait(false));
        conocidos.ExceptWith(AsociadorRespuesta.DominiosGenericos);
        return conocidos;
    }

    /// <summary>Baja los adjuntos A MEMORIA con el mismo filtro de la lectura real (solo PDF verificado, sin repetir).</summary>
    private async Task<(List<AdjuntoEnsayo> Adjuntos, List<PdfParaLeer> Pdfs)> AdjuntosAsync(MensajeBuzon m, CancellationToken ct)
    {
        var lista = new List<AdjuntoEnsayo>();
        var pdfs = new List<PdfParaLeer>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in m.Adjuntos ?? [])
        {
            // JULES: el nombre del adjunto suele llevar la cédula: va enmascarado como el resto del texto.
            var nombre = Privado(FiltroAdjuntos.NombreSeguro(a.Nombre), 80) ?? "adjunto";
            if (FiltroAdjuntos.MotivoPrevio(a) is { } previo)
            {
                lista.Add(new AdjuntoEnsayo(nombre, a.TamanoBytes, false, previo));
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = await buzon.DescargarAdjuntoAsync(m.MessageId, a.IdEnBuzon, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                lista.Add(new AdjuntoEnsayo(nombre, a.TamanoBytes, false, LecturaBuzonDp.EsDescartePermanente(ex) ? "no se pudo descargar (se descartaría)" : "no se pudo descargar (falla transitoria)"));
                continue;
            }

            if (FiltroAdjuntos.MotivoContenido(bytes) is { } motivo)
            {
                lista.Add(new AdjuntoEnsayo(nombre, bytes.LongLength, false, motivo));
                continue;
            }

            var sha = FiltroAdjuntos.Sha256(bytes);
            if (!vistos.Add(sha))
            {
                lista.Add(new AdjuntoEnsayo(nombre, bytes.LongLength, false, "repetido en el mismo correo"));
                continue;
            }

            lista.Add(new AdjuntoEnsayo(nombre, bytes.LongLength, true, null));
            pdfs.Add(new PdfParaLeer(nombre, bytes, sha));
        }

        return (lista, pdfs);
    }

    private async Task<List<CandidatoEnsayo>> CandidatosAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];
        var lista = ids.Take(20).ToList();
        return await (from d in db.DerechosPeticion.AsNoTracking()
                      join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
                      join e in db.ConfiguracionesEmpresa.AsNoTracking() on d.TenantId equals e.TenantId into es
                      from e in es.DefaultIfEmpty()
                      join o in db.OrganismosTransito.AsNoTracking() on d.OrganismoTransitoId equals o.Id into os
                      from o in os.DefaultIfEmpty()
                      where lista.Contains(d.Id)
                      select new CandidatoEnsayo(d.Id, d.Radicado, e != null && e.EmpresaNombre != null ? e.EmpresaNombre : d.TenantId.ToString(), c.Placa, o != null ? o.Nombre : null))
            .ToListAsync(ct).ConfigureAwait(false);
    }

    // ---------------- privacidad del reporte ----------------

    /// <summary>
    /// Texto para el reporte: espacios colapsados, recortado, correos con la parte local enmascarada y números de 6 o más
    /// dígitos con solo los 4 últimos (cédulas, NIT, teléfonos, radicados: los que coinciden salen aparte en las pistas).
    /// </summary>
    public static string? Privado(string? texto, int maximo)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var t = Espacios().Replace(texto, " ").Trim();
        t = Correo().Replace(t, x => $"{x.Groups[1].Value[0]}***@{x.Groups[2].Value}");
        t = Numero().Replace(t, x => AsociadorRespuesta.Enmascarar(new string(x.Value.Where(char.IsAsciiDigit).ToArray())));
        return t.Length > maximo ? t[..maximo] + "…" : t;
    }

    /// <summary>El remitente: completo si es de una organización; con correo gratuito, la parte local enmascarada (puede ser un ciudadano).</summary>
    public static string Remitente(string? remitente)
    {
        var r = (remitente ?? string.Empty).Trim();
        var dominio = AsociadorRespuesta.Dominio(r);
        if (dominio is null || !AsociadorRespuesta.DominiosGenericos.Contains(dominio))
            return Recortar(r, 254);
        var arroba = r.LastIndexOf('@');
        return arroba <= 0 ? "***" : $"{r[0]}***{r[arroba..]}";
    }

    private static string Recortar(string texto, int maximo) => texto.Length > maximo ? texto[..maximo] : texto;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();

    [GeneratedRegex(@"([A-Za-z0-9._%+\-]+)@([A-Za-z0-9.\-]+\.[A-Za-z]{2,})")]
    private static partial Regex Correo();

    // 6 o más dígitos seguidos, o con separadores de miles («1.036.123.456», «79 795 089»).
    [GeneratedRegex(@"\d{6,}|\b\d{1,3}(?:[.\s]\d{3}){2,3}\b")]
    private static partial Regex Numero();

    // ---------------- escritura del reporte ----------------

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Escribe <c>ensayo-buzon-AAAAMMDD-HHMM.json</c> y <c>.md</c> en la carpeta. Devuelve las dos rutas.</summary>
    public static async Task<(string Json, string Resumen)> EscribirAsync(ReporteEnsayo reporte, string carpeta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reporte);
        Directory.CreateDirectory(carpeta);
        var nombre = $"ensayo-buzon-{reporte.GeneradoEn.ToOffset(TimeSpan.FromHours(-5)):yyyyMMdd-HHmm}";
        var json = Path.Combine(carpeta, nombre + ".json");
        var md = Path.Combine(carpeta, nombre + ".md");
        await File.WriteAllTextAsync(json, JsonSerializer.Serialize(reporte, Json), new UTF8Encoding(false), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(md, Resumen(reporte), new UTF8Encoding(false), ct).ConfigureAwait(false);
        return (json, md);
    }

    /// <summary>Resumen legible en Markdown.</summary>
    public static string Resumen(ReporteEnsayo r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(c, $"# Ensayo de lectura del buzón — {r.GeneradoEn.ToOffset(TimeSpan.FromHours(-5)):yyyy-MM-dd HH:mm} (hora Colombia)");
        sb.AppendLine();
        sb.AppendLine(c, $"- Origen: **{r.Origen}** · buzón `{r.Buzon}` · últimos {r.Dias} días");
        sb.AppendLine(c, $"- Correos evaluados: **{r.Leidos}**{(r.Truncado ? " (hay más: subir `--max`)" : string.Empty)}");
        sb.AppendLine(c, $"- Lectura de PDF: {r.LecturaPdf} · base en solo lectura: {(r.BaseEnSoloLectura ? "sí" : "no")}");
        sb.AppendLine(c, $"- Lecturas de IA: **{r.LecturasIa}** (tope {r.MaxLecturasIa}) · correos que llegaron a la lectura: **{r.CorreosLeidosConIa}** · duración: {r.DuracionSegundos.ToString("0.0", c)} s");
        if (r.SinIaPorTope > 0)
            sb.AppendLine(c, $"- ⚠️ Se llegó al tope de lecturas de IA: {r.SinIaPorTope} correos con PDF se evaluaron solo con el texto (subir `--max-lecturas-ia` si hace falta).");
        sb.AppendLine("- Nada se guardó: ni correos, ni archivos, ni el punto de lectura del buzón.");
        foreach (var falla in r.Fallas)
            sb.AppendLine(c, $"- ⚠️ Una carpeta no se leyó completa: {falla}");
        if (r.OmitidosPorRestriccion > 0)
            sb.AppendLine(c, $"- Modo restringido: {r.OmitidosPorRestriccion} correos de otros remitentes se ignoraron y no se listan.");
        sb.AppendLine();
        sb.AppendLine("| Carpeta | Correos | Se lee |");
        sb.AppendLine("|---|---|---|");
        foreach (var carpeta in r.PorCarpeta)
            sb.AppendLine(c, $"| {Celda(Privado(carpeta.Nombre, 60))} | {carpeta.Correos} | {(carpeta.Excluida ? "no (excluida; total de la carpeta, no solo la ventana)" : "sí (en la ventana)")} |");
        sb.AppendLine();
        if (r.PerfilNoDeseado is { } p)
        {
            sb.AppendLine(c, $"## Correo no deseado en la ventana (perfil; no se lee)");
            sb.AppendLine();
            if (p.Nota is { Length: > 0 } nota)
                sb.AppendLine(c, $"- {nota}");
            sb.AppendLine(c, $"- Total: **{p.Total}**{(p.Truncado ? " (se cortó en el tope del perfil)" : string.Empty)} · dominios distintos: {p.DominiosDistintos}");
            sb.AppendLine(c, $"- De `.gov.co`: **{p.GovCo}** · de dominios de organismos conocidos: **{p.DeOrganismosConocidos}**");
            sb.AppendLine();
            sb.AppendLine("| Dominio del remitente | Correos |");
            sb.AppendLine("|---|---|");
            foreach (var d in p.TopDominios)
                sb.AppendLine(c, $"| {Celda(d.Dominio)} | {d.Correos} |");
            sb.AppendLine();
        }

        sb.AppendLine("| Decisión | Correos |");
        sb.AppendLine("|---|---|");
        foreach (var (k, v) in r.PorDecision)
            sb.AppendLine(c, $"| {Celda(Grupo(k))} | {v} |");
        sb.AppendLine();
        sb.AppendLine("| Recibido | Carpeta | Remitente | Asunto | Clasificación | DMARC | Pistas | Decisión | Sentido sugerido |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var x in r.Correos)
        {
            var decision = x.Motivo is { Length: > 0 } && !x.Decision.StartsWith("Asociaría", StringComparison.Ordinal) ? $"{x.Decision}: {x.Motivo}" : x.Decision;
            if (x.ServidorDescargaPorAprender is { } h)
                decision += $" · enlace termina en `{h}` (se aprende al asignar a mano)";
            if (x.YaGuardado is { } g)
                decision += $" · ya está en la base ({g})";
            sb.AppendLine(c, $"| {x.RecibidoEn.ToOffset(TimeSpan.FromHours(-5)):MM-dd HH:mm} | {Celda(x.Carpeta)} | {Celda(x.Remitente)} | {Celda(x.Asunto)} | {x.Clasificacion}{(x.Ruido ? " (ruido)" : string.Empty)} | {x.Dmarc} | {Celda(string.Join("; ", x.PistasValidadas))} | {Celda(decision)} | {x.SentidoSugerido ?? "—"} |");
        }

        return sb.ToString();
    }

    private static string Grupo(string decision) => decision.StartsWith("Asociaría", StringComparison.Ordinal) ? "Asociaría" : decision;

    private static string Celda(string? t) => string.IsNullOrEmpty(t) ? "—" : t.Replace("|", "\\|", StringComparison.Ordinal).Replace('\n', ' ');
}

internal static class LecturaBuzonExtensiones
{
    /// <summary>Mensajes con Message-ID, sin repetir.</summary>
    public static List<MensajeBuzon> MensajesUnicos(this LecturaBuzon lectura) =>
        lectura.Mensajes.Where(m => !string.IsNullOrWhiteSpace(m.MessageId))
            .GroupBy(m => m.MessageId.Trim(), StringComparer.Ordinal).Select(g => g.First()).ToList();
}

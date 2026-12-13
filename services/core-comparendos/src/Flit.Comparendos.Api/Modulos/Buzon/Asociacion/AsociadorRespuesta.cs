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
    DescargaPdfEnlace? descargaEnlace = null) : IAsociadorRespuesta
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
        if (correo.Clasificacion == ClasificacionCorreo.Ruido)
        {
            // Tráfico ajeno a los DP: ni lectura ni bandeja del superadmin.
            correo.Estado = EstadoCorreoEntrante.Descartado;
            correo.DatosExtraidos = Datos([], null, null, "Correo ajeno a los derechos de petición.", []);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return Resultado(correo, "Correo ajeno a los derechos de petición.");
        }

        // 1. Pistas del texto (deterministas) y del adjunto (lectura con esquema cerrado).
        var pistas = PistasDelTexto(correo);
        await PdfPorEnlaceAsync(correo, pistas, ct).ConfigureAwait(false);
        var lecturas = new List<ResultadoLecturaRespuesta>();
        if (lector.Disponible)
        {
            var adjuntos = await db.CorreoEntranteAdjuntos.AsNoTracking().Where(a => a.CorreoId == correo.Id && a.ContentType == "application/pdf")
                .OrderBy(a => a.Id).Take(opciones.Value.MaxAdjuntosLeidos).ToListAsync(ct).ConfigureAwait(false);
            foreach (var a in adjuntos.Where(a => a.TamanoBytes <= OpcionesAsociacion.MaxBytesAdjunto))
            {
                var leido = await archivos.LeerAsync(a.ArchivoId, ct).ConfigureAwait(false);
                if (leido is not { } l || !LectorRespuestaDp.EsPdf(l.Contenido))
                    continue;
                var r = await lector.LeerAsync(new EntradaLecturaRespuesta(correo.Id, correo.Remitente, correo.Asunto, correo.Cuerpo, l.Contenido, a.Sha256), ct).ConfigureAwait(false);
                if (r.Tecnico)
                    return await FallaTecnicaAsync(correo, r.Motivo ?? "La lectura del adjunto falló.", ct).ConfigureAwait(false);
                if (r.FueraDeEsquema)
                    return await SinAsociarAsync(correo, [], null, $"La lectura del adjunto no es confiable: {r.Motivo}", [], ct).ConfigureAwait(false);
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
        if (remitente.Valor.Length > 0)
            candidatosPorPista[remitente] = await CandidatosPorRemitenteAsync(remitente.Valor, correo.RecibidoEn, ct).ConfigureAwait(false);

        // En DatosExtraidos solo quedan las pistas que coincidieron en la base (JULES: ni cédulas ni números sueltos del cuerpo).
        var validadas = candidatosPorPista.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).ToList();

        foreach (var metodo in Cascada)
        {
            var delMetodo = candidatosPorPista.Where(kv => kv.Key.Metodo == metodo && kv.Value.Count > 0).ToList();
            if (delMetodo.Count == 0)
                continue;
            var union = delMetodo.SelectMany(kv => kv.Value).ToHashSet();
            if (union.Count > 1)
                return await SinAsociarAsync(correo, validadas, lectura, $"Hay más de un derecho de petición posible por {Texto(metodo)}.", union, ct).ConfigureAwait(false);
            var elegido = union.Single();
            // Contradicciones: una pista con candidatos que no incluyen al elegido (el remitente no cuenta: es la más débil).
            var contradicen = candidatosPorPista.Where(kv => kv.Key.Metodo != MetodoAsociacionCorreo.RemitenteYFecha && kv.Value.Count > 0 && !kv.Value.Contains(elegido)).ToList();
            if (contradicen.Count > 0)
            {
                var todos = contradicen.SelectMany(kv => kv.Value).Append(elegido).ToHashSet();
                return await SinAsociarAsync(correo, validadas, lectura, "Las pistas del correo apuntan a derechos de petición distintos.", todos, ct).ConfigureAwait(false);
            }

            // JULES: la asociación automática exige (a) un dato del DP en el correo, no solo el remitente, y (b) que el
            // remitente sea del dominio de un buzón al que se envió ESE DP. Si no, decide el superadmin con el candidato.
            var dp = await db.DerechosPeticion.FirstAsync(d => d.Id == elegido, ct).ConfigureAwait(false);
            // F0e (JULES): si el servidor dice que el remitente NO pasó DMARC, nada que dependa del remitente se hace solo.
            if (ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) == Dmarc.Falla)
                return await SinAsociarAsync(correo, validadas, lectura, MotivoRemitenteNoVerificado, [elegido], ct).ConfigureAwait(false);
            if (metodo == MetodoAsociacionCorreo.RemitenteYFecha)
                return await SinAsociarAsync(correo, validadas, lectura, "Solo coincide el remitente: el correo no cita ningún dato del derecho de petición.", [elegido], ct).ConfigureAwait(false);
            if (!await RemitenteVerificadoAsync(correo.Remitente, dp, ct).ConfigureAwait(false))
                return await SinAsociarAsync(correo, validadas, lectura, "El remitente no es un buzón del organismo al que se envió el derecho de petición.", [elegido], ct).ConfigureAwait(false);

            var corroboran = candidatosPorPista.Count(kv => kv.Key.Metodo != metodo && kv.Value.Contains(elegido));
            var confianza = Math.Min(0.99m, ConfianzaBase(metodo) + (0.05m * corroboran));
            var acuse = correo.Clasificacion == ClasificacionCorreo.AcuseRadicacion || lectura?.Tipo == TipoRespuestaLeida.AcuseRadicacion;
            if (correo.Clasificacion is ClasificacionCorreo.SinClasificar or ClasificacionCorreo.Otro && lectura is not null)
                correo.Clasificacion = Clasificacion(lectura.Tipo);
            correo.SentidoSugerido = lectura?.SentidoSugerido;
            // El acuse (con remitente ya verificado) guarda el radicado del organismo; queda anotado para revertirlo al desasociar.
            var radOrg = acuse && dp.RadicadoOrganismo is null ? RadicadoOrganismoDelAcuse(pistas) : null;
            if (radOrg is not null)
                dp.RadicadoOrganismo = radOrg;
            correo.DatosExtraidos = Datos(validadas, lectura, null, null, [], radOrg);
            await AplicarAsociacionAsync(correo, dp, metodo, confianza, Actor.Sistema, ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            LogAsociado(logger, correo.Id, dp.Id, metodo, confianza);
            return Resultado(correo, null);
        }

        return await SinAsociarAsync(correo, validadas, lectura, "Ninguna pista del correo coincide con un derecho de petición enviado.", [], ct).ConfigureAwait(false);
    }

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
    /// Borra los dominios APRENDIDOS con este correo (desasociar = la asignación estuvo mal). Los MANUAL no se tocan.
    /// Devuelve los dominios borrados para auditarlos. No guarda.
    /// </summary>
    public async Task<IReadOnlyList<OrganismoTransitoDominio>> OlvidarDominiosAprendidosAsync(Guid correoId, CancellationToken ct)
    {
        var filas = await db.OrganismosTransitoDominio.Where(o => o.CorreoEntranteId == correoId && o.Origen == "APRENDIDO").ToListAsync(ct).ConfigureAwait(false);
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
        var organismos = await db.OrganismosTransitoDominio.AsNoTracking().Where(o => o.Dominio == dominio).Select(o => o.OrganismoTransitoId).ToListAsync(ct).ConfigureAwait(false);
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
        dominios.UnionWith(await db.OrganismosTransitoDominio.AsNoTracking().Where(o => o.OrganismoTransitoId == dp.OrganismoTransitoId)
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
        if (DominiosGenericos.Contains(dominio))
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
        if (regla == Aprendizaje.No || (regla == Aprendizaje.Opcional && !confirmado) || Dominio(correo.Remitente) is not { } dominio)
            return null;
        if ((await DominiosDelDpAsync(dp, ct).ConfigureAwait(false)).Contains(dominio))
            return null;
        db.OrganismosTransitoDominio.Add(new OrganismoTransitoDominio
        {
            Id = Guid.CreateVersion7(), OrganismoTransitoId = dp.OrganismoTransitoId, Dominio = dominio, Origen = "APRENDIDO", CorreoEntranteId = correo.Id,
            CreadoEn = reloj.Ahora, CreadoPor = usuario,
        });
        return dominio;
    }

    /// <summary>
    /// Segunda vuelta B2: si el correo no trae PDF y el cuerpo trae un enlace de descarga a un dominio del organismo de
    /// algún DP candidato (por remitente o por las pistas del texto), lo baja con <see cref="DescargaPdfEnlace"/> y lo deja
    /// como adjunto (sin empresa, dominio «buzon») para la lectura normal.
    /// </summary>
    private async Task PdfPorEnlaceAsync(CorreoEntrante correo, List<Pista> pistas, CancellationToken ct)
    {
        if (descargaEnlace is null || string.IsNullOrWhiteSpace(correo.Cuerpo) || DescargaPdfEnlace.Enlaces(correo.Cuerpo).Count == 0)
            return;
        if (await db.CorreoEntranteAdjuntos.AnyAsync(a => a.CorreoId == correo.Id && a.ContentType == "application/pdf", ct).ConfigureAwait(false))
            return;
        var candidatos = new HashSet<Guid>();
        if (Dominio(correo.Remitente) is { } dom && !DominiosGenericos.Contains(dom) && ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) != Dmarc.Falla)
            candidatos.UnionWith(await CandidatosPorRemitenteAsync(dom, correo.RecibidoEn, ct).ConfigureAwait(false));
        foreach (var p in pistas)
            candidatos.UnionWith(await CandidatosAsync(p, correo.RecibidoEn, ct).ConfigureAwait(false));
        if (candidatos.Count == 0 || candidatos.Count > 50)
            return;
        var dominios = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dp in await db.DerechosPeticion.AsNoTracking().Where(d => candidatos.Contains(d.Id)).ToListAsync(ct).ConfigureAwait(false))
            dominios.UnionWith(await DominiosDelDpAsync(dp, ct).ConfigureAwait(false));
        if (dominios.Count == 0)
            return;
        var (pdf, _) = await descargaEnlace.BajarAsync(correo.Cuerpo, dominios, ct).ConfigureAwait(false);
        if (pdf is null)
            return;
        var archivoId = await archivos.GuardarAsync(null, "buzon", pdf.Nombre, "application/pdf", pdf.Contenido, ct).ConfigureAwait(false);
        db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto
        {
            Id = Guid.CreateVersion7(), CorreoId = correo.Id, ArchivoId = archivoId, Nombre = pdf.Nombre, ContentType = "application/pdf",
            TamanoBytes = pdf.Contenido.LongLength, Sha256 = Lectura.FiltroAdjuntos.Sha256(pdf.Contenido),
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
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

    private async Task<ResultadoAsociacion> SinAsociarAsync(CorreoEntrante correo, List<Pista> pistas, LecturaRespuestaDp? lectura, string motivo, HashSet<Guid> candidatos, CancellationToken ct)
    {
        correo.Estado = EstadoCorreoEntrante.SinAsociar;
        correo.TenantId = null;
        correo.SentidoSugerido = null;
        if (correo.Clasificacion is ClasificacionCorreo.SinClasificar && lectura is not null)
            correo.Clasificacion = Clasificacion(lectura.Tipo);
        correo.DatosExtraidos = Datos(pistas, lectura, null, motivo, candidatos);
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
    public static string Datos(IEnumerable<Pista> pistas, LecturaRespuestaDp? lectura, string? modelo, string? motivo, IReadOnlyCollection<Guid> candidatos, string? radicadoOrganismoGuardado = null) =>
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

    private static string Enmascarar(string v) => v.Length <= 4 ? new string('*', v.Length) : $"{new string('*', v.Length - 4)}{v[^4..]}";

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

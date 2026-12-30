using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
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

    /// <summary>Ronda 7: con lo que se sabe hoy, el DP pasa a envío fallido (no le llegó a NINGUNO de sus buzones, DP Enviado y sin respuesta).</summary>
    public bool RebotePasaAEnvioFallido { get; init; }

    /// <summary>Los buzones del organismo de ese envío.</summary>
    public IReadOnlyCollection<string> Buzones { get; init; } = [];

    /// <summary>A quién no le llegó, según un rebote que sí manda un servidor de correo: al aplicar, sus correos dejan de decir «Enviado».</summary>
    public IReadOnlyCollection<string> Rebotados { get; init; } = [];

    /// <summary>Lo confirmó una persona: no se le aplican las reglas que solo buscan un rebote falso.</summary>
    public bool Confirmado { get; init; }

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
/// <remarks>
/// DP 2.0 (S3.6): se decide por carta. Los comparendos de una misma carta son un solo candidato (<see cref="UnoPorCartaAsync"/>), y el correo
/// queda en la carta: qué dice de cada comparendo lo confirma una persona.
/// </remarks>
public sealed partial class AsociadorRespuesta(
    ComparendosDb db,
    ILectorRespuestaDp lector,
    RegistroArchivos archivos,
    Timeline timeline,
    Reloj reloj,
    Microsoft.Extensions.Options.IOptions<OpcionesAsociacion> opciones,
    ILogger<AsociadorRespuesta> logger,
    EstadosCarta cartas,
    IRespuestasCarta respuestas,
    DerechosPeticion.ServicioDp servicioDp,
    DescargaPdfEnlace? descargaEnlace = null,
    OpcionesBuzon? opcionesBuzon = null) : IAsociadorRespuesta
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
            return NoExiste;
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

        return await AplicarAsync(correoId, e, ct).ConfigureAwait(false);
    }

    /// <summary>La lectura pudo tardar minutos: aquí se vuelve a leer todo, con la carta y el correo bloqueados, y se escribe junto.</summary>
    private Task<ResultadoAsociacion> AplicarAsync(Guid correoId, EvaluacionCorreo e, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var (correo, dp) = await BloquearAsync(correoId, e.DerechoPeticionId!.Value, ct).ConfigureAwait(false);
            if (correo is not { Estado: EstadoCorreoEntrante.Pendiente })
                return correo is null ? NoExiste : Resultado(correo, null);
            // La carta se descartó mientras se leía: el correo sigue pendiente y se vuelve a evaluar en la próxima lectura.
            if (dp is null)
                return Resultado(correo, "La carta se descartó mientras se leía el correo.");

            string Extraidos(string? radicado) => Datos(e.PistasValidadas, e.Lectura, null, e.NotaAcuse, [], radicado, e.HostDescargaNoConfiable, e.MotivoTecnico);
            correo.DatosExtraidos = Extraidos(null);
            await AplicarAsociacionAsync(correo, dp, e.Metodo!.Value, e.Confianza!.Value, Actor.Sistema, ct).ConfigureAwait(false);
            // El acuse (con remitente ya verificado) guarda el radicado del organismo; queda anotado para revertirlo al desasociar.
            if (e.RadicadoOrganismoAcuse is { } radicado && await CambiarRadicadoOrganismoAsync(correo, null, radicado, ct).ConfigureAwait(false))
                correo.DatosExtraidos = Extraidos(radicado);
            if (e.Rebotados.Count > 0)
                (correo.DatosExtraidos, _, _) = await AplicarReboteAsync(correo, dp, e, ct).ConfigureAwait(false);

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            LogAsociado(logger, correo.Id, dp.Id, e.Metodo.Value, e.Confianza.Value);
            return Resultado(correo, null);
        });

    /// <summary>
    /// El correo de cada buzón que rebotó queda «Rebotado», y si ya no le llegó a ninguno, la carta falla. Con la carta bloqueada: ni otro
    /// rebote ni el cierre del envío de otro buzón se cruzan. Si la carta aún se está enviando, decide <see cref="DerechosPeticion.ReaccionDp"/> con
    /// el último correo. Devuelve los datos extraídos, la nota que llevan y si el envío cambió.
    /// </summary>
    private async Task<(string Datos, string? Nota, bool Cambio)> AplicarReboteAsync(CorreoEntrante correo, DerechoPeticion dp, EvaluacionCorreo e, CancellationToken ct)
    {
        string Extraidos(string? nota, List<Guid>? ids) => Datos(e.PistasValidadas, e.Lectura, null, nota, [], detalleTecnico: e.MotivoTecnico, correosRebotados: ids);
        // Otra vez con la carta bloqueada: el radicado pudo llegar mientras se leía el rebote.
        if (await TieneRadicadoAsync(dp, correo.CartaInsistenciaId, ct).ConfigureAwait(false))
            return (Extraidos(NotaReboteRadicado, null), NotaReboteRadicado, false);

        var motivo = e.MotivoRebote ?? "el buzón del organismo no existe o rechazó el correo";
        var (desde, hasta) = (e.Confirmado ? DateTimeOffset.MinValue : correo.RecibidoEn - PlazoRebote, correo.RecibidoEn + EstadosCarta.MargenRebote);
        var enviados = await DelUltimoEnvio(dp, correo.CartaInsistenciaId)
            .Where(m => m.Estado == EstadoComunicacion.Enviado && (m.EnviadoEn ?? m.CreadoEn) <= hasta && (m.EnviadoEn ?? m.CreadoEn) >= desde)
            .Select(m => new { m.Id, m.Destinatarios }).ToListAsync(ct).ConfigureAwait(false);
        var ids = enviados.Where(m => Para(m.Destinatarios) is { Count: > 0 } para && para.All(e.Rebotados.Contains)).Select(m => m.Id).ToList();
        // Uno que se abrió entre tanto no se pisa.
        await db.Comunicaciones.Where(m => ids.Contains(m.Id) && m.Estado == EstadoComunicacion.Enviado)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoComunicacion.Rebotado).SetProperty(m => m.MotivoFallo, motivo), ct).ConfigureAwait(false);

        var sinRecibir = e.Rebote ? (await SinRecibirAsync(dp, correo.CartaInsistenciaId, e.Buzones, e.Rebotados, desde, correo.RecibidoEn, ct).ConfigureAwait(false)).SinRecibir : [];
        var nota = e.NotaAcuse ?? NotaRebote(sinRecibir.Count, e.Buzones.Count, correo.CartaInsistenciaId is not null);
        var cambio = ids.Count > 0;
        if (sinRecibir.Count > 0 && sinRecibir.Count == e.Buzones.Count)
        {
            var destinatario = string.Join(", ", sinRecibir);
            cambio = dp.CartaId is { } carta
                ? await respuestas.MarcarReboteAsync(dp.TenantId, carta, correo.CartaInsistenciaId, destinatario, motivo, correo.RecibidoEn, ct).ConfigureAwait(false)
                : await servicioDp.MarcarReboteAsync(dp, destinatario, motivo, correo.RecibidoEn, ct).ConfigureAwait(false);
            nota = cambio ? NotaRebote(sinRecibir.Count, e.Buzones.Count, correo.CartaInsistenciaId is not null) : NotaReboteSinEfecto;
        }

        return (Extraidos(nota, ids), nota, cambio);
    }

    /// <summary>El correo dice que otro no se entregó.</summary>
    public static bool EsRebote(CorreoEntrante correo)
    {
        ArgumentNullException.ThrowIfNull(correo);
        return correo.Clasificacion == ClasificacionCorreo.AcuseEntrega && AcusesEntrega.EsRebote(correo.Asunto, correo.Cuerpo);
    }

    /// <summary>
    /// Quien lo asignó a mano confirma que de verdad rebotó: el mismo efecto que uno comprobado. Va después de
    /// <see cref="AplicarAsociacionAsync"/>, con todo bloqueado. Si el envío no cambiaría, se lo dice y no se asigna. No guarda.
    /// </summary>
    public async Task ConfirmarReboteAsync(CorreoEntrante correo, DerechoPeticion dp, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        ArgumentNullException.ThrowIfNull(dp);
        var rebotados = EsRebote(correo) ? AcusesEntrega.DestinatariosQueConfirmaAlguien(correo.Cuerpo, opcionesBuzon?.Buzon) : [];
        var destinos = correo.CartaInsistenciaId is { } insistencia
            ? await db.CartaDpInsistencias.AsNoTracking().Where(i => i.Id == insistencia).Select(i => i.CorreosDestino).SingleAsync(ct).ConfigureAwait(false)
            : dp.CorreosDestino;
        var buzones = Buzones(destinos);
        var esDelOrganismo = buzones.Overlaps(rebotados);
        var (datos, nota, cambio) = await AplicarReboteAsync(correo, dp, new EvaluacionCorreo(DecisionAsociacion.Asociar, dp.Id, MetodoAsociacionCorreo.Manual, 1m, null, [], 0, [dp.Id], null, null, 0, null, null, null)
        {
            Rebote = esDelOrganismo, Buzones = buzones, Rebotados = rebotados, Confirmado = true, NotaAcuse = esDelOrganismo ? null : NotaReboteCopia,
            MotivoRebote = AcusesEntrega.MotivoCliente(correo.Cuerpo), MotivoTecnico = AcusesEntrega.MotivoCorto(correo.Cuerpo),
        }, ct).ConfigureAwait(false);
        if (!cambio)
            throw ReglaException.Conflicto("REBOTE_SIN_EFECTO", nota == NotaReboteRadicado
                ? "El organismo ya le dio radicado a este envío, así que sí lo recibió. Asigna el correo sin confirmar el rebote."
                : "Con este correo el envío no cambia: no nombra un buzón al que se envió, es de un envío anterior, ya estaba contado o el organismo ya respondió. Asígnalo sin confirmar el rebote.");
        correo.DatosExtraidos = datos;
    }

    /// <summary>El organismo le dio su radicado a este envío: lo recibió, diga lo que diga un rebote.</summary>
    private async Task<bool> TieneRadicadoAsync(DerechoPeticion dp, Guid? insistenciaId, CancellationToken ct) => insistenciaId is { } id
        ? await db.CartaDpInsistencias.AnyAsync(i => i.Id == id && i.RadicadoOrganismo != null, ct).ConfigureAwait(false)
        : dp.RadicadoOrganismo is not null;

    private static HashSet<string> Buzones(IEnumerable<string> correos) => correos.Select(c => c.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Para asociar: la carta con sus filas y después el correo, bloqueados hasta que termine la transacción y leídos otra vez. El derecho de
    /// petición vuelve vacío si la carta se descartó mientras tanto.
    /// </summary>
    internal async Task<(CorreoEntrante? Correo, DerechoPeticion? Dp)> BloquearAsync(Guid correoId, Guid dpId, CancellationToken ct)
    {
        ExigirTransaccion();
        // Sin seguimiento y con sus filas: lo que se carga antes de bloquearlo no muestra lo que acaba de registrar otro.
        if (await db.DerechosPeticion.AsNoTracking().FirstOrDefaultAsync(d => d.Id == dpId, ct).ConfigureAwait(false) is { CartaId: { } cartaId, TenantId: var tenant })
            await cartas.AbrirAsync(tenant, cartaId, ct, conSusFilas: true).ConfigureAwait(false);
        var correo = await BloquearCorreoAsync(correoId, ct).ConfigureAwait(false);
        return (correo, await db.DerechosPeticion.FirstOrDefaultAsync(d => d.Id == dpId, ct).ConfigureAwait(false));
    }

    internal async Task<CorreoEntrante?> BloquearCorreoAsync(Guid correoId, CancellationToken ct)
    {
        ExigirTransaccion();
        return (await db.CorreosEntrantes.FromSqlInterpolated($"SELECT * FROM comparendos.correo_entrante WHERE id = {correoId} FOR UPDATE").ToListAsync(ct).ConfigureAwait(false)).SingleOrDefault();
    }

    /// <summary>Sin transacción, un candado se suelta en la misma consulta que lo toma.</summary>
    private void ExigirTransaccion()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Asociar un correo exige una transacción abierta.");
    }

    private static readonly ResultadoAsociacion NoExiste = new(EstadoCorreoEntrante.SinAsociar, null, null, null, null, "El correo no existe.");

    private static string NotaRebote(int sinRecibir, int buzones, bool insistencia) => sinRecibir == buzones
        ? $"Rebote: {(insistencia ? "la insistencia" : "el DP")} pasa a envío fallido para reenviar."
        : $"Rebote de {sinRecibir} de {buzones} buzones del organismo: el DP no cambia si le llega a otro.";

    /// <summary>Un servidor avisa que no pudo entregar en horas o pocos días. Uno que llega después no es de fiar.</summary>
    private static readonly TimeSpan PlazoRebote = TimeSpan.FromDays(7);

    /// <summary>Un rebote cita el correo que no se entregó: uno o dos radicados. Muchos son un intento de acertarle a alguno.</summary>
    private const int MaxRadicadosRebote = 5;

    public const string NotaReboteSinEfecto = "Rebote: solo se asocia, el envío no cambia.";
    public const string NotaReboteRadicado = "Rebote de un envío al que el organismo ya le dio radicado: solo se asocia, el envío no cambia.";
    public const string NotaReboteTarde = "Rebote que llegó más de 7 días después del envío: solo se asocia, el envío no cambia.";
    private const string NotaReboteCopia = "Rebotó una copia: el DP no cambia.";
    public const string MotivoReboteDesconocido = "Rebote de un servidor que no es el nuestro ni el del organismo: lo revisa el superadmin.";
    public const string MotivoReboteSinComprobar = "Rebote que dice venir de nuestro servidor de correo, pero no se pudo comprobar: lo revisa el superadmin.";
    public const string MotivoReboteMuchosRadicados = "Rebote que cita más de 5 radicados: lo revisa el superadmin.";
    public const string MotivoReboteOtraDireccion = "Rebote que nombra una dirección a la que no se mandó este envío: puede ser de otro correo. Lo revisa el superadmin.";
    public const string MotivoReboteAsunto = "Rebote con una dirección de correo en el asunto: puede ser de otro correo. Lo revisa el superadmin.";
    public const string MotivoReboteSinDireccion = "Rebote que no dice a qué buzón no llegó: lo revisa el superadmin.";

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

        // Con la constancia de radicación puede venir la respuesta: manda la respuesta, sin importar en qué orden vengan.
        var lectura = lecturas.Select(l => l.Lectura!)
            .MinBy(l => l.Tipo switch { TipoRespuestaLeida.Fondo => 0, TipoRespuestaLeida.EnEstudio => 1, TipoRespuestaLeida.AcuseRadicacion => 2, _ => 3 });
        pistas = pistas.DistinctBy(p => (p.Metodo, p.Valor)).ToList();

        // 2. Cada pista contra la base. La primera de la cascada con candidatos decide; las demás no pueden contradecirla.
        var candidatosPorPista = await CandidatosAsync(pistas, correo.RecibidoEn, ct).ConfigureAwait(false);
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
            var dp = await db.DerechosPeticion.AsNoTracking().FirstAsync(d => d.Id == elegido, ct).ConfigureAwait(false);
            // Contradicciones: una pista con candidatos que no incluyen al elegido (el remitente no cuenta: es la más débil).
            var contradicen = candidatosPorPista.Where(kv => kv.Key.Metodo != MetodoAsociacionCorreo.RemitenteYFecha && kv.Value.Count > 0 && !kv.Value.Contains(elegido)).ToList();
            // Una placa solo busca lo que espera respuesta. Si también es de la carta elegida, donde ya se contestó, no la contradice; salvo que a
            // esa carta no le falte nada: entonces la respuesta es de la que espera, aunque venga en el hilo viejo.
            if (contradicen.Exists(kv => kv.Key.Metodo == MetodoAsociacionCorreo.Placa))
            {
                var suyas = await PlacasSiEsperaAsync(dp, ct).ConfigureAwait(false);
                contradicen.RemoveAll(kv => kv.Key.Metodo == MetodoAsociacionCorreo.Placa && suyas.Contains(kv.Key.Valor));
            }

            if (contradicen.Count > 0)
                return Fin(DecisionAsociacion.SinAsociar, "Las pistas del correo apuntan a derechos de petición distintos.", contradicen.SelectMany(kv => kv.Value).Append(elegido).ToHashSet());

            // JULES: la asociación automática exige (a) un dato del DP en el correo, no solo el remitente, y (b) que el
            // remitente sea del dominio de un buzón al que se envió ESE DP. Si no, decide el superadmin con el candidato.
            // F0e (JULES): si el servidor dice que el remitente NO pasó DMARC, nada que dependa del remitente se hace solo.
            if (ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) == Dmarc.Falla)
                return Fin(DecisionAsociacion.SinAsociar, MotivoRemitenteNoVerificado, [elegido]);
            if (metodo == MetodoAsociacionCorreo.RemitenteYFecha)
                return Fin(DecisionAsociacion.SinAsociar, "Solo coincide el remitente: el correo no cita ningún dato del derecho de petición.", [elegido]);
            if (!await RemitenteVerificadoAsync(correo.Remitente, dp, ct).ConfigureAwait(false))
                return Fin(DecisionAsociacion.SinAsociar, "El remitente no es un buzón del organismo al que se envió el derecho de petición.", [elegido]);

            var corroboran = candidatosPorPista.Count(kv => kv.Key.Metodo != metodo && kv.Value.Contains(elegido));
            var confianza = Math.Min(0.99m, ConfianzaBase(metodo) + (0.05m * corroboran));
            var acuse = correo.Clasificacion == ClasificacionCorreo.AcuseRadicacion
                || (correo.Clasificacion == ClasificacionCorreo.Otro && ClasificadorReglas.HablaDeRadicacion(correo.Asunto, correo.Cuerpo)) || lecturas.Exists(l => l.Lectura!.Tipo == TipoRespuestaLeida.AcuseRadicacion);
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
        var fallidos = rebote ? AcusesEntrega.DestinatariosFallidos(correo.Cuerpo, opcionesBuzon?.Buzon) : [];
        var coinciden = new List<(DerechoPeticion Dp, CartaDpInsistencia? Insistencia, HashSet<string> Buzones, List<string> Destinos)>();
        if (radicados.Count > 0)
        {
            var insistencias = await db.CartaDpInsistencias.AsNoTracking().Where(i => radicados.Contains(i.Radicado)).Take(10).ToListAsync(ct).ConfigureAwait(false);
            var ids = await UnoPorCartaAsync(await ConRadicadoAsync(db.DerechosPeticion, radicados, ct).ConfigureAwait(false), 10, ct).ConfigureAwait(false);
            foreach (var dp in await db.DerechosPeticion.AsNoTracking().Where(d => ids.Contains(d.Id)).ToListAsync(ct).ConfigureAwait(false))
            {
                // La insistencia cita también el radicado de su carta: si está la insistencia, el acuse es de ella.
                var insistencia = insistencias.Where(i => i.CartaId == dp.CartaId).MaxBy(i => i.Numero);
                var buzones = Buzones(insistencia?.CorreosDestino ?? dp.CorreosDestino);
                var destinos = buzones.Where(correos.Contains).ToList();
                if (destinos.Count > 0)
                    coinciden.Add((dp, insistencia, buzones, destinos));
            }
        }

        if (coinciden.Count == 0)
            return Evaluacion(DecisionAsociacion.Descartar, $"{MotivoAcuseAjeno}.");
        if (coinciden.Count > 1)
            return Evaluacion(DecisionAsociacion.SinAsociar, "El acuse cita más de un derecho de petición.") with { Candidatos = coinciden.Select(x => x.Dp.Id).ToList() };

        var (elegido, deInsistencia, destinosDp, citados) = coinciden[0];
        EvaluacionCorreo LoRevisaAlguien(string motivo) => Evaluacion(DecisionAsociacion.SinAsociar, motivo) with { Candidatos = [elegido.Id] };
        if (rebote && radicados.Count > MaxRadicadosRebote)
            return LoRevisaAlguien(MotivoReboteMuchosRadicados);
        // JULES (S3.6): «postmaster@» lo puede usar cualquiera. Solo cuenta el servidor nuestro, que es el que envía, o el del organismo
        // con DMARC en regla. Lo demás queda para el superadmin con el candidato (y sus PDF siguen sin empresa).
        var servidorNuestro = AcusesEntrega.RemitenteDeServidor(correo.Remitente) && Lectura.ClasificadorReglas.EsDominioPropio(correo.Remitente);
        if (servidorNuestro ? !EntroDeAdentro(correo.AutenticacionRemitente, correo.Remitente)
            : ResultadoDmarc(correo.AutenticacionRemitente, correo.Remitente) != Dmarc.Pasa || !await RemitenteVerificadoAsync(correo.Remitente, elegido, ct).ConfigureAwait(false))
            return LoRevisaAlguien(!rebote ? "Acuse de un remitente no verificado: lo revisa el superadmin." : servidorNuestro ? MotivoReboteSinComprobar : MotivoReboteDesconocido);
        // JULES: un rebote verdadero, de un correo ajeno que cita el radicado y el buzón, no puede tumbar la carta. Basta una dirección a la
        // que no se mandó este envío. Y el informe repite el asunto: nuestros correos no llevan una dirección ahí, así que la puso otro.
        if (rebote && AcusesEntrega.Correos(correo.Asunto).Count > 0)
            return LoRevisaAlguien(MotivoReboteAsunto);
        if (rebote && fallidos.Count == 0)
            return LoRevisaAlguien(MotivoReboteSinDireccion);
        if (rebote && !AcusesEntrega.DelInforme(correo.Cuerpo, opcionesBuzon?.Buzon).IsSubsetOf(await EnviadoAAsync(elegido, deInsistencia, ct).ConfigureAwait(false)))
            return LoRevisaAlguien(MotivoReboteOtraDireccion);
        var pista = new Pista(MetodoAsociacionCorreo.RadicadoDp, deInsistencia?.Radicado ?? elegido.Radicado, "texto");
        var rebotados = fallidos.Where(destinosDp.Contains).ToList();
        var esReboteDelDp = rebote && rebotados.Count > 0;
        // JULES: además, quien envía el rebote debe ser una cuenta de servidor (mailer-daemon, postmaster…).
        var deServidor = AcusesEntrega.RemitenteDeServidor(correo.Remitente);
        // Envío fallido solo si no le llegó a NINGUNO de los buzones del DP (como el envío: fallido solo si fallaron todos) y el DP está
        // Enviado y sin respuesta.
        var radicado = await TieneRadicadoAsync(elegido, deInsistencia?.Id, ct).ConfigureAwait(false);
        var (sinRecibir, tarde) = esReboteDelDp && deServidor && !radicado
            ? await SinRecibirAsync(elegido, deInsistencia?.Id, destinosDp, rebotados, correo.RecibidoEn - PlazoRebote, correo.RecibidoEn, ct).ConfigureAwait(false) : ([], false);
        var espera = deInsistencia is null
            ? await db.DerechosPeticion.AnyAsync(d => (d.Id == elegido.Id || (elegido.CartaId != null && d.CartaId == elegido.CartaId)) && d.Estado == EstadoDp.Enviado && d.RespuestaOrigen == null, ct).ConfigureAwait(false)
            : deInsistencia.Estado == EstadoCartaDp.Enviada;
        var motivo = rebote ? AcusesEntrega.MotivoCliente(correo.Cuerpo) : null;
        var nota = !rebote ? "Confirmación de entrega o de lectura: el DP no cambia."
            : !esReboteDelDp ? NotaReboteCopia
            : !deServidor ? "Rebote que no viene de un servidor de correo: solo se asocia."
            : radicado ? NotaReboteRadicado
            : tarde ? NotaReboteTarde
            : sinRecibir.Count == 0 ? "Rebote de un envío anterior al último: el DP no cambia."
            : sinRecibir.Count == destinosDp.Count && !espera ? "Rebote de un DP que ya tiene respuesta o no está enviado: solo se asocia."
            : NotaRebote(sinRecibir.Count, destinosDp.Count, deInsistencia is not null);
        return new EvaluacionCorreo(DecisionAsociacion.Asociar, elegido.Id, MetodoAsociacionCorreo.RadicadoDp, ConfianzaBase(MetodoAsociacionCorreo.RadicadoDp),
            null, [pista], 0, [elegido.Id], null, null, 0, null, null, null)
        {
            Rebote = esReboteDelDp,
            RebotePasaAEnvioFallido = espera && sinRecibir.Count == destinosDp.Count,
            Buzones = destinosDp,
            // También las copias: su correo rebotó igual, aunque la carta no dependa de ellas.
            Rebotados = deServidor && !radicado ? fallidos : [],
            DestinatarioFallido = esReboteDelDp ? string.Join(", ", rebotados) : citados[0],
            MotivoRebote = motivo,
            MotivoTecnico = rebote ? AcusesEntrega.MotivoCorto(correo.Cuerpo) : null,
            NotaAcuse = nota,
        };
    }

    /// <summary>
    /// A qué buzones del organismo no les llegó el último envío: su correo falló o ya rebotó, o lo dice este rebote (si es posterior a la salida
    /// de ese correo; si no, es de un envío anterior). Uno en cola o por reintentar todavía puede llegar. Tarde: todos los que nombra salieron
    /// antes de <paramref name="desde"/>, así que ninguno se cuenta.
    /// </summary>
    private async Task<(List<string> SinRecibir, bool Tarde)> SinRecibirAsync(DerechoPeticion dp, Guid? insistenciaId, IReadOnlyCollection<string> buzones, IReadOnlyCollection<string> rebotados, DateTimeOffset desde,
        DateTimeOffset recibidoEn, CancellationToken ct)
    {
        var salidas = (await DelUltimoEnvio(dp, insistenciaId).Select(m => new { m.Destinatarios, m.Estado, Salio = m.EnviadoEn ?? m.CreadoEn }).ToListAsync(ct).ConfigureAwait(false))
            .SelectMany(m => Para(m.Destinatarios).Select(b => (Buzon: b, m.Estado, m.Salio)))
            .GroupBy(m => m.Buzon, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(m => m.Salio), StringComparer.Ordinal);
        return ([.. buzones.Where(b => salidas.TryGetValue(b, out var s)
            ? s.Estado is EstadoComunicacion.Fallido or EstadoComunicacion.Rebotado || (rebotados.Contains(b) && s.Salio <= recibidoEn + EstadosCarta.MargenRebote && s.Salio >= desde)
            : rebotados.Contains(b))], buzones.Where(rebotados.Contains).All(b => salidas.TryGetValue(b, out var s) && s.Salio < desde));
    }

    private IQueryable<ComunicacionSaliente> DelUltimoEnvio(DerechoPeticion dp, Guid? insistenciaId)
    {
        // Todos los comparendos de una carta guardan los correos de su último intento.
        var ids = dp.ComunicacionIds;
        return db.Comunicaciones.AsNoTracking().Where(m => m.TenantId == dp.TenantId && (insistenciaId == null ? ids.Contains(m.Id) : m.CartaInsistenciaId == insistenciaId));
    }

    /// <summary>Todas las direcciones a las que se mandó la carta (o la insistencia) en cualquier intento, con sus copias.</summary>
    private async Task<HashSet<string>> EnviadoAAsync(DerechoPeticion dp, CartaDpInsistencia? insistencia, CancellationToken ct)
    {
        var (ids, carta, insistenciaId) = (dp.ComunicacionIds, dp.CartaId, insistencia?.Id);
        var copias = insistencia?.CorreosCopia ?? await db.CartasDp.Where(c => c.Id == carta).Select(c => c.CorreosCopia).FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? [];
        var correos = await db.Comunicaciones.AsNoTracking().Where(m => m.TenantId == dp.TenantId && (insistenciaId != null ? m.CartaInsistenciaId == insistenciaId
            : ids.Contains(m.Id) || (carta != null && m.CartaId == carta && m.CartaInsistenciaId == null))).Select(m => m.Destinatarios).ToListAsync(ct).ConfigureAwait(false);
        return Buzones([.. insistencia?.CorreosDestino ?? dp.CorreosDestino, .. copias, .. correos.SelectMany(Direcciones)]);
    }

    /// <summary>«Para», «cc» y «bcc» de un correo ya registrado.</summary>
    private static List<string> Direcciones(string destinatarios)
    {
        using var doc = JsonDocument.Parse(destinatarios);
        return [.. doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array).SelectMany(p => p.Value.EnumerateArray())
            .Select(x => x.ValueKind == JsonValueKind.Object ? x.GetProperty("email").GetString() : x.GetString()).OfType<string>()];
    }

    private static List<string> Para(string destinatarios) => [.. Correo.ServicioCorreo.Para(destinatarios).Select(b => b.Trim().ToLowerInvariant())];

    private static EvaluacionCorreo Evaluacion(DecisionAsociacion decision, string motivo) =>
        new(decision, null, null, null, null, [], 0, [], motivo, null, 0, null, null, null);

    /// <summary>
    /// Deja el correo (y sus archivos) con la empresa del DP. La usan la asociación automática y la asignación manual del
    /// superadmin, con todo bloqueado por <see cref="BloquearAsync"/>. No guarda: la confirma el SaveChanges de quien llama.
    /// </summary>
    public async Task AplicarAsociacionAsync(CorreoEntrante correo, DerechoPeticion dp, MetodoAsociacionCorreo metodo, decimal confianza, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        ArgumentNullException.ThrowIfNull(dp);
        ArgumentNullException.ThrowIfNull(actor);
        ExigirTransaccion();
        TomarLectura(correo);
        var carta = dp.CartaId is { } id ? await cartas.AbrirAsync(dp.TenantId, id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta") : null;
        var renglones = carta?.Renglones ?? [new RenglonAbierto(dp, await db.Comparendos.FirstAsync(x => x.Id == dp.ComparendoId, ct).ConfigureAwait(false))];
        // Con varios comparendos no se dice de cuál es: lo confirma una persona, uno por uno.
        var unico = renglones.Count == 1 ? renglones[0] : null;
        (correo.Estado, correo.TenantId, correo.CartaId, correo.DerechoPeticionId, correo.ComparendoId) = (EstadoCorreoEntrante.Asociado, dp.TenantId, dp.CartaId, unico?.Dp.Id, unico?.Comparendo.Id);
        correo.CartaInsistenciaId = carta is null ? null : await InsistenciaCitadaAsync(correo, carta.Carta.Id, ct).ConfigureAwait(false);
        (correo.MetodoAsociacion, correo.Confianza, correo.AsociadoEn, correo.AsociadoPor) = (metodo, confianza, reloj.Ahora, actor.UsuarioId);
        correo.UltimoError = null;
        var ids = await db.CorreoEntranteAdjuntos.Where(a => a.CorreoId == correo.Id).Select(a => a.ArchivoId).ToListAsync(ct).ConfigureAwait(false);
        foreach (var a in await db.Archivos.Where(a => ids.Contains(a.Id)).ToListAsync(ct).ConfigureAwait(false))
            a.TenantId = dp.TenantId;
        foreach (var (_, c) in renglones)
            timeline.Agregar(c, TipoEventoTimeline.CorreoOrganismoAsociado,
                $"Llegó un correo del organismo ({TextoClasificacion(correo.Clasificacion)}) y quedó asociado {(unico is null ? "a la carta" : "al DP")} {dp.Radicado} {(metodo == MetodoAsociacionCorreo.Manual ? "a mano" : $"por {Texto(metodo)}")}.",
                actor, new { correoId = correo.Id, metodo = metodo.ToString(), confianza }, "correo_entrante", correo.Id);
    }

    /// <summary>
    /// El tipo y el sentido que se leyeron del PDF y quedaron guardados. Vale igual si lo asigna una persona, o si se desasocia y se vuelve a
    /// asignar: sin esto la respuesta no queda por confirmar y se podría insistir diciendo que no contestaron.
    /// </summary>
    private static void TomarLectura(CorreoEntrante correo)
    {
        if (LecturaGuardada(correo.DatosExtraidos) is not { } lectura)
            return;
        // «Se remite respuesta al radicado…» parece un acuse por su texto, pero el PDF dice lo que es.
        if (correo.Clasificacion is ClasificacionCorreo.SinClasificar or ClasificacionCorreo.Otro
            || (correo.Clasificacion is ClasificacionCorreo.AcuseRadicacion && lectura.Tipo is TipoRespuestaLeida.Fondo or TipoRespuestaLeida.EnEstudio))
            correo.Clasificacion = Clasificacion(lectura.Tipo);
        correo.SentidoSugerido = lectura.Sentido;
    }

    /// <summary>La última insistencia de la carta que nombra el correo (o su adjunto), por su radicado o por el que le dio el organismo.</summary>
    private async Task<Guid?> InsistenciaCitadaAsync(CorreoEntrante correo, Guid cartaId, CancellationToken ct)
    {
        var texto = $"{correo.Asunto}\n{correo.Cuerpo}\n{correo.DatosExtraidos}";
        bool Cita(string? radicado) => radicado is not null && System.Text.RegularExpressions.Regex.IsMatch(texto, $"(?<![A-Z0-9]){System.Text.RegularExpressions.Regex.Escape(radicado)}(?![A-Z0-9])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var suyas = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.CartaId == cartaId).OrderByDescending(i => i.Numero)
            .Select(i => new { i.Id, i.Radicado, i.RadicadoOrganismo }).ToListAsync(ct).ConfigureAwait(false);
        return suyas.FirstOrDefault(i => Cita(i.Radicado) || Cita(i.RadicadoOrganismo))?.Id;
    }

    /// <summary>
    /// El radicado que dio el organismo, solo si hoy es <paramref name="actual"/>. Va en la insistencia, si el correo es de una; si no, en la
    /// carta y en cada comparendo, que lo repite. Devuelve si cambió algo. No guarda.
    /// </summary>
    private async Task<bool> CambiarRadicadoOrganismoAsync(CorreoEntrante correo, string? actual, string? nuevo, CancellationToken ct)
    {
        if (correo.CartaInsistenciaId is { } insistenciaId)
        {
            var insistencia = await db.CartaDpInsistencias.FirstOrDefaultAsync(i => i.Id == insistenciaId && i.RadicadoOrganismo == actual, ct).ConfigureAwait(false);
            if (insistencia is null)
                return false;
            insistencia.RadicadoOrganismo = nuevo;
            return true;
        }

        var carta = await db.CartasDp.FirstOrDefaultAsync(c => c.Id == correo.CartaId && c.TenantId == correo.TenantId && c.RadicadoOrganismo == actual, ct).ConfigureAwait(false);
        var dps = await db.DerechosPeticion.Where(d => d.TenantId == correo.TenantId && (d.Id == correo.DerechoPeticionId || (d.CartaId != null && d.CartaId == correo.CartaId)) && d.RadicadoOrganismo == actual)
            .ToListAsync(ct).ConfigureAwait(false);
        if (carta is not null)
            carta.RadicadoOrganismo = nuevo;
        foreach (var dp in dps)
            dp.RadicadoOrganismo = nuevo;
        return carta is not null || dps.Count > 0;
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
    /// radicado del organismo en el DP (acuse), se revierte. Exige una transacción con la carta bloqueada. No guarda.
    /// </summary>
    public async Task QuitarAsociacionAsync(CorreoEntrante correo, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        ExigirTransaccion();
        if (RadicadoGuardado(correo.DatosExtraidos) is { } guardado)
            await CambiarRadicadoOrganismoAsync(correo, guardado, null, ct).ConfigureAwait(false);
        // Si el rebote no era de este envío, los correos que marcó vuelven a como estaban, y la carta o la insistencia que falló por él, también.
        if (Ids(correo.DatosExtraidos, "correosRebotados") is { Count: > 0 } rebotados)
        {
            var marcados = db.Comunicaciones.Where(m => rebotados.Contains(m.Id) && m.TenantId == correo.TenantId && m.Estado == EstadoComunicacion.Rebotado);
            var devueltos = await marcados.Select(m => m.Id).ToListAsync(ct).ConfigureAwait(false);
            await marcados.ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoComunicacion.Enviado).SetProperty(m => m.MotivoFallo, (string?)null), ct).ConfigureAwait(false);
            if (devueltos.Count > 0 && correo is { TenantId: { } empresa, CartaId: { } carta })
                await respuestas.QuitarReboteAsync(empresa, carta, correo.CartaInsistenciaId, devueltos, ct).ConfigureAwait(false);
        }

        (correo.Estado, correo.TenantId, correo.DerechoPeticionId, correo.ComparendoId) = (EstadoCorreoEntrante.SinAsociar, null, null, null);
        (correo.CartaId, correo.CartaInsistenciaId) = (null, null);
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
        foreach (var c in l.NumerosComparendo)
            yield return new(MetodoAsociacionCorreo.NumeroComparendo, c, "adjunto");
        foreach (var d in l.Placas)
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

    /// <summary>
    /// Un candidato por carta: la representa su primer comparendo, sea cual sea la pista. Sin esto, una carta de 250 parecería 250 posibles y
    /// ningún correo suyo se asociaría solo.
    /// </summary>
    private async Task<HashSet<Guid>> UnoPorCartaAsync(IQueryable<DerechoPeticion> dps, int tope, CancellationToken ct)
    {
        var claves = await dps.Select(d => d.CartaId ?? d.Id).Distinct().Take(tope).ToListAsync(ct).ConfigureAwait(false);
        return [.. (await PrimerosAsync(claves, ct).ConfigureAwait(false)).Values];
    }

    /// <summary>De cada carta, o de cada DP sin carta, el que la representa.</summary>
    private async Task<Dictionary<Guid, Guid>> PrimerosAsync(List<Guid> claves, CancellationToken ct) =>
        claves.Count == 0 ? [] : await db.DerechosPeticion.AsNoTracking()
            .Where(d => (d.CartaId == null && claves.Contains(d.Id))
                || (d.CartaId != null && claves.Contains(d.CartaId.Value) && !db.DerechosPeticion.Any(x => x.CartaId == d.CartaId && x.Orden < d.Orden)))
            .Select(d => new { Clave = d.CartaId ?? d.Id, d.Id }).ToDictionaryAsync(x => x.Clave, x => x.Id, ct).ConfigureAwait(false);

    /// <summary>Las placas de los comparendos de la carta de ese DP, contestados o no. Ninguna si ya se contestaron todos.</summary>
    private async Task<List<string>> PlacasSiEsperaAsync(DerechoPeticion dp, CancellationToken ct)
    {
        var suyos = db.DerechosPeticion.AsNoTracking().Where(d => dp.CartaId == null ? d.Id == dp.Id : d.CartaId == dp.CartaId);
        if (!await suyos.AnyAsync(d => d.Estado == EstadoDp.Enviado || d.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion, ct).ConfigureAwait(false))
            return [];
        return await (from d in suyos join c in db.Comparendos on d.ComparendoId equals c.Id where c.Placa != null select c.Placa!).Distinct().ToListAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Los de esos radicados, el de la carta o el de una insistencia. Se llega por la carta: en <c>derecho_peticion</c> el radicado solo tiene
    /// índice cuando no hay carta, y con una sola consulta la base recorrería la tabla entera por cada correo.
    /// </summary>
    private async Task<IQueryable<DerechoPeticion>> ConRadicadoAsync(IQueryable<DerechoPeticion> dps, IReadOnlyCollection<string> radicados, CancellationToken ct)
    {
        var deCartas = await db.CartasDp.AsNoTracking().Where(c => radicados.Contains(c.Radicado)).Select(c => c.Id)
            .Union(db.CartaDpInsistencias.AsNoTracking().Where(i => radicados.Contains(i.Radicado)).Select(i => i.CartaId)).ToListAsync(ct).ConfigureAwait(false);
        return dps.Where(d => (d.CartaId == null && radicados.Contains(d.Radicado)) || (d.CartaId != null && deCartas.Contains(d.CartaId.Value)));
    }

    /// <summary>Los que el organismo radicó con ese número, en la carta o en una insistencia.</summary>
    private async Task<IQueryable<DerechoPeticion>> ConRadicadoOrganismoAsync(IQueryable<DerechoPeticion> dps, string radicado, CancellationToken ct)
    {
        var deInsistencias = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.RadicadoOrganismo == radicado).Select(i => i.CartaId).ToListAsync(ct).ConfigureAwait(false);
        return dps.Where(d => d.RadicadoOrganismo == radicado || (d.CartaId != null && deInsistencias.Contains(d.CartaId.Value)));
    }

    /// <summary>
    /// DP que corresponden a cada pista, uno por carta. Las fuertes valen con cualquier estado ya enviado; las débiles solo con el DP esperando
    /// respuesta y dentro de la ventana. Los comparendos y las placas van cada uno en una sola consulta: un oficio puede citar los 250 de una carta.
    /// </summary>
    private async Task<Dictionary<Pista, HashSet<Guid>>> CandidatosAsync(List<Pista> pistas, DateTimeOffset recibido, CancellationToken ct)
    {
        var resultado = new Dictionary<Pista, HashSet<Guid>>();
        if (pistas.Count == 0)
            return resultado;
        var dia = DateOnly.FromDateTime(recibido.ToOffset(Colombia).DateTime);
        var desde = dia.AddDays(-opciones.Value.VentanaDias);
        // Al insistir, los comparendos toman la fecha nueva: un correo de antes se compara con la de la carta.
        var enviados = db.DerechosPeticion.AsNoTracking().Where(d => d.FechaRadicacion <= dia || db.CartasDp.Any(k => k.Id == d.CartaId && k.FechaRadicacion <= dia));
        // «Esperando» = sin respuesta real del organismo: enviado, o con la respuesta automática por desaparición (por
        // confirmar o confirmada), que el correo del organismo viene justo a confirmar o reemplazar.
        var esperando = enviados.Where(d => d.FechaRadicacion >= desde
            && (d.Estado == EstadoDp.Enviado || d.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion));
        var numeros = pistas.Where(p => p.Metodo == MetodoAsociacionCorreo.NumeroComparendo).Select(p => p.Valor).Distinct().ToList();
        var placas = pistas.Where(p => p.Metodo == MetodoAsociacionCorreo.Placa).Select(p => p.Valor).Distinct().ToList();
        var porNumero = numeros.Count == 0 ? [] : await (from d in enviados join c in db.Comparendos on d.ComparendoId equals c.Id
                                                         where numeros.Contains(c.NumeroNormalizado) select new { Valor = c.NumeroNormalizado, Clave = d.CartaId ?? d.Id }).Distinct().ToListAsync(ct).ConfigureAwait(false);
        var porPlaca = placas.Count == 0 ? [] : await (from d in esperando join c in db.Comparendos on d.ComparendoId equals c.Id
                                                       where c.Placa != null && placas.Contains(c.Placa) select new { Valor = c.Placa!, Clave = d.CartaId ?? d.Id }).Distinct().ToListAsync(ct).ConfigureAwait(false);
        var primeros = await PrimerosAsync([.. porNumero.Concat(porPlaca).Select(x => x.Clave).Distinct()], ct).ConfigureAwait(false);
        var deNumero = porNumero.ToLookup(x => x.Valor, x => primeros[x.Clave], StringComparer.Ordinal);
        var dePlaca = porPlaca.ToLookup(x => x.Valor, x => primeros[x.Clave], StringComparer.Ordinal);

        foreach (var p in pistas)
        {
            resultado[p] = p.Metodo switch
            {
                MetodoAsociacionCorreo.RadicadoOrganismo => await UnoPorCartaAsync(await ConRadicadoOrganismoAsync(enviados, p.Valor, ct).ConfigureAwait(false), 200, ct).ConfigureAwait(false),
                MetodoAsociacionCorreo.RadicadoDp => await UnoPorCartaAsync(await ConRadicadoAsync(enviados, [p.Valor], ct).ConfigureAwait(false), 200, ct).ConfigureAwait(false),
                MetodoAsociacionCorreo.NumeroComparendo => [.. deNumero[p.Valor]],
                MetodoAsociacionCorreo.Placa => [.. dePlaca[p.Valor]],
                MetodoAsociacionCorreo.DocumentoPeticionario => await UnoPorCartaAsync(
                    from d in esperando join c in db.Comparendos on d.ComparendoId equals c.Id where c.NumeroDocumentoInfractor == p.Valor select d, 200, ct).ConfigureAwait(false),
                _ => [],
            };
        }

        return resultado;
    }

    /// <summary>DP sin respuesta real del organismo (enviado o con respuesta automática), dentro de la ventana, enviados a un buzón del mismo dominio que el remitente.</summary>
    private async Task<HashSet<Guid>> CandidatosPorRemitenteAsync(string dominio, DateTimeOffset recibido, CancellationToken ct)
    {
        if (DominiosGenericos.Contains(dominio))
            return [];
        var dia = DateOnly.FromDateTime(recibido.ToOffset(Colombia).DateTime);
        var desde = dia.AddDays(-opciones.Value.VentanaDias);
        var organismos = await db.OrganismosTransitoDominio.AsNoTracking().Where(o => o.Dominio == dominio && o.Origen != OrigenDescarga).Select(o => o.OrganismoTransitoId).ToListAsync(ct).ConfigureAwait(false);
        var ids = await UnoPorCartaAsync(db.DerechosPeticion.Where(d => (d.Estado == EstadoDp.Enviado || d.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion)
            && d.FechaRadicacion != null && d.FechaRadicacion <= dia && d.FechaRadicacion >= desde), 5000, ct).ConfigureAwait(false);
        var filas = await db.DerechosPeticion.AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.CorreosDestino, d.OrganismoTransitoId, Copia = db.CartasDp.Where(k => k.Id == d.CartaId).Select(k => k.CorreosCopia).FirstOrDefault() }).ToListAsync(ct).ConfigureAwait(false);
        return filas.Where(f => organismos.Contains(f.OrganismoTransitoId) || f.CorreosDestino.Concat(f.Copia ?? []).Any(c => Dominio(c) == dominio)).Select(f => f.Id).ToHashSet();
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
    /// un pass de otro dominio o «dmarc=fail» → falla; none, temperror… o sin cabecera → desconocido. JULES: antes del resultado van valores
    /// en los que influye quien envía. Con dos «dmarc=» o dos «header.from=» distintos no se sabe cuál puso el servidor, y una cabecera sin
    /// «dmarc=» quedó cortada antes de llegar a él → falla, igual que si no se pudo leer o llegó al máximo que se guarda. Repetido no es ambiguo: Microsoft puede escribir
    /// otra vez el dominio dentro de «arc=pass (…)».
    /// </summary>
    public static Dmarc ResultadoDmarc(string? autenticacion, string? remitente)
    {
        var (_, resultados) = Lectura.AutenticacionCorreo.Separar(autenticacion);
        var dichos = DmarcRegex().Matches(resultados);
        if (Lectura.AutenticacionCorreo.Incompleta(autenticacion) || Distintos(dichos) > 1 || Distintos(HeaderFromRegex().Matches(resultados)) > 1)
            return Dmarc.Falla;
        if (dichos.Count == 0)
            return string.IsNullOrWhiteSpace(resultados) ? Dmarc.Desconocido : Dmarc.Falla;
        switch (dichos[0].Groups[1].Value.ToLowerInvariant())
        {
            case "fail":
                return Dmarc.Falla;
            case "pass" or "bestguesspass":
                var from = HeaderFromRegex().Match(resultados);
                var host = Host(remitente);
                if (!from.Success || host is null)
                    return Dmarc.Falla;
                var d = from.Groups[1].Value.TrimEnd('.').ToLowerInvariant();
                return host == d || host.EndsWith("." + d, StringComparison.Ordinal) ? Dmarc.Pasa : Dmarc.Falla;
            default:
                return Dmarc.Desconocido;
        }
    }

    private static int Distintos(System.Text.RegularExpressions.MatchCollection valores) =>
        valores.Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>
    /// Un correo que firma nuestro servidor salió de adentro, donde no se verifica: vale con dmarc=pass, con none y sin cabecera. No vale con otro
    /// resultado, con una cabecera que no lo trae (se guarda recortada, y quien envía la puede alargar), si el servidor anotó que entró de afuera
    /// ni si las cabeceras no se pudieron leer o quedaron cortadas.
    /// </summary>
    internal static bool EntroDeAdentro(string? autenticacion, string? remitente)
    {
        var (entrada, resultados) = Lectura.AutenticacionCorreo.Separar(autenticacion);
        if (string.Equals(entrada, "Anonymous", StringComparison.OrdinalIgnoreCase) || Lectura.AutenticacionCorreo.Incompleta(autenticacion))
            return false;
        var dmarc = ResultadoDmarc(resultados, remitente);
        return resultados.Length == 0 || dmarc == Dmarc.Pasa
            || (dmarc == Dmarc.Desconocido && DmarcRegex().Match(resultados) is { Success: true } dicho && dicho.Groups[1].Value.Equals("none", StringComparison.OrdinalIgnoreCase));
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
        var dominios = (await BuzonesAsync(dp, ct).ConfigureAwait(false)).Select(Dominio).OfType<string>().ToHashSet(StringComparer.Ordinal);
        // Un servidor de descarga (DESCARGA) NO es un dominio del organismo: no verifica remitentes ni candidatos.
        dominios.UnionWith(await db.OrganismosTransitoDominio.AsNoTracking().Where(o => o.OrganismoTransitoId == dp.OrganismoTransitoId && o.Origen != OrigenDescarga)
            .Select(o => o.Dominio).ToListAsync(ct).ConfigureAwait(false));
        dominios.ExceptWith(DominiosGenericos);
        return dominios;
    }

    /// <summary>Los correos del organismo a los que se escribió, también en copia: con la carta y con sus insistencias.</summary>
    private async Task<List<string>> BuzonesAsync(DerechoPeticion dp, CancellationToken ct)
    {
        if (dp.CartaId is not { } cartaId)
            return dp.CorreosDestino;
        var copias = await db.CartasDp.AsNoTracking().Where(k => k.Id == cartaId).Select(k => k.CorreosCopia).ToListAsync(ct).ConfigureAwait(false);
        var insistencias = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.CartaId == cartaId && i.EnviadaEn != null).Select(i => new { i.CorreosDestino, i.CorreosCopia }).ToListAsync(ct).ConfigureAwait(false);
        return [.. dp.CorreosDestino, .. copias.SelectMany(x => x), .. insistencias.SelectMany(i => i.CorreosDestino.Concat(i.CorreosCopia))];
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
            return (await BuzonesAsync(dp, ct).ConfigureAwait(false)).Any(c => string.Equals(c.Trim(), remitente!.Trim().Trim('<', '>'), StringComparison.OrdinalIgnoreCase));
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
        candidatos.UnionWith((await CandidatosAsync(pistas, correo.RecibidoEn, ct).ConfigureAwait(false)).Values.SelectMany(v => v));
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
    /// Devuelve el host y si es nuevo, o null si no se aprende. No guarda ni baja nada: de eso se encarga <see cref="BajarPdfAprendidoAsync"/>,
    /// ya sin la transacción abierta.
    /// </summary>
    public async Task<(string Host, bool Nuevo)?> AprenderServidorDescargaAsync(CorreoEntrante correo, DerechoPeticion dp, Guid? usuario, bool confirmado, CancellationToken ct)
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

        return (host, !existe);
    }

    /// <summary>
    /// Con el servidor ya confiable, baja el PDF del correo recién asignado (si no tenía). Va después de guardar la asignación: la descarga
    /// puede tardar y no puede dejar la carta bloqueada. Si falla, el correo queda asignado sin ese PDF.
    /// </summary>
    public async Task BajarPdfAprendidoAsync(Guid correoId, DerechoPeticion dp, string host, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dp);
        try
        {
            await GuardarPdfAprendidoAsync(correoId, dp, host, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // La red y el almacén fallan de muchas formas, y la asignación ya quedó guardada.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogSinPdf(logger, ex, correoId);
        }
    }

    private async Task GuardarPdfAprendidoAsync(Guid correoId, DerechoPeticion dp, string host, CancellationToken ct)
    {
        if (descargaEnlace is null || await TienePdfAsync().ConfigureAwait(false))
            return;
        var cuerpo = await db.CorreosEntrantes.AsNoTracking().Where(x => x.Id == correoId).Select(x => x.Cuerpo).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var permitidos = await HostsPermitidosAsync([dp], ct).ConfigureAwait(false);
        permitidos = permitidos with { HostsDescarga = permitidos.HostsDescarga.Append(host).Distinct().ToList() };
        if ((await descargaEnlace.BajarAsync(cuerpo, permitidos, ct).ConfigureAwait(false)).Pdf is not { } pdf)
            return;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            // Si mientras se bajaba le quitaron la asociación, el PDF ya no es de esta empresa.
            if (await BloquearCorreoAsync(correoId, ct).ConfigureAwait(false) is { Estado: EstadoCorreoEntrante.Asociado } correo && correo.TenantId == dp.TenantId && !await TienePdfAsync().ConfigureAwait(false))
                await GuardarPdfEnlaceAsync(correo, pdf, dp.TenantId, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);

        Task<bool> TienePdfAsync() => db.CorreoEntranteAdjuntos.AnyAsync(a => a.CorreoId == correoId && a.ContentType == "application/pdf", ct);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "El correo {CorreoId} quedó asignado sin el PDF de su enlace.")]
    private static partial void LogSinPdf(ILogger logger, Exception ex, Guid correoId);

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
    public static string Datos(IEnumerable<Pista> pistas, LecturaRespuestaDp? lectura, string? modelo, string? motivo, IReadOnlyCollection<Guid> candidatos, string? radicadoOrganismoGuardado = null, string? hostDescarga = null, string? detalleTecnico = null, IReadOnlyCollection<Guid>? correosRebotados = null) =>
        JsonSerializer.Serialize(new
        {
            version = PromptLecturaRespuesta.Version,
            pistas = pistas.Select(p => new { metodo = p.Metodo.ToString(), valor = p.Metodo == MetodoAsociacionCorreo.DocumentoPeticionario ? Enmascarar(p.Valor) : p.Valor, origen = p.Origen }),
            lectura = lectura is null ? null : new
            {
                tipo = lectura.Tipo.ToString(), sentidoSugerido = lectura.SentidoSugerido?.ToString(), fechaRespuesta = lectura.FechaRespuesta,
                lectura.RadicadoOrganismo, lectura.RadicadoDp, lectura.NumerosComparendo, lectura.Placas,
                documentoPeticionario = lectura.DocumentoPeticionario is { } d ? Enmascarar(d) : null,
            },
            modelo,
            motivo,
            candidatos,
            radicadoOrganismoGuardado,
            hostDescarga,
            detalleTecnico,
            correosRebotados,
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

    private static (TipoRespuestaLeida Tipo, SentidoRespuestaOt? Sentido)? LecturaGuardada(string? datos)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(datos) ? "{}" : datos);
            if (!doc.RootElement.TryGetProperty("lectura", out var l) || l.ValueKind != JsonValueKind.Object || !Enum.TryParse<TipoRespuestaLeida>(Campo("tipo"), out var tipo))
                return null;
            return (tipo, Enum.TryParse<SentidoRespuestaOt>(Campo("sentidoSugerido"), out var sentido) ? sentido : null);

            string? Campo(string nombre) => l.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static IReadOnlyList<Guid> Candidatos(string? datos) => Ids(datos, "candidatos");

    private static List<Guid> Ids(string? datos, string campo)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(datos) ? "{}" : datos);
            return doc.RootElement.TryGetProperty(campo, out var c) && c.ValueKind == JsonValueKind.Array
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
        mapa["correosRebotados"] = null;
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

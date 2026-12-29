using System.Text;
using System.Text.RegularExpressions;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Épica #14915: clasifica por reglas (asunto, remitente y comienzo del cuerpo, sin tildes y en minúscula). Calibrado con
/// las 5 muestras reales de Itagüí, Medellín y Girardota. Orden: ruido de V1 (remitente o FT en asunto/cuerpo) → aviso
/// del servidor de correo → ruido sin ninguna señal de DP → respuesta de fondo → en estudio → acuse de radicación → otro.
/// El ruido no se guarda ni pasa por la IA, así que ante la duda (hay señal de DP) el correo queda como «otro».
/// </summary>
public sealed partial class ClasificadorReglas : IClasificadorCorreo
{
    /// <summary>Lo que se mira del cuerpo: el comienzo basta y evita recorrer historiales largos citados.</summary>
    private const int MaximoCuerpo = 4000;

    private static readonly string[] RemitentesServidor = ["mailer-daemon", "postmaster", "microsoftexchange", "no-reply-dsn", "mail-daemon"];

    private static readonly string[] AsuntosServidor =
    [
        "entregado:", "delivered:", "leido:", "read:", "no leido:", "not read:", "undeliverable:", "no se puede entregar",
        "delivery status notification", "mail delivery", "retransmitido:", "relayed:", "entrega retrasada", "delivery delayed",
        "returned mail", "failure notice",
    ];

    private static readonly string[] SenalesDp =
    [
        "radicad", "radicacion", "pqr", "peticion", "comparendo", "prescripcion", "caducidad", "transito", "movilidad",
        "solicitud", "infraccion", "fotomulta", "resolucion",
    ];

    private static readonly string[] Fondo =
    [
        "da respuesta", "damos respuesta", "dar respuesta a su", "en respuesta a su", "respuesta a su radicado", "respuesta a su solicitud",
        "respuesta a su peticion", "respuesta de fondo", "se resolvio", "se resuelve", "decision de fondo", "acto administrativo",
    ];

    /// <summary>
    /// Cómo cuenta un organismo lo que decidió. Los acuses y los avisos legales usan las mismas palabras («si no completa la solicitud, se
    /// archiva»), así que nunca bastan para darla por contestada: solo para que un correo con cara de acuse lo lea una persona.
    /// </summary>
    [GeneratedRegex(@"\b(se\s+(archivan?|archivo|archivaron|niegan?|nego|negaron|revocan?|revoco|revocaron|decreta|decreto|(ordena|ordeno|dispone|dispuso)\s+(el|su)\s+archivo|(accede|accedio)\s+a\s+(lo|la|las|su|sus)\s+(solicitad[oa]s?|solicitud(es)?|pedido|peticion(es)?|pretension(es)?)|(exoneran?|exonero)\s+(del\s+pago|de\s+la\s+(multa|sancion))|(declara|declaro)\s+(probada\s+)?la\s+(caducidad|prescripcion))|(fue|fueron|queda|quedan|quedo|quedaron)\s+(archivad|revocad|exonerad|negad)[oa]s?|(no\s+es|no\s+resulta)\s+procedente|improcedente)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Decision();

    /// <summary>
    /// Lo dice el correo con que FLIT insiste («venció el … sin respuesta de fondo»): citado en un acuse, no es una respuesta. Solo esa frase:
    /// el organismo puede contar con otras lo que le reclamaron y ahí mismo contestar.
    /// </summary>
    [GeneratedRegex(@"\bvencio\b[^.]{0,80}?\bsin[\s>]+respuesta[\s>]+de[\s>]+fondo\b", RegexOptions.CultureInvariant)]
    private static partial Regex SinRespuesta();

    private static bool Contiene(string texto, string[] senales) => senales.Any(s => texto.Contains(s, StringComparison.Ordinal));

    private static ClasificacionCorreo PorContenido(string texto)
    {
        texto = SinRespuesta().Replace(texto, " ");
        return Contiene(texto, Fondo) ? ClasificacionCorreo.RespuestaFondo
            : Contiene(texto, Estudio) ? ClasificacionCorreo.EnEstudio
            : Contiene(texto, Radicacion) && !Decision().IsMatch(texto) ? ClasificacionCorreo.AcuseRadicacion
            : ClasificacionCorreo.Otro;
    }

    /// <summary>Habla de la radicación, aunque también parezca decidir: el radicado que cita es el que dio el organismo.</summary>
    internal static bool HablaDeRadicacion(string? asunto, string? cuerpo) => Contiene(Texto(asunto, cuerpo), Radicacion);

    private static string Texto(string? asunto, string? cuerpo) => Normalizar(asunto) + "\n" + Normalizar(cuerpo is { Length: > MaximoCuerpo } c ? c[..MaximoCuerpo] : cuerpo);

    private static readonly string[] Estudio =
    [
        "fue actualizada", "cambio de tipo de solicitud", "en estudio", "en tramite", "se encuentra en proceso", "ampliacion del termino",
        "ampliacion de termino", "prorroga", "fue asignada", "fue reasignada", "traslado por competencia", "trasladada",
    ];

    private static readonly string[] Radicacion =
    [
        "radicacion exitosa", "recibimos tu solicitud", "recibimos su solicitud", "hemos recibido", "ha sido radicad", "fue radicad",
        "se ha radicado", "numero de verificacion", "iniciado correctamente", "acuse de recibo", "constancia de radicacion",
        "numero radicado", "numero de radicado", "radicado no", "radicado n°",
    ];

    private readonly string[] _remitentesRuido;
    private readonly Regex[] _asuntosRuido;
    private readonly OpcionesBuzon _opciones;

    public ClasificadorReglas(OpcionesBuzon opciones)
    {
        ArgumentNullException.ThrowIfNull(opciones);
        _opciones = opciones;
        _remitentesRuido = opciones.RemitentesRuido.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim().ToLowerInvariant()).ToArray();
        _asuntosRuido = opciones.AsuntosRuido.Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => new Regex(r, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200))).ToArray();
    }

    public Task<ClasificacionCorreo> ClasificarAsync(MensajeBuzon mensaje, CancellationToken ct) => Task.FromResult(Clasificar(mensaje));

    public ClasificacionCorreo Clasificar(MensajeBuzon mensaje)
    {
        ArgumentNullException.ThrowIfNull(mensaje);
        var remitente = (mensaje.Remitente ?? string.Empty).Trim().ToLowerInvariant();
        var asunto = Normalizar(mensaje.Asunto);
        var texto = Texto(mensaje.Asunto, mensaje.Cuerpo);

        // QA/DEV (SoloRemitentes): lo que no viene de un probador es ruido, sin mirar nada más; lo del probador no pasa por
        // los filtros de ruido (su dirección es de flitsas.com) y se clasifica por el contenido.
        if (_opciones.Restringido)
        {
            if (!_opciones.EsRemitentePermitido(mensaje.Remitente))
                return ClasificacionCorreo.Ruido;
            return PorContenido(texto);
        }

        // Primero el tráfico de V1 (también sus rebotes y acuses de lectura): no se guarda ni pasa a la IA.
        var crudo = (mensaje.Asunto ?? string.Empty) + "\n" + (mensaje.Cuerpo is { Length: > MaximoCuerpo } b ? b[..MaximoCuerpo] : mensaje.Cuerpo);
        // REX (ronda 8): un informe de NO ENTREGA de nuestro propio servidor (postmaster@, MicrosoftExchange…@flitsas.com)
        // sobre un correo que cita el radicado de un DP no es tráfico de V1: sigue el camino de los acuses.
        if (EsNoEntregaPropiaDeUnDp(remitente, mensaje.Asunto, crudo))
            return ClasificacionCorreo.AcuseEntrega;
        if (EsRemitenteRuido(remitente) || _asuntosRuido.Any(r => CoincideSinColgarse(r, crudo)))
            return ClasificacionCorreo.Ruido;
        if (RemitentesServidor.Any(r => remitente.Contains(r, StringComparison.Ordinal)) ||
            AsuntosServidor.Any(a => asunto.StartsWith(a, StringComparison.Ordinal)))
            return ClasificacionCorreo.AcuseEntrega;
        if (!remitente.EndsWith(".gov.co", StringComparison.Ordinal) && !SenalesDp.Any(s => texto.Contains(s, StringComparison.Ordinal)))
            return ClasificacionCorreo.Ruido;
        return PorContenido(texto);
    }

    /// <summary>JULES: una expresión configurada que se pase del tiempo no tumba la lectura; ese correo no cuenta como ruido por ella.</summary>
    private static bool CoincideSinColgarse(Regex r, string texto)
    {
        try
        {
            return r.IsMatch(texto);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static readonly string[] DominiosPropios = ["flitsas.com", "flitsas.io"];

    /// <summary>La dirección es de un dominio nuestro o de uno de sus servidores.</summary>
    public static bool EsDominioPropio(string? remitente)
    {
        var r = (remitente ?? string.Empty).Trim().Trim('<', '>').ToLowerInvariant();
        var dominio = r[(r.LastIndexOf('@') + 1)..];
        return r.Contains('@', StringComparison.Ordinal) && DominiosPropios.Any(d => dominio == d || dominio.EndsWith("." + d, StringComparison.Ordinal));
    }

    /// <summary>Remitente de servidor de un dominio propio + informe de no entrega + el texto cita el radicado de un DP.</summary>
    public static bool EsNoEntregaPropiaDeUnDp(string remitente, string? asunto, string crudo)
    {
        if (!EsDominioPropio(remitente) || !Asociacion.AcusesEntrega.RemitenteDeServidor(remitente))
            return false;
        return Asociacion.AcusesEntrega.EsRebote(asunto, crudo) && Ocr.PistasDeTexto.Extraer(crudo).RadicadosDp.Count > 0;
    }

    /// <summary>
    /// Ronda 8 (rendimiento): ruido seguro solo con remitente y asunto (sin cuerpo), para no pedir cabeceras ni adjuntos de
    /// lo que se va a descartar. Conservador: ante la duda (p. ej. un servidor propio que podría traer un rebote de un DP) false.
    /// </summary>
    public bool EsRuidoPorEncabezado(string? remitente, string? asunto)
    {
        var r = (remitente ?? string.Empty).Trim().ToLowerInvariant();
        if (_opciones.Restringido)
            return !_opciones.EsRemitentePermitido(remitente);
        if (Asociacion.AcusesEntrega.RemitenteDeServidor(r))
            return false;
        return EsRemitenteRuido(r) || _asuntosRuido.Any(x => CoincideSinColgarse(x, asunto ?? string.Empty));
    }

    private bool EsRemitenteRuido(string remitente)
    {
        var dominio = remitente.Contains('@', StringComparison.Ordinal) ? remitente[(remitente.LastIndexOf('@') + 1)..] : string.Empty;
        return _remitentesRuido.Any(r => r.Contains('@', StringComparison.Ordinal)
            ? remitente == r
            : dominio == r || dominio.EndsWith("." + r, StringComparison.Ordinal));
    }

    /// <summary>
    /// Minúsculas, sin tildes y con los espacios colapsados. Las tildes se quitan con una tabla propia: el servicio corre con
    /// globalización invariante y ahí <c>string.Normalize(FormD)</c> no descompone las letras acentuadas.
    /// </summary>
    internal static string Normalizar(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
            return string.Empty;
        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto)
        {
            // Marcas combinadas (texto ya descompuesto: «i» + tilde): se omiten.
            if (c is >= '\u0300' and <= '\u036f')
                continue;
            sb.Append(c switch
            {
                'á' or 'à' or 'ä' or 'â' or 'Á' or 'À' or 'Ä' or 'Â' => 'a',
                'é' or 'è' or 'ë' or 'ê' or 'É' or 'È' or 'Ë' or 'Ê' => 'e',
                'í' or 'ì' or 'ï' or 'î' or 'Í' or 'Ì' or 'Ï' or 'Î' => 'i',
                'ó' or 'ò' or 'ö' or 'ô' or 'Ó' or 'Ò' or 'Ö' or 'Ô' => 'o',
                'ú' or 'ù' or 'ü' or 'û' or 'Ú' or 'Ù' or 'Ü' or 'Û' => 'u',
                'ñ' or 'Ñ' => 'n',
                '\u00a0' => ' ',
                _ => char.ToLowerInvariant(c),
            });
        }

        return Espacios().Replace(sb.ToString(), " ");
    }

    [GeneratedRegex(@"[ \t ]+")]
    private static partial Regex Espacios();
}

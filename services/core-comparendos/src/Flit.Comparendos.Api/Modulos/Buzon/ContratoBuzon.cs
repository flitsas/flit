using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Buzon;

// Épica #14915 · F0: contratos congelados que comparten s3-buzon-correo, s5-asociacion-adjunto y s4-pantallas-dp.
// Cambiar una firma de este archivo exige avisar a la coordinadora (ver .trees/f2-CONTRATO.md).

/// <summary>Un mensaje tal como lo entrega el buzón, antes de guardarlo.</summary>
public sealed record MensajeBuzon(
    string MessageId, string Remitente, string Asunto, DateTimeOffset RecibidoEn, string? Cuerpo, IReadOnlyList<AdjuntoBuzon> Adjuntos)
{
    /// <summary>
    /// F0e (aviso a la coordinadora): cabecera Authentication-Results que puso el servidor receptor (la primera, la de más
    /// arriba), y por dónde entró si lo dijo (<see cref="Lectura.AutenticacionCorreo"/>). Null si no anotó nada; si no se pudo leer, lleva su marca. Va a
    /// <c>correo_entrante.autenticacion_remitente</c>; nunca a logs.
    /// </summary>
    public string? AutenticacionRemitente { get; init; }

    /// <summary>Ronda 3 (s7, aditivo): nombre de la carpeta del buzón donde está el correo. Null si no se supo (simulado).</summary>
    public string? Carpeta { get; init; }
}

/// <summary>Adjunto todavía en el buzón; se descarga con <see cref="IBuzonCorreo.DescargarAdjuntoAsync"/>.</summary>
public sealed record AdjuntoBuzon(string IdEnBuzon, string Nombre, string ContentType, long TamanoBytes);

/// <summary>Una lectura incremental: los mensajes nuevos y el cursor para la siguiente.</summary>
public sealed record LecturaBuzon(IReadOnlyList<MensajeBuzon> Mensajes, string? Cursor)
{
    /// <summary>Ronda 3 (s7, aditivo): correos vistos en carpetas excluidas (enviados, borradores…), por nombre. Solo se cuentan.</summary>
    public IReadOnlyDictionary<string, int> Excluidos { get; init; } = new Dictionary<string, int>();

    /// <summary>Quedaron páginas por leer: la próxima lectura sigue con <see cref="Cursor"/>.</summary>
    public bool Pendiente { get; init; }

    /// <summary>
    /// Ronda 5 (s7, aditivo): carpetas que fallaron a mitad (quedan incompletas: la marca no pasa de ellas). Cada texto es un
    /// diagnóstico SIN datos del correo (ruta con ids recortados, código HTTP y tipo de error). Vacío si todo se leyó.
    /// </summary>
    public IReadOnlyList<string> Fallas { get; init; } = [];

    /// <summary>Ronda 8 (REX): carpetas que fallan de forma repetida y ya no frenan el avance de la lectura.</summary>
    public int CarpetasSaltadas { get; init; }
}

/// <summary>
/// Acceso de SOLO LECTURA al buzón de respuestas. Nunca borra, mueve ni marca correos (el buzón lo comparte V1).
/// Implementaciones: no conectado (sin credenciales), simulado (muestras .eml) y el real.
/// </summary>
public interface IBuzonCorreo
{
    bool Conectado { get; }
    Task<LecturaBuzon> LeerNuevosAsync(string? cursor, CancellationToken ct);
    Task<byte[]> DescargarAdjuntoAsync(string messageId, string idAdjunto, CancellationToken ct);
}

/// <summary>Qué es un correo: acuse de entrega, acuse de radicación, en estudio, respuesta de fondo, otro o ruido.</summary>
public interface IClasificadorCorreo
{
    Task<ClasificacionCorreo> ClasificarAsync(MensajeBuzon mensaje, CancellationToken ct);
}

/// <summary>Resultado de intentar asociar un correo guardado a un DP.</summary>
public sealed record ResultadoAsociacion(
    EstadoCorreoEntrante Estado, Guid? DerechoPeticionId, MetodoAsociacionCorreo? Metodo, decimal? Confianza, SentidoRespuestaOt? SentidoSugerido, string? Motivo);

/// <summary>
/// Asocia un <c>correo_entrante</c> ya guardado a su DP. La IA solo propone: toda pista se valida contra la base y la
/// empresa sale del DP encontrado. Si hay duda (sin pistas o más de un candidato), el correo queda SinAsociar.
/// </summary>
public interface IAsociadorRespuesta
{
    Task<ResultadoAsociacion> AsociarAsync(Guid correoId, CancellationToken ct);
}

// ---------- Rutas que consume s4-pantallas-dp (las implementa s5; la de respuesta usa ServicioDp de s1) ----------

public sealed record AdjuntoCorreoDto(Guid ArchivoId, string Nombre);

/// <summary>GET /comparendos/{id}/correos-organismo — correos ya asociados al DP de ese comparendo (gestora de la empresa).</summary>
/// <param name="SinRegistrar">Es la respuesta del organismo y nadie la ha registrado: la misma regla de «Por confirmar» y del freno de la insistencia.</param>
public sealed record CorreoOrganismoDto(
    Guid Id, string Remitente, string Asunto, DateTimeOffset RecibidoEn, ClasificacionCorreo Clasificacion,
    MetodoAsociacionCorreo? MetodoAsociacion, decimal? Confianza, SentidoRespuestaOt? SentidoSugerido,
    IReadOnlyList<AdjuntoCorreoDto> Adjuntos, string? Cuerpo, bool SinRegistrar);

/// <summary>Respuesta de GET /comparendos/{id}/correos-organismo.</summary>
public sealed record CorreosOrganismoDto(DateTimeOffset? UltimaLecturaBuzon, bool BuzonConectado, IReadOnlyList<CorreoOrganismoDto> Correos);

/// <param name="Comparendos">DP 2.0: cuántos lleva la carta. Cada carta es un solo candidato, con los datos de uno de sus comparendos.</param>
public sealed record CandidatoDpDto(Guid DerechoPeticionId, Guid ComparendoId, string Empresa, string RadicadoDp, string? Placa, string NumeroComparendo, int Comparendos = 1);

/// <summary>GET /buzon/sin-asociar — solo superadmin.</summary>
public sealed record CorreoSinAsociarDto(
    Guid Id, string Remitente, string Asunto, DateTimeOffset RecibidoEn, ClasificacionCorreo Clasificacion, string? Motivo,
    IReadOnlyList<CandidatoDpDto> Candidatos, IReadOnlyList<AdjuntoCorreoDto> Adjuntos, string? Cuerpo,
    bool RemitenteVerificado, string? DominioRemitente, string AprendizajeDominio,
    /* El mensaje dice que un correo no se entregó: al asignarlo se puede confirmar (PedidoAsignarCorreo.ConfirmaRebote). */ bool Rebote);

// Segunda vuelta (coordinadora, 2026-12-13): el cuerpo (texto ya recortado por s3) va al final de los dos DTO de correo;
// nunca a logs. GET /buzon/candidatos?buscar= (solo superadmin) devuelve hasta 20 CandidatoDpDto de cualquier empresa.

/// <summary>POST /buzon/correos/{id}/asignar — superadmin asigna a mano.</summary>
/// <remarks>
/// Segunda vuelta B1 (JULES) + F0e: solo con remitente verificado (dmarc=pass). Un *.gov.co se aprende solo; cualquier otro
/// no genérico (p. ej. el proveedor de notificaciones de un municipio) solo si el superadmin lo confirma con
/// <paramref name="AprenderDominio"/>. La regla vive en el backend: ver <see cref="CorreoSinAsociarDto.AprendizajeDominio"/>
/// («automatico» | «opcional» | «no»).
/// <para>
/// <paramref name="ConfirmaRebote"/>: quien asigna confirma que el correo de verdad no le llegó al organismo. Tiene el mismo efecto que un
/// rebote comprobado: si no le llegó a ningún buzón, la carta queda con el envío fallido y se puede reenviar. 409 «REBOTE_SIN_EFECTO», sin
/// asignar nada, si con él no cambiaría el envío.
/// </para>
/// </remarks>
public sealed record PedidoAsignarCorreo(Guid DerechoPeticionId, bool AprenderDominio = false, bool ConfirmaRebote = false);

/// <summary>
/// POST /comparendos/{id}/dp/respuesta-desde-correo — la gestora confirma la respuesta con el PDF del correo ya guardado
/// (sin volver a subirlo). Mismas validaciones que /dp/respuesta.
/// </summary>
public sealed record PedidoRespuestaDesdeCorreo(Guid CorreoId, Guid ArchivoId, string RadicadoOt, DateOnly Fecha, SentidoRespuestaOt Sentido);

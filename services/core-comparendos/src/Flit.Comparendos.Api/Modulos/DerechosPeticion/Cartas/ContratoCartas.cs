using Flit.Comparendos.Domain.Dp.Cartas;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

// DP 2.0 (épicas #15228 y #15230): lo que viaja por /cartas-dp. Es el contrato con la pantalla
// (frontend-comparendos/lib/cartasDp.ts): un cambio aquí se hace también allá, y lo pide quien lo necesite a la coordinación.
// Las enumeraciones viajan como texto con su nombre de C#; las fechas, aaaa-mm-dd.

// ── Armar ────────────────────────────────────────────────────────────────

/// <param name="ComparendoIds">Los elegidos en la bandeja o uno solo desde el detalle.</param>
/// <param name="TipologiaId">Solo para las tipologías que siguen a mano (audiencia, notificación, acto), de a un comparendo.</param>
public sealed record PedidoPreparar(IReadOnlyList<Guid> ComparendoIds, Guid? TipologiaId = null);

/// <param name="Letra">A a J.</param>
public sealed record ArgumentoDto(LetraArgumento Letra, string Nombre, string Razon);

public sealed record RenglonPreparadoDto(
    Guid ComparendoId,
    int Orden,
    string Numero,
    string? Placa,
    DateOnly? Fecha,
    string? Codigo,
    decimal? Valor,
    IReadOnlyList<ArgumentoDto> Argumentos);

/// <summary>Un comparendo que no entra a ninguna carta, y por qué.</summary>
/// <param name="Codigo">El mismo código de bloqueo del derecho de petición de a uno; <c>SIN_ARGUMENTOS</c> si ninguno aplica.</param>
public sealed record FueraDto(Guid ComparendoId, string Numero, string? Placa, string Codigo, string Motivo);

/// <summary>Una carta que saldría: un propietario, un organismo y hasta 250 comparendos.</summary>
/// <param name="Clave">La identifica al enviarla: propietario, organismo y parte. Cambia si cambian los comparendos.</param>
/// <param name="Parte">Desde 1. Más de 250 comparendos del mismo propietario y organismo dan varias.</param>
/// <param name="CanalComprobado">Falso = nadie ha verificado por dónde recibe peticiones ese organismo: se avisa antes de enviar.</param>
/// <param name="Bloqueos">Lo que impide enviar ESTA carta (sin representante, sin correo del organismo, sin texto aprobado).</param>
public sealed record CartaPreparadaDto(
    string Clave,
    string PropietarioDocumento,
    string? PropietarioNombre,
    Guid OrganismoId,
    string Organismo,
    int Parte,
    int Partes,
    string Canal,
    bool CanalComprobado,
    string? EnlacePortal,
    string? Instrucciones,
    IReadOnlyList<string> CorreosDestino,
    IReadOnlyList<string> CorreosCopia,
    string? Representante,
    IReadOnlyList<string> Anexos,
    int Total,
    decimal ValorTotal,
    IReadOnlyList<RenglonPreparadoDto> Comparendos,
    IReadOnlyList<Bloqueo> Bloqueos,
    IReadOnlyList<string> Advertencias);

public sealed record PreparacionCartasDto(IReadOnlyList<CartaPreparadaDto> Cartas, IReadOnlyList<FueraDto> Fuera);

/// <summary>Vista previa del PDF o del correo de una de las cartas preparadas.</summary>
public sealed record PedidoVistaPrevia(IReadOnlyList<Guid> ComparendoIds, string Clave, Guid? TipologiaId = null);

/// <param name="ClaveSolicitud">La pone la pantalla, una por intento de envío: repetirla devuelve lo ya creado y no envía dos veces.</param>
/// <param name="Claves">Cuáles de las preparadas salen. Vacío = todas las que no tengan bloqueos.</param>
public sealed record PedidoEnviarCartas(Guid ClaveSolicitud, IReadOnlyList<Guid> ComparendoIds, IReadOnlyList<string>? Claves = null, Guid? TipologiaId = null);

public sealed record CartaCreadaDto(Guid Id, string Radicado, string Estado, int Total);

/// <summary>202: las cartas quedan creadas y un trabajo de fondo arma el PDF y las envía.</summary>
/// <param name="Fuera">Lo que cambió entre la vista previa y el envío (alguien envió uno, se pagó otro).</param>
public sealed record EnvioCartasDto(IReadOnlyList<CartaCreadaDto> Cartas, IReadOnlyList<FueraDto> Fuera);

// ── Bandeja de cartas ────────────────────────────────────────────────────

/// <param name="SinValor">Comparendos que no traen valor: si hay alguno, <c>ValorTotal</c> no es el total de la carta.</param>
/// <param name="FechaLimiteRespuesta">La de la carta, tal como salió.</param>
/// <param name="LimiteVigente">La que cuenta hoy: la más próxima entre los que esperan respuesta, con lo que haya movido una insistencia. No cuentan los pagados ni los que dejaron de aparecer antes de que el organismo recibiera la carta. Vacío = no corre ninguno.</param>
/// <param name="PlazoVencido">Pasó el plazo legal y queda al menos un comparendo de los que cuentan en <paramref name="LimiteVigente"/>.</param>
/// <param name="Insistencias">Sin contar las descartadas.</param>
/// <param name="PuedeInsistir">Vencida o con respuestas sin fondo, y sin una insistencia en camino.</param>
/// <param name="PorConfirmar">Llegó un correo con la respuesta y nadie la ha registrado: mientras sea cierto, no se insiste.</param>
/// <param name="CorreoPorLeer">Llegó un correo que FLIT no reconoció como respuesta y nadie lo ha leído. Solo avisa.</param>
public sealed record CartaFilaDto(
    Guid Id,
    Guid TenantId,
    string? Empresa,
    string Radicado,
    string PropietarioDocumento,
    string? PropietarioNombre,
    Guid OrganismoId,
    string Organismo,
    string Canal,
    string Estado,
    int Total,
    decimal? ValorTotal,
    int SinValor,
    DateTimeOffset CreadaEn,
    DateOnly? FechaRadicacion,
    DateOnly? FechaLimiteRespuesta,
    DateOnly? LimiteVigente,
    bool PlazoVencido,
    int Respondidos,
    int Favorables,
    int Desfavorables,
    int SinFondo,
    int Insistencias,
    bool PuedeInsistir,
    bool EnvioAutomatico,
    bool PorConfirmar,
    bool CorreoPorLeer);

/// <summary>Para Inicio: lo que pide atención hoy.</summary>
/// <param name="PorConfirmar">Llegó un correo del organismo con una respuesta sin registrar, o que FLIT no reconoció y falta leer.</param>
public sealed record ResumenCartasDto(int PorRadicar, int EnvioFallido, int Vencidas, int PorInsistir, int EnCurso, int PorConfirmar);

// ── Ficha de la carta ────────────────────────────────────────────────────

/// <summary>Por qué no se le vigila el plazo a un comparendo que espera respuesta, ni se insiste por él. Si coinciden varios, vale el primero.</summary>
public enum MotivoSinPlazo
{
    Pagado,

    /// <summary>Lo inactivó una persona: la empresa no sigue con él, sin importar cuándo.</summary>
    Inactivado,

    /// <summary>Dejó de aparecer en la fuente antes de que el organismo recibiera la carta. No fue por ella: tampoco cuenta como favorable.</summary>
    DejoDeAparecer,
}

/// <param name="RespuestaAutomatica">
/// La dedujo FLIT porque dejó de aparecer en la fuente, esté o no confirmada: la del organismo la reemplaza. La que registró una persona, no,
/// salvo que sea «sin respuesta de fondo».
/// </param>
/// <param name="SinPlazo">Espera respuesta, pero ya no se le vigila el plazo ni se insiste por él (<see cref="MotivoSinPlazo"/>). Vacío = sí, o ya contestaron.</param>
public sealed record RenglonCartaDto(
    Guid DerechoPeticionId,
    Guid ComparendoId,
    int Orden,
    string Numero,
    string? Placa,
    DateOnly? Fecha,
    string? Codigo,
    decimal? Valor,
    IReadOnlyList<string> Argumentos,
    string Estado,
    string? Sentido,
    DateOnly? FechaRespuesta,
    string? RadicadoRespuesta,
    Guid? SoporteRespuestaId,
    bool RespuestaAutomatica,
    string? SinPlazo);

public sealed record AnexoDto(string Nombre, Guid ArchivoId);

public sealed record CorreoEnviadoDto(Guid Id, string Asunto, IReadOnlyList<string> Destinatarios, string Estado, DateTimeOffset? EnviadoEn, string? Error);

/// <param name="Reintentable">Falló y volver a enviarla puede servir. Falso en una insistencia fallida = se descarta: fallaría igual o ya no queda por quién insistir.</param>
/// <param name="EnvioAutomatico">La envió el sistema al vencerse el plazo.</param>
/// <param name="SigueCierta">Falso = está por radicar y, después de armarla, el organismo contestó por alguno de sus comparendos o avisó que está en estudio: el escrito dice que no. En los demás estados, siempre cierto.</param>
public sealed record InsistenciaDto(
    Guid Id,
    short Numero,
    string Radicado,
    string Canal,
    string Estado,
    int Total,
    DateTimeOffset CreadaEn,
    DateOnly? FechaRadicacion,
    DateOnly? FechaLimiteRespuesta,
    string? RadicadoOrganismo,
    Guid? DocumentoId,
    Guid? SoporteRadicacionId,
    string? MotivoFallo,
    bool Reintentable,
    bool PuedeAnularRadicacion,
    bool SigueCierta,
    bool EnvioAutomatico,
    IReadOnlyList<Guid> ComparendoIds);

/// <summary>Un argumento que la carta alega, con el nombre que tenía en el texto con que salió.</summary>
public sealed record ArgumentoUsadoDto(string Letra, string Nombre);

/// <param name="Reintentable">Falló y volver a enviarla puede servir. Falso en una carta fallida = la salida es descartarla y armar otra.</param>
/// <param name="PuedeAnularRadicacion">La radicó una persona y nadie ha contestado ni insistido: si se registró mal, vuelve a estar por radicar.</param>
/// <param name="Argumentos">Los que usa al menos un comparendo de la carta, por letra.</param>
/// <param name="TextoVersion">«FLIT · versión 3» o «Propia · versión 2». Vacío en las cartas anteriores.</param>
/// <param name="Tipologia">Solo en las cartas de una tipología que sigue a mano y en las anteriores.</param>
public sealed record CartaDetalleDto(
    CartaFilaDto Carta,
    string? EnlacePortal,
    string? Instrucciones,
    IReadOnlyList<string> CorreosDestino,
    IReadOnlyList<string> CorreosCopia,
    string? Representante,
    string? TextoVersion,
    string? Tipologia,
    string? RadicadoOrganismo,
    Guid? DocumentoId,
    Guid? SoporteRadicacionId,
    string? MotivoFallo,
    bool Reintentable,
    bool PuedeAnularRadicacion,
    IReadOnlyList<ArgumentoUsadoDto> Argumentos,
    IReadOnlyList<AnexoDto> Anexos,
    IReadOnlyList<RenglonCartaDto> Comparendos,
    IReadOnlyList<InsistenciaDto> Insistencias,
    IReadOnlyList<CorreoEnviadoDto> Correos);

/// <summary>De qué carta es un comparendo, para su detalle: lo que se hace con ella (reintentar, responder, insistir) se hace en su ficha.</summary>
/// <param name="Total">Comparendos de la carta, contando este.</param>
/// <param name="LimiteVigente">El de este comparendo, con lo que haya movido una insistencia. Vacío = no espera respuesta, o dejó de aparecer antes de que el organismo recibiera la carta.</param>
/// <param name="Argumentos">Los que se alegaron por este comparendo.</param>
/// <param name="Insistencias">Las que lo incluyeron, sin contar las descartadas.</param>
public sealed record CartaDelComparendoDto(
    Guid Id,
    string Estado,
    string Canal,
    int Total,
    bool Reintentable,
    DateOnly? LimiteVigente,
    IReadOnlyList<ArgumentoUsadoDto> Argumentos,
    int Insistencias);

// ── Radicar en portal, responder e insistir ──────────────────────────────

/// <summary>Una respuesta del organismo para uno o varios comparendos de la carta. Viaja en el campo <c>renglones</c> del formulario.</summary>
/// <param name="Sentido"><c>Favorable</c>, <c>Desfavorable</c> o <c>SinFondo</c>.</param>
public sealed record RespuestaRenglon(Guid ComparendoId, string Sentido);

/// <summary>La misma respuesta, con el PDF que llegó en un correo ya asociado a la carta.</summary>
public sealed record PedidoRespuestaCartaDesdeCorreo(Guid CorreoId, Guid ArchivoId, string RadicadoOt, DateOnly Fecha, IReadOnlyList<RespuestaRenglon> Renglones);

/// <summary>Suelta los comparendos de una carta que nunca llegó al organismo (envío fallido o por radicar).</summary>
public sealed record PedidoDescartarCarta(string Motivo);

/// <summary>Deshace una radicación mal registrada, de la carta o de una insistencia: vuelve a estar por radicar.</summary>
public sealed record PedidoAnularRadicacion(string Motivo);

/// <param name="ComparendoIds">Vacío = todos los que siguen pendientes. Los mismos en la preparación, la vista previa y el envío.</param>
public sealed record PedidoPrepararInsistencia(IReadOnlyList<Guid>? ComparendoIds = null);

/// <summary>Con qué saldría la insistencia. Los comparendos ya resueltos no entran.</summary>
public sealed record PreparacionInsistenciaDto(
    short Numero,
    string Canal,
    string? EnlacePortal,
    string? Instrucciones,
    IReadOnlyList<string> CorreosDestino,
    IReadOnlyList<string> CorreosCopia,
    DateOnly VencioEl,
    int HabilesVencidos,
    IReadOnlyList<RenglonCartaDto> Comparendos,
    IReadOnlyList<Bloqueo> Bloqueos,
    IReadOnlyList<string> Advertencias);

/// <param name="ComparendoIds">Vacío = todos los que siguen pendientes.</param>
public sealed record PedidoInsistir(Guid ClaveSolicitud, IReadOnlyList<Guid>? ComparendoIds = null);

// ── Canal por organismo (SuperAdmin) ─────────────────────────────────────

/// <param name="Uso">Para qué usa el organismo ese correo; el de peticiones es el destino y los demás pueden ir en copia.</param>
public sealed record CorreoOrganismoDto(string Correo, string Uso);

public sealed record CanalOrganismoDto(
    Guid OrganismoId,
    string Codigo,
    string Organismo,
    string? Municipio,
    string? Departamento,
    string Canal,
    IReadOnlyList<CorreoOrganismoDto> Correos,
    string? EnlacePortal,
    string? Instrucciones,
    string? SitioOficial,
    string? NombreOficial,
    string? Direccion,
    bool Comprobado,
    DateOnly? ComprobadoEn,
    bool TieneDirectorio);

public sealed record DatosCanalOrganismo(
    string Canal,
    IReadOnlyList<CorreoOrganismoDto> Correos,
    string? EnlacePortal,
    string? Instrucciones,
    string? SitioOficial,
    string? NombreOficial,
    string? Direccion,
    bool Comprobado);


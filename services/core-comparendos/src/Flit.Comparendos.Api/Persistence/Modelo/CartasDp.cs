using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Persistence.Modelo;

/// <summary>
/// DP 2.0: lo que comparten una carta y su insistencia al salir hacia el organismo: a quién, por dónde, con qué documento y en qué va.
/// </summary>
/// <remarks>
/// El PDF y el correo se hacen FUERA de la transacción que crea la fila: nace en <see cref="EstadoCartaDp.EnPreparacion"/> y un trabajo
/// de fondo la toma (<see cref="TomadaEn"/>), genera el documento y la deja en Enviando o PorRadicar.
/// </remarks>
public abstract class EnvioCartaDp : Auditada
{
    public const int MaxComparendos = 250;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }

    /// <summary>Radicado propio (<c>PREFIJO-AAMMDDHHMMSS-mmm</c>), reservado en <see cref="RadicadoReservado"/>. Único entre empresas.</summary>
    public string Radicado { get; set; } = string.Empty;
    public CanalRadicacionDp Canal { get; set; } = CanalRadicacionDp.Correo;
    public EstadoCartaDp Estado { get; set; } = EstadoCartaDp.EnPreparacion;

    /// <summary>Cuántos comparendos lleva: de 1 a <see cref="MaxComparendos"/>.</summary>
    public int Total { get; set; }

    /// <summary>Correos del organismo. Solo si uno de estos la recibe, la carta queda «Enviada».</summary>
    public List<string> CorreosDestino { get; set; } = [];

    /// <summary>Otros correos del organismo, en copia: que lleguen no cuenta como enviada.</summary>
    public List<string> CorreosCopia { get; set; } = [];

    /// <summary>Con qué texto aprobado salió. Vacío en las cartas anteriores a DP 2.0 y en las de una tipología que sigue a mano.</summary>
    public Guid? TextoVersionId { get; set; }

    /// <summary>Con qué membrete salió. Vacío = el de FLIT (o el del conjunto Renting).</summary>
    public Guid? MembreteId { get; set; }
    public Guid? RepresentanteLegalId { get; set; }

    /// <summary>JSON con el peticionario y su firmante tal como salieron.</summary>
    public string PeticionarioSnapshot { get; set; } = "{}";

    /// <summary>
    /// JSON con lo demás que afirma el documento y puede cambiar después: destinatario, tipo de flota y, por comparendo, si constaba la
    /// notificación y el acuerdo de pago. El reintento y la insistencia hablan de la misma carta. Vacío en las anteriores a DP 2.0.
    /// </summary>
    public string? DatosDocumento { get; set; }

    /// <summary>Vacío mientras está en preparación.</summary>
    public Guid? DocumentoArchivoId { get; set; }

    /// <summary>JSON <c>[{nombre, archivoId}]</c>: los anexos tal como salieron, sin contar la carta.</summary>
    public string Anexos { get; set; } = "[]";
    public Guid? EnviadoPor { get; set; }
    public DateTimeOffset? EnviadaEn { get; set; }

    /// <summary>Día en que el organismo la tuvo; desde aquí corre el plazo.</summary>
    public DateOnly? FechaRadicacion { get; set; }
    public DateOnly? FechaLimiteRespuestaOt { get; set; }

    /// <summary>Número que dio el organismo al recibirla.</summary>
    public string? RadicadoOrganismo { get; set; }

    /// <summary>Constancia de la radicación en portal, ventanilla o correo certificado.</summary>
    public Guid? SoporteRadicacionArchivoId { get; set; }
    public Guid? RadicadaPor { get; set; }

    /// <summary>Contra el doble envío: la pantalla manda una clave por solicitud; repetirla devuelve lo ya creado.</summary>
    public Guid? ClaveSolicitud { get; set; }

    /// <summary>Una solicitud puede dar varias cartas (más de 250, o varios propietarios u organismos): cuál es esta.</summary>
    public short ParteSolicitud { get; set; } = 1;
    public short Intentos { get; set; }

    /// <summary>Cuándo la tomó el trabajo de fondo; si pasa mucho tiempo sin terminar, otro la puede tomar.</summary>
    public DateTimeOffset? TomadaEn { get; set; }

    /// <summary>Por qué falló, en palabras para el usuario.</summary>
    public string? MotivoFallo { get; set; }
}

/// <summary>
/// DP 2.0 (épica #15228): una carta al organismo de tránsito por un propietario, con 1 a 250 comparendos. Cada comparendo sigue siendo
/// una fila de <see cref="DerechoPeticion"/> (<see cref="DerechoPeticion.CartaId"/>), y ahí vive su respuesta.
/// </summary>
public sealed class CartaDp : EnvioCartaDp
{
    /// <summary>Documento del propietario solo con dígitos y, si es NIT, sin el de verificación: una carta es de un solo propietario.</summary>
    public string PropietarioDocumento { get; set; } = string.Empty;
    public string? PropietarioNombre { get; set; }
    public Guid OrganismoTransitoId { get; set; }

    /// <summary>Solo en las cartas de una tipología que sigue a mano (audiencia, notificación, acto) y en las anteriores a DP 2.0.</summary>
    public Guid? TipologiaId { get; set; }

    /// <summary>Suma del valor de sus comparendos al armarla.</summary>
    public decimal? ValorTotal { get; set; }
    public bool EnvioAutomatico { get; set; }
}

/// <summary>DP 2.0 (épica #15230): insistencia de una carta vencida, solo con los comparendos sin respuesta o sin respuesta de fondo.</summary>
public sealed class CartaDpInsistencia : EnvioCartaDp
{
    public Guid CartaId { get; set; }

    /// <summary>1, 2, 3… dentro de su carta.</summary>
    public short Numero { get; set; }

    /// <summary>La envió el sistema porque venció el plazo, no una persona. Cuenta en el tope diario.</summary>
    public bool EnvioAutomatico { get; set; }
}

/// <summary>Qué comparendos llevó una insistencia.</summary>
public sealed class CartaDpInsistenciaItem
{
    public Guid InsistenciaId { get; set; }
    public Guid DerechoPeticionId { get; set; }

    /// <summary>JSON con la respuesta sin fondo que tenía al insistir (el comparendo vuelve a esperar respuesta). Vacío si no había respuesta.</summary>
    public string? RespuestaAnterior { get; set; }
}

/// <summary>
/// DP 2.0 (épica #15231): una versión del texto legal completo (carta, insistencia y correo al organismo). Sin empresa es la de FLIT.
/// Un borrador y una aprobada a la vez por empresa; la aprobada no se edita: se aprueba otra.
/// </summary>
public sealed class TextoDpVersion : Auditada
{
    public Guid Id { get; set; }

    /// <summary>Vacío = la versión de FLIT, que usa toda empresa sin una propia aprobada.</summary>
    public Guid? TenantId { get; set; }
    public int NumeroVersion { get; set; }
    public EstadoTextoDp Estado { get; set; } = EstadoTextoDp.Borrador;

    /// <summary>JSON de <c>ContenidoTextoDp</c>.</summary>
    public string Contenido { get; set; } = "{}";

    /// <summary>De qué versión de FLIT salió: si la vigente de FLIT ya es otra, se le avisa a la empresa.</summary>
    public Guid? BasadaEnId { get; set; }
    public string? Nota { get; set; }
    public DateTimeOffset? AprobadaEn { get; set; }
    public Guid? AprobadaPor { get; set; }
    public string? AprobadaPorNombre { get; set; }
    public DateTimeOffset? RetiradaEn { get; set; }
}

/// <summary>
/// DP 2.0 (épica #15232): una versión del membrete de una empresa para sus documentos y correos de Comparendos. Un borrador y uno
/// publicado a la vez; el publicado no se edita. Imágenes solo PNG o JPG.
/// </summary>
public sealed class MembreteEmpresa : Auditada
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public int NumeroVersion { get; set; }
    public EstadoMembrete Estado { get; set; } = EstadoMembrete.Borrador;

    /// <summary>Banda superior de cada hoja.</summary>
    public Guid? EncabezadoArchivoId { get; set; }

    /// <summary>Banda inferior de cada hoja.</summary>
    public Guid? PieArchivoId { get; set; }

    /// <summary>Imagen de página completa, en vez de las dos bandas.</summary>
    public Guid? FondoArchivoId { get; set; }

    /// <summary>Con una imagen de página completa: cuánto espacio deja arriba y abajo para el texto, en milímetros.</summary>
    public short? MargenSuperiorMm { get; set; }
    public short? MargenInferiorMm { get; set; }
    public string? TextoPieDocumento { get; set; }
    public Guid? EncabezadoCorreoArchivoId { get; set; }
    public Guid? PieCorreoArchivoId { get; set; }

    /// <summary>Color <c>#RRGGBB</c> de títulos y botones del correo.</summary>
    public string? ColorCorreo { get; set; }
    public string? TextoPieCorreo { get; set; }

    /// <summary>
    /// Va en la dirección pública de las imágenes del correo (el lector de correo no inicia sesión). Aleatoria: no se deduce de la
    /// empresa ni del id.
    /// </summary>
    public Guid ClavePublica { get; set; }
    public DateTimeOffset? PublicadoEn { get; set; }
    public Guid? PublicadoPor { get; set; }
    public string? PublicadoPorNombre { get; set; }
    public DateTimeOffset? RetiradoEn { get; set; }
}

/// <summary>
/// DP 2.0: por dónde recibe peticiones un organismo y cómo se le dirige la carta. Tabla propia para que la réplica diaria del catálogo no
/// la pise. Sin fila, se usan los correos de radicación del catálogo.
/// </summary>
public sealed class OrganismoCanalDp : Auditada
{
    public Guid OrganismoTransitoId { get; set; }
    public CanalRadicacionDp Canal { get; set; } = CanalRadicacionDp.Correo;

    /// <summary>JSON <c>[{correo, uso}]</c> con <see cref="UsoCorreoOrganismo"/>.</summary>
    public string Correos { get; set; } = "[]";
    public string? EnlacePortal { get; set; }
    public string? Instrucciones { get; set; }
    public string? SitioOficial { get; set; }

    /// <summary>Cómo se llama el organismo en la carta; vacío = el nombre del catálogo.</summary>
    public string? NombreOficial { get; set; }

    /// <summary>Va en el encabezado de la carta; vacío = la carta sale sin dirección del organismo.</summary>
    public string? Direccion { get; set; }

    /// <summary>Alguien verificó estos datos en la fuente oficial. Lo no comprobado se avisa antes de enviar.</summary>
    public bool Comprobado { get; set; }
    public DateOnly? ComprobadoEn { get; set; }

    /// <summary>SEMILLA o MANUAL: la semilla nunca pisa lo que cambió una persona.</summary>
    public string Origen { get; set; } = "MANUAL";
}

/// <summary>
/// DP 2.0: copia del registro público de cámaras autorizadas de la ANSV (<c>sast.json</c>). Se reemplaza entero en cada carga aceptada.
/// </summary>
public sealed class CamaraAutorizada
{
    /// <summary>Identificador de la ubicación en el registro.</summary>
    public int Id { get; set; }
    public string Solicitud { get; set; } = string.Empty;
    public string? CodigoUnico { get; set; }
    public string Departamento { get; set; } = string.Empty;
    public string Municipio { get; set; } = string.Empty;
    public string Jurisdiccion { get; set; } = string.Empty;
    public string Solicitante { get; set; } = string.Empty;
    public string Direccion { get; set; } = string.Empty;
    public string? Codigo { get; set; }
    public string? Tecnologia { get; set; }
    public string EstadoOperacion { get; set; } = string.Empty;

    /// <summary>Códigos de infracción autorizados; vacío = no restringe.</summary>
    public List<string> Infracciones { get; set; } = [];
    public DateOnly? Aprobada { get; set; }
    public DateOnly? Inicio { get; set; }
    public DateOnly? Vence { get; set; }
    public DateOnly? Prorroga { get; set; }
    public string? VelocidadMaxima { get; set; }
}

/// <summary>
/// DP 2.0: qué ubicaciones del registro de cámaras son de un organismo nuestro. Tabla aparte porque el registro se reemplaza entero en cada
/// carga, y porque un solicitante (una gobernación) puede ser varios organismos. Un organismo puede tener varias filas; sin ninguna no hay
/// veredicto: no se afirma «sin registro».
/// </summary>
public sealed class OrganismoCamara : Auditada
{
    public Guid Id { get; set; }
    public Guid OrganismoTransitoId { get; set; }

    /// <summary>Tal como viene en el registro.</summary>
    public string Departamento { get; set; } = string.Empty;

    /// <summary>Vacío = todo el departamento.</summary>
    public string? Municipio { get; set; }

    /// <summary>Vacío = cualquier solicitante de ese lugar.</summary>
    public string? Solicitante { get; set; }

    /// <summary>SEMILLA o MANUAL: la semilla nunca pisa lo que cambió una persona.</summary>
    public string Origen { get; set; } = "MANUAL";
}

/// <summary>DP 2.0: cada intento de traer el registro de cámaras. Los argumentos I y J dependen de que haya una carga aceptada y reciente.</summary>
public sealed class CamaraCarga
{
    public Guid Id { get; set; }

    /// <summary>Fecha que declara el registro.</summary>
    public DateTimeOffset? Corte { get; set; }
    public DateTimeOffset CargadaEn { get; set; }
    public int Ubicaciones { get; set; }

    /// <summary>Una carga con menos de la mitad de lo que había se rechaza: es más probable un archivo incompleto.</summary>
    public bool Aceptada { get; set; }
    public string? Detalle { get; set; }
}

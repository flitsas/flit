using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Persistence.Modelo;

/// <summary>
/// Épica #14915: un correo que llegó al buzón compartido de respuestas de los organismos. Entra sin empresa:
/// <see cref="TenantId"/> se fija al asociarlo, con la empresa del DP encontrado. Mientras no tenga empresa, solo lo ve
/// el superadmin y el trabajo de fondo.
/// </summary>
public sealed class CorreoEntrante : Auditada
{
    public Guid Id { get; set; }

    /// <summary>Identificador del mensaje en internet (único): evita procesar dos veces el mismo correo.</summary>
    public string MessageId { get; set; } = string.Empty;
    public string Remitente { get; set; } = string.Empty;
    public string Asunto { get; set; } = string.Empty;
    public DateTimeOffset RecibidoEn { get; set; }

    /// <summary>Cuerpo en texto plano, recortado. No se escribe en logs.</summary>
    public string? Cuerpo { get; set; }
    public ClasificacionCorreo Clasificacion { get; set; } = ClasificacionCorreo.SinClasificar;
    public EstadoCorreoEntrante Estado { get; set; } = EstadoCorreoEntrante.Pendiente;
    public Guid? TenantId { get; set; }
    public Guid? DerechoPeticionId { get; set; }
    public Guid? ComparendoId { get; set; }

    /// <summary>DP 2.0: la carta a la que responde. Puede quedar con carta y sin comparendo: la persona confirma uno por uno.</summary>
    public Guid? CartaId { get; set; }

    /// <summary>DP 2.0: si responde a una insistencia, a cuál.</summary>
    public Guid? CartaInsistenciaId { get; set; }

    /// <summary>De 0 a 1: qué tan segura es la asociación automática.</summary>
    public decimal? Confianza { get; set; }
    public MetodoAsociacionCorreo? MetodoAsociacion { get; set; }
    public Guid? AsociadoPor { get; set; }
    public DateTimeOffset? AsociadoEn { get; set; }

    /// <summary>Sentido que sugiere la lectura del adjunto. Nunca se registra solo: la gestora lo confirma.</summary>
    public SentidoRespuestaOt? SentidoSugerido { get; set; }

    /// <summary>Lo extraído (radicados, comparendo, placa, documento, candidatos y motivo de no asociar), en JSON.</summary>
    public string DatosExtraidos { get; set; } = "{}";
    public int Intentos { get; set; }
    public string? UltimoError { get; set; }

    /// <summary>
    /// Resultado de autenticación del remitente según el servidor de correo (cabecera Authentication-Results, recortada):
    /// la asociación automática y el aprendizaje de dominios exigen dmarc=pass. Vacío = no se supo (p. ej. simulado).
    /// </summary>
    public string? AutenticacionRemitente { get; set; }
}

/// <summary>Épica #14915: adjunto de un correo entrante (solo PDF verificado por contenido).</summary>
public sealed class CorreoEntranteAdjunto
{
    public Guid Id { get; set; }
    public Guid CorreoId { get; set; }
    public Guid ArchivoId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long TamanoBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

/// <summary>Épica #14915: estado de la lectura del buzón (una sola fila, Id = 1): cursor incremental y última lectura.</summary>
public sealed class BuzonEstado
{
    public short Id { get; set; } = 1;
    public string? Cursor { get; set; }
    public DateTimeOffset? UltimaLecturaEn { get; set; }
    public string? UltimoError { get; set; }
}

/// <summary>
/// Épica #14915: dominio desde el que responde un organismo (además de los de sus correos de radicación), por ejemplo
/// el de su proveedor de PQRS. Se aprende cuando el superadmin asigna a mano un correo de ese dominio, o se registra a
/// mano. Tabla propia: la réplica diaria del catálogo de organismos no la pisa.
/// </summary>
public sealed class OrganismoTransitoDominio : Auditada
{
    public Guid Id { get; set; }
    public Guid OrganismoTransitoId { get; set; }

    /// <summary>Dominio en minúsculas, sin «@» (p. ej. «1cero1.com»).</summary>
    public string Dominio { get; set; } = string.Empty;

    /// <summary>«APRENDIDO» (asignación manual) o «MANUAL».</summary>
    public string Origen { get; set; } = "APRENDIDO";

    /// <summary>Correo con el que se aprendió, para auditar.</summary>
    public Guid? CorreoEntranteId { get; set; }
}

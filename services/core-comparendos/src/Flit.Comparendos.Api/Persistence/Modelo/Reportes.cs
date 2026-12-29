namespace Flit.Comparendos.Api.Persistence.Modelo;

/// <summary>
/// Reportes 2.0 — consulta personalizada guardada (motor compartido Flit.Queries.Core). Las de fábrica (V1:
/// «caducan pronto», «seguimiento de radicados»…) no tienen empresa ni usuario y no se editan ni se borran.
/// </summary>
public sealed class ConsultaGuardada
{
    public Guid Id { get; set; }

    /// <summary>Null solo en las de fábrica.</summary>
    public Guid? TenantId { get; set; }

    /// <summary>Quien la guardó; null solo en las de fábrica.</summary>
    public Guid? UsuarioId { get; set; }

    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public bool DeFabrica { get; set; }

    /// <summary><c>QueryDefinition</c> normalizada, en JSON.</summary>
    public string Definicion { get; set; } = "{}";

    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ActualizadoEn { get; set; }
}

/// <summary>
/// Reportes 2.0 — envío periódico por correo de una consulta guardada, con el Excel adjunto. Lo ejecuta el trabajo
/// de reportes automáticos; el resultado se escribe en términos de negocio porque lo lee la empresa.
/// </summary>
public sealed class ConsultaProgramada
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ConsultaId { get; set; }
    public Guid CreadoPor { get; set; }

    /// <summary>«semanal» o «mensual».</summary>
    public string Periodicidad { get; set; } = "semanal";

    /// <summary>1 = lunes … 7 = domingo; solo semanal.</summary>
    public int? DiaSemana { get; set; }

    /// <summary>1 … 28; solo mensual (hasta 28 para que exista en todos los meses).</summary>
    public int? DiaMes { get; set; }

    /// <summary>Hora de Colombia.</summary>
    public TimeOnly Hora { get; set; }

    public List<string> Destinatarios { get; set; } = [];

    /// <summary>Frente 7: con copia.</summary>
    public List<string> Cc { get; set; } = [];

    /// <summary>Frente 7: varios días ISO (1 = lunes … 7 = domingo) en semanal; reemplaza a <see cref="DiaSemana"/>, que se conserva por compatibilidad.</summary>
    public List<int> DiasSemana { get; set; } = [];

    /// <summary>Frente 7: asunto y cuerpo editables; null = los de siempre. El cuerpo admite {{tabla}} y las variables del envío.</summary>
    public string? Asunto { get; set; }
    public string? Cuerpo { get; set; }
    public bool AdjuntarExcel { get; set; } = true;

    /// <summary>Frente 7: hasta cuándo cubrió el último envío (filtro «nuevos o con cambio desde el último envío»).</summary>
    public DateTimeOffset? UltimoCorte { get; set; }
    public bool Activa { get; set; } = true;
    public DateTimeOffset? UltimaEjecucion { get; set; }
    public DateTimeOffset? ProximaEjecucion { get; set; }
    public string? UltimoResultado { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Frente 6 — envío periódico por correo del informe gerencial en PDF de UNA empresa. Es una tabla aparte de
/// <see cref="ConsultaProgramada"/>: no depende de ninguna consulta guardada. Desde la HU #15277 también guarda los envíos del
/// seguimiento diario, que son internos de FLIT: quien lea esta tabla filtra siempre por <see cref="Tipo"/>.
/// </summary>
public sealed class InformeProgramado
{
    public const string Gerencial = "gerencial";
    public const string Seguimiento = "seguimiento";

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }

    /// <summary><see cref="Gerencial"/> (lo programa la empresa) o <see cref="Seguimiento"/> (solo el SuperAdmin de FLIT).</summary>
    public string Tipo { get; set; } = Gerencial;

    /// <summary>Solo seguimiento: hasta dónde llegó el último envío programado que quedó en la cola de salida. El siguiente empieza ahí.</summary>
    public DateTimeOffset? CubiertoHasta { get; set; }

    public Guid CreadoPor { get; set; }

    /// <summary>«semanal» o «mensual».</summary>
    public string Periodicidad { get; set; } = "semanal";

    /// <summary>1 … 28; solo mensual.</summary>
    public int? DiaMes { get; set; }

    /// <summary>Días ISO (1 = lunes … 7 = domingo); solo semanal.</summary>
    public List<int> DiasSemana { get; set; } = [];

    /// <summary>Hora de Colombia.</summary>
    public TimeOnly Hora { get; set; }

    public List<string> Destinatarios { get; set; } = [];
    public List<string> Cc { get; set; } = [];

    /// <summary>Null = los de siempre. Admiten {{empresa}}, {{fecha}} y {{periodo}}.</summary>
    public string? Asunto { get; set; }
    public string? Cuerpo { get; set; }
    public bool Activa { get; set; } = true;
    public DateTimeOffset? UltimaEjecucion { get; set; }
    public DateTimeOffset? ProximaEjecucion { get; set; }
    public string? UltimoResultado { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

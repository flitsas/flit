using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;

/// <summary>Lo que se le pide a una fuente: el canal y la clave exacta (NIT con o sin DV, otro documento o placa).</summary>
public sealed record ClaveConsulta(CanalIngesta Canal, TipoDocumento? TipoDocumento, string Clave);

/// <summary>Un comparendo tal como lo trae una fuente, ya normalizado al modelo interno (§8).</summary>
public sealed record ItemFuente
{
    public required string Numero { get; init; }
    public string? Placa { get; init; }
    public TipoDocumento? TipoDocumentoInfractor { get; init; }
    public string? NumeroDocumentoInfractor { get; init; }
    public string? NombreInfractor { get; init; }
    public string? CodigoInfraccion { get; init; }
    public string? DescripcionInfraccion { get; init; }
    public string? DireccionInfraccion { get; init; }
    public DateOnly? FechaImposicion { get; init; }
    public TimeOnly? HoraImposicion { get; init; }
    public DateOnly? FechaNotificacion { get; init; }
    public bool? EsFotomulta { get; init; }
    public string? Secretaria { get; init; }
    public string? TipoVehiculo { get; init; }
    public string? ServicioVehiculo { get; init; }
    public decimal? ValorCapital { get; init; }
    public decimal? ValorAdicional { get; init; }
    public decimal? ValorTotal { get; init; }
    public string? EstadoFuente { get; init; }
    public string? FotoEvidenciaUrl { get; init; }

    // HU #14757: resolución que sigue al comparendo (solo Verifik SIMIT la trae). No entran a CamposConValor ni al hash
    // cuando están ausentes, para no alterar las fotos ya guardadas.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NumeroResolucion { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? IdResolucion { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? TipoResolucion { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? FechaResolucion { get; init; }

    // Frente 2 (HU #15036): coactivo, cartera, señales de pago, intereses y curso (hoy solo Verifik SIMIT). Igual que la
    // resolución: fuera de CamposConValor y del hash cuando faltan, para no alterar las fotos ya guardadas.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NumeroCoactivo { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? FechaCoactivo { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EstadoCartera { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EstadoCarteraCodigo { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EstadoPago { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ReferenciaPago { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? LiquidacionImpresa { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ValorIntereses { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? PoseeCurso { get; init; }

    /// <summary>
    /// Frente 7: de qué lista de SIMIT vino («comparendos», «multas» o «resoluciones»); ausente si la fuente no lo distingue
    /// (SmartCloud, municipal). Fuera de CamposConValor y del hash cuando falta, para no alterar las fotos ya guardadas.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ListaOrigen { get; init; }

    /// <summary>Campos con valor, para fusionar repetidos (gana el más completo, S-50).</summary>
    public int CamposConValor => new object?[]
    {
        Placa, TipoDocumentoInfractor, NumeroDocumentoInfractor, NombreInfractor, CodigoInfraccion, DescripcionInfraccion,
        DireccionInfraccion, FechaImposicion, HoraImposicion, FechaNotificacion, EsFotomulta, Secretaria, TipoVehiculo,
        ServicioVehiculo, ValorCapital, ValorAdicional, ValorTotal, EstadoFuente, FotoEvidenciaUrl,
    }.Count(v => v is not null);
}

/// <summary>
/// Resultado de una consulta (o de un municipio, en la fuente municipal). Clasificación §6.3 [Excel C3]: solo una
/// respuesta 200/201 bien formada con lista vacía es <see cref="ResultadoConsulta.ExitosaVacia"/>; todo lo demás que
/// no trae datos es <see cref="ResultadoConsulta.Error"/> y no toca nada de esa clave.
/// </summary>
public sealed record ResultadoParcial(
    string? MunicipioCodigo,
    ResultadoConsulta Resultado,
    IReadOnlyList<ItemFuente> Items,
    TipoErrorFuente? TipoError = null,
    string? MensajeError = null);

public sealed record RespuestaFuente(
    IReadOnlyList<ResultadoParcial> Parciales,
    int? HttpStatus,
    int DuracionMs,
    string? CuerpoCrudo,
    string? ContentType = "application/json")
{
    /// <summary>La fuente respondió bien, pero no tiene registrado el documento consultado (hoy solo lo informa la municipal).</summary>
    public bool DocumentoNoRegistrado { get; init; }

    public static RespuestaFuente Error(TipoErrorFuente tipo, string mensaje, int? http = null, int duracionMs = 0, string? cuerpo = null) =>
        new([new ResultadoParcial(null, ResultadoConsulta.Error, [], tipo, mensaje)], http, duracionMs, cuerpo);

    public static RespuestaFuente Exitosa(IReadOnlyList<ItemFuente> items, int http = 200, int duracionMs = 0, string? cuerpo = null) =>
        new([new ResultadoParcial(null, items.Count == 0 ? ResultadoConsulta.ExitosaVacia : ResultadoConsulta.ExitosaConDatos, items)], http, duracionMs, cuerpo);
}

/// <summary>Un proveedor de comparendos tal como lo reporta la plataforma (información interna de FLIT).</summary>
public sealed record ProveedorFuente(string Clave, string Nombre, IReadOnlyList<CanalIngesta> Canales, bool Conectado, string? Motivo);

/// <summary>
/// Las fuentes de comparendos (HU #13520). En los ambientes se consultan por core-consultas
/// (<c>FuentesComparendosService</c>): este producto decide qué, cuándo y con qué proveedor, según la configuración de
/// cada empresa; core-consultas ejecuta. Sin core-consultas (local) hay un modo simulado, y fuera de DEV nada.
/// </summary>
public interface IFuenteComparendos
{
    Task<IReadOnlyList<ProveedorFuente>> ProveedoresAsync(CancellationToken ct);

    /// <param name="empresa">
    /// Por quién se consulta (la metadata x-flit-tenant-id de core-consultas). El ciclo corre en segundo plano, sin
    /// petición de la que tomarla: una clave que vigilan varias empresas se consulta una vez, a nombre de una de ellas.
    /// </param>
    Task<RespuestaFuente> ConsultarAsync(ClaveConsulta clave, string proveedor, Guid empresa, CancellationToken ct);

    /// <summary>
    /// Frente 7: las resoluciones SIMIT de una identificación (consulta aparte de la de comparendos). Las fuentes que no la
    /// ofrecen responden con un error de negocio, nunca con una lista vacía: la ausencia no dice nada.
    /// </summary>
    Task<RespuestaResoluciones> ConsultarResolucionesAsync(TipoDocumento tipoDocumento, string numeroDocumento, string proveedor, Guid empresa, CancellationToken ct) =>
        Task.FromResult(RespuestaResoluciones.Error("Esta fuente no consulta resoluciones."));
}

/// <summary>Una resolución tal como la entrega la consulta de resoluciones (Frente 7).</summary>
public sealed record ResolucionFuente(
    string Numero,
    DateOnly? FechaResolucion,
    string? NumeroComparendo,
    DateOnly? FechaComparendo,
    string? Estado,
    string? Secretaria,
    bool? Fotodeteccion,
    decimal? ValorTotal,
    string? NombreInfractor);

/// <param name="Mensaje">Mensaje de negocio si la consulta falló o respondió con error parcial; null si todo salió bien.</param>
public sealed record RespuestaResoluciones(IReadOnlyList<ResolucionFuente> Resoluciones, string? Mensaje)
{
    public bool Exitosa => Mensaje is null;

    public static RespuestaResoluciones Error(string mensaje) => new([], mensaje);
}

/// <summary>QA y PDN sin core-consultas configurado: no hay proveedores y no se consulta nada.</summary>
public sealed class FuenteNoConectada : IFuenteComparendos
{
    public Task<IReadOnlyList<ProveedorFuente>> ProveedoresAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ProveedorFuente>>([]);

    public Task<RespuestaFuente> ConsultarAsync(ClaveConsulta clave, string proveedor, Guid empresa, CancellationToken ct) =>
        Task.FromResult(RespuestaFuente.Error(TipoErrorFuente.Excepcion, "Las fuentes de comparendos no están conectadas en este ambiente."));
}

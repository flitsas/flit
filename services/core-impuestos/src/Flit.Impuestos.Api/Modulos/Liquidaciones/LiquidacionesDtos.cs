using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>Cuerpo de <c>POST /liquidaciones/individual</c> (esquema <c>SolicitudIndividual</c>): solo la placa (D-ENTRADA).</summary>
public sealed record SolicitudIndividualEntrada(string? Placa);

/// <summary>Esquema <c>Referencia</c>: id y nombre (vacío si la plataforma no lo da).</summary>
public sealed record ReferenciaDto(Guid Id, string Nombre);

/// <summary>Esquema <c>Contadores</c> de la cabecera; <see cref="NoAplica"/> (1.3.0) son las placas de servicio público.</summary>
public sealed record ContadoresDto(
    int Exitosas, int ConDeuda, int PazYSalvo, int Error, int DatosIncompletos, int DepartamentoNoHabilitado, int Incierto, int SinResultado, int Pendientes,
    int NoAplica);

/// <summary>
/// Esquema <c>ResumenLiquidacion</c> (fila del grid). <see cref="Placa"/>, <see cref="ItemId"/> y <see cref="EstadoItem"/> solo en la
/// individual (delta 4 de la 1.1.0); null en la masiva. <see cref="PlacaNoInscrita"/> (1.2.3) también solo en la individual: true si su
/// ítem quedó en <c>ERROR</c> de placa no inscrita (<see cref="ClasificacionErrores.EsPlacaNoInscrita"/>). Los enums van con su código
/// (<c>INDIVIDUAL</c>, <c>EN_PROCESO</c>).
/// </summary>
public record ResumenLiquidacionDto(
    Guid Id, string Tipo, string Estado, int TotalItems, ContadoresDto Contadores, DateTimeOffset CreadaEn, ReferenciaDto CreadaPor,
    ReferenciaDto Empresa, string? NombreArchivo, string? Placa, Guid? ItemId, string? EstadoItem, bool? PlacaNoInscrita);

/// <summary>Copia de configuración de la cabecera (<c>configCopia</c>; en la base <c>maxRegistros</c>, en el contrato <c>maxRegistrosLote</c>).</summary>
public sealed record ConfigCopiaDto(int? MaxRegistrosLote, IReadOnlyList<string>? DepartamentosHabilitados, int Concurrencia);

/// <summary>
/// Esquema <c>Liquidacion</c>: el resumen más fechas de terminación y cierre, el motivo del cierre manual (delta 5; null hasta que se
/// conecte la columna <c>motivo_cierre</c> de la 1.2.0) y la copia de configuración.
/// </summary>
public record LiquidacionDto(
    Guid Id, string Tipo, string Estado, int TotalItems, ContadoresDto Contadores, DateTimeOffset CreadaEn, ReferenciaDto CreadaPor,
    ReferenciaDto Empresa, string? NombreArchivo, string? Placa, Guid? ItemId, string? EstadoItem, bool? PlacaNoInscrita,
    DateTimeOffset? TerminadaEn, ReferenciaDto? CerradaPor, DateTimeOffset? CerradaEn, string? MotivoCierre, ConfigCopiaDto ConfigCopia)
    : ResumenLiquidacionDto(Id, Tipo, Estado, TotalItems, Contadores, CreadaEn, CreadaPor, Empresa, NombreArchivo, Placa, ItemId, EstadoItem, PlacaNoInscrita);

/// <summary>Esquema <c>LiquidacionConItems</c>: respuesta 201 de la individual con <c>items[0]</c>.</summary>
public sealed record LiquidacionConItemsDto(
    Guid Id, string Tipo, string Estado, int TotalItems, ContadoresDto Contadores, DateTimeOffset CreadaEn, ReferenciaDto CreadaPor,
    ReferenciaDto Empresa, string? NombreArchivo, string? Placa, Guid? ItemId, string? EstadoItem, bool? PlacaNoInscrita,
    DateTimeOffset? TerminadaEn, ReferenciaDto? CerradaPor, DateTimeOffset? CerradaEn, string? MotivoCierre, ConfigCopiaDto ConfigCopia,
    IReadOnlyList<ItemDto> Items)
    : LiquidacionDto(Id, Tipo, Estado, TotalItems, Contadores, CreadaEn, CreadaPor, Empresa, NombreArchivo, Placa, ItemId, EstadoItem, PlacaNoInscrita,
        TerminadaEn, CerradaPor, CerradaEn, MotivoCierre, ConfigCopia);

/// <summary>Esquema <c>Departamento</c> del ítem.</summary>
public sealed record DepartamentoItemDto(string Codigo, string Nombre);

/// <summary>Esquema <c>Propietario</c>: completo, sin enmascarar (DA-7=b); nunca dirección, correo ni teléfono.</summary>
public sealed record PropietarioDto(string? Nombre, string? DocumentoTipo, string? DocumentoNumero);

/// <summary>
/// Esquema <c>Secretaria</c> (delta 5 de la 1.1.0): la secretaría de tránsito según el RUNT. <see cref="Nombre"/> va null: el modelo
/// solo guarda <c>secretaria_ciudad</c> (no hay columna para el nombre y M09 no crea migraciones).
/// </summary>
public sealed record SecretariaDto(string? Nombre, string? Ciudad);

/// <summary>
/// Esquema <c>Item</c> (placa del lote). <see cref="TotalAPagar"/> null = «Sin dato», nunca 0. <see cref="RelanzadoDesdeItemId"/> lleva
/// el mismo valor que <see cref="RelanzadoDesde"/> (delta 5) y <see cref="RelanzadoDesdeLiquidacionId"/> es el lote del ítem original,
/// que sale del join sobre <c>relanzado_desde</c> (sin columna propia).
/// </summary>
public record ItemDto(
    Guid Id, Guid LiquidacionId, int? Fila, string Placa, string Estado, string? ErrorCodigo, string? ErrorClase, string? ErrorMensaje,
    string? CampoFaltante, DepartamentoItemDto? Departamento, PropietarioDto? Propietario, decimal? TotalAPagar, string? ResultadoStatus,
    bool Parcial, bool PosibleDuplicado, bool ResultadoTardio, Guid? RelanzadoDesde, Guid? RelanzadoDesdeItemId, Guid? RelanzadoDesdeLiquidacionId,
    SecretariaDto? Secretaria)
{
    public string? CapaFallo { get; init; }

    /// <summary>Capa del fallo con el nombre del contrato 1.4.0 (<c>capa</c>, C3); <see cref="CapaFallo"/> queda como alias.</summary>
    public string? Capa => CapaFallo;

    public string? OrigenDireccion { get; init; }

    public string? OrigenCorreo { get; init; }

    public string? OrigenTelefono { get; init; }
}

/// <summary>
/// Esquema <c>Periodo</c>: una vigencia; todo monto puede ser null («Sin dato»). <see cref="MotivoNoLiquidable"/> es el mensaje
/// saneado del portal si no es liquidable (1.6.0). <see cref="ReciboId"/> es el recibo de su <c>fileId</c>.
/// </summary>
public sealed record PeriodoDto(
    string Periodo, decimal? Avaluo, decimal? Impuesto, decimal? Sancion, decimal? Intereses, decimal? Descuentos, decimal? PagosPrevios,
    decimal? TotalAPagar, JsonElement OtrosCargos, DateOnly? Vencimiento, string? ReferenciaPago, bool NoLiquidable, string? MotivoNoLiquidable,
    Guid? ReciboId)
{
    /// <summary>1.6.0: <c>fiscalProcesses</c> de la vigencia en el resultado del intento en curso, saneados; siempre un arreglo.</summary>
    public IReadOnlyList<Resultados.ProcesoFiscal> ProcesosFiscales { get; init; } = [];
}

/// <summary>Esquema <c>Recibo</c> tal como está declarado (la descarga es de M11). <see cref="Razon"/> va null: el modelo no la guarda.</summary>
public sealed record ReciboDto(Guid Id, string Tipo, IReadOnlyList<string> Periodos, string Estado, string? Motivo, string? Razon);

/// <summary>
/// Esquema <c>IntentoItem</c> (1.3.0): un intento cerrado del ítem al relanzarlo. <see cref="TotalAPagar"/> null = «Sin dato».
/// </summary>
public sealed record IntentoItemDto(
    int Numero, string Estado, string? ErrorCodigo, string? ErrorMensaje, decimal? TotalAPagar, DateTimeOffset RegistradoEn, string? RelanzadoPor,
    [property: System.Text.Json.Serialization.JsonIgnore] int? ErrorHttpStatus = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? ErrorDetalle = null);

/// <summary>
/// Esquema <c>ItemDetalle</c>: el <see cref="ItemDto"/> más la compañía, quién y cuándo creó la liquidación, <c>consultaStatus</c>, el
/// <c>resultado</c> del proveedor (null sin resultado), las vigencias y los recibos del intento en curso, su
/// <see cref="NumeroIntento"/> y los <see cref="Intentos"/> cerrados, el más reciente primero (1.3.0).
/// </summary>
public sealed record ItemDetalleDto(
    Guid Id, Guid LiquidacionId, int? Fila, string Placa, string Estado, string? ErrorCodigo, string? ErrorClase, string? ErrorMensaje,
    string? CampoFaltante, DepartamentoItemDto? Departamento, PropietarioDto? Propietario, decimal? TotalAPagar, string? ResultadoStatus,
    bool Parcial, bool PosibleDuplicado, bool ResultadoTardio, Guid? RelanzadoDesde, Guid? RelanzadoDesdeItemId, Guid? RelanzadoDesdeLiquidacionId,
    SecretariaDto? Secretaria, ReferenciaDto Empresa, ReferenciaDto CreadaPor, DateTimeOffset CreadaEn, string? ConsultaStatus,
    JsonElement? Resultado, IReadOnlyList<PeriodoDto> Periodos, IReadOnlyList<ReciboDto> Recibos, int NumeroIntento,
    IReadOnlyList<IntentoItemDto> Intentos)
    : ItemDto(Id, LiquidacionId, Fila, Placa, Estado, ErrorCodigo, ErrorClase, ErrorMensaje, CampoFaltante, Departamento, Propietario, TotalAPagar,
        ResultadoStatus, Parcial, PosibleDuplicado, ResultadoTardio, RelanzadoDesde, RelanzadoDesdeItemId, RelanzadoDesdeLiquidacionId, Secretaria);

/// <summary>Página del contrato: <c>{ items, total, page, pageSize }</c>.</summary>
public sealed record PaginaDto<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>
/// Errores de regla de las liquidaciones con el literal exacto de <c>x-flit-literales.errores</c> (impuestos.v1.yaml 1.1.0): el front
/// muestra el <c>error</c> tal cual.
/// </summary>
internal static class ErroresLiquidaciones
{
    public const string PlacaInvalida = "PLACA_INVALIDA";
    public const string AprovisionamientoNoListo = "APROVISIONAMIENTO_NO_LISTO";
    public const string ProductoSuspendido = "PRODUCTO_SUSPENDIDO";
    public const string LiquidacionNoEncontrada = "LIQUIDACION_NO_ENCONTRADA";
    public const string FiltroInvalido = RangoDias.CodigoFiltroInvalido;
    public const string RangoInvalido = RangoDias.CodigoRangoInvalido;
    public const string PaginacionInvalida = "PAGINACION_INVALIDA";

    public const string LiteralPlacaInvalida = "Escribe una placa válida: de 4 a 10 letras o números.";
    public const string LiteralNoListo = "La compañía todavía no puede liquidar porque su configuración con el proveedor no está lista.";
    public const string LiteralSuspendido = "Impuestos está suspendido para la compañía: solo lectura.";
    public const string LiteralNoEncontrada = "La liquidación no existe.";
    public const string LiteralFiltroInvalido = "Un filtro no es válido.";
    public const string LiteralRangoInvalido = "El rango de fechas no es válido.";
    public const string LiteralPaginacionInvalida = "La paginación no es válida.";

    public static ReglaException Placa() => new(PlacaInvalida, LiteralPlacaInvalida) { Campo = "placa" };

    public static ReglaException NoListo() => ReglaException.Conflicto(AprovisionamientoNoListo, LiteralNoListo);

    public static ReglaException Suspendido() => ReglaException.Conflicto(ProductoSuspendido, LiteralSuspendido);

    public static ReglaException NoEncontrada() => new(LiquidacionNoEncontrada, LiteralNoEncontrada, StatusCodes.Status404NotFound);

    public static ReglaException ItemNoEncontrado() =>
        new("ITEM_NO_ENCONTRADO", "La placa no existe en esta liquidación.", StatusCodes.Status404NotFound);

    public static ReglaException YaTerminada() =>
        ReglaException.Conflicto(CierreLote.CodigoYaTerminada, "La liquidación ya terminó: no se puede cerrar.");

    public const string LiteralNoRelanzable =
        "Solo se relanzan placas en «Incierto — requiere decisión», con datos incompletos, con error reintentable o con placa no inscrita, que no estén en curso y cuya liquidación no se haya cerrado a mano.";

    public static ReglaException NoRelanzable() => ReglaException.Conflicto(TransicionesItem.CodigoNoRelanzable, LiteralNoRelanzable);

    /// <summary>
    /// Motivo de cierre de más de <c>maxLength</c> 300. El contrato no le da un código propio: va el genérico del servicio
    /// (<see cref="ManejadorReglas.CodigoValorInvalido"/>, el mismo de un CHECK de la base) en el campo <c>motivo</c>.
    /// </summary>
    public static ReglaException MotivoInvalido() =>
        new(ManejadorReglas.CodigoValorInvalido, "Los datos no cumplen una regla de validación del servicio.") { Campo = "motivo" };

    public static ReglaException Filtro(string campo) => new(FiltroInvalido, LiteralFiltroInvalido, StatusCodes.Status400BadRequest) { Campo = campo };

    public static ReglaException Paginacion(string campo) => new(PaginacionInvalida, LiteralPaginacionInvalida, StatusCodes.Status400BadRequest) { Campo = campo };

    /// <summary>
    /// El error de <see cref="RangoDias.Leer"/> con el literal del contrato para su código (el de <c>RangoDias</c> explica el motivo
    /// técnico; el contrato manda un texto único por código).
    /// </summary>
    public static ReglaException ConLiteral(ReglaException rango)
    {
        ArgumentNullException.ThrowIfNull(rango);
        var literal = rango.Codigo == RangoInvalido ? LiteralRangoInvalido : LiteralFiltroInvalido;
        return new ReglaException(rango.Codigo, literal, StatusCodes.Status400BadRequest) { Campo = rango.Campo };
    }
}

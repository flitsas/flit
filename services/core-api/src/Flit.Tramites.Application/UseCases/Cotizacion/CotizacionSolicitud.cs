using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Lo que se quiere cotizar, venga de un trámite o de una simulación. Lleva placa, VIN y documentos: no se registra,
/// no se guarda y su texto no los muestra (SG-3).
/// </summary>
public sealed record CotizacionSolicitud
{
    /// <summary>Empresa del trámite o la elegida en la simulación; nunca la de la cabecera de la petición.</summary>
    public required Guid TenantId { get; init; }

    /// <summary>Null en una simulación.</summary>
    public required Guid? TramiteId { get; init; }

    public required Guid TipoTramiteId { get; init; }

    public required ProcedureFamily Familia { get; init; }

    public string? Placa { get; init; }

    public string? Vin { get; init; }

    /// <summary>Dueño actual, para consultar el vehículo por placa. Algunos proveedores no lo piden.</summary>
    public CotizacionDocumento? DocumentoPropietario { get; init; }

    public required CotizacionCriterioOrganismo CriterioOrganismo { get; init; }

    public decimal? VentaCop { get; init; }

    /// <summary>Todos, no solo el principal. En la familia Otros es el propietario.</summary>
    public IReadOnlyList<CotizacionDocumento> Compradores { get; init; } = [];

    public IReadOnlyList<CotizacionDocumento> Vendedores { get; init; } = [];

    /// <summary>Lo declarado en una simulación; null = se deduce de <see cref="Vendedores"/>.</summary>
    public bool? VendedorNatural { get; init; }

    public CotizacionModo Modo => TramiteId is null ? CotizacionModo.Simulacion : CotizacionModo.Tramite;

    /// <summary>Cotizar con <paramref name="otra"/> daría lo mismo. La igualdad del record no compara las personas de las listas.</summary>
    public bool MismosDatosQue(CotizacionSolicitud otra)
    {
        ArgumentNullException.ThrowIfNull(otra);
        return this == otra with { Compradores = Compradores, Vendedores = Vendedores }
            && Compradores.SequenceEqual(otra.Compradores)
            && Vendedores.SequenceEqual(otra.Vendedores);
    }

    public override string ToString() => $"{nameof(CotizacionSolicitud)} {Modo} {TramiteId}";
}

public enum CotizacionModo
{
    Tramite,
    Simulacion,
}

/// <summary>Documento de una persona; su texto no lo muestra (SG-3).</summary>
public sealed record CotizacionDocumento(string? Tipo, string? Numero)
{
    /// <summary>Trae lo necesario para consultar.</summary>
    public bool Completo => !string.IsNullOrWhiteSpace(Tipo) && !string.IsNullOrWhiteSpace(Numero);

    public override string ToString() => nameof(CotizacionDocumento);
}

/// <param name="LoEligeElGestor">False = manda el organismo que devuelve el RUNT.</param>
/// <param name="OrganismoId">El del trámite. Si manda el RUNT, solo se usa cuando el RUNT no trae organismo.</param>
public sealed record CotizacionCriterioOrganismo(bool LoEligeElGestor, Guid? OrganismoId);

/// <summary>Códigos estables con que se rechaza una cotización. El monto fuera de rango lo lanza el cálculo.</summary>
public static class CotizacionErrores
{
    public const string TramiteNoEncontrado = "tramite_no_encontrado";
    public const string CotizacionNoAplica = "cotizacion_no_aplica";
    public const string VehiculoNoConsultable = "vehiculo_no_consultable";
    public const string VehiculoNoEncontrado = "vehiculo_no_encontrado";
    public const string RuntNoDisponible = "runt_no_disponible";
    public const string CotizacionNoHabilitada = "cotizacion_no_habilitada";
    public const string CotizacionNoEncontrada = "cotizacion_no_encontrada";
    public const string CotizacionSoloBorrador = "cotizacion_solo_borrador";
    public const string ConflictoConcurrencia = "conflicto_concurrencia";
    public const string CotizacionEnCurso = "cotizacion_en_curso";
    public const string LimiteCotizaciones = "limite_cotizaciones";

    // Solo de la simulación (HU #15310).
    public const string SimulacionRequierePlaca = "simulacion_requiere_placa";
    public const string PlacaInvalida = "placa_invalida";
    public const string TipoNoEncontrado = "tipo_no_encontrado";
    public const string TipoInactivo = "tipo_inactivo";
    public const string CompaniaNoEncontrada = "compania_no_encontrada";
    public const string CompaniaNoAplica = "compania_no_aplica";
    public const string DocumentoInvalido = "documento_invalido";
    public const string VendedorNoAplica = "vendedor_no_aplica";
    public const string VendedorInconsistente = "vendedor_inconsistente";
    public const string MontoInvalido = "monto_invalido";
    public const string DocumentoPropietarioRequerido = "documento_propietario_requerido";
}

/// <summary>Los insumos, o el motivo por el que no hay cotización. Nunca los dos.</summary>
public sealed record CotizacionInsumosResultado
{
    private CotizacionInsumosResultado(CotizacionInsumos? insumos, string? error) => (Insumos, Error) = (insumos, error);

    public CotizacionInsumos? Insumos { get; }

    /// <summary>De <see cref="CotizacionErrores"/>.</summary>
    public string? Error { get; }

    public static CotizacionInsumosResultado Con(CotizacionInsumos insumos) => new(insumos, null);

    public static CotizacionInsumosResultado Sin(string error) => new(null, error);
}

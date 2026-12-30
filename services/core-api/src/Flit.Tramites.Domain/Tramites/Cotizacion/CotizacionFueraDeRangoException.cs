namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>La venta, un rubro o el total supera el máximo guardable: 422 <c>total_fuera_de_rango</c>.</summary>
public sealed class CotizacionFueraDeRangoException() : Exception("La cotización supera el valor máximo permitido.")
{
    public const string Codigo = "total_fuera_de_rango";
}

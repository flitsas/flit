using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Libro;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>
/// Métricas del libro mayor que no se guardan (HU #14959 E2, E5; plan D.3). La regla de <c>null</c> es la de CONTRATO §9.2: un
/// monto null es «sin dato», no entra en sumas y se cuenta aparte; nunca se toma como 0. No se calcula porcentaje, tramo, ahorro
/// perdido ni tasa de captura (D3=c).
/// </summary>
/// <example>
/// <code>
/// CalculadoraLibro.DeudaLiquidable(obligaciones); // Σ total_ultimo de las ABIERTAS con dato
/// CalculadoraLibro.SobrecostoMora(o);             // sanción + intereses, null si ambos faltan
/// </code>
/// </example>
public static class CalculadoraLibro
{
    /// <summary>Σ <c>total_ultimo</c> de las obligaciones ABIERTAS con dato (las NO_LIQUIDABLE no suman).</summary>
    public static decimal DeudaLiquidable(IEnumerable<ObligacionFiscal> obligaciones) =>
        obligaciones.Where(o => o.Estado == EstadosObligacion.Abierta && o.TotalUltimo is not null).Sum(o => o.TotalUltimo!.Value);

    /// <summary>Vigencias con deuda sin cuantificar (<c>period_not_liquidable</c>): posible cobro coactivo, bloqueo o acuerdo de pago.</summary>
    public static int DeudaSinCuantificar(IEnumerable<ObligacionFiscal> obligaciones) =>
        obligaciones.Count(o => o.Estado == EstadosObligacion.NoLiquidable);

    /// <summary>Descuento informado por el portal (D6=b): el <c>discounts</c> de la última observación con deuda; null en Bogotá.</summary>
    public static decimal? DescuentoInformado(ObligacionFiscal o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return o.DescuentoUltimo;
    }

    /// <summary>Sobrecosto por mora: sanción + intereses de la última observación con deuda; null si falta alguno (null no es 0).</summary>
    public static decimal? SobrecostoMora(ObligacionFiscal o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return o.SancionUltima is { } s && o.InteresesUltimos is { } i ? s + i : null;
    }

    /// <summary>Desviación liquidado frente a pagado: <c>total_inicial − valor_pagado</c>, solo si ambos tienen dato.</summary>
    public static decimal? Desviacion(ObligacionFiscal o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return o.TotalInicial is { } inicial && o.ValorPagado is { } pagado ? inicial - pagado : null;
    }

    /// <summary>
    /// Descuento informado por el portal y sobrecosto por mora de un conjunto de obligaciones (E5): sumas con dato y el conteo de
    /// vigencias sin dato de descuento (Bogotá). Sin porcentaje, tramo, ahorro perdido ni tasa de captura (D3=c).
    /// </summary>
    public static ResumenDescuentos Descuentos(IEnumerable<ObligacionFiscal> obligaciones)
    {
        ArgumentNullException.ThrowIfNull(obligaciones);
        var lista = obligaciones.Where(o => o.Estado is EstadosObligacion.Abierta or EstadosObligacion.Pagada).ToList();
        var (descuento, sinDato) = SumaConDato(lista.Select(DescuentoInformado));
        var (mora, _) = SumaConDato(lista.Select(SobrecostoMora));
        return new ResumenDescuentos(descuento, sinDato, mora);
    }

    /// <summary>Suma con dato y conteo de vigencias sin dato de un monto (la regla de null).</summary>
    public static (decimal Suma, int SinDato) SumaConDato(IEnumerable<decimal?> montos)
    {
        var suma = 0m;
        var sinDato = 0;
        foreach (var m in montos)
        {
            if (m is { } v)
                suma += v;
            else
                sinDato++;
        }

        return (suma, sinDato);
    }
}

/// <summary>Descuento informado por el portal (suma con dato), vigencias sin dato de descuento y sobrecosto por mora.</summary>
public sealed record ResumenDescuentos(decimal DescuentoInformado, int VigenciasSinDato, decimal SobrecostoMora);

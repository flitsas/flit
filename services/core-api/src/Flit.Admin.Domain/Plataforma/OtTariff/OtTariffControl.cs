namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>
/// SUMA DE CONCEPTOS y CONTROL de una fila (contrato §3.4). Los calcula siempre el servidor: ni el
/// Excel ni el cliente los imponen.
/// <example><c>OtTariffControl.Compute([100_000, 50_000], 150_002)</c> → <c>(150_000, "OK")</c></example>
/// </summary>
public static class OtTariffControl
{
    public const string Ok = "OK";
    public const string SinDesglose = "SIN DESGLOSE";
    public const string TotalEnCero = "TOTAL EN CERO";
    public const string FaltaTotal = "FALTA TOTAL";
    public const string Revisar = "REVISAR";

    /// <summary>Diferencia en pesos entre la suma y el TOTAL que se atribuye a redondeos.</summary>
    public const long ToleranceCop = 2;

    public static (long SumCop, string Status) Compute(IEnumerable<long?> concepts, long? totalCop)
    {
        ArgumentNullException.ThrowIfNull(concepts);

        var values = concepts.OfType<long>().ToList();
        var sum = values.Sum();
        var status = totalCop switch
        {
            null => FaltaTotal,
            0 => TotalEnCero,
            _ when values.Count == 0 => SinDesglose,
            { } total when Math.Abs(sum - total) <= ToleranceCop => Ok,
            _ => Revisar,
        };
        return (sum, status);
    }
}

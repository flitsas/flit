using System.Globalization;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Plataforma;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>
/// Procesos fiscales por vigencia (contrato del webhook §4.2.1; impuestos.v1.yaml 1.6.0 <c>procesosFiscales</c> de
/// <c>VigenciaEjecucion</c> y <c>Periodo</c>): los <c>pendingPeriods[].fiscalProcesses</c> del resultado guardado (cifrado), leídos y
/// saneados con <see cref="LectorResultado"/>. Sin resultado, ilegible o sin procesos, ninguno (una vigencia sin entrada publica
/// <c>[]</c>).
/// </summary>
/// <example>
/// <code>
/// var procesos = ProcesosFiscalesGuardados.Leer(item.ResultadoCifrado, proteccion);
/// ProcesosFiscalesGuardados.De(procesos, "2024"); // [] si la vigencia no trae procesos
/// </code>
/// </example>
internal static class ProcesosFiscalesGuardados
{
    /// <summary>Procesos por año de vigencia; solo las vigencias que traen alguno.</summary>
    public static Dictionary<int, IReadOnlyList<ProcesoFiscal>> Leer(byte[]? cifrado, IProteccionImpuestos proteccion)
    {
        ArgumentNullException.ThrowIfNull(proteccion);
        var porVigencia = new Dictionary<int, IReadOnlyList<ProcesoFiscal>>();
        if (cifrado is null)
            return porVigencia;
        string json;
        try
        {
            json = proteccion.DesprotegerResultado(cifrado);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return porVigencia;
        }

        foreach (var p in LectorResultado.DesdeConsulta(json)?.Periodos ?? [])
        {
            if (p.ProcesosFiscales.Count > 0 && Anio(p.Periodo) is > 0 and var anio)
                porVigencia.TryAdd(anio, p.ProcesosFiscales);
        }

        return porVigencia;
    }

    /// <summary>Los procesos de la vigencia <paramref name="periodo"/>; vacío si no trae.</summary>
    public static IReadOnlyList<ProcesoFiscal> De(IReadOnlyDictionary<int, IReadOnlyList<ProcesoFiscal>> procesos, string periodo)
    {
        ArgumentNullException.ThrowIfNull(procesos);
        return procesos.TryGetValue(Anio(periodo ?? string.Empty), out var lista) ? lista : [];
    }

    private static int Anio(string periodo) =>
        int.TryParse(periodo.AsSpan(0, Math.Min(4, periodo.Length)), NumberStyles.None, CultureInfo.InvariantCulture, out var anio) ? anio : 0;
}

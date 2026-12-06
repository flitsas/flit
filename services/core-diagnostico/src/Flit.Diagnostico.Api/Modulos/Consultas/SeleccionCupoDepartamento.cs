namespace Flit.Diagnostico.Api.Modulos.Consultas;

/// <summary>
/// Arma una ráfaga hacia el scraper: como máximo <see cref="MaximoPorDepartamentoPorDefecto"/> placa por departamento
/// y hasta <see cref="CupoPorDefecto"/> en total, contando las que ya están en vuelo. Las candidatas van de la más antigua
/// a la más nueva; un departamento que ya llegó al tope se salta y el hueco lo ocupa otro.
/// </summary>
public static class SeleccionCupoDepartamento
{
    public const int CupoPorDefecto = 8;

    public const int MaximoPorDepartamentoPorDefecto = 1;

    /// <summary>
    /// Elige las candidatas que caben. <paramref name="enVuelo"/> es cuántas placas de cada departamento ya están en el scraper.
    /// </summary>
    public static IReadOnlyList<T> Elegir<T>(
        IEnumerable<T> candidatas,
        Func<T, string?> departamento,
        IReadOnlyDictionary<string, int> enVuelo,
        int cupo = CupoPorDefecto,
        int maxPorDepartamento = MaximoPorDepartamentoPorDefecto)
    {
        ArgumentNullException.ThrowIfNull(candidatas);
        ArgumentNullException.ThrowIfNull(departamento);
        ArgumentNullException.ThrowIfNull(enVuelo);
        var hueco = cupo - enVuelo.Values.Sum();
        if (hueco <= 0 || maxPorDepartamento < 1)
            return [];

        var ocupados = new Dictionary<string, int>(enVuelo, StringComparer.Ordinal);
        var elegidas = new List<T>();
        foreach (var candidata in candidatas)
        {
            if (elegidas.Count >= hueco)
                break;
            var depto = departamento(candidata);
            if (string.IsNullOrWhiteSpace(depto))
                continue;
            ocupados.TryGetValue(depto, out var ya);
            if (ya >= maxPorDepartamento)
                continue;
            ocupados[depto] = ya + 1;
            elegidas.Add(candidata);
        }

        return elegidas;
    }
}

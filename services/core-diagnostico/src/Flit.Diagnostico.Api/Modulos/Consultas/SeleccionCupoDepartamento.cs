namespace Flit.Diagnostico.Api.Modulos.Consultas;

/// <summary>
/// Arma una ráfaga hacia el scraper: como máximo el tope de cada departamento (por defecto
/// <see cref="MaximoPorDepartamentoPorDefecto"/>) y hasta <see cref="CupoPorDefecto"/> en total, contando las que ya están en
/// vuelo. Las candidatas van de la más antigua a la más nueva; un departamento que ya llegó a su tope se salta y el hueco lo
/// ocupa otro.
/// </summary>
public static class SeleccionCupoDepartamento
{
    public const int CupoPorDefecto = 8;

    public const int MaximoPorDepartamentoPorDefecto = 1;

    /// <summary>
    /// Tope de un departamento: la excepción de <paramref name="porDepartamento"/> o, sin ella, <paramref name="general"/>; siempre
    /// entre 1 y el cupo total.
    /// </summary>
    public static int Tope(string departamento, int general, IReadOnlyDictionary<string, int>? porDepartamento, int cupo)
    {
        var techo = Math.Max(1, cupo);
        var tope = porDepartamento is not null && porDepartamento.TryGetValue(departamento.Trim(), out var excepcion) ? excepcion : general;
        return Math.Clamp(tope, 1, techo);
    }

    /// <summary>
    /// Elige las candidatas que caben. <paramref name="enVuelo"/> es cuántas placas de cada departamento ya están en el scraper;
    /// <paramref name="topePara"/> da el tope de cada departamento (sin él, <see cref="MaximoPorDepartamentoPorDefecto"/>).
    /// </summary>
    public static IReadOnlyList<T> Elegir<T>(
        IEnumerable<T> candidatas,
        Func<T, string?> departamento,
        IReadOnlyDictionary<string, int> enVuelo,
        int cupo = CupoPorDefecto,
        Func<string, int>? topePara = null)
    {
        ArgumentNullException.ThrowIfNull(candidatas);
        ArgumentNullException.ThrowIfNull(departamento);
        ArgumentNullException.ThrowIfNull(enVuelo);
        topePara ??= _ => MaximoPorDepartamentoPorDefecto;
        var hueco = cupo - enVuelo.Values.Sum();
        if (hueco <= 0)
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
            if (ya >= topePara(depto))
                continue;
            ocupados[depto] = ya + 1;
            elegidas.Add(candidata);
        }

        return elegidas;
    }
}

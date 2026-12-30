using System.Globalization;

namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <param name="Motivo">Null si la suma cuenta.</param>
/// <param name="Simulado">Alguna consulta que aplica trajo datos de prueba.</param>
internal sealed record ComparendosEvaluados(
    long SumaCop,
    string? Motivo,
    bool Simulado,
    bool TieneComparendos,
    IReadOnlyList<CotizacionFuenteComparendos> Fuentes,
    IReadOnlyList<CotizacionComparendo> Comparendos);

/// <summary>
/// Une los comparendos de todas las consultas. Falla cerrado: solo dice «sin comparendos» si cada fuente que aplica
/// lo confirmó (SF-23).
/// </summary>
internal static class CotizadorComparendos
{
    private const int MaximoComparendos = 200;
    private const int LargoMaximoNumero = 40;

    private static readonly ComparendosRol[] OrdenRoles =
        [ComparendosRol.Vehiculo, ComparendosRol.Comprador, ComparendosRol.Vendedor];

    public static ComparendosEvaluados Evaluar(CotizacionInsumos insumos)
    {
        var entrada = insumos.Comparendos;
        if (entrada.Inhabilitados)
        {
            return new ComparendosEvaluados(0, CotizacionMotivos.ComparendosInhabilitados, false, false,
                [.. OrdenRoles.Select(r => FuenteQueNoAplica(r, CotizacionMotivos.ComparendosInhabilitados))], []);
        }

        var hayVendedor = insumos.TiposDocumentoVendedores.Count > 0;
        bool Aplica(ComparendosRol rol) => rol switch
        {
            ComparendosRol.Vehiculo => entrada.TienePlaca,
            ComparendosRol.Vendedor => hayVendedor,
            _ => true,
        };

        var consultas = entrada.Consultas
            .Select(c => new ConsultaAplicable([.. c.Roles.Where(Aplica).Order()], c, MotivoDeFallo(c, insumos.PermitirSimulado)))
            .Where(c => c.Roles.Count > 0)
            .OrderBy(c => c.Roles[0])
            .ToList();
        var fuentes = OrdenRoles
            .Select(rol => Aplica(rol)
                ? Fuente(rol, consultas)
                : FuenteQueNoAplica(rol, rol == ComparendosRol.Vehiculo ? CotizacionMotivos.SinPlaca : CotizacionMotivos.SinVendedor))
            .ToList();

        var union = Unir(consultas.Where(c => c.MotivoFallo is null && TraeComparendos(c.Consulta)));
        var motivo = !entrada.TienePlaca ? CotizacionMotivos.SinPlaca
            : union.ExcedeMaximo || Alguna(fuentes, CotizacionMotivos.ComparendosConsultaFallida) ? CotizacionMotivos.ComparendosConsultaFallida
            : Alguna(fuentes, CotizacionMotivos.ConsultaSimulada) ? CotizacionMotivos.ConsultaSimulada
            : union.AlgunoSinValor ? CotizacionMotivos.ComparendoSinValor
            : !union.Hay ? CotizacionMotivos.SinComparendos
            : null;

        return new ComparendosEvaluados(
            union.Comparendos.Sum(c => c.ValorCop),
            motivo,
            consultas.Any(c => c.Consulta.Simulada),
            union.Hay,
            fuentes,
            union.Comparendos);
    }

    private static Union Unir(IEnumerable<ConsultaAplicable> conComparendos)
    {
        var consultas = conComparendos.ToList();
        if (consultas.Sum(c => c.Consulta.Comparendos?.Count ?? 0) > MaximoComparendos)
            return new Union([], Hay: true, AlgunoSinValor: false, ExcedeMaximo: true);

        var comparendos = new List<CotizacionComparendo>();
        var posiciones = new Dictionary<string, int>(StringComparer.Ordinal);
        var algunoSinValor = false;

        foreach (var (roles, consulta, _) in consultas)
        {
            // Advertencia de multas sin la lista: hay comparendos, pero no se sabe cuánto suman.
            algunoSinValor |= consulta.Comparendos is not { Count: > 0 };

            foreach (var reportado in consulta.Comparendos ?? [])
            {
                if (ValorAlPeso(reportado.Valor) is not { } valor)
                {
                    algunoSinValor = true;
                    continue;
                }

                var numero = NormalizarNumero(reportado.Numero);
                if (numero is not null && posiciones.TryGetValue(numero, out var posicion))
                {
                    comparendos[posicion] = comparendos[posicion] with { ValorCop = Math.Max(comparendos[posicion].ValorCop, valor) };
                    continue;
                }

                if (numero is not null)
                    posiciones.Add(numero, comparendos.Count);
                comparendos.Add(new CotizacionComparendo(numero, valor, Tipo(roles[0])));
            }
        }

        return new Union(comparendos, consultas.Count > 0, algunoSinValor, ExcedeMaximo: false);
    }

    private static string? MotivoDeFallo(ComparendosConsulta consulta, bool permitirSimulado) =>
        !EsEstado(consulta, "ok") && !EsEstado(consulta, "warn") ? CotizacionMotivos.ComparendosConsultaFallida
            : consulta.Simulada && !permitirSimulado ? CotizacionMotivos.ConsultaSimulada
            : null;

    private static bool TraeComparendos(ComparendosConsulta consulta) =>
        EsEstado(consulta, "warn") || consulta.Comparendos is { Count: > 0 };

    private static bool EsEstado(ComparendosConsulta consulta, string estado) =>
        string.Equals(consulta.EstadoMultas, estado, StringComparison.OrdinalIgnoreCase);

    private static CotizacionFuenteComparendos Fuente(ComparendosRol rol, List<ConsultaAplicable> consultas)
    {
        var delRol = consultas.Where(c => c.Roles.Contains(rol)).ToList();
        var motivo = delRol.Count == 0 || delRol.Any(c => c.MotivoFallo == CotizacionMotivos.ComparendosConsultaFallida)
            ? CotizacionMotivos.ComparendosConsultaFallida
            : delRol.Select(c => c.MotivoFallo).FirstOrDefault(m => m is not null);

        return new CotizacionFuenteComparendos(
            Tipo(rol), motivo is null ? CotizacionFuentesComparendos.Respondio : CotizacionFuentesComparendos.Fallo, motivo);
    }

    private static CotizacionFuenteComparendos FuenteQueNoAplica(ComparendosRol rol, string motivo) =>
        new(Tipo(rol), CotizacionFuentesComparendos.NoAplica, motivo);

    private static bool Alguna(List<CotizacionFuenteComparendos> fuentes, string motivo) => fuentes.Any(f => f.Motivo == motivo);

    private static long? ValorAlPeso(decimal? valor)
    {
        if (valor is not { } v || v < 0)
            return null;

        var redondeado = Math.Round(v, 0, MidpointRounding.AwayFromZero);
        return redondeado <= CotizadorCompaniaCalculator.MaximoCop ? (long)redondeado : null;
    }

    private static string? NormalizarNumero(string? numero)
    {
        if (numero is null || numero.Any(char.IsControl))
            return null;

        var limpio = string.Concat(numero.Where(c =>
            !char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) != UnicodeCategory.DashPunctuation)).ToUpperInvariant();
        return limpio.Length is > 0 and <= LargoMaximoNumero ? limpio : null;
    }

    private static string Tipo(ComparendosRol rol) => rol switch
    {
        ComparendosRol.Vehiculo => CotizacionFuentesComparendos.Vehiculo,
        ComparendosRol.Comprador => CotizacionFuentesComparendos.Comprador,
        ComparendosRol.Vendedor => CotizacionFuentesComparendos.Vendedor,
        _ => throw new ArgumentOutOfRangeException(nameof(rol)),
    };

    /// <param name="Roles">Solo los que aplican, en orden: el primero da la fuente del comparendo.</param>
    private sealed record ConsultaAplicable(IReadOnlyList<ComparendosRol> Roles, ComparendosConsulta Consulta, string? MotivoFallo);

    private sealed record Union(IReadOnlyList<CotizacionComparendo> Comparendos, bool Hay, bool AlgunoSinValor, bool ExcedeMaximo);
}

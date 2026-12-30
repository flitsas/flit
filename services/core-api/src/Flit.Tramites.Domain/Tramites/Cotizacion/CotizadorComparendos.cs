using System.Globalization;
using Flit.Tramites.Domain.Enums;

namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <param name="Motivo">Null si la suma cuenta.</param>
/// <param name="Simulado">Alguna consulta que aplica trajo datos de prueba.</param>
/// <param name="SinDocumento">Solo en una simulación: a quién no se consultó porque no se indicó su documento.</param>
internal sealed record ComparendosEvaluados(
    long SumaCop,
    string? Motivo,
    bool Simulado,
    bool TieneComparendos,
    IReadOnlyList<CotizacionFuenteComparendos> Fuentes,
    IReadOnlyList<CotizacionComparendo> Comparendos,
    IReadOnlyList<ComparendosRol> SinDocumento);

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
                [.. OrdenRoles.Select(r => FuenteQueNoAplica(r, CotizacionMotivos.ComparendosInhabilitados))], [], []);
        }

        bool Aplica(ComparendosRol rol) => rol switch
        {
            ComparendosRol.Vehiculo => entrada.TienePlaca,
            ComparendosRol.Vendedor => entrada.Vendedores > 0 || (insumos.EsSimulacion && insumos.Familia == ProcedureFamily.Traspaso),
            _ => true,
        };

        List<ComparendosRol> sinDocumento = !insumos.EsSimulacion ? []
            : [.. OrdenRoles.Where(rol => Aplica(rol) && rol switch
            {
                ComparendosRol.Comprador => entrada.Compradores == 0,
                ComparendosRol.Vendedor => entrada.Vendedores == 0,
                _ => false,
            })];

        var consultas = entrada.Consultas
            .Select(c => new ConsultaAplicable([.. c.Roles.Where(Aplica).Order()], c, MotivoDeFallo(c, insumos.PermitirSimulado)))
            .Where(c => c.Roles.Count > 0)
            .OrderBy(c => c.Roles[0])
            .ToList();
        if (consultas.Where(EsUsable).Sum(c => c.Consulta.Comparendos?.Count ?? 0) > MaximoComparendos)
        {
            // Demasiados para guardarlos: ninguna de las que los trajeron sirve, y no se muestra una lista recortada.
            consultas = [.. consultas.Select(c => EsUsable(c) && TraeComparendos(c.Consulta)
                ? c with { MotivoFallo = CotizacionMotivos.ComparendosConsultaFallida, ExcedeMaximo = true }
                : c)];
        }

        var fuentes = OrdenRoles
            .Select(rol => sinDocumento.Contains(rol)
                ? new CotizacionFuenteComparendos(
                    Tipo(rol), CotizacionFuentesComparendos.NoConsultado, CotizacionMotivos.DocumentoNoInformado, null, null)
                : Aplica(rol)
                ? Fuente(rol, consultas, Esperadas(entrada, rol))
                : FuenteQueNoAplica(rol, rol == ComparendosRol.Vehiculo ? CotizacionMotivos.SinPlaca : CotizacionMotivos.SinVendedor))
            .ToList();

        var union = Unir(consultas.Where(EsUsable));
        var hay = union.Hay || consultas.Any(c => c.ExcedeMaximo);
        var motivo = !entrada.TienePlaca ? CotizacionMotivos.SinPlaca
            : Alguna(fuentes, CotizacionMotivos.ComparendosConsultaFallida) ? CotizacionMotivos.ComparendosConsultaFallida
            : Alguna(fuentes, CotizacionMotivos.ConsultaSimulada) ? CotizacionMotivos.ConsultaSimulada
            : union.SumaCop is null ? CotizacionMotivos.ComparendoSinValor
            : !hay ? (sinDocumento.Count > 0 ? CotizacionMotivos.DocumentoNoInformado : CotizacionMotivos.SinComparendos)
            : null;

        return new ComparendosEvaluados(
            union.SumaCop ?? 0,
            motivo,
            consultas.Any(c => c.Consulta.Simulada),
            hay,
            fuentes,
            union.Comparendos,
            sinDocumento);
    }

    /// <summary>Quita los repetidos antes de mirar el valor: basta con que una consulta lo traiga.</summary>
    private static Union Unir(IEnumerable<ConsultaAplicable> consultas)
    {
        var comparendos = new List<CotizacionComparendo>();
        var posiciones = new Dictionary<string, int>(StringComparer.Ordinal);
        var faltaLaLista = false;

        foreach (var consulta in consultas)
        {
            // Advertencia de multas sin la lista: hay comparendos, pero no se sabe cuáles ni cuánto suman.
            faltaLaLista |= TraeComparendos(consulta.Consulta) && consulta.Consulta.Comparendos is not { Count: > 0 };

            foreach (var reportado in consulta.Consulta.Comparendos ?? [])
            {
                var valor = ValorAlPeso(reportado.Valor);
                var numero = NormalizarNumero(reportado.Numero);
                if (numero is not null && posiciones.TryGetValue(numero, out var posicion))
                {
                    var anterior = comparendos[posicion];
                    if (anterior.ValorCop is null || valor > anterior.ValorCop)
                        comparendos[posicion] = anterior with { ValorCop = valor };
                    continue;
                }

                if (numero is not null)
                    posiciones.Add(numero, comparendos.Count);
                comparendos.Add(new CotizacionComparendo(numero, valor, Tipo(consulta.Roles[0])));
            }
        }

        return new Union(comparendos, faltaLaLista);
    }

    private static bool EsUsable(ConsultaAplicable consulta) => consulta.MotivoFallo is null;

    private static string? MotivoDeFallo(ComparendosConsulta consulta, bool permitirSimulado) =>
        !EsEstado(consulta, "ok") && !EsEstado(consulta, "warn") ? CotizacionMotivos.ComparendosConsultaFallida
            : consulta.Simulada && !permitirSimulado ? CotizacionMotivos.ConsultaSimulada
            : null;

    private static bool TraeComparendos(ComparendosConsulta consulta) =>
        EsEstado(consulta, "warn") || consulta.Comparendos is { Count: > 0 };

    private static bool EsEstado(ComparendosConsulta consulta, string estado) =>
        string.Equals(consulta.EstadoMultas, estado, StringComparison.OrdinalIgnoreCase);

    /// <summary>Siempre hay al menos una: sin comprador no se puede afirmar que no tenga comparendos.</summary>
    private static int Esperadas(CotizacionComparendosInsumo entrada, ComparendosRol rol) => rol switch
    {
        ComparendosRol.Comprador => Math.Max(1, entrada.Compradores),
        ComparendosRol.Vendedor => entrada.Vendedores,
        _ => 1,
    };

    private static CotizacionFuenteComparendos Fuente(ComparendosRol rol, List<ConsultaAplicable> consultas, int esperadas)
    {
        var delRol = consultas.Where(c => c.Roles.Contains(rol)).ToList();
        var motivo = delRol.Count < esperadas || delRol.Any(c => c.MotivoFallo == CotizacionMotivos.ComparendosConsultaFallida)
            ? CotizacionMotivos.ComparendosConsultaFallida
            : delRol.Select(c => c.MotivoFallo).FirstOrDefault(m => m is not null);

        if (motivo is not null)
            return new CotizacionFuenteComparendos(Tipo(rol), CotizacionFuentesComparendos.Fallo, motivo, null, null);

        var union = Unir(delRol);
        return new CotizacionFuenteComparendos(
            Tipo(rol),
            CotizacionFuentesComparendos.Respondio,
            Motivo: null,
            union.FaltaLaLista ? null : union.Comparendos.Count,
            union.SumaCop);
    }

    private static CotizacionFuenteComparendos FuenteQueNoAplica(ComparendosRol rol, string motivo) =>
        new(Tipo(rol), CotizacionFuentesComparendos.NoAplica, motivo, null, null);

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
    private sealed record ConsultaAplicable(
        IReadOnlyList<ComparendosRol> Roles, ComparendosConsulta Consulta, string? MotivoFallo, bool ExcedeMaximo = false);

    private sealed record Union(IReadOnlyList<CotizacionComparendo> Comparendos, bool FaltaLaLista)
    {
        public bool Hay => FaltaLaLista || Comparendos.Count > 0;

        /// <summary>Null si falta el valor de alguno: una suma parcial se leería como el total.</summary>
        public long? SumaCop =>
            FaltaLaLista || Comparendos.Any(c => c.ValorCop is null) ? null : Comparendos.Sum(c => c.ValorCop);
    }
}

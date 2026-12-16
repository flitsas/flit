using Flit.Consultas.Grpc.V1;

namespace Flit.Consultas.Tests;

/// <summary>Compara respuestas SIMIT ya obtenidas para la misma placa, sin ejecutar ingesta, consultas ni escrituras.</summary>
internal static class ComparacionSimitDePrueba
{
    internal sealed record Diferencias(ResultadoFuente EstadoFcm, ResultadoFuente EstadoReferencia,
        string[] SoloFcm, string[] SoloReferencia, string[] ConDatosDistintos);

    public static Diferencias Comparar(ConsultarComparendosResponse fcm, ConsultarComparendosResponse referencia)
    {
        var a = fcm.Parciales.Single();
        var b = referencia.Parciales.Single();
        if (a.Resultado == ResultadoFuente.Error || b.Resultado == ResultadoFuente.Error)
            return new(a.Resultado, b.Resultado, [], [], []);

        var itemsFcm = PorNumero(a.Comparendos);
        var itemsReferencia = PorNumero(b.Comparendos);
        return new(a.Resultado, b.Resultado,
            itemsFcm.Keys.Except(itemsReferencia.Keys).Order(StringComparer.Ordinal).ToArray(),
            itemsReferencia.Keys.Except(itemsFcm.Keys).Order(StringComparer.Ordinal).ToArray(),
            itemsFcm.Keys.Intersect(itemsReferencia.Keys)
                .Where(n => Campos(itemsFcm[n]) != Campos(itemsReferencia[n])).Order(StringComparer.Ordinal).ToArray());
    }

    private static Dictionary<string, ComparendoDeFuente> PorNumero(IEnumerable<ComparendoDeFuente> items) =>
        items.GroupBy(c => new string(c.Numero.Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray()), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    private static (string Placa, string Codigo, string Fecha, string Estado, string Capital, string Total) Campos(ComparendoDeFuente c) =>
        (c.Placa, c.CodigoInfraccion, c.FechaImposicion, c.EstadoFuente, c.ValorCapital, c.ValorTotal);
}

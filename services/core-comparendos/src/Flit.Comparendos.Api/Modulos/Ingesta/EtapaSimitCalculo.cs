using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Textos;

namespace Flit.Comparendos.Api.Modulos.Ingesta;

/// <summary>
/// Frente 7 (contrato §2.1): en qué etapa está un comparendo según SIMIT. «Multa» solo con prueba (un número de
/// resolución o un estado de la fuente que la configuración declaró como multa); «Cobro coactivo» cuando la fuente lo
/// dice. Nunca se deduce por fechas. La lista de origen NO decide: en Verifik la lista «multas» trae comparendos
/// pendientes sin resolución (ensayo real de S1, 14-12-2026); solo sirve para saber de dónde vino. Las fuentes que no son SIMIT (municipal, OCR) no tienen etapa.
/// </summary>
public static class EtapaSimitCalculo
{
    /// <param name="conResolucion">Hay un número de resolución del comparendo (consulta SIMIT o consulta de resoluciones).</param>
    /// <param name="estadosQueSonMulta">Estados de la fuente (ya normalizados) que la configuración cuenta como multa; vacío por defecto.</param>
    public static EtapaSimit? Calcular(Comparendo c, bool conResolucion, IReadOnlySet<string> estadosQueSonMulta)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(estadosQueSonMulta);
        if (c.FuentePrincipal is not (CanalIngesta.SimitNit or CanalIngesta.SimitPlaca))
            return null;
        if (c.EnCobroCoactivo)
            return EtapaSimit.CobroCoactivo;
        if (conResolucion || EstadoCuentaComoMulta(c, estadosQueSonMulta))
            return EtapaSimit.Multa;
        return EtapaSimit.Comparendo;
    }

    /// <summary>La lista no retrocede: una vez en «multas» (o «resoluciones») un ciclo que lo trae como «comparendos» no la baja.</summary>
    public static ListaSimit? Combinar(ListaSimit? actual, ListaSimit? nueva) =>
        actual is null ? nueva : nueva is null ? actual : (ListaSimit)Math.Max((int)actual.Value, (int)nueva.Value);

    public static ListaSimit? Lista(string? origen) => TextoNormalizado.De(origen) switch
    {
        "COMPARENDOS" => ListaSimit.Comparendos,
        "MULTAS" => ListaSimit.Multas,
        "RESOLUCIONES" => ListaSimit.Resoluciones,
        _ => null,
    };

    /// <summary>Los estados de <c>Comparendos:EtapaSimit:EstadosFuenteQueSonMulta</c>, normalizados para comparar.</summary>
    public static IReadOnlySet<string> EstadosConfigurados(Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var lista = configuration.GetSection("Comparendos:EtapaSimit:EstadosFuenteQueSonMulta").Get<string[]>() ?? [];
        return lista.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => TextoNormalizado.De(e)).ToHashSet(StringComparer.Ordinal);
    }

    private static bool EstadoCuentaComoMulta(Comparendo c, IReadOnlySet<string> estados) =>
        estados.Count > 0 && !string.IsNullOrWhiteSpace(c.EstadoFuente) && estados.Contains(TextoNormalizado.De(c.EstadoFuente));
}

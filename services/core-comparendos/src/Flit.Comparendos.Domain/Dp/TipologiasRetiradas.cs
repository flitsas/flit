namespace Flit.Comparendos.Domain.Dp;

/// <summary>
/// DP 2.0 (S2.4): las tipologías que pasaron a ser argumentos de la carta. Quedan en el catálogo, inactivas, para que los derechos de
/// petición que se enviaron con ellas conserven su nombre. La audiencia, la notificación y el acto administrativo (DA, AN, AA) siguen.
/// </summary>
public static class TipologiasRetiradas
{
    public static readonly IReadOnlyList<string> Codigos = ["DP", "DI", "DC", "DCI", "DBN", "DPR", "DLL", "DRP"];
}

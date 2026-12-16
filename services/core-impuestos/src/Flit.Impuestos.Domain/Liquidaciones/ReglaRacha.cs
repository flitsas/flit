namespace Flit.Impuestos.Domain.Liquidaciones;

/// <summary>Qué hace una consulta cerrada con la racha de fallas de su departamento (épica 15107).</summary>
public enum EfectoRacha
{
    /// <summary>No suma y no reinicia.</summary>
    Nada,

    /// <summary>Una consulta buena (<c>succeeded</c> o <c>partial</c>) deja la racha en cero.</summary>
    Reiniciar,

    /// <summary>HTTP 400, HTTP 5xx o <c>parse_error</c>: suma uno.</summary>
    Sumar,
}

/// <summary>
/// Clasifica el cierre de una consulta para la racha. Un <c>http_status</c> sin número no suma: no se distingue un 400
/// de un 403. Un 401, un 403, un timeout o un <c>portal_rejected</c> sin 400 no mueven la racha.
/// </summary>
public static class ReglaRacha
{
    public static EfectoRacha De(string? status, string? codigo, int? httpStatus)
    {
        if (status is "succeeded" or "partial")
            return EfectoRacha.Reiniciar;
        if (httpStatus == 400 || httpStatus is >= 500 and <= 599 || codigo == "parse_error")
            return EfectoRacha.Sumar;
        return EfectoRacha.Nada;
    }
}

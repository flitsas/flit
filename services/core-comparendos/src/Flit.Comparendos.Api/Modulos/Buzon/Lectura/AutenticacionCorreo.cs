namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Lo que anotó nuestro servidor al recibir un correo, en la única columna que hay (<c>autenticacion_remitente</c>): por dónde entró
/// (<c>authas=Internal; </c> o <c>authas=Anonymous; </c>, si lo dijo) y después la cabecera Authentication-Results.
/// </summary>
internal static class AutenticacionCorreo
{
    public const int Maximo = 1000;
    private const string Marca = "authas=";

    /// <summary>
    /// No se pudieron leer las cabeceras. Vacío es otra cosa: se leyeron y el servidor no anotó nada, como en un correo que sale de adentro.
    /// </summary>
    public const string NoLeida = "authas=NoLeida; ";
    private const string Fin = "; ";

    /// <summary>Por dónde entró va primero: la otra cabecera se recorta, y quien envía la puede alargar.</summary>
    public static string? Unir(string? entrada, string? resultados)
    {
        var letras = string.Concat((entrada ?? string.Empty).Where(char.IsAsciiLetter));
        var junto = (letras.Length > 0 ? Marca + letras + Fin : string.Empty) + resultados;
        return junto.Length == 0 ? null : junto.Length > Maximo ? junto[..Maximo] : junto;
    }

    /// <summary>
    /// No se leyó, o llegó al máximo y pudo quedar cortada: quien envía puede alargarla para que lo que puso el servidor quede por fuera. No
    /// prueba nada, diga lo que diga.
    /// </summary>
    public static bool Incompleta(string? guardado) => guardado == NoLeida || guardado?.Length >= Maximo;

    public static (string? Entrada, string Resultados) Separar(string? guardado)
    {
        var s = guardado ?? string.Empty;
        return s.StartsWith(Marca, StringComparison.Ordinal) && s.IndexOf(Fin, StringComparison.Ordinal) is > 0 and var fin
            ? (s[Marca.Length..fin], s[(fin + Fin.Length)..])
            : (null, s);
    }
}

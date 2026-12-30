namespace Flit.Comparendos.Domain.Dp.Cartas;

/// <summary>El texto de un argumento. Cuándo aplica lo decide FLIT (<see cref="EvaluadorArgumentos"/>); el abogado cambia el texto o lo apaga.</summary>
/// <param name="Activo">Apagado: no se usa en ninguna carta de la empresa aunque aplique.</param>
/// <param name="Corto">Nombre corto, para la pantalla y la tabla anexa.</param>
public sealed record TextoArgumento(
    LetraArgumento Letra,
    bool Activo,
    string Corto,
    string Titulo,
    string Norma,
    IReadOnlyList<string> Fundamento,
    string Peticion,
    IReadOnlyList<string> Pruebas);

/// <summary>
/// DP 2.0 (épica #15231): todo el texto legal de una versión, tal como se guarda en <c>texto_dp_version.contenido</c>. Los argumentos van
/// con su forma propia; lo demás de la carta, de la insistencia y del correo son bloques con clave (<c>carta.apertura</c>,
/// <c>insistencia.hechos</c>, <c>correo.asunto</c>…), para agregar uno sin migrar la base ni tocar el editor.
/// </summary>
public sealed record ContenidoTextoDp(IReadOnlyList<TextoArgumento> Argumentos, IReadOnlyDictionary<string, string> Bloques)
{
    public static readonly ContenidoTextoDp Vacio = new([], new Dictionary<string, string>());
}

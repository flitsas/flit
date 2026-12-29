using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>
/// Por qué falló una consulta, en palabras que entiende quien hace el seguimiento. El texto técnico de la fuente no va en el mensaje:
/// queda aparte, solo en la tabla de la pestaña. Un motivo desconocido sale como «respondió con un error».
/// </summary>
public static class MotivosDeFallo
{
    public const string Desconocido = "respondió con un error";

    /// <param name="esMunicipio">En un municipio se habla de «su portal».</param>
    public static string EnPalabras(TipoErrorFuente? tipo, string? mensaje, bool esMunicipio)
    {
        var m = mensaje ?? string.Empty;
        bool Dice(params string[] partes) => partes.Any(p => m.Contains(p, StringComparison.OrdinalIgnoreCase));

        // El mensaje es más preciso que el tipo: la fuente municipal marca «EstadoNoOk» para casi todo.
        if (Dice("SSL", "certificate"))
            return esMunicipio ? "no se pudo abrir una conexión segura con su portal" : "no se pudo abrir una conexión segura con la fuente";
        if (tipo == TipoErrorFuente.Timeout || Dice("A task was canceled", "operation was canceled", "timed out", "timeout"))
            return "no respondió a tiempo";
        if (tipo == TipoErrorFuente.Red || Dice("connection attempt failed", "did not properly respond", "actively refused", "No such host", "Name or service not known", "respondió por ningún municipio"))
            return "no respondió";
        if (Dice("no vino en la respuesta"))
            return "no vino en la respuesta de la fuente";
        if (Dice("Unexpected character", "invalid start of a value", "Error reading"))
            return "respondió algo que no se pudo leer";
        if (Dice("configuración de consultas cambió"))
            return "la configuración de las consultas cambió mientras corría";
        return tipo switch
        {
            TipoErrorFuente.Autenticacion => "no aceptó nuestro acceso",
            TipoErrorFuente.RespuestaInvalida => "respondió algo que no se pudo leer",
            _ => Desconocido,
        };
    }
}

using System.Text.RegularExpressions;

namespace Flit.Ict.Api.Pdf;

/// <summary>Feature B (Oleada 4) — textos exactos del contrato (ProblemDetails <c>detail</c>), tope y nombre de archivo seguro.</summary>
public static partial class TramitePdfMensajes
{
    public const string Fallo = "No se pudo generar el PDF del trámite: fallo al armar el archivo.";
    public const string Fuera = "No puedes descargar este trámite: está fuera de tu alcance.";

    /// <summary>Tope duro de filas por lista (contrato de la Feature B); se supera → H-1, nunca un PDF parcial.</summary>
    public const int TopeFilas = 5000;

    /// <summary>Solo letras ASCII, dígitos, «.», «_» y «-».</summary>
    public static string NombreSeguro(string? nombre)
    {
        var limpio = NoPermitido().Replace(nombre ?? "", "-").Trim('-', '.');
        return limpio.Length == 0 ? "tramite" : limpio;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el PDF del trámite ({Tipo}).")]
    public static partial void LogFallo(ILogger logger, string tipo);

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex NoPermitido();
}

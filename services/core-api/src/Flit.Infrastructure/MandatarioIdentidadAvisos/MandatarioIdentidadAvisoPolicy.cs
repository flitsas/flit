using System.Globalization;

namespace Flit.Infrastructure.MandatarioIdentidadAvisos;

/// <summary>Resultados de un aviso en <c>admin.mandate_signer_identity_expiry_notices.resultado</c>.</summary>
internal static class MandatarioIdentidadAvisoResultados
{
    public const string Pendiente = "pendiente";
    public const string Enviado = "enviado";
    public const string Fallido = "fallido";
    public const string SinDestinatario = "sin_destinatario";
}

/// <summary>
/// HU #14790 — reglas puras del aviso: ventana de días, asunto y texto. Sin reloj ni E/S: «hoy» lo decide el llamador
/// (día calendario de Colombia).
/// </summary>
internal static class MandatarioIdentidadAvisoPolicy
{
    /// <summary>Se avisa desde 5 días antes del fin del rango (−5) hasta el propio día (0).</summary>
    public const int DiasAnticipacion = 5;

    // Cultura invariante a propósito: dd/MM/yyyy es numérico y «es-CO» no existe con globalización invariante.
    private static readonly CultureInfo Formato = CultureInfo.InvariantCulture;

    /// <summary>
    /// Días que faltan para el fin del rango (0 = vence hoy) si <paramref name="hoy"/> cae en la ventana −5…0 Y dentro del propio
    /// rango (no antes de <paramref name="inicioDeRango"/>); <c>null</c> si el rango ya terminó (nunca se recuperan avisos
    /// atrasados), todavía falta más de 5 días o el rango aún no empezó. Así un rango de un día avisa solo «vence hoy», uno corto
    /// solo los días que caben, y uno que no empieza avisa solo en los 5 días previos al fin.
    /// </summary>
    public static int? DiasRestantes(DateOnly hoy, DateOnly finDeRango, DateOnly? inicioDeRango = null)
    {
        if (inicioDeRango is { } inicio && hoy < inicio)
            return null;
        var dias = finDeRango.DayNumber - hoy.DayNumber;
        return dias is >= 0 and <= DiasAnticipacion ? dias : null;
    }

    public static string Fecha(DateOnly fecha) => fecha.ToString("dd/MM/yyyy", Formato);

    public static string Asunto(DateOnly finDeRango, int diasRestantes) =>
        diasRestantes == 0
            ? "Tu validación de identidad vence hoy"
            : $"Tu validación de identidad vence el {Fecha(finDeRango)}";

    /// <summary>«Vence hoy» o «Te quedan N días» (singular: «Te queda 1 día»).</summary>
    public static string Cuenta(int diasRestantes) => diasRestantes switch
    {
        0 => "Vence hoy",
        1 => "Te queda 1 día",
        _ => $"Te quedan {diasRestantes.ToString(Formato)} días",
    };
}

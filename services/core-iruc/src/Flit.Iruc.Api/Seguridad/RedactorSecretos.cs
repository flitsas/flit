using System.Text;

namespace Flit.Iruc.Api.Seguridad;

/// <summary>
/// Quita las credenciales de cualquier texto antes de que llegue a un log o a una respuesta (HU #14864). Reemplaza el
/// valor tal cual y sus formas habituales (base64 y codificado como URL).
/// </summary>
public static class RedactorSecretos
{
    public const string Marca = "***";

    public static string Redactar(string? texto, params string?[] secretos)
    {
        if (string.IsNullOrEmpty(texto))
            return texto ?? string.Empty;

        var resultado = texto;
        foreach (var secreto in secretos.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).Distinct(StringComparer.Ordinal).OrderByDescending(s => s.Length))
        {
            foreach (var variante in Variantes(secreto))
                resultado = resultado.Replace(variante, Marca, StringComparison.Ordinal);
        }

        return resultado;
    }

    private static IEnumerable<string> Variantes(string secreto)
    {
        yield return secreto;
        yield return Convert.ToBase64String(Encoding.UTF8.GetBytes(secreto));
        yield return Uri.EscapeDataString(secreto);
    }
}

/// <summary>Errores al log sin credenciales ni el objeto de la excepción (cuyo texto completo podría traerlas).</summary>
public static class RegistroSeguro
{
    private static readonly Action<ILogger, string, string, string, Exception?> Falla =
        LoggerMessage.Define<string, string, string>(LogLevel.Error, new EventId(7001, "FallaSinCredenciales"),
            "{Operacion} falló: {TipoError}: {Detalle}");

    /// <summary>Registra el error con el mensaje redactado; no pasa la excepción al logger (su ToString incluye mensaje y causas).</summary>
    public static void ErrorSinSecretos(this ILogger logger, string operacion, Exception error, params string?[] secretos)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(error);
        Falla(logger, operacion, error.GetType().Name, RedactorSecretos.Redactar(MensajeCompleto(error), secretos), null);
    }

    private static string MensajeCompleto(Exception error)
    {
        var partes = new List<string>();
        for (Exception? e = error; e is not null; e = e.InnerException)
            partes.Add(e.Message);

        return string.Join(" -> ", partes);
    }
}

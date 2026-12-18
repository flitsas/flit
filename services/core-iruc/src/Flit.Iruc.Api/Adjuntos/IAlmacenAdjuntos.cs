using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Flit.Iruc.Api.Adjuntos;

/// <summary>El adjunto guardado: la referencia opaca que se persiste, su huella SHA-256 (del PDF en claro) y su tamaño.</summary>
public sealed record AdjuntoGuardado(string Referencia, string Sha256, long Tamano);

/// <summary>El adjunto no cumple las reglas (tipo o tamaño). <see cref="Codigo"/> es estable para la API.</summary>
public sealed class AdjuntoInvalidoException(string codigo, string message) : Exception(message)
{
    public string Codigo { get; } = codigo;
}

/// <summary>
/// Almacén de adjuntos de IRUC (HU #15178, Feature #15177). Hoy guarda el econtrato (PDF) fuera de la base. La clave lleva la
/// compañía (<c>iruc/{tenant}/econtratos/{id}</c>): quien pide con otra compañía recibe <c>null</c>, igual que si no existiera.
/// Los bytes se guardan cifrados (AES-256-GCM) y no hay URL pública: la descarga es por un endpoint autenticado.
/// </summary>
public interface IAlmacenAdjuntos
{
    /// <exception cref="AdjuntoInvalidoException">No es un PDF, está vacío o pesa más de <see cref="ReglasAdjunto.MaximoBytes"/>.</exception>
    Task<AdjuntoGuardado> GuardarEcontratoAsync(Guid tenantId, Guid id, byte[] contenido, CancellationToken ct);

    /// <summary>Los bytes del adjunto, o <c>null</c> si no existe o es de otra compañía.</summary>
    Task<byte[]?> LeerAsync(Guid tenantId, string referencia, CancellationToken ct);
}

public static partial class ReglasAdjunto
{
    public const long MaximoBytes = 5L * 1024 * 1024;

    public const string ContentTypePdf = "application/pdf";

    /// <summary>Clave lógica del econtrato: incluye la compañía.</summary>
    public static string ClaveEcontrato(Guid tenantId, Guid id) =>
        string.Create(CultureInfo.InvariantCulture, $"iruc/{tenantId:D}/econtratos/{id:D}");

    public static void ValidarPdf(byte[] contenido)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        if (contenido.Length == 0 || contenido.LongLength > MaximoBytes)
            throw new AdjuntoInvalidoException("ADJUNTO_TAMANO_INVALIDO", $"El archivo debe pesar entre 1 byte y {MaximoBytes / 1024 / 1024} MB.");
        if (!(contenido.Length >= 5 && contenido[0] == '%' && contenido[1] == 'P' && contenido[2] == 'D' && contenido[3] == 'F' && contenido[4] == '-'))
            throw new AdjuntoInvalidoException("ADJUNTO_TIPO_INVALIDO", "Solo se aceptan archivos PDF.");
    }

    public static string Huella(byte[] contenido) => Convert.ToHexStringLower(SHA256.HashData(contenido));

    /// <summary>
    /// Separa la referencia en clave lógica y, si el almacén externo la dio, su id. <c>null</c> si la referencia no es
    /// del formato propio o su compañía no es <paramref name="tenantId"/> (así nunca se arma una ruta con texto ajeno).
    /// </summary>
    internal static (string Clave, string? ExternoId)? Interpretar(Guid tenantId, string? referencia)
    {
        if (string.IsNullOrWhiteSpace(referencia))
            return null;
        var m = FormatoReferencia().Match(referencia);
        if (!m.Success || !Guid.TryParse(m.Groups["t"].Value, out var tenant) || tenant != tenantId || tenantId == Guid.Empty)
            return null;
        return (m.Groups["c"].Value, m.Groups["x"].Success ? m.Groups["x"].Value : null);
    }

    [GeneratedRegex("^(?<c>iruc/(?<t>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})/econtratos/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})(@(?<x>[A-Za-z0-9_-]{1,100}))?$")]
    private static partial Regex FormatoReferencia();
}

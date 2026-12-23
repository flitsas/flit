using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>
/// Motivo del portal por vigencia no liquidable (ajustes Kyverum D; impuestos.v1.yaml 1.6.0 <c>motivoNoLiquidable</c> de
/// <c>VigenciaEjecucion</c> y <c>Periodo</c>): el <c>message</c> de cada warning <c>period_not_liquidable</c> de
/// <c>result.warnings</c> del resultado guardado (cifrado), por su <c>period</c>, saneado antes de publicarlo (Ley 1581): sin
/// caracteres de control, espacios colapsados, máximo <see cref="Maximo"/> caracteres y, si trae una secuencia de 6 o más dígitos
/// (posible documento) o un correo, el <see cref="LiteralGenerico"/>. Sin resultado o ilegible, ninguno (no se inventa texto).
/// </summary>
/// <example>
/// <code>
/// var motivos = MotivoNoLiquidable.Leer(item.ResultadoCifrado, proteccion);
/// var motivo = MotivoNoLiquidable.De(motivos, "2024"); // "La vigencia 2024 se encuentra en proceso fiscal" o null
/// </code>
/// </example>
internal static partial class MotivoNoLiquidable
{
    public const int Maximo = 300;

    private const int Examinado = 4 * Maximo;

    public const string LiteralGenerico =
        "El portal no permite liquidar esta vigencia en línea (posible cobro coactivo, bloqueo o acuerdo de pago).";

    /// <summary>Motivos saneados por año de vigencia; vacío sin resultado, ilegible o sin warnings con <c>message</c>.</summary>
    public static Dictionary<int, string> Leer(byte[]? cifrado, IProteccionImpuestos proteccion)
    {
        ArgumentNullException.ThrowIfNull(proteccion);
        var motivos = new Dictionary<int, string>();
        if (cifrado is null)
            return motivos;
        try
        {
            using var doc = JsonDocument.Parse(proteccion.DesprotegerResultado(cifrado));
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object
                || !result.TryGetProperty("warnings", out var warnings) || warnings.ValueKind != JsonValueKind.Array)
                return motivos;
            foreach (var w in warnings.EnumerateArray().Where(w => w.ValueKind == JsonValueKind.Object))
            {
                var codigo = Texto(w, "code") ?? Texto(w, "type");
                if (!string.Equals(codigo, SenalesPlaca.AvisoNoLiquidable, StringComparison.Ordinal) || Sanear(Texto(w, "message")) is not { } mensaje)
                    continue;
                int? periodo = w.TryGetProperty("period", out var p) ? p.ValueKind switch
                {
                    JsonValueKind.Number when p.TryGetInt32(out var n) => n,
                    JsonValueKind.String => Anio(p.GetString() ?? string.Empty),
                    _ => null,
                } : null;
                if (periodo is > 0)
                    motivos.TryAdd(periodo.Value, mensaje);
            }
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            motivos.Clear();
        }

        return motivos;
    }

    /// <summary>El motivo de la vigencia <paramref name="periodo"/> (texto que empieza por el año) o null.</summary>
    public static string? De(IReadOnlyDictionary<int, string> motivos, string periodo)
    {
        ArgumentNullException.ThrowIfNull(motivos);
        return motivos.TryGetValue(Anio(periodo ?? string.Empty), out var motivo) ? motivo : null;
    }

    /// <summary>
    /// Texto publicable del <c>message</c>: sin caracteres de control, espacios colapsados y recortado a <see cref="Maximo"/>; null
    /// si no queda texto; el <see cref="LiteralGenerico"/> si trae 6 o más dígitos seguidos o un correo.
    /// </summary>
    public static string? Sanear(string? mensaje)
    {
        if (string.IsNullOrEmpty(mensaje))
            return null;
        // Solo se examina el comienzo: lo que pase de 4 veces el máximo nunca se publica y acota el costo de las expresiones.
        var texto = new StringBuilder(Math.Min(mensaje.Length, Examinado));
        var espacio = false;
        foreach (var c in mensaje.AsSpan(0, Math.Min(mensaje.Length, Examinado)))
        {
            if (char.IsWhiteSpace(c))
            {
                espacio = texto.Length > 0;
                continue;
            }

            if (char.IsControl(c))
                continue;
            if (espacio)
            {
                texto.Append(' ');
                espacio = false;
            }

            texto.Append(c);
        }

        if (texto.Length == 0)
            return null;
        var limpio = texto.ToString();
        try
        {
            if (PosibleDocumento().IsMatch(limpio) || Correo().IsMatch(limpio))
                return LiteralGenerico;
        }
        catch (RegexMatchTimeoutException)
        {
            return LiteralGenerico;
        }

        if (limpio.Length <= Maximo)
            return limpio;
        var corte = char.IsHighSurrogate(limpio[Maximo - 1]) ? Maximo - 1 : Maximo;
        return limpio[..corte].TrimEnd();
    }

    private static int Anio(string periodo) =>
        int.TryParse(periodo.AsSpan(0, Math.Min(4, periodo.Length)), NumberStyles.None, CultureInfo.InvariantCulture, out var anio) ? anio : 0;

    private static string? Texto(JsonElement padre, string nombre) =>
        padre.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    [GeneratedRegex("[0-9]{6,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex PosibleDocumento();

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[^\s@]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Correo();
}

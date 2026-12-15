using System.Text.Json.Nodes;
using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <summary>Trámite del conjunto congelado del lote, con lo mínimo para asignarle un archivo.</summary>
public sealed record TramiteAsignable(Guid InstanceId, string Codigo, string? Placa, string? Vin);

/// <summary>Resultado de asignar un archivo a un trámite del lote. <c>Fuente</c> es un valor de <see cref="CargaDocumentosAsignacion"/>.</summary>
public sealed record AsignacionArchivo(Guid? InstanceId, string? Fuente)
{
    public static readonly AsignacionArchivo Ninguna = new(null, null);
}

/// <summary>
/// Lo que el OCR leyó de la licencia frente a un trámite (HU #15066). <c>Parece</c>: <c>es_valido</c> del prompt (<c>null</c> = sin
/// dato). <c>*Coincide</c>: <c>null</c> cuando falta alguna de las dos mitades (sin las dos no hay nada que afirmar).
/// </summary>
public sealed record CotejoLicencia(bool? Parece, string? PlacaLeida, string? VinLeido, bool? PlacaCoincide, bool? VinCoincide)
{
    public bool OtroVehiculo => PlacaCoincide == false || VinCoincide == false;
}

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — reglas PURAS (sin IO) del lote de Licencias de Tránsito del OT:
/// <list type="number">
///   <item><b>Asignación por nombre</b>: ID del trámite, luego placa, luego VIN, SOLO contra los trámites del lote y por TOKEN completo
///   del nombre (separado por cualquier no alfanumérico), nunca por subcadena: una placa dentro de un VIN no asigna. Si dos trámites
///   distintos aparecen en el nombre con el mismo nivel, el nombre no decide (lo resuelve el OCR o la revisión).</item>
///   <item><b>Asignación por OCR</b>: placa leída y, si no, VIN leído, contra el mismo conjunto. Si placa y VIN señalan trámites
///   distintos no se adivina: queda sin asignar.</item>
///   <item><b>Cotejo</b>: placa y VIN leídos contra los del trámite. Un documento puede traer varios valores (separados por coma,
///   punto y coma, barra o salto de línea): coincide si el del trámite está entre ellos.</item>
/// </list>
/// </summary>
public static class LicenciasOtAsignador
{
    private static readonly char[] Separadores = [',', ';', '/', '\n'];

    /// <summary>Un VIN real tiene 17 caracteres; por debajo de 11 un token del nombre es demasiado ambiguo para asignar.</summary>
    internal const int MinCaracteresVin = 11;

    /// <summary>Una placa tiene 5 o 6 caracteres; un token más corto no identifica un vehículo.</summary>
    internal const int MinCaracteresPlaca = 5;

    public static string Compactar(string? valor) =>
        new([.. (valor ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant)]);

    /// <summary>Tokens alfanuméricos en mayúscula de un texto (sin extensión si <paramref name="sinExtension"/>).</summary>
    internal static IReadOnlyList<string> Tokens(string? texto, bool sinExtension)
    {
        var t = texto ?? string.Empty;
        if (sinExtension)
        {
            var punto = t.LastIndexOf('.');
            if (punto > 0 && t.Length - punto <= 6)
                t = t[..punto];
        }

        var salida = new List<string>();
        var actual = new System.Text.StringBuilder();
        foreach (var c in t)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                actual.Append(char.ToUpperInvariant(c));
            }
            else if (actual.Length > 0)
            {
                salida.Add(actual.ToString());
                actual.Clear();
            }
        }

        if (actual.Length > 0)
            salida.Add(actual.ToString());
        return salida;
    }

    /// <summary>ID, placa o VIN que aparece en el nombre del archivo, contra los trámites del lote.</summary>
    public static AsignacionArchivo PorNombre(string? nombreArchivo, IReadOnlyCollection<TramiteAsignable> tramites)
    {
        ArgumentNullException.ThrowIfNull(tramites);
        var tokens = Tokens(nombreArchivo, sinExtension: true);
        if (tokens.Count == 0 || tramites.Count == 0)
            return AsignacionArchivo.Ninguna;

        var frase = "-" + string.Join('-', tokens) + "-";
        var conjunto = tokens.ToHashSet(StringComparer.Ordinal);

        var porId = tramites
            .Where(t => CodigoEnNombre(t.Codigo, frase, conjunto))
            .Select(t => t.InstanceId).Distinct().ToList();
        if (porId.Count == 1)
            return new AsignacionArchivo(porId[0], CargaDocumentosAsignacion.NombreId);
        if (porId.Count > 1)
            return AsignacionArchivo.Ninguna;

        var porPlaca = tramites
            .Where(t => Compactar(t.Placa) is { Length: >= MinCaracteresPlaca } p && conjunto.Contains(p))
            .Select(t => t.InstanceId).Distinct().ToList();
        if (porPlaca.Count == 1)
            return new AsignacionArchivo(porPlaca[0], CargaDocumentosAsignacion.NombrePlaca);
        if (porPlaca.Count > 1)
            return AsignacionArchivo.Ninguna;

        var porVin = tramites
            .Where(t => Compactar(t.Vin) is { Length: >= MinCaracteresVin } v && conjunto.Contains(v))
            .Select(t => t.InstanceId).Distinct().ToList();
        return porVin.Count == 1
            ? new AsignacionArchivo(porVin[0], CargaDocumentosAsignacion.NombreVin)
            : AsignacionArchivo.Ninguna;
    }

    private static bool CodigoEnNombre(string codigo, string frase, HashSet<string> conjunto)
    {
        var compacto = Compactar(codigo);
        if (compacto.Length == 0)
            return false;
        if (conjunto.Contains(compacto))
            return true;
        var partes = Tokens(codigo, sinExtension: false);
        return partes.Count > 1 && frase.Contains("-" + string.Join('-', partes) + "-", StringComparison.Ordinal);
    }

    /// <summary>Placa o VIN que leyó el OCR, contra los trámites del lote. Placa primero.</summary>
    public static AsignacionArchivo PorOcr(string? placaLeida, string? vinLeido, IReadOnlyCollection<TramiteAsignable> tramites)
    {
        ArgumentNullException.ThrowIfNull(tramites);
        var placas = Partir(placaLeida);
        var vins = Partir(vinLeido);

        Guid? porPlaca = null;
        if (placas.Count > 0)
        {
            var c = tramites.Where(t => Compactar(t.Placa) is { Length: > 0 } p && placas.Contains(p)).Select(t => t.InstanceId).Distinct().ToList();
            if (c.Count == 1)
                porPlaca = c[0];
        }

        Guid? porVin = null;
        if (vins.Count > 0)
        {
            var c = tramites.Where(t => Compactar(t.Vin) is { Length: > 0 } v && vins.Contains(v)).Select(t => t.InstanceId).Distinct().ToList();
            if (c.Count == 1)
                porVin = c[0];
        }

        if (porPlaca is { } a && porVin is { } b && a != b)
            return AsignacionArchivo.Ninguna;
        if (porPlaca is { } p1)
            return new AsignacionArchivo(p1, CargaDocumentosAsignacion.OcrPlaca);
        return porVin is { } v1 ? new AsignacionArchivo(v1, CargaDocumentosAsignacion.OcrVin) : AsignacionArchivo.Ninguna;
    }

    /// <summary>Lo que dijo el OCR (JSON del prompt <c>tarjeta_propiedad</c>) frente a un trámite; <c>null</c> como trámite = sin cotejo.</summary>
    public static CotejoLicencia Cotejar(JsonObject? data, string? placaTramite, string? vinTramite)
    {
        if (data is null)
            return new CotejoLicencia(null, null, null, null, null);

        bool? parece = data["es_valido"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        var placaLeida = Texto(data, "vehiculo_placa");
        var vinLeido = Texto(data, "vehiculo_vin");
        return Cotejar(parece, placaLeida, vinLeido, placaTramite, vinTramite);
    }

    public static CotejoLicencia Cotejar(bool? parece, string? placaLeida, string? vinLeido, string? placaTramite, string? vinTramite) =>
        new(
            parece,
            string.IsNullOrWhiteSpace(placaLeida) ? null : placaLeida.Trim(),
            string.IsNullOrWhiteSpace(vinLeido) ? null : vinLeido.Trim(),
            Coincide(placaLeida, placaTramite),
            Coincide(vinLeido, vinTramite));

    private static bool? Coincide(string? leido, string? esperado)
    {
        var e = Compactar(esperado);
        var l = Partir(leido);
        if (e.Length == 0 || l.Count == 0)
            return null;
        return l.Contains(e);
    }

    private static HashSet<string> Partir(string? valor) =>
        [.. (valor ?? string.Empty).Split(Separadores, StringSplitOptions.RemoveEmptyEntries).Select(Compactar).Where(s => s.Length > 0)];

    private static string? Texto(JsonObject data, string campo) =>
        data[campo] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}

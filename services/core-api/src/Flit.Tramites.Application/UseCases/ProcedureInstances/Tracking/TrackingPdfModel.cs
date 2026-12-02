using System.Globalization;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

/// <summary>Épica #14781 — cabecera del PDF de tracking: lo que identifica el trámite y es igual en todas las filas.</summary>
public sealed record TrackingPdfHeader(
    string Radicado,
    string? Placa,
    string? Cliente,
    string? Ot,
    string? Responsable,
    // Solo trazabilidad de identidad: persona validada («Documento · Nombre»).
    string? Identificacion = null);

/// <summary>Un movimiento visible en la pantalla de tracking. <see cref="Fecha"/> viene en UTC.</summary>
public sealed record TrackingPdfRow(
    string Tipo,
    string Detalle,
    DateTimeOffset Fecha,
    string? Quien,
    string? CompaniaActor,
    string? Motivo,
    string? Responsable);

public sealed record TrackingPdfContent(
    string Titulo,
    TrackingPdfHeader Header,
    IReadOnlyList<TrackingPdfRow> Rows);

/// <summary>Textos exactos del contrato (ProblemDetails.detail).</summary>
public static class TrackingPdfMensajes
{
    public const string FalloGeneracion = "No se pudo generar el PDF del tracking: fallo al armar el archivo.";
    public const string FueraDeAlcance = "No puedes descargar el tracking de este trámite: está fuera de tu alcance.";
}

/// <summary>Redacción común de las filas (gestor y OT comparten la misma lectura).</summary>
public static class TrackingPdfTexto
{
    /// <summary>«De → a» cuando hay valor previo; si no, solo el nuevo. Los estados se muestran legibles.</summary>
    public static string Detalle(string campo, string anterior, string nuevo)
    {
        var a = campo == "estado" ? Estado(anterior) : (anterior ?? "").Trim();
        var n = campo == "estado" ? Estado(nuevo) : (nuevo ?? "").Trim();
        if (a.Length == 0)
            return n;
        return n.Length == 0 ? a : $"{a} → {n}";
    }

    public static string Estado(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return "";
        var t = valor.Trim().Replace('_', ' ');
        return char.ToUpper(t[0], CultureInfo.InvariantCulture) + t[1..];
    }
}

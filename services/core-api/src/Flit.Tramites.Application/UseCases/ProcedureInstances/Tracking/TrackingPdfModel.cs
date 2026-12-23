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
    IReadOnlyList<TrackingPdfRow> Rows,
    // Base del nombre del archivo cuando no hay radicado (validación de identidad sin trámite); null = el radicado.
    string? NombreArchivoBase = null,
    // Bug #15224 — vista de soporte (solo Super Admin): aviso de diagnóstico y textos propios que no pasan por el saneo.
    TrackingPdfAviso? Aviso = null,
    bool TextoSinSaneo = false);

public sealed record TrackingPdfAviso(string Titulo, string Explicacion, string Responsable);

/// <summary>Textos exactos del contrato (ProblemDetails.detail).</summary>
public static class TrackingPdfMensajes
{
    public const string FalloGeneracion = "No se pudo generar el PDF del tracking: fallo al armar el archivo.";
    public const string FueraDeAlcance = "No puedes descargar el tracking de este trámite: está fuera de tu alcance.";
}

/// <summary>Redacción común de las filas (gestor y OT comparten la misma lectura).</summary>
public static class TrackingPdfTexto
{
    /// <summary>Tipo de movimiento del PDF: estado | evento | documento.</summary>
    public static string Categoria(string campo) =>
        campo == "estado" ? "estado" : campo == "documento_admin" ? "documento" : "evento";

    /// <summary>Descripción de la fila: los estados van como «De → a»; el resto lleva su etiqueta delante.</summary>
    public static string Descripcion(string etiqueta, string campo, string anterior, string nuevo)
    {
        var cambio = Detalle(campo, anterior, nuevo);
        if (campo == "estado" || string.IsNullOrWhiteSpace(etiqueta) || cambio == etiqueta)
            return cambio;
        return cambio.Length == 0 ? etiqueta : $"{etiqueta}: {cambio}";
    }

    /// <summary>«De → a» cuando hay valor previo; si no, solo el nuevo. Los estados se muestran legibles.</summary>
    public static string Detalle(string campo, string anterior, string nuevo)
    {
        var a = campo == "estado" ? Estado(anterior) : (anterior ?? "").Trim();
        var n = campo == "estado" ? Estado(nuevo) : (nuevo ?? "").Trim();
        if (a.Length == 0)
            return n;
        return n.Length == 0 ? a : $"{a} → {n}";
    }

    /// <summary>
    /// Etiquetas de estado que muestra la pantalla (<c>frontend/lib/tramites/estados.ts</c>, <c>ESTADO_LABELS</c>).
    /// Un código que no esté aquí se capitaliza tal cual.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> EtiquetasDeEstado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["borrador"] = "Borrador",
        ["anulado"] = "Anulado",
        ["preparado"] = "Preparado",
        ["preasignacion"] = "Preasignación",
        ["asignado"] = "Asignado",
        ["entregado"] = "Entregado",
        ["aprobado"] = "Aprobado",
        ["rechazado"] = "Rechazado",
        ["revocado"] = "Revocado",
        ["subsanacion"] = "En subsanación",
    };

    public static string Estado(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return "";
        var codigo = valor.Trim();
        if (EtiquetasDeEstado.TryGetValue(codigo, out var etiqueta))
            return etiqueta;
        var t = codigo.Replace('_', ' ');
        return char.ToUpper(t[0], CultureInfo.InvariantCulture) + t[1..];
    }
}

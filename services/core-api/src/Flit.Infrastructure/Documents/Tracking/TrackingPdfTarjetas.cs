using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Texto de cada tarjeta del PDF de tracking, ya listo para imprimir. El texto de datos (título, detalle, motivo, archivo)
/// pasa por <see cref="TrackingPdfSaneo.Limpio"/>; los nombres de personas y compañías NO se tocan. Un campo sin dato es
/// <c>null</c> y no se pinta.
/// </summary>
internal sealed record TrackingTarjeta(
    string Titulo,
    string Detalle,
    string? Quien,
    string? Compania,
    string Fecha,
    string? Motivo,
    string? Responsable,
    bool EsDocumento,
    string? Archivo,
    bool Vigente);

internal static class TrackingPdfTarjetas
{
    /// <summary>Una tarjeta por movimiento, en el orden recibido (ascendente); la última es la vigente.</summary>
    public static IReadOnlyList<TrackingTarjeta> Tarjetas(TrackingPdfContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var lista = new List<TrackingTarjeta>(content.Rows.Count);
        for (var i = 0; i < content.Rows.Count; i++)
        {
            var r = content.Rows[i];
            var crudo = r.Detalle ?? "";
            string titulo, detalle;
            string? archivo = null;
            var corte = crudo.IndexOf(": ", StringComparison.Ordinal);
            switch (r.Tipo)
            {
                case "estado":
                {
                    // Como en pantalla: el título es el ESTADO NUEVO y el detalle dice «X desde Y» (sin anterior, solo el estado).
                    var flecha = crudo.IndexOf(" → ", StringComparison.Ordinal);
                    titulo = flecha > 0 ? crudo[(flecha + 3)..] : crudo;
                    detalle = flecha > 0 ? $"{titulo} desde {crudo[..flecha]}" : titulo;
                    break;
                }
                case "documento":
                    titulo = corte > 0 ? crudo[..corte] : "Documento";
                    detalle = corte > 0 ? crudo[(corte + 2)..] : crudo;
                    archivo = detalle;
                    break;
                default:
                    // Heurística conocida: el título es lo que va antes de «: » (el modelo no trae la etiqueta aparte).
                    titulo = corte > 0 ? crudo[..corte] : crudo;
                    detalle = corte > 0 ? crudo[(corte + 2)..] : "";
                    break;
            }

            var responsable = !string.IsNullOrWhiteSpace(r.Responsable) && r.Responsable != content.Header.Responsable
                ? r.Responsable
                : null;
            lista.Add(new TrackingTarjeta(
                TrackingPdfSaneo.Limpio(titulo) ?? "",
                TrackingPdfSaneo.Limpio(detalle) ?? "",
                Presente(r.Quien),
                Presente(r.CompaniaActor),
                FlitDocumentDate.Format(r.Fecha),
                string.IsNullOrWhiteSpace(r.Motivo) ? null : TrackingPdfSaneo.Limpio(r.Motivo),
                responsable,
                r.Tipo == "documento",
                archivo is null ? null : TrackingPdfSaneo.Limpio(archivo),
                i == content.Rows.Count - 1));
        }

        return lista;
    }

    /// <summary>
    /// Datos fijos de la ficha, en el orden en que se pintan. Los campos vacíos no aparecen; el radicado siempre.
    /// La identificación solo existe en la trazabilidad de identidad.
    /// </summary>
    public static IReadOnlyList<(string Etiqueta, string Valor, uint Columnas)> Ficha(TrackingPdfHeader h)
    {
        ArgumentNullException.ThrowIfNull(h);
        var campos = new List<(string, string, uint)> { ("Radicado", h.Radicado, 1) };
        void Agregar(string etiqueta, string? valor, uint columnas = 1)
        {
            if (Presente(valor) is { } v)
                campos.Add((etiqueta, v, columnas));
        }

        Agregar("Placa", h.Placa);
        Agregar("Responsable", h.Responsable);
        Agregar("Cliente / compañía", h.Cliente, 2);
        Agregar("OT", h.Ot);
        Agregar("Identificación", h.Identificacion, 3);
        return campos;
    }

    /// <summary>Un dato sin valor (vacío o «—») no se pinta.</summary>
    private static string? Presente(string? v) =>
        string.IsNullOrWhiteSpace(v) || v == TrackingPdfGenerator.Vacio ? null : v;
}

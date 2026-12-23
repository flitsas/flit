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
    public const string TituloDeRespaldo = "Movimiento";

    /// <summary>Una tarjeta por movimiento, en el orden recibido (ascendente); la última es la vigente.</summary>
    public static IReadOnlyList<TrackingTarjeta> Tarjetas(TrackingPdfContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var lista = new List<TrackingTarjeta>(content.Rows.Count);
        // Bug #15224 — los textos de soporte ya vienen escritos para el Super Admin: el saneo los alteraría.
        Func<string?, string?> limpiar = content.TextoSinSaneo ? t => t : TrackingPdfSaneo.Limpio;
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

            // El responsable solo aparece si difiere del de la ficha (sin distinguir mayúsculas ni espacios); «—» o vacío no cuenta.
            var propio = Presente(r.Responsable)?.Trim();
            var fijo = Presente(content.Header.Responsable)?.Trim();
            var responsable = propio is not null && !string.Equals(propio, fijo, StringComparison.OrdinalIgnoreCase) ? propio : null;
            var tituloLimpio = limpiar(titulo)?.Trim();
            // Un movimiento sin texto (vacío o solo « → ») no deja una tarjeta sin título.
            if (tituloLimpio is null || !tituloLimpio.Any(char.IsLetterOrDigit))
            {
                tituloLimpio = TituloDeRespaldo;
                detalle = "";
            }

            lista.Add(new TrackingTarjeta(
                tituloLimpio,
                limpiar(detalle) ?? "",
                Presente(r.Quien),
                Presente(r.CompaniaActor),
                FlitDocumentDate.Format(r.Fecha),
                string.IsNullOrWhiteSpace(r.Motivo) ? null : limpiar(r.Motivo),
                responsable,
                r.Tipo == "documento",
                archivo is null ? null : limpiar(archivo),
                // En el PDF de soporte el sello «Vigente» se leía como «el enlace sigue vigente».
                !content.TextoSinSaneo && i == content.Rows.Count - 1));
        }

        return lista;
    }

    /// <summary>
    /// Datos fijos de la ficha, en el orden en que se pintan. Los campos vacíos no aparecen; el radicado siempre.
    /// La identificación solo existe en la trazabilidad de identidad.
    /// </summary>
    public static IReadOnlyList<(string Etiqueta, string Valor, uint Columnas)> Ficha(TrackingPdfHeader h, bool sinTramite = false)
    {
        ArgumentNullException.ThrowIfNull(h);
        // Una validación de identidad sin trámite no tiene radicado: el dato se llama «Origen».
        var campos = new List<(string, string, uint)> { (sinTramite ? "Origen" : "Radicado", h.Radicado, 1) };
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

using Flit.Tramites.Application.UseCases.ProcedureInstances;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 1) — PDF del historial por placa: la MISMA lectura que <c>GET /instances/plate-history</c>
/// (<see cref="ListProcedureInstancesFilteredHandler"/> con el alcance de <c>PlateHistoryScope</c>), pero TODOS los trámites y
/// del más antiguo al más reciente (contrato de la Feature B; la pantalla pagina del más reciente al más antiguo).
/// <para>
/// Tabla compacta con las columnas del contrato: radicado, compañía (solo en el alcance global de Super Admin, como la pantalla),
/// tipo, estado, fechas, gestor. Comprador y vendedor (nombres de terceros) no van al PDF.
/// </para>
/// </summary>
internal static class PlateHistoryPdfMapper
{
    public const string Modulo = "Trámites";
    public const string Titulo = "Historial por placa";

    public static string NombreArchivo(string placa) => $"historial-placa-{placa}";

    public static TrackingDocumento Mapear(string placa, IReadOnlyList<InstanceSummaryDto> tramites, bool alcanceGlobal)
    {
        ArgumentNullException.ThrowIfNull(placa);
        ArgumentNullException.ThrowIfNull(tramites);

        var ficha = new List<CampoFicha> { new("Placa", placa) };
        TrackingDocumentoTexto.Campo(ficha, "Trámites", TrackingDocumentoTexto.Miles(tramites.Count));
        if (alcanceGlobal)
            TrackingDocumentoTexto.Campo(ficha, "Alcance", "Todas las compañías");

        var columnas = new List<ColumnaTabla> { new("Radicado", 1.25f) };
        if (alcanceGlobal)
            columnas.Add(new ColumnaTabla("Compañía", 1.5f));
        columnas.AddRange(
        [
            new ColumnaTabla("Tipo de trámite", 1.5f),
            new ColumnaTabla("Estado", 1f),
            new ColumnaTabla("Radicado el", 1.05f),
            new ColumnaTabla("Última actualización", 1.05f),
            new ColumnaTabla("Gestor", 1.35f),
        ]);

        var filas = tramites.Select(t =>
        {
            var fila = new List<string> { t.ReferenceNumber };
            if (alcanceGlobal)
                fila.Add(t.CompaniaNombre ?? "");
            fila.AddRange(
            [
                TrackingDocumentoTexto.Presente(t.TipoNombre) ?? Modalidad(t.Modalidad),
                TrackingDocumentoTexto.EstadoTramite(t.Estado) ?? TrackingDocumentoTexto.Vacio,
                FlitDocumentDate.Format(t.CreatedAt),
                t.UpdatedAt is { } u ? FlitDocumentDate.Format(u) : "",
                t.GestorNombre ?? "",
            ]);
            return (IReadOnlyList<string>)fila;
        }).ToList();

        return new TrackingDocumento(
            Modulo,
            Titulo,
            $"Placa {placa}",
            ficha,
            [new SeccionTabla("Trámites de la placa", columnas, filas, $"No hay trámites registrados para la placa {placa}.")]);
    }

    /// <summary>Sin nombre de tipo, la modalidad legible («matricula_inicial» → «Matrícula inicial»); otra modalidad no se imprime.</summary>
    private static string Modalidad(string? modalidad) => modalidad switch
    {
        "matricula_inicial" => "Matrícula inicial",
        "traspaso" => "Traspaso",
        _ => TrackingDocumentoTexto.Vacio,
    };
}

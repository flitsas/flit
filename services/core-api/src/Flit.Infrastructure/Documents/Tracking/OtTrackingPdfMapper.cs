using Flit.Admin.Application.OtClientProcedures;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Épica #14781 — filas del PDF del OT desde el MISMO detalle que pinta la pantalla
/// (<see cref="OtClientProcedureResponse"/>: <c>Modificaciones</c> + <c>StatusHistory</c>) con el mismo
/// descarte que <c>ClientProcedureDetailModal</c>: un paso de <c>StatusHistory</c> que ya es una
/// modificación «estado» (mismo de→a e instante) no se repite. Orden ascendente.
/// </summary>
public static class OtTrackingPdfMapper
{
    public static TrackingPdfContent Map(OtClientProcedureResponse p, string? organismo)
    {
        var responsable = p.GestorNombre;
        var header = new TrackingPdfHeader(p.ReferenceNumber, p.Placa, p.ClientTenantName, organismo, responsable);

        var mods = p.Modificaciones ?? [];
        var rows = new List<TrackingPdfRow>();

        foreach (var m in mods)
        {
            rows.Add(new TrackingPdfRow(
                TrackingPdfTexto.Categoria(m.Campo),
                TrackingPdfSaneo.Limpio(TrackingPdfTexto.Descripcion(m.Etiqueta, m.Campo, m.Anterior, m.Nuevo))!,
                m.ChangedAt,
                TrackingPdfSaneo.Limpio(m.ActorNombre),
                TrackingPdfSaneo.Limpio(m.ActorCompania),
                TrackingPdfSaneo.Limpio(m.Motivo),
                responsable));
        }

        var transiciones = mods
            .Where(m => m.Campo == "estado")
            .Select(m => (m.Anterior.Trim(), m.Nuevo.Trim(), m.ChangedAt))
            .ToHashSet();

        foreach (var h in p.StatusHistory ?? [])
        {
            if (transiciones.Contains(((h.FromStatus ?? "").Trim(), h.ToStatus.Trim(), h.ChangedAt)))
                continue;
            rows.Add(new TrackingPdfRow(
                "estado",
                TrackingPdfSaneo.Limpio(TrackingPdfTexto.Descripcion("Estado", "estado", h.FromStatus ?? "", h.ToStatus))!,
                h.ChangedAt,
                TrackingPdfSaneo.Limpio(h.ChangedByName),
                TrackingPdfSaneo.Limpio(h.ChangedByCompania),
                TrackingPdfSaneo.Limpio(h.Reason),
                responsable));
        }

        if (rows.Count > GetTrackingPdfContentHandler.MaxFilas)
            throw new InvalidOperationException("Demasiados movimientos para un PDF.");

        return new TrackingPdfContent(
            "Tracking del trámite", header, rows.OrderBy(r => r.Fecha).ToList());
    }
}

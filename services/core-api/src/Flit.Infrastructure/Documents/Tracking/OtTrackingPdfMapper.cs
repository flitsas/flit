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
                m.Etiqueta,
                TrackingPdfTexto.Detalle(m.Campo, m.Anterior, m.Nuevo),
                m.ChangedAt,
                m.ActorNombre,
                m.ActorCompania,
                m.Motivo,
                responsable));
        }

        foreach (var h in p.StatusHistory ?? [])
        {
            var repetida = mods.Any(m => m.Campo == "estado"
                && m.Anterior.Trim() == (h.FromStatus ?? "").Trim()
                && m.Nuevo.Trim() == h.ToStatus.Trim()
                && m.ChangedAt == h.ChangedAt);
            if (repetida)
                continue;
            rows.Add(new TrackingPdfRow(
                "Estado",
                TrackingPdfTexto.Detalle("estado", h.FromStatus ?? "", h.ToStatus),
                h.ChangedAt,
                h.ChangedByName,
                h.ChangedByCompania,
                h.Reason,
                responsable));
        }

        return new TrackingPdfContent(
            "Tracking del trámite", header, rows.OrderBy(r => r.Fecha).ToList());
    }
}

using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Bug #15233 — los borradores ya llevan el organismo en la columna, así que las consultas del portal OT que no
/// filtran por estado tienen que dejar fuera lo que nunca llegó al organismo: borradores y anulados sin radicar.
/// </summary>
internal static class VisibilidadDelOrganismo
{
    public static IQueryable<ProcedureInstance> SinBorradores(this IQueryable<ProcedureInstance> query) =>
        query.Where(p => p.Status != TramiteEstado.Borrador
            && (p.Status != TramiteEstado.Anulado || p.SubmittedAt != null));
}

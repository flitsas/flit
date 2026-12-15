using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Un trámite que el principal ve pero no puede cargar, o que no ve («no encontrado», indistinguible).</summary>
public sealed record TramiteNoDisponible(Guid InstanceId, string Codigo, string Motivo);

/// <summary>
/// Resultado de <see cref="ResolverTramitesCargablesHandler"/>: <c>Elegibles</c> son los trámites visibles y editables;
/// <c>NoDisponibles</c> trae UNA entrada por cada id pedido que no es elegible, con la misma estructura sea que no exista,
/// sea de otra compañía o esté fuera del alcance.
/// </summary>
public sealed record TramitesCargables(
    IReadOnlyList<ProcedureInstanceRef> Elegibles,
    IReadOnlyList<TramiteNoDisponible> NoDisponibles);

/// <summary>
/// Épica #14676 (HU #14994, ADR-0100 §7) — «qué trámites puede tocar este principal en el lote»: visibles
/// (<see cref="ICargaDocumentosVisibilidad"/>) y elegibles por estado (<see cref="CargaDocumentosElegibilidad"/>). Una sola
/// regla para la consulta de faltantes, la creación del lote y el worker. Número constante de consultas: la visibilidad
/// resuelve el lote en bloque y el estado se lee con UNA consulta lean.
/// </summary>
public sealed class ResolverTramitesCargablesHandler(
    ICargaDocumentosVisibilidad visibilidad,
    ICargaDocumentosEstadoReader estados)
{
    public async Task<TramitesCargables> HandleAsync(
        CargaDocumentosPrincipal principal,
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(ids);

        // Cada id se procesa una sola vez, en el orden en que llegó.
        var pedidos = ids.Where(i => i != Guid.Empty).Distinct().ToList();
        if (pedidos.Count == 0)
            return new TramitesCargables([], []);

        var visibles = await visibilidad.ResolverVisiblesAsync(principal, pedidos, ct).ConfigureAwait(false);
        var visiblesPorId = visibles.ToDictionary(v => v.Id);

        var estadoPorId = new Dictionary<Guid, TramiteEstadoLectura>();
        if (visibles.Count > 0)
        {
            var lecturas = await estados
                .LeerEstadosAsync(visibles, cruzaTenants: principal.Perfil == CargaDocumentosPerfil.Ot, ct)
                .ConfigureAwait(false);
            foreach (var l in lecturas)
                estadoPorId.TryAdd(l.Id, l);
        }

        var elegibles = new List<ProcedureInstanceRef>();
        var noDisponibles = new List<TramiteNoDisponible>();
        foreach (var id in pedidos)
        {
            // «No visible» y «no existe» salen igual; también un visible cuyo estado no se pudo leer (falla cerrado).
            if (!visiblesPorId.TryGetValue(id, out var visible) || !estadoPorId.TryGetValue(id, out var estado))
            {
                noDisponibles.Add(new TramiteNoDisponible(
                    id, CargaDocumentosNoDisponible.NoEncontrado, CargaDocumentosNoDisponible.MotivoNoEncontrado));
                continue;
            }

            var resultado = CargaDocumentosElegibilidad.Evaluar(estado.Status, estado.SubsanacionActiva, estado.BloqueoCodigo);
            if (resultado.Elegible)
                elegibles.Add(visible);
            else
                noDisponibles.Add(new TramiteNoDisponible(id, resultado.Codigo!, resultado.Motivo!));
        }

        return new TramitesCargables(elegibles, noDisponibles);
    }
}

using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Trámite identificado por el canal por su ID de negocio, su placa o ambos.</summary>
public sealed record TramiteSolicitado(string? Id, string? Placa);

/// <summary>Un trámite pedido que no entra al lote, con la misma estructura sea cual sea la causa de «no encontrado».</summary>
public sealed record NoDisponibleLote(Guid? InstanceId, string? Referencia, string Codigo, string Motivo);

/// <summary>Elegible del lote junto con la referencia con que el canal lo identificó (<c>null</c> si vino por selección).</summary>
public sealed record TramiteDelLote(ProcedureInstanceRef Instancia, string? ReferenciaPedida);

public sealed record ResolucionTramitesLote(
    IReadOnlyList<TramiteDelLote> Elegibles,
    IReadOnlyList<NoDisponibleLote> NoDisponibles);

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100 §5.3 y §17) — identifica los trámites de un lote por <c>instanceIds</c> (la selección del
/// listado) y/o por ID o placa (canales sin UI), SIEMPRE dentro del alcance del principal.
/// <para>Seguridad: la búsqueda por ID/placa devuelve solo candidatos internos; cada uno pasa por
/// <see cref="ResolverTramitesCargablesHandler"/> (visibilidad + elegibilidad) y lo que el principal no ve sale como
/// «no encontrado» con el mismo texto que un ID inexistente. Una placa fuera de alcance no se distingue de una inexistente.</para>
/// </summary>
public sealed class CargaDocumentosResolverTramites(
    ResolverTramitesCargablesHandler cargables,
    ICargaDocumentosTramiteReader lector)
{
    public const string PlacaAmbigua = "placa_ambigua";
    public const string MotivoPlacaAmbigua = "Hay más de un trámite con esa referencia; identifícalo por su ID.";

    public static string NormalizarId(string? id) => (id ?? string.Empty).Trim().ToUpperInvariant();

    public static string NormalizarPlaca(string? placa) =>
        new string((placa ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    public async Task<ResolucionTramitesLote> ResolverAsync(
        CargaDocumentosPrincipal principal,
        IReadOnlyCollection<Guid> instanceIds,
        IReadOnlyCollection<TramiteSolicitado> referencias,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var ids = instanceIds.Where(i => i != Guid.Empty).Distinct().ToList();
        var pedidas = referencias
            .Select(r => (r.Id, r.Placa, IdN: NormalizarId(r.Id), PlacaN: NormalizarPlaca(r.Placa)))
            .Where(r => r.IdN.Length > 0 || r.PlacaN.Length > 0)
            .DistinctBy(r => (r.IdN, r.PlacaN))
            .ToList();

        var cruza = principal.Perfil == CargaDocumentosPerfil.Ot;
        IReadOnlyList<TramiteCandidato> candidatos = [];
        if (pedidas.Count > 0)
        {
            candidatos = await lector.BuscarCandidatosAsync(
                pedidas.Where(r => r.IdN.Length > 0).Select(r => r.IdN).Distinct().ToList(),
                pedidas.Where(r => r.PlacaN.Length > 0).Select(r => r.PlacaN).Distinct().ToList(),
                cruza ? null : principal.TenantId,
                cruza,
                ct).ConfigureAwait(false);
        }

        var todos = ids.Concat(candidatos.Select(c => c.Id)).Distinct().ToList();
        var resueltos = await cargables.HandleAsync(principal, todos, ct).ConfigureAwait(false);
        var elegibles = resueltos.Elegibles.ToDictionary(e => e.Id);
        var noDisponiblesPorId = resueltos.NoDisponibles.GroupBy(n => n.InstanceId).ToDictionary(g => g.Key, g => g.First());

        var salida = new List<TramiteDelLote>();
        var noDisponibles = new List<NoDisponibleLote>();
        var incluidos = new HashSet<Guid>();

        // 1) Selección por id: se conserva el orden pedido.
        foreach (var id in ids)
        {
            if (elegibles.TryGetValue(id, out var e))
            {
                if (incluidos.Add(id))
                    salida.Add(new TramiteDelLote(e, null));
            }
            else if (noDisponiblesPorId.TryGetValue(id, out var n))
            {
                noDisponibles.Add(new NoDisponibleLote(id, null, n.Codigo, n.Motivo));
            }
            else
            {
                noDisponibles.Add(new NoDisponibleLote(id, null, CargaDocumentosNoDisponible.NoEncontrado, CargaDocumentosNoDisponible.MotivoNoEncontrado));
            }
        }

        // 2) Referencias por ID o placa, siempre contra lo que el principal ve.
        foreach (var r in pedidas)
        {
            var referencia = r.IdN.Length > 0 ? r.IdN : r.PlacaN;
            var coinciden = candidatos.Where(c =>
                (r.IdN.Length == 0 || string.Equals(NormalizarId(c.ReferenceNumber), r.IdN, StringComparison.Ordinal))
                && (r.PlacaN.Length == 0 || string.Equals(NormalizarPlaca(c.Plate), r.PlacaN, StringComparison.Ordinal)))
                .Select(c => c.Id).Distinct().ToList();

            var vigentes = coinciden.Where(elegibles.ContainsKey).ToList();
            if (vigentes.Count == 1)
            {
                if (incluidos.Add(vigentes[0]))
                    salida.Add(new TramiteDelLote(elegibles[vigentes[0]], referencia));
                continue;
            }

            if (vigentes.Count > 1)
            {
                noDisponibles.Add(new NoDisponibleLote(null, referencia, PlacaAmbigua, MotivoPlacaAmbigua));
                continue;
            }

            // Visible pero no editable: se dice por qué, porque es un trámite que el principal ya ve.
            var visibleNoEditable = coinciden
                .Where(noDisponiblesPorId.ContainsKey)
                .Select(i => noDisponiblesPorId[i])
                .FirstOrDefault(n => n.Codigo != CargaDocumentosNoDisponible.NoEncontrado);
            noDisponibles.Add(visibleNoEditable is not null
                ? new NoDisponibleLote(null, referencia, visibleNoEditable.Codigo, visibleNoEditable.Motivo)
                : new NoDisponibleLote(null, referencia, CargaDocumentosNoDisponible.NoEncontrado, CargaDocumentosNoDisponible.MotivoNoEncontrado));
        }

        return new ResolucionTramitesLote(salida, noDisponibles);
    }
}

using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>Resolver de selección falso: devuelve lo configurado y registra el contexto con el que lo llamaron.</summary>
internal sealed class ResolverFalso(string origen, params ProcedureInstanceRef[] universo) : ILoteSeleccionResolver
{
    public string Origen => origen;
    public int Llamadas { get; private set; }
    public LoteSeleccionContexto? UltimoContexto { get; private set; }

    /// <summary>Si es <c>true</c> devuelve TODO el universo aunque no se haya pedido (simula una fuga del resolver).</summary>
    public bool Filtra { get; init; } = true;

    public Task<IReadOnlyList<ProcedureInstanceRef>> ResolverAsync(
        LoteSeleccion seleccion, LoteSeleccionContexto contexto, int? limite, CancellationToken ct = default)
    {
        Llamadas++;
        UltimoContexto = contexto;
        var ids = ((SeleccionPorIds)seleccion).Ids.ToHashSet();
        IReadOnlyList<ProcedureInstanceRef> r = Filtra ? universo.Where(u => ids.Contains(u.Id)).ToList() : universo;
        return Task.FromResult(r);
    }

    public Task<int> ContarAsync(LoteSeleccion seleccion, LoteSeleccionContexto contexto, CancellationToken ct = default) =>
        Task.FromResult(0);
}

/// <summary>Lector de estado falso que cuenta sus llamadas (una consulta por lote).</summary>
internal sealed class EstadoReaderFalso(params TramiteEstadoLectura[] estados) : ICargaDocumentosEstadoReader
{
    public int Llamadas { get; private set; }
    public bool? UltimoCruzaTenants { get; private set; }

    public Task<IReadOnlyList<TramiteEstadoLectura>> LeerEstadosAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, bool cruzaTenants, CancellationToken ct = default)
    {
        Llamadas++;
        UltimoCruzaTenants = cruzaTenants;
        var ids = refs.Select(r => r.Id).ToHashSet();
        IReadOnlyList<TramiteEstadoLectura> r = estados.Where(e => ids.Contains(e.Id)).ToList();
        return Task.FromResult(r);
    }
}

/// <summary>Lector de grafo falso que cuenta sus llamadas (una lectura por lote, sin importar cuántos trámites).</summary>
internal sealed class FaltantesReaderFalso(params Flit.Tramites.Domain.Repositories.TramiteParaFaltantes[] datos)
    : Flit.Tramites.Domain.Repositories.ICargaDocumentosFaltantesReader
{
    public int Llamadas { get; private set; }

    public Task<IReadOnlyList<Flit.Tramites.Domain.Repositories.TramiteParaFaltantes>> LeerAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs, bool cruzaTenants, CancellationToken ct = default)
    {
        Llamadas++;
        var ids = refs.Select(r => r.Id).ToHashSet();
        IReadOnlyList<Flit.Tramites.Domain.Repositories.TramiteParaFaltantes> r =
            datos.Where(d => ids.Contains(d.Instancia.Id)).ToList();
        return Task.FromResult(r);
    }
}

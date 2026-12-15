namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Épica #14676 (HU #14994) — estado mínimo de un trámite para decidir si admite carga de documentos.
/// <c>BloqueoCodigo</c>: código de un bloqueo a nivel de trámite (p. ej. <c>adjunto_bloqueado_flito</c>), o <c>null</c>.
/// </summary>
public sealed record TramiteEstadoLectura(Guid Id, string Status, bool SubsanacionActiva, string? BloqueoCodigo = null);

/// <summary>
/// Épica #14676 (HU #14994) — lectura LEAN del estado de varios trámites en UNA consulta (sin grafo, sin N+1). Solo lee los
/// que vienen en <c>refs</c>: quien llama ya los resolvió como visibles para el principal. La implementación acota por id y
/// por tenant de cada referencia.
/// </summary>
public interface ICargaDocumentosEstadoReader
{
    /// <param name="refs">Trámites ya visibles para el principal.</param>
    /// <param name="cruzaTenants">
    /// <c>true</c> solo cuando las referencias son de varias compañías cliente (OT): la lectura se hace sin RLS, siempre
    /// acotada a los ids y tenants de <paramref name="refs"/>.
    /// </param>
    Task<IReadOnlyList<TramiteEstadoLectura>> LeerEstadosAsync(
        IReadOnlyCollection<ProcedureInstanceRef> refs,
        bool cruzaTenants,
        CancellationToken ct = default);
}

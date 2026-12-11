using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities.ConsolidadoLotes;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14994) — implementación de <see cref="ICargaDocumentosVisibilidad"/> sobre
/// <see cref="LoteSeleccionResolverPorOrigen"/> (los mismos resolvers del listado y de los lotes de consolidados):
/// <list type="bullet">
///   <item>Gestor → origen <c>tramites</c>, acotado a la compañía del token.</item>
///   <item>Super Admin → origen <c>superadmin</c> con la compañía elegida; SIN compañía elegida no ve ninguno (a diferencia
///   de los lotes de consolidados, aquí «todas las compañías» no existe).</item>
///   <item>OT → origen <c>ot_bandeja</c>: el universo y el alcance de clientes del usuario los aplica el repositorio de la
///   bandeja; un alcance restringido nunca amplía.</item>
/// </list>
/// Falla cerrado: canal desconocido, perfil sin tenant o resolver ausente ⇒ cero trámites visibles.
/// </summary>
public sealed class CargaDocumentosVisibilidad(LoteSeleccionResolverPorOrigen resolvers) : ICargaDocumentosVisibilidad
{
    public async Task<IReadOnlyList<ProcedureInstanceRef>> ResolverVisiblesAsync(
        CargaDocumentosPrincipal principal,
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(ids);

        var pedidos = ids.Where(i => i != Guid.Empty).Distinct().ToList();
        if (pedidos.Count == 0)
            return [];

        // El alcance es el del canal del principal, nunca el de otro: un canal que no es el listado no tiene alcance aún.
        if (!string.Equals(principal.Canal, CargaDocumentosCanales.Tramites, StringComparison.Ordinal))
            return [];

        // Todos los perfiles exigen un tenant: la compañía del Gestor, la elegida por el Super Admin o el organismo del OT.
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty)
            return [];

        var origen = principal.Perfil switch
        {
            CargaDocumentosPerfil.Gestor => ConsolidadoExportOrigin.Tramites,
            CargaDocumentosPerfil.SuperAdmin => ConsolidadoExportOrigin.Superadmin,
            CargaDocumentosPerfil.Ot => ConsolidadoExportOrigin.OtBandeja,
            _ => null,
        };
        if (origen is null || !resolvers.Atiende(origen))
            return [];

        var contexto = new LoteSeleccionContexto(
            tenantId,
            principal.UsuarioId,
            principal.Perfil == CargaDocumentosPerfil.Ot ? principal.OtTransitOfficeId : null);

        IReadOnlyList<ProcedureInstanceRef> refs;
        try
        {
            refs = await resolvers.Para(origen)
                .ResolverAsync(new SeleccionPorIds(pedidos), contexto, limite: null, ct)
                .ConfigureAwait(false);
        }
        catch (LoteSeleccionInvalidaException)
        {
            // Mismo resultado que «no existe»: nada de pistas sobre por qué.
            return [];
        }

        var solicitados = pedidos.ToHashSet();
        var visibles = refs.Where(r => solicitados.Contains(r.Id));

        // Defensa en profundidad (ADR-0100 §7): el Gestor y el Super Admin solo ven trámites de SU compañía. El OT ve
        // trámites de las compañías cliente de su organismo; ese acotamiento (y el alcance de clientes) lo hace la bandeja.
        if (principal.Perfil != CargaDocumentosPerfil.Ot)
            visibles = visibles.Where(r => r.TenantId == tenantId);

        return visibles.DistinctBy(r => r.Id).ToList();
    }
}

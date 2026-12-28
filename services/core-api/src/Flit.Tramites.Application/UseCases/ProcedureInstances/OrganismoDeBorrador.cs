using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15233 — en borrador la columna sigue al field_value; en subsanación cambia al reenviar. Un organismo sin
/// grant o no operativo la deja en <c>null</c>. Sin la fila del field_value no se toca (integración).
/// </summary>
internal static class OrganismoDeBorrador
{
    public static async Task SincronizarAsync(
        IProcedureInstanceRepository repo,
        ITransitOfficeGrantGate grantGate,
        IOtOperabilityGate operabilityGate,
        ProcedureInstance instance,
        CancellationToken ct)
    {
        if (!string.Equals(instance.Status, TramiteEstado.Borrador, StringComparison.Ordinal)
            || !instance.FieldValues.Any(f =>
                string.Equals(f.FieldKey, OtEfectivaResolver.FieldKey, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var elegido = OtEfectivaResolver.FromFieldValues(instance.FieldValues);
        if (elegido == instance.TransitOfficeId)
            return;

        if (elegido is { } id
            && (!await grantGate.IsEnabledForTenantAsync(instance.TenantId, id, ct).ConfigureAwait(false)
                || !await operabilityGate.IsOperableAsync(id, ct).ConfigureAwait(false)))
        {
            elegido = null;
        }

        if (elegido == instance.TransitOfficeId)
            return;

        await repo.GuardarOrganismoDeBorradorAsync(instance, elegido, ct).ConfigureAwait(false);
    }
}

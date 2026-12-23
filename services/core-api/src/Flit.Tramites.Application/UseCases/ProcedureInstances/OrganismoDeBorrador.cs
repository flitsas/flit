using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15233 — mientras el trámite está en BORRADOR, la columna <c>TransitOfficeId</c> (la que leen reportes,
/// métricas y bandejas) sigue al field_value <c>transit_office_id</c> (el que muestran listado, detalle y FUR).
/// Fuera de borrador no hace nada: en rechazado/subsanación la columna cambia al reenviar.
///
/// <para>La columna solo apunta a un organismo que pasaría la radicación (grant de la compañía y organismo
/// operativo). Si el elegido no pasa, o se vació, queda en <c>null</c>: nunca conserva el anterior.</para>
///
/// <para>Si el trámite no tiene la fila <c>transit_office_id</c> no se toca: hay borradores (integración) que
/// nacen con la columna y sin el field_value.</para>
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

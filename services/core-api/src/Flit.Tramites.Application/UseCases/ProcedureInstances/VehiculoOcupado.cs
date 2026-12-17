using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Los otros trámites de la compañía con el mismo vehículo que uno ya guardado.</summary>
internal static class VehiculoOcupado
{
    public static async Task<List<(Guid Id, string Estado, bool SubsanacionActiva)>> BuscarAsync(
        IProcedureInstanceRepository repo, ProcedureInstance instance, CancellationToken ct)
    {
        string? Campo(string key) => instance.FieldValues.FirstOrDefault(f =>
            string.Equals(f.FieldKey, key, StringComparison.OrdinalIgnoreCase))?.ValueText;

        var llave = VehiculoLlave.Para(instance.Family, Campo("vin"), Campo("plate"));
        if (llave is null)
            return [];

        return llave.Familia == ProcedureFamily.Matriculas
            ? [.. (await repo.FindTramitesByVinAsync(instance.TenantId, llave.Valor, instance.Id, ct))
                .Select(e => (e.Id, e.Estado, e.SubsanacionActiva))]
            : [.. (await repo.FindTramitesByPlacaAsync(instance.TenantId, llave.Valor, instance.Id, ct))
                .Select(e => (e.Id, e.Estado, e.SubsanacionActiva))];
    }
}

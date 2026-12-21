using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Los otros trámites de la compañía con el mismo vehículo que uno ya guardado.</summary>
internal static class VehiculoOcupado
{
    public static VehiculoLlave? Llave(ProcedureInstance instance)
    {
        string? Campo(string key) => instance.FieldValues.FirstOrDefault(f =>
            string.Equals(f.FieldKey, key, StringComparison.OrdinalIgnoreCase))?.ValueText;

        return VehiculoLlave.Para(instance.Family, Campo("vin"), Campo("plate"));
    }

    /// <summary>
    /// Guarda con el candado del vehículo cuando la duplicidad bloquea: la comprobación previa no ve al que guarda a la
    /// vez. Sin vehículo, o si no bloquea, es el guardado de siempre.
    /// </summary>
    public static async Task<(Guid? Ocupado, bool Conflicto)> GuardarAsync(
        IProcedureInstanceRepository repo, ProcedureInstance instance, bool bloquea, bool cuentanBorradores, CancellationToken ct) =>
        bloquea && Llave(instance) is { } llave
            ? await repo.SaveChangesWithConcurrencyGuardIfVehicleFreeAsync(instance.TenantId, llave, instance.Id, cuentanBorradores, ct)
            : (null, !await repo.SaveChangesWithConcurrencyGuardAsync(ct));

    public static async Task<List<(Guid Id, string Estado, bool SubsanacionActiva)>> BuscarAsync(
        IProcedureInstanceRepository repo, ProcedureInstance instance, CancellationToken ct)
    {
        var llave = Llave(instance);
        if (llave is null)
            return [];

        return llave.Familia == ProcedureFamily.Matriculas
            ? [.. (await repo.FindTramitesByVinAsync(instance.TenantId, llave.Valor, instance.Id, ct))
                .Select(e => (e.Id, e.Estado, e.SubsanacionActiva))]
            : [.. (await repo.FindTramitesByPlacaAsync(instance.TenantId, llave.Valor, instance.Id, ct))
                .Select(e => (e.Id, e.Estado, e.SubsanacionActiva))];
    }
}

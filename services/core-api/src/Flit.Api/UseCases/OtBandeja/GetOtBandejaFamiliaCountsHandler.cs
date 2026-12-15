using Flit.Admin.Domain.OtClientProcedures;
using Flit.Tramites.Domain.Enums;

namespace Flit.Api.UseCases.OtBandeja;

/// <summary>Pedido del conteo por familia de la bandeja del OT. El filtro lleva estado y criterios; su familia se ignora.</summary>
public sealed class GetOtBandejaFamiliaCountsQuery
{
    public Guid OtTenantId { get; init; }

    /// <summary>Override de organismo para SuperAdmin; null = el del perfil OT del tenant.</summary>
    public Guid? TransitOfficeId { get; init; }

    public OtClientProcedureFilter? Filtro { get; init; }
}

/// <summary>
/// Respuesta con la MISMA forma que <c>FamiliaCountsResponse</c> del gestor: <c>total</c> y
/// <c>porFamilia</c> (clave = código de familia).
/// </summary>
public sealed record OtBandejaFamiliaCountsResult(int Total, IReadOnlyDictionary<string, int> PorFamilia);

/// <summary>
/// Conteo por familia para las pestañas de la bandeja del OT (Todos · Matrículas · Traspaso · Otros). Mismo
/// universo, alcance y predicado que los contadores por estado de la bandeja (el repositorio comparte
/// <c>BuildAccessibleQuery</c> y <c>ApplyListFilters</c>), con una sola consulta agrupada. La bandeja del OT no
/// aplica permiso por familia, así que SIEMPRE devuelve las tres familias (con 0 donde no hay filas).
/// </summary>
public sealed class GetOtBandejaFamiliaCountsHandler(IOtClientProcedureRepository repository)
{
    public async Task<OtBandejaFamiliaCountsResult> HandleAsync(
        GetOtBandejaFamiliaCountsQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        // Sin organismo resoluble el repositorio devuelve null: tres ceros, igual que «el organismo no tiene trabajo».
        var conteos = await repository
            .GetBandejaFamilyCountsAsync(query.OtTenantId, query.Filtro, query.TransitOfficeId, cancellationToken)
            .ConfigureAwait(false)
            ?? new Dictionary<string, int>();

        var porFamilia = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var familia in ProcedureFamilyCodes.All)
        {
            var codigo = familia.Trim().ToUpperInvariant();
            porFamilia[codigo] = conteos.GetValueOrDefault(codigo);
        }

        return new OtBandejaFamiliaCountsResult(porFamilia.Values.Sum(), porFamilia);
    }
}

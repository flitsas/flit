using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.EnvioOtMasivo;

/// <summary>Veredictos de la vista previa (y de la re-evaluación al crear el lote) — HU #14910.</summary>
public static class EnvioOtMasivoVeredicto
{
    public const string Listo = "listo";
    public const string YaEntregado = "ya_entregado";
    public const string NoAsignado = "no_asignado";
    public const string FirmaPendiente = "firma_pendiente";
    public const string NoEncontrado = "no_encontrado";
    public const string RadicadoNoCoincide = "radicado_no_coincide";
}

/// <summary>
/// Alcance de quien llama (lo resuelve la API desde el JWT / <c>TenantScope</c>, nunca del body).
/// <list type="bullet">
///   <item>Usuario de compañía (Single o Group): <see cref="TenantId"/> es la suya; solo ve y aplica trámites de esa
///   compañía (un Group escribe solo en la propia).</item>
///   <item>Super Admin (<see cref="EsSuperAdmin"/>): puede abarcar varias compañías; <see cref="TenantId"/> es el X-Tenant-Id
///   opcional con el que acota.</item>
/// </list>
/// <see cref="PuedeEscribir"/> (TenantScope.CanWrite) y <see cref="IdsNoLegibles"/> (familias sin «.read») se aplican ÍTEM POR
/// ÍTEM: un ítem fuera de alcance da <c>no_encontrado</c> sin distinguirlo de uno inexistente y nunca tumba el lote.
/// </summary>
public sealed record EnvioOtMasivoAlcance(
    bool EsSuperAdmin,
    Guid? TenantId,
    Func<Guid, bool>? PuedeEscribir = null,
    IReadOnlySet<Guid>? IdsNoLegibles = null)
{
    /// <summary>Compañía del lote: NULL para origen superadmin.</summary>
    public Guid? LoteTenantId => EsSuperAdmin ? null : TenantId;

    /// <summary>Compañía a la que el Super Admin acotó el lote.</summary>
    public Guid? ScopeTenantId => EsSuperAdmin ? TenantId : null;

    public string Origen => EsSuperAdmin
        ? Domain.Entities.EnvioOtMasivo.EnvioOtMasivoOrigen.SuperAdmin
        : Domain.Entities.EnvioOtMasivo.EnvioOtMasivoOrigen.Tramites;
}

public sealed record EnvioOtMasivoItemEvaluado(
    int Linea, Guid ProcedureInstanceId, string Radicado, string? EstadoActual, string Veredicto, string Detalle,
    Guid? TenantId = null);

/// <summary>
/// Veredicto por línea, SOLO LECTURA (HU #14910): no consulta el RUNT, no llama a <c>FirmaGate.NotificarAsync</c>
/// y no escribe nada. Un trámite inexistente, uno de OTRA compañía (fuera del alcance), uno sin permiso de escritura o de
/// una familia no legible dan el MISMO <c>no_encontrado</c>: no se revela que existe en otra compañía.
/// </summary>
public sealed class EnvioOtMasivoEvaluador(IProcedureInstanceRepository repo, ITramiteFirmaGate firmaGate, IProcedureInstanceOwnerLookup owners)
{
    private const string NoEncontradoDetalle = "No se encontró el trámite en esta compañía.";

    public async Task<IReadOnlyList<EnvioOtMasivoItemEvaluado>> EvaluarAsync(
        EnvioOtMasivoAlcance alcance, IReadOnlyList<EnvioOtMasivoLinea> lineas, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(alcance);
        ArgumentNullException.ThrowIfNull(lineas);
        if (!alcance.EsSuperAdmin && alcance.TenantId is null)
            throw new ArgumentException("Un usuario de compañía necesita su tenant.", nameof(alcance));

        // Super Admin: la compañía dueña de cada trámite sale de UNA consulta; usuario de compañía: siempre la suya.
        IReadOnlyDictionary<Guid, Guid>? duenos = alcance.EsSuperAdmin
            ? await owners.GetOwnerTenantIdsAsync(lineas.Select(l => l.ProcedureInstanceId).ToList(), ct).ConfigureAwait(false)
            : null;

        var resultado = new List<EnvioOtMasivoItemEvaluado>(lineas.Count);
        foreach (var linea in lineas)
        {
            Guid? tenant = alcance.EsSuperAdmin
                ? (duenos!.TryGetValue(linea.ProcedureInstanceId, out var d) ? d : null)
                : alcance.TenantId;
            resultado.Add(await EvaluarAsync(alcance, tenant, linea, ct).ConfigureAwait(false));
        }

        return resultado;
    }

    private async Task<EnvioOtMasivoItemEvaluado> EvaluarAsync(
        EnvioOtMasivoAlcance alcance, Guid? tenantId, EnvioOtMasivoLinea l, CancellationToken ct)
    {
        EnvioOtMasivoItemEvaluado R(Guid? tenant, string? estado, string veredicto, string detalle) =>
            new(l.Linea, l.ProcedureInstanceId, l.Radicado, estado, veredicto, detalle, tenant);
        EnvioOtMasivoItemEvaluado NoEncontrado() =>
            R(null, null, EnvioOtMasivoVeredicto.NoEncontrado, NoEncontradoDetalle);

        if (tenantId is not { } tenant
            || (alcance.EsSuperAdmin && alcance.TenantId is { } acotado && acotado != tenant)
            || (alcance.PuedeEscribir is { } puede && !puede(tenant))
            || alcance.IdsNoLegibles?.Contains(l.ProcedureInstanceId) == true)
            return NoEncontrado();

        var instance = await repo.GetByIdAsync(l.ProcedureInstanceId, tenant, ct).ConfigureAwait(false);
        if (instance is null)
            return NoEncontrado();

        if (!string.Equals(instance.ReferenceNumber?.Trim(), l.Radicado, StringComparison.OrdinalIgnoreCase))
            return R(tenant, instance.Status, EnvioOtMasivoVeredicto.RadicadoNoCoincide,
                "El radicado del lote no coincide con el del trámite.");

        if (instance.Status == TramiteEstado.Entregado)
            return R(tenant, instance.Status, EnvioOtMasivoVeredicto.YaEntregado, "El trámite ya está entregado.");

        if (instance.Status != TramiteEstado.Asignado)
            return R(tenant, instance.Status, EnvioOtMasivoVeredicto.NoAsignado,
                $"El trámite está en «{instance.Status}»; solo se cambian los que están en «asignado».");

        var sinFirma = await firmaGate.PartesSinFirmaAsync(l.ProcedureInstanceId, tenant, ct).ConfigureAwait(false);
        if (sinFirma.Count > 0)
            return R(tenant, instance.Status, EnvioOtMasivoVeredicto.FirmaPendiente,
                $"Falta la firma de: {string.Join(", ", sinFirma)}.");

        return R(tenant, instance.Status, EnvioOtMasivoVeredicto.Listo, "Listo para entregar.");
    }
}

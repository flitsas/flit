using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Resultado de forzar la matrícula: el trámite queda marcado y se devuelve el preflight ya sin el bloqueo.</summary>
public sealed record ForzarMatriculaResult(Guid Id, bool Forzada, PreflightSnapshotDto? Preflight);

/// <summary>
/// Forzar matrícula (paridad con FLIT 1): el Admin FLIT (SuperAdmin) deja seguir un trámite de Matrícula
/// Inicial cuyo vehículo YA figura matriculado. Marca el trámite (<see cref="MatriculaForzada"/>), deja la
/// constancia en la bitácora con quién y cuándo, y re-corre el preflight, que a partir de la marca no aplica
/// el bloqueo CF-03 «ya matriculado» (ni el segundo momento, al radicar) SOLO para este trámite.
///
/// <para>El rol NO se comprueba aquí: el endpoint exige SuperAdmin antes de invocar al handler (403 si no).
/// Aquí viven las reglas de negocio:</para>
/// <list type="bullet">
/// <item><c>not_found</c> — la instancia no existe en el tenant.</item>
/// <item><c>not_draft</c> — solo se fuerza mientras el trámite admite edición (borrador / subsanación).</item>
/// <item><see cref="MatriculaForzada.NoAplicaErrorCode"/> — no es Matrícula Inicial, no hay bloqueo, o el
/// bloqueo no es de «ya matriculado» (DESCONOCIDO o el organismo del RUNT no habilitado no se pueden forzar).</item>
/// <item>Cualquier otro error del preflight (p. ej. duplicidad 409) se devuelve tal cual.</item>
/// </list>
///
/// <para>Idempotente: si el trámite ya estaba forzado, vuelve a responder éxito sin duplicar la bitácora.</para>
/// </summary>
public sealed class ForzarMatriculaHandler(
    IProcedureInstanceRepository repo,
    RunPreflightHandler preflightHandler,
    IPreflightPreviewStore? previewStore = null)
{
    public async Task<(ForzarMatriculaResult? Result, string? Error, Guid? ExistingProcedureInstanceId, VehicleStateBlock? VehicleState)> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid? forzadoPorUserId,
        CancellationToken ct = default)
    {
        var instance = await repo.GetByIdWithWizardGraphAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found", null, null);

        if (instance.Family != ProcedureFamily.Matriculas)
            return (null, MatriculaForzada.NoAplicaErrorCode, null, null);

        // Reusa la consulta del vehículo que dejó el preflight que bloqueó este trámite (store por instancia+VIN):
        // evita una segunda consulta paga al proveedor. Si no hay (venció, otro proceso, nunca bloqueó) ⇒ consulta fresca.
        PreflightVehicleSnapshot? consultaPrevia = null;
        var vinInstancia = VinNormalizer.Normalize(instance.FieldValues
            .FirstOrDefault(f => string.Equals(f.FieldKey, "vin", StringComparison.OrdinalIgnoreCase))?.ValueText);
        if (previewStore is not null && vinInstancia is not null)
            consultaPrevia = previewStore.TryTakeByBinding(tenantId, RunPreflightHandler.InstanceBindingKey(id, vinInstancia));

        var (preflight, error, existingId, vehicleState) = await preflightHandler.HandleAsync(
            id,
            tenantId,
            precomputedVehicle: consultaPrevia,
            new PreflightRunOptions(ForzarMatricula: true, ForzadoPorUserId: forzadoPorUserId),
            ct);

        if (error is not null)
        {
            // El bloqueo que queda en pie NO es de «ya matriculado» (lo forzable ya se saltó): no hay nada
            // que forzar. El detalle del bloqueo viaja para que el endpoint lo explique.
            return error == VehicleStatePolicy.ErrorCode
                ? (null, MatriculaForzada.NoAplicaErrorCode, null, vehicleState)
                : (null, error, existingId, vehicleState);
        }

        // La corrida no falló: solo es «forzada» si la marca quedó puesta (es decir, había un bloqueo que
        // saltar). Sin marca, el vehículo no estaba matriculado y no hay nada que forzar.
        var vin = instance.FieldValues
            .FirstOrDefault(f => string.Equals(f.FieldKey, "vin", StringComparison.OrdinalIgnoreCase))?.ValueText;
        if (!RunPreflightHandler.MarcaForzadaVigente(instance, vin))
            return (null, MatriculaForzada.NoAplicaErrorCode, null, null);

        return (new ForzarMatriculaResult(instance.Id, true, preflight), null, null, null);
    }
}

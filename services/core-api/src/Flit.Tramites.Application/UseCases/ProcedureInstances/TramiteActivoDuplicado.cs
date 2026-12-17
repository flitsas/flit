using Flit.Tramites.Domain.Tramites.Services;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Error <c>DUPLICATE_ACTIVE_PROCEDURE:{id}</c>: el vehículo ya tiene un trámite en proceso. Lleva el id para que el
/// endpoint lo devuelva en <c>procedureInstanceId</c> y la pantalla ofrezca retomarlo.
/// </summary>
public static class TramiteActivoDuplicado
{
    public static string Error(Guid existente) =>
        $"{InitialProcedureValidationGate.DuplicateActiveProcedure}:{existente}";

    public static bool TryParse(string? error, out Guid existente)
    {
        existente = Guid.Empty;
        const string prefijo = InitialProcedureValidationGate.DuplicateActiveProcedure + ":";
        return error is not null
               && error.StartsWith(prefijo, StringComparison.Ordinal)
               && Guid.TryParse(error[prefijo.Length..], out existente);
    }
}

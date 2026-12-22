using System.Text.Json;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Quién (usuario FLIT autenticado) pide la validación de identidad de un actor del trámite. <see cref="Role"/> sale del JWT.</summary>
public sealed record IdentityRequestedBy(Guid UserId, string? Role);

/// <summary>
/// Épica #14777 — evento de bitácora <c>identidad_solicitada</c>: deja en el tracking del trámite QUIÉN pidió la validación de identidad de
/// un actor (usuario, rol y compañía). Lo registran los casos de uso que crean la validación cuando un usuario FLIT la envía desde el
/// trámite (mock y Kyverum). Sin usuario (disparos automáticos de ICT, avisos del sistema) no se registra nada. Solo se ENCOLA: lo
/// persiste el SaveChanges del caso de uso que lo llama, en la misma operación que crea la validación.
/// </summary>
public static class IdentidadSolicitadaEvento
{
    public const string EventoTipo = "identidad_solicitada";

    public static async Task RegistrarAsync(
        IProcedureInstanceRepository repo,
        Guid tenantId,
        Guid procedureInstanceId,
        string? partyRole,
        IdentityRequestedBy? requestedBy,
        DateTimeOffset now,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(repo);
        if (requestedBy is null || requestedBy.UserId == Guid.Empty)
            return;

        // La compañía del usuario se congela en el payload: el tracking debe mostrar la de ESE momento, no la actual.
        var companias = await repo.GetUserCompaniasAsync([requestedBy.UserId], ct).ConfigureAwait(false);
        companias.TryGetValue(requestedBy.UserId, out var compania);

        await repo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = procedureInstanceId,
            Tipo = EventoTipo,
            Payload = JsonSerializer.Serialize(new
            {
                party_role = partyRole,
                user_role = string.IsNullOrWhiteSpace(requestedBy.Role) ? null : requestedBy.Role.Trim(),
                user_company = string.IsNullOrWhiteSpace(compania) ? null : compania,
            }),
            CreatedAt = now,
            CreatedBy = requestedBy.UserId,
        }, ct).ConfigureAwait(false);
    }
}

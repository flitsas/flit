using Flit.Admin.Domain.ProcedureMessages;

namespace Flit.Admin.Application.ProcedureMessages;

/// <summary>
/// Consulta la configuración general del muro de mensajes (correos Super Admin, límite de caracteres
/// y correos por organismo de tránsito). Exclusivo SuperAdmin.
/// </summary>
public sealed class GetProcedureMessageSettingsHandler(IProcedureMessageSettingsRepository repository)
{
    public Task<ProcedureMessageSettingsSnapshot> HandleAsync(CancellationToken cancellationToken = default) =>
        repository.GetAsync(cancellationToken);
}

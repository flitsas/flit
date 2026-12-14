namespace Flit.Admin.Domain.ProcedureMessages;

/// <summary>
/// Puerto de persistencia de la configuración general del muro de mensajes por trámite (Épica #14775).
/// </summary>
public interface IProcedureMessageSettingsRepository
{
    Task<ProcedureMessageSettingsSnapshot> GetAsync(CancellationToken cancellationToken = default);

    Task<SaveProcedureMessageSettingsOutcome> SaveAsync(
        SaveProcedureMessageSettingsCommand command,
        CancellationToken cancellationToken = default);

    Task<bool> TransitOfficesExistAsync(
        IReadOnlyCollection<Guid> transitOfficeIds,
        CancellationToken cancellationToken = default);
}

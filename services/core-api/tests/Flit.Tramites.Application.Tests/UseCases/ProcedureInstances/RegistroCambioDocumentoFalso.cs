using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>HU #15253 — doble del registro de auditoría: anota en memoria y guarda con el repositorio.</summary>
internal sealed class RegistroCambioDocumentoFalso(IProcedureInstanceRepository repo) : IRegistroCambioDocumento
{
    public List<CambioDocumentoAuditado> Cambios { get; } = [];

    public Exception? Falla { get; init; }

    public Task AnotarAsync(CambioDocumentoAuditado cambio, CancellationToken ct = default)
    {
        if (Falla is not null)
            throw Falla;
        Cambios.Add(cambio);
        return Task.CompletedTask;
    }

    public Task GuardarAtomicoAsync(Action antesDeGuardar, CancellationToken ct = default)
    {
        antesDeGuardar();
        return repo.SaveChangesAsync(ct);
    }
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.EnvioOtMasivo;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// El worker del cambio masivo no tiene HTTP ni GUC de tenant. Cada «Enviar al OT» corre bajo
/// <see cref="TenantRlsScope"/> de la compañía del ítem, la misma que usa el envío manual.
/// </summary>
internal sealed class EnvioOtMasivoEnviadorConRls(
    EnvioOtMasivoEnviador inner,
    FlitDbContext db) : IEnvioOtMasivoEnviador
{
    public Task<(string? Error, string? Warning)> EnviarAsync(
        Guid id, Guid tenantId, Guid? changedBy, CancellationToken ct) =>
        TenantRlsScope.ExecuteAsync(
            db,
            tenantId,
            () => inner.EnviarAsync(id, tenantId, changedBy, ct),
            ct);
}

using System.Text.Json.Nodes;
using Flit.Infrastructure.OtClientProcedures;
using Flit.Admin.Domain.OtProfile;
using Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;
using Flit.Tramites.Application.UseCases.ProcedureInstances;

namespace Flit.Infrastructure.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #15066) — <see cref="ICargaLicenciasOtPuerto"/>: compone, sin añadir reglas, lo mismo que hace
/// <c>POST /admin/ot/client-procedures/{id}/attachments</c>: la guarda Quipux del organismo (<c>adjuntar_lt</c>) y el
/// <see cref="AdjuntarLicenciaTransitoHandler"/> dentro del scope RLS del tenant CLIENTE del trámite. El acceso del OT al trámite se
/// resuelve igual que en el endpoint (<see cref="IOtClientProcedureConsolidadoContext.ResolverAccesoAsync"/>); un trámite fuera de
/// la bandeja del organismo es <c>not_found</c>.
/// </summary>
internal sealed class CargaLicenciasOtPuerto(
    IQuipuxReadOnlyGuard quipux,
    IOtClientProcedureConsolidadoContext contexto,
    AdjuntarLicenciaTransitoHandler adjuntar) : ICargaLicenciasOtPuerto
{
    public async Task<bool> QuipuxSoloLecturaAsync(Guid otTenantId, CancellationToken ct = default) =>
        !(await quipux.ValidateActionAsync(otTenantId, "adjuntar_lt", ct).ConfigureAwait(false)).IsAllowed;

    public async Task<AdjuntoLicenciaResultado> AdjuntarAsync(
        Guid otTenantId, Guid instanceId, Guid clientTenantId, UploadAttachmentInput input, Guid? uploadedBy,
        JsonObject ocrPrecomputado, CancellationToken ct = default)
    {
        var acceso = await contexto.ResolverAccesoAsync(otTenantId, instanceId, null, ct).ConfigureAwait(false);
        if (acceso is null || acceso.ClientTenantId != clientTenantId)
            return new AdjuntoLicenciaResultado(null, "not_found");

        var (resultado, error, _) = await contexto.EjecutarEnContextoClienteAsync(
            acceso,
            resolverPrecedencia: false,
            _ => adjuntar.HandleAsync(instanceId, acceso.ClientTenantId, input, uploadedBy, ocrPrecomputado, ct),
            ct).ConfigureAwait(false);
        return new AdjuntoLicenciaResultado(resultado?.Id, error);
    }
}

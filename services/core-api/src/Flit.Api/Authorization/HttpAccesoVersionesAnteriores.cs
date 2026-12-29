using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.AspNetCore.Http;

namespace Flit.Api.Authorization;

/// <summary>HU #15252 — las versiones anteriores solo son visibles para el rol Super Admin de la petición en curso.</summary>
internal sealed class HttpAccesoVersionesAnteriores(IHttpContextAccessor accessor) : IAccesoVersionesAnteriores
{
    public bool Permitido => accessor.HttpContext?.User is { } user && CompanyTenantAccess.IsSuperAdmin(user);
}

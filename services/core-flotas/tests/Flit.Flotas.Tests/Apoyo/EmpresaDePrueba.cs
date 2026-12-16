using Flit.Platform.Sdk.Tenancy;

namespace Flit.Flotas.Tests.Apoyo;

/// <summary>Accessor de empresa fijo para pruebas: una empresa dada, o ninguna.</summary>
internal sealed class EmpresaDePrueba(Guid? empresa = null) : IPlatformTenantAccessor
{
    public PlatformTenantContext Current => new(empresa, IsSuperAdmin: false, IsService: false);
}

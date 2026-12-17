namespace Flit.Flotas.Api.Modulos.Comun;

/// <summary>
/// Toda entidad de Flotas pertenece a una empresa (ADR-0072): el filtro global de <see cref="TenantFilter"/> y la validación al
/// guardar leen <see cref="TenantId"/> y lo comparan con la empresa del token.
/// </summary>
public interface IEntidadDeEmpresa
{
    /// <summary>Empresa dueña de la fila (columna <c>tenant_id</c>).</summary>
    Guid TenantId { get; set; }
}

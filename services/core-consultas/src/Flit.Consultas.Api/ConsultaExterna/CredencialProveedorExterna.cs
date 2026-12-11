namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>
/// Credencial de una empresa ante un proveedor externo (Épica #14780, opción B). Guardada cifrada; el texto claro nunca toca la
/// base ni se devuelve. Un par (empresa, proveedor) tiene como máximo una credencial.
/// </summary>
public sealed class CredencialProveedorExterna
{
    public Guid TenantId { get; set; }

    /// <summary>Id del proveedor en el catálogo de IRUC.</summary>
    public Guid ProveedorId { get; set; }

    public byte[] CredencialCifrada { get; set; } = [];

    public DateTimeOffset CreadoEn { get; set; }

    public string CreadoPor { get; set; } = string.Empty;

    public DateTimeOffset ActualizadoEn { get; set; }
}

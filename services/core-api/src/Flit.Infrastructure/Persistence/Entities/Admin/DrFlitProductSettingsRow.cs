namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>
/// Fila de <c>admin.dr_flit_settings_productos</c> — interruptor de DR. FLIT de un producto (Épica #14791, HU #14924).
/// Global de plataforma: sin <c>TenantId</c>.
/// </summary>
internal sealed class DrFlitProductSettingsRow
{
    public Guid Id { get; set; }

    public string ProductCode { get; set; } = string.Empty;

    public bool UiEnabled { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

namespace Flit.Infrastructure.Persistence.Entities.Security;

/// <summary>
/// HU #14834 (Épica #14492, ADR-0097 decisión C): configuración GLOBAL de FLIT de la inactividad de sesión. Fila única
/// (<c>id = 1</c>); sin fila rigen los valores por defecto (60 y 55 minutos).
/// </summary>
public sealed class SessionPolicySetting
{
    public const short SingletonId = 1;

    public short Id { get; set; } = SingletonId;

    public int IdleTimeoutMinutes { get; set; }

    public int WarnAfterMinutes { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

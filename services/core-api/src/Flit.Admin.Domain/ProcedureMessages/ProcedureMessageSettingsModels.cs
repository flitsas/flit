using System.Text.RegularExpressions;

namespace Flit.Admin.Domain.ProcedureMessages;

/// <summary>
/// Configuración general del muro de mensajes por trámite (Épica #14775, ADR-0091).
/// Aplica globalmente a todos los trámites: correos del Super Admin, límite de caracteres
/// y correos de notificación por organismo de tránsito.
/// </summary>
public sealed record ProcedureMessageSettingsSnapshot(
    IReadOnlyList<string> SuperAdminEmails,
    int MaxCharacters,
    long RowVersion,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    IReadOnlyList<TransitOfficeMessageRecipientItem> TransitOffices);

public sealed record TransitOfficeMessageRecipientItem(
    Guid TransitOfficeId,
    string Code,
    string Name,
    string? CityName,
    string? DepartmentName,
    IReadOnlyList<string> Emails,
    DateTimeOffset? UpdatedAt);

public sealed record TransitOfficeRecipientUpdate(
    Guid TransitOfficeId,
    IReadOnlyList<string> Emails);

public sealed record SaveProcedureMessageSettingsCommand(
    IReadOnlyList<string> SuperAdminEmails,
    int MaxCharacters,
    IReadOnlyList<TransitOfficeRecipientUpdate> TransitOffices,
    Guid ActorUserId,
    long? ExpectedRowVersion = null);

public enum SaveProcedureMessageSettingsStatus
{
    Ok,
    Conflict,
}

public sealed record SaveProcedureMessageSettingsOutcome(
    SaveProcedureMessageSettingsStatus Status,
    ProcedureMessageSettingsSnapshot? Snapshot);

/// <summary>
/// Reglas de dominio para validar y normalizar correos y límites del muro de mensajes.
/// </summary>
public static partial class ProcedureMessageSettingsRules
{
    public const int DefaultMaxCharacters = 1000;
    public const int MinMaxCharacters = 1;
    public const int MaxMaxCharacters = 5000;
    public const int MaxEmailLength = 320;
    public const int MaxRecipientsPerSide = 25;

    [GeneratedRegex(@"^[^@\s,;]+@[^@\s,;]+\.[^@\s,;]+$", RegexOptions.CultureInvariant)]
    private static partial Regex BasicEmailRegex();

    public static bool IsValidMaxCharacters(int maxCharacters) =>
        maxCharacters is >= MinMaxCharacters and <= MaxMaxCharacters;

    /// <summary>
    /// Normaliza una lista de correos (admitiendo también valores separados por coma o punto y coma),
    /// deduplica sin distinguir mayúsculas y devuelve errores de validación por formato o exceso.
    /// </summary>
    public static (IReadOnlyList<string> Normalized, IReadOnlyList<string> Errors) NormalizeAndValidateEmails(
        IEnumerable<string>? rawEntries,
        string fieldLabel)
    {
        if (rawEntries is null)
            return ([], []);

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();

        foreach (var raw in rawEntries)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var parts = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var part in parts)
            {
                var candidate = part.Trim();
                if (candidate.Length == 0)
                    continue;

                if (candidate.Length > MaxEmailLength || !BasicEmailRegex().IsMatch(candidate))
                {
                    errors.Add($"{fieldLabel}: correo con formato inválido.");
                    continue;
                }

                var lower = candidate.ToLowerInvariant();
                if (seen.Add(lower))
                    normalized.Add(lower);
            }
        }

        if (normalized.Count > MaxRecipientsPerSide)
        {
            errors.Add($"{fieldLabel}: máximo {MaxRecipientsPerSide} correos permitidos.");
        }

        return (normalized, errors);
    }
}

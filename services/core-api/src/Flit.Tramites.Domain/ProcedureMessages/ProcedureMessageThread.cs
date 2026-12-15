namespace Flit.Tramites.Domain.ProcedureMessages;

/// <summary>
/// Hilos por canal del muro de mensajes del trámite (Épica #14775, F#15070/F#15071, ADR-0102).
/// Un solo juego de literales en BD, API, URL (<c>hilo=</c>) y <c>data-testid</c>.
/// </summary>
public static class ProcedureMessageThread
{
    /// <summary>Organismo de tránsito ↔ Plataforma (hilo existente, privado).</summary>
    public const string OrganismoPlataforma = "organismo-plataforma";

    /// <summary>Empresa gestora ↔ Organismo de tránsito (F#15070).</summary>
    public const string GestorOrganismo = "gestor-organismo";

    /// <summary>Empresa gestora ↔ Plataforma (F#15071).</summary>
    public const string GestorPlataforma = "gestor-plataforma";

    public static readonly IReadOnlyList<string> All = [OrganismoPlataforma, GestorOrganismo, GestorPlataforma];

    /// <summary>
    /// Literal exacto: sin trim ni cambio de mayúsculas. Un valor desconocido se trata como no visible (404, SP-2).
    /// </summary>
    public static bool IsValid(string? value) =>
        value is not null && All.Contains(value, StringComparer.Ordinal);
}

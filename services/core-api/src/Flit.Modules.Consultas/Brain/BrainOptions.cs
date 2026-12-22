namespace Flit.Infrastructure.Consultations.Brain;

/// <summary>
/// Conexión con Flit Brain, el orquestador de fuentes externas de la suite (ADR-0104). Se carga de
/// <c>Brain:*</c> o de las variables <c>BRAIN_BASE_URL</c>, <c>BRAIN_API_KEY</c>, <c>BRAIN_TIMEOUT_SECONDS</c> y
/// <c>BRAIN_PROVIDERS</c>.
/// </summary>
/// <remarks>
/// <see cref="RoutedProviders"/> es la bandera por servicio y por ambiente: lista de claves de proveedor de FLIT
/// (por ejemplo <c>verifik_simit</c>) que pasan a resolverse a través de Brain. Vacía = nada cambia. Sin
/// <see cref="BaseUrl"/> o sin <see cref="ApiKey"/> la bandera se ignora y cada clave sigue con su proveedor directo.
/// </remarks>
public sealed class BrainOptions
{
    public const string SectionName = "Brain";

    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Token del proyecto «Plataforma de Trámites» en Brain (cabecera <c>X-Api-Key</c>). Secreto.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Claves de proveedor separadas por coma, punto y coma o espacio.</summary>
    public string RoutedProviders { get; set; } = string.Empty;

    public bool Configured => !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(ApiKey);

    public IReadOnlySet<string> RoutedSet() =>
        RoutedProviders
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool Routes(string providerKey) => Configured && RoutedSet().Contains(providerKey);
}

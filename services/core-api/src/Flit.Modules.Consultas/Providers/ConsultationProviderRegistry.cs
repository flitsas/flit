using Flit.Infrastructure.Consultations.Brain;
using Flit.Tramites.Application.UseCases.Consultations;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.Consultations;

/// <summary>
/// Registro de proveedores indexado por Key (case-insensitive). Resuelve el
/// <see cref="IConsultationProvider"/> que corresponde al provider declarado en el
/// template de consulta.
/// </summary>
/// <remarks>
/// ADR-0104: si una clave está en <see cref="BrainOptions.RoutedProviders"/> (y Brain está configurado), se resuelve
/// con el <see cref="IBrainRoutedProvider"/> que la reemplaza. Así la migración a Brain es una bandera por servicio y por
/// ambiente, sin tocar plantillas ni cadenas de proveedores.
/// </remarks>
internal sealed class ConsultationProviderRegistry : IConsultationProviderRegistry
{
    private readonly Dictionary<string, IConsultationProvider> _providers;

    public ConsultationProviderRegistry(IEnumerable<IConsultationProvider> providers, IOptions<BrainOptions>? brainOptions = null)
    {
        _providers = new Dictionary<string, IConsultationProvider>(StringComparer.OrdinalIgnoreCase);
        var all = providers.ToList();
        foreach (var provider in all)
        {
            _providers[provider.Key] = provider;
        }

        var brain = brainOptions?.Value;
        if (brain is null) return;
        foreach (var routed in all.OfType<IBrainRoutedProvider>())
        {
            if (brain.Routes(routed.Replaces))
                _providers[routed.Replaces] = routed;
        }
    }

    public IConsultationProvider? Resolve(string providerKey) =>
        !string.IsNullOrWhiteSpace(providerKey) && _providers.TryGetValue(providerKey, out var provider)
            ? provider
            : null;
}

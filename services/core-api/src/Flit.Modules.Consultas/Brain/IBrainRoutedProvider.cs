using Flit.Tramites.Application.UseCases.Consultations;

namespace Flit.Infrastructure.Consultations.Brain;

/// <summary>
/// Proveedor que resuelve a través de Brain lo mismo que hoy resuelve un proveedor directo de FLIT. El registro lo pone
/// en lugar de <see cref="Replaces"/> cuando esa clave está en <see cref="BrainOptions.RoutedProviders"/>.
/// </summary>
public interface IBrainRoutedProvider : IConsultationProvider
{
    /// <summary>Clave del proveedor directo que reemplaza (p. ej. <c>verifik_simit</c>).</summary>
    string Replaces { get; }
}

namespace Flit.Tramites.Application.UseCases.Consultations;

/// <summary>
/// Consulta de comparendos de una persona natural por documento, con la fuente que tiene configurada la
/// empresa. La comparten el lookup del RUNT y la confirmación manual. Las excepciones del proveedor se
/// propagan: cada llamador decide cómo degradar.
/// </summary>
internal static class ConsultaMultasPersona
{
    /// <summary>
    /// Proveedor resuelto y su resultado; <c>Resultado</c> es <c>null</c> si el proveedor no está registrado.
    /// </summary>
    public static async Task<(string ProviderKey, ConsultationResult? Resultado)> ConsultarAsync(
        IConsultationProviderRegistry registry,
        ConsultationTenantOverride? tenantOverride,
        string documentType,
        string documentNumber,
        Guid instanceId,
        Guid tenantId,
        CancellationToken ct)
    {
        var providerKey = FinesProviderResolver.Resolve(tenantOverride?.FinesQuerySource, isNaturalPerson: true);
        var provider = registry.Resolve(providerKey);
        if (provider is null)
            return (providerKey, null);

        var fv = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["owner_document_type"] = documentType,
            ["owner_document_number"] = documentNumber,
        };
        var ctx = new ConsultationContext(instanceId, tenantId, provider.Key, fv);
        return (provider.Key, await provider.ConsultAsync(ctx, ct));
    }

    /// <summary>
    /// El check de multas, solo si la fuente de verdad respondió. Una fuente caída o sin datos no lo
    /// trae en <c>ok</c>/<c>warn</c>, y no puede leerse como «a paz y salvo». Una fuente en modo
    /// simulado tampoco verifica nada.
    /// </summary>
    public static ConsultationCheck? CheckVerificado(ConsultationResult? resultado) =>
        resultado is null or { Simulado: true }
            ? null
            : resultado.Checks.FirstOrDefault(c =>
            string.Equals(c.Key, FinesCheckFactory.KeyMultas, StringComparison.Ordinal)
            && c.Status is "ok" or "warn");
}

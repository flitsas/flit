using System.Text.Json;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15211 — nombres y apellidos estructurados de las partes naturales de un trámite, para que el FUR no
/// tenga que adivinarlos partiendo el nombre completo. El actor solo guarda el nombre completo, así que el
/// desglose se lee de datos que ya existen, sin llamar a ningún proveedor: la caché de persona del RUNT del
/// tenant (vigente o no) y, si no sirve, la confirmación manual registrada en el trámite. Solo se usa el que
/// sea coherente con el nombre guardado.
/// </summary>
public sealed class ActorNameBreakdownReader(
    IExternalQueryCacheRepository cacheRepo,
    ICatalogRepository catalogRepo,
    IProcedureInstanceRepository repo)
{
    private const string RuntSourceCode = "RUNT";

    public async Task<IReadOnlyDictionary<ProcedureInstanceActor, DriverNames>> ReadAsync(
        ProcedureInstance instance, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(instance);

        var result = new Dictionary<ProcedureInstanceActor, DriverNames>(ReferenceEqualityComparer.Instance);
        var naturales = instance.Actors
            .Where(a => !ActorPersonTypes.IsJuridical(a.PersonType)
                && !string.Equals(a.DocumentType, "NIT", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(a.FullName)
                && !string.IsNullOrWhiteSpace(a.DocumentType)
                && !string.IsNullOrWhiteSpace(a.DocumentNumber))
            .ToList();
        if (naturales.Count == 0)
            return result;

        var source = await catalogRepo.GetExternalDataSourceByCodeAsync(RuntSourceCode, ct);
        IReadOnlyList<string>? confirmaciones = null;

        foreach (var actor in naturales)
        {
            var desglose = source is null ? null : await FromCacheAsync(instance.TenantId, source.Id, actor, ct);
            if (desglose is null)
            {
                confirmaciones ??= await repo.ListRuntManualConfirmationPayloadsAsync(instance.Id, instance.TenantId, ct);
                desglose = FromManualConfirmation(confirmaciones, actor);
            }

            if (desglose is not null)
                result[actor] = desglose;
        }

        return result;
    }

    private async Task<DriverNames?> FromCacheAsync(
        Guid tenantId, Guid sourceId, ProcedureInstanceActor actor, CancellationToken ct)
    {
        var entry = await cacheRepo.FindPersonAsync(
            tenantId, sourceId, actor.DocumentType.Trim().ToUpperInvariant(), actor.DocumentNumber.Trim(), ct);
        if (entry is null)
            return null;

        var fields = ExternalQueryCacheService.DeserializePayload(entry.Payload);
        string? Value(string key) => fields
            .FirstOrDefault(f => string.Equals(f.FieldKey, key, StringComparison.OrdinalIgnoreCase))?.ValueText;

        var names = DriverNameResolver.FromParts(
            Value("person_first_name"), Value("person_second_name"),
            Value("person_first_last_name"), Value("person_second_last_name"));

        return DriverNameResolver.AlignToFullName(names, actor.FullName);
    }

    private static DriverNames? FromManualConfirmation(
        IReadOnlyList<string> payloads, ProcedureInstanceActor actor)
    {
        var key = RuntPersonaConsultada.Key(actor.DocumentType, actor.DocumentNumber);
        foreach (var payload in payloads)
        {
            if (RuntPersonaConsultada.KeyFromPayload(payload) != key)
                continue;

            // KeyFromPayload ya validó que es un objeto JSON.
            using var doc = JsonDocument.Parse(payload);
            string? Value(string name) =>
                doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()
                    : null;

            var names = DriverNameResolver.FromCombined(Value("nombres"), Value("apellidos"));
            return DriverNameResolver.AlignToFullName(names, actor.FullName);
        }

        return null;
    }
}

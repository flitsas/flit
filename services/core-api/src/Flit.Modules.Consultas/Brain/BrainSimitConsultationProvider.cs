using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Certifications;

namespace Flit.Infrastructure.Consultations.Brain;

/// <summary>
/// SIMIT a través de Brain (ADR-0104): reemplaza a <c>verifik_simit</c> cuando la clave está en <c>BRAIN_PROVIDERS</c>.
/// Despacha igual que el proveedor directo: por documento (<c>person_simit</c>) si hay tipo y número en el contexto,
/// si no por placa (<c>vehicle_simit</c>). Brain elige la fuente (Verifik, SmartCloud…) y hace el respaldo entre ellas.
/// </summary>
/// <remarks>
/// El resultado conserva la clave del proveedor reemplazado para que Trámites, el gate de radicación y el Diagnóstico
/// no vean diferencia. La respuesta cruda sí va como <c>brain_simit</c>: su forma es el contrato de Brain, no la de
/// Verifik, y quien la reprocese debe saberlo.
/// </remarks>
internal sealed class BrainSimitConsultationProvider(BrainQueryClient brain) : IBrainRoutedProvider
{
    public const string ProviderKey = "brain_simit";

    public string Key => ProviderKey;

    public string Replaces => "verifik_simit";

    public async Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct)
    {
        var documentType = Value(ctx, "owner_document_type") ?? Value(ctx, "documentType");
        var documentNumber = Value(ctx, "owner_document_number") ?? Value(ctx, "documentNumber");
        var plate = Value(ctx, "plate");

        if (!string.IsNullOrWhiteSpace(documentType) && !string.IsNullOrWhiteSpace(documentNumber))
        {
            var p = new Dictionary<string, string?> { ["documentType"] = documentType, ["documentNumber"] = documentNumber };
            return await SendAsync("person_simit", p, RawProviderPayload.PersonSubject, documentNumber, ct);
        }

        if (!string.IsNullOrWhiteSpace(plate))
            return await SendAsync("vehicle_simit", new Dictionary<string, string?> { ["plate"] = plate }, RawProviderPayload.VehicleSubject, plate, ct);

        return new ConsultationResult(Replaces, "yellow",
            [new ConsultationCheck("input", "Datos de consulta", "unknown", Replaces, "Se requiere documento (tipo+número) o placa para consultar SIMIT")],
            []);
    }

    private async Task<ConsultationResult> SendAsync(string service, Dictionary<string, string?> parameters, string subjectKind, string subjectKey, CancellationToken ct)
    {
        var outcome = await brain.QueryAsync(service, parameters, ct);
        RawProviderPayload? Crudo() => outcome.Raw is null ? null : new(ProviderKey, subjectKind, subjectKey, outcome.Raw, DateTimeOffset.UtcNow);

        if (outcome.Success)
            return BrainSimitResultMapper.Map(Replaces, outcome.Data) with { RawPayload = Crudo() };

        if (outcome.NotFound)
            return new ConsultationResult(Replaces, "green",
                [new ConsultationCheck("multas", "Multas SIMIT", "ok", Replaces, "Sin registros SIMIT")], []) with { RawPayload = Crudo() };

        // Mismo aviso que el proveedor directo: no bloquea; el gestor ve «POR REVISAR» y puede reintentar.
        return new ConsultationResult(Replaces, "yellow",
            [new ConsultationCheck("provider", "Consulta SIMIT", "warn", Replaces,
                "No fue posible verificar la información en SIMIT en este momento. Puedes continuar y reintentar más tarde.")],
            []) with { Fallo = outcome.Fallo };
    }

    private static string? Value(ConsultationContext ctx, string key) => ctx.FieldValues.TryGetValue(key, out var v) ? v : null;
}

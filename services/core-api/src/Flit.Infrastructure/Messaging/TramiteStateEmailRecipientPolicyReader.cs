using System.Text.Json;
using Flit.Infrastructure.Persistence;
using Flit.Tramites.Application.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Messaging;

/// <summary>
/// Lector único de <c>admin.tenant_operational_policies.tramite_state_email_recipients</c>
/// (HU #11465; extraído en HU #15075 de <c>ProcedureStateChangeEmailEnqueueNotifier.LoadRecipientPolicyAsync</c>
/// sin cambio de comportamiento). Lo usan el correo de cambio de estado y el aviso del muro de mensajes
/// al lado gestor (diseño de la ola muro-gestor §3.2): sin fila, JSON vacío o inválido ⇒
/// <see cref="TramiteStateEmailRecipientPolicy.AllOn"/>.
/// </summary>
internal static class TramiteStateEmailRecipientPolicyReader
{
    private static readonly JsonSerializerOptions RecipientJson = new(JsonSerializerDefaults.Web);

    public static async Task<TramiteStateEmailRecipientPolicy> ReadAsync(
        FlitDbContext db,
        Guid tenantId,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);

        var row = await db.TenantOperationalPolicies.AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .Select(p => p.TramiteStateEmailRecipients)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        return Parse(row);
    }

    internal static TramiteStateEmailRecipientPolicy Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return TramiteStateEmailRecipientPolicy.AllOn;

        try
        {
            var parsed = JsonSerializer.Deserialize<RecipientPolicyJson>(json, RecipientJson);
            if (parsed is null)
                return TramiteStateEmailRecipientPolicy.AllOn;
            return new TramiteStateEmailRecipientPolicy(
                parsed.Comprador, parsed.VendedorOPropietario, parsed.Radicador, parsed.ExtraEmail);
        }
        catch (JsonException)
        {
            return TramiteStateEmailRecipientPolicy.AllOn;
        }
    }

    private sealed record RecipientPolicyJson(
        bool Comprador = true,
        bool VendedorOPropietario = true,
        bool Radicador = true,
        string? ExtraEmail = null);
}

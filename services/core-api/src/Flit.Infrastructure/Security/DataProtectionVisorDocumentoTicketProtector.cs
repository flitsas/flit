using System.Globalization;
using System.Security.Cryptography;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Microsoft.AspNetCore.DataProtection;

namespace Flit.Infrastructure.Security;

/// <summary>
/// Bug #14912 — tickets del visor de documentos sobre Data Protection con vencimiento
/// (<see cref="ITimeLimitedDataProtector"/>). Propósito PROPIO (<c>Flit.VisorDocumento.v1</c>): un ticket no sirve en
/// ningún otro contexto cifrado del API. Las llaves viven en Postgres (<c>PersistKeysToDbContext</c>, ApplicationName
/// estable), así que un ticket sobrevive a un reinicio o a otra réplica dentro de su vida (5 minutos).
/// Payload mínimo: tenant, instancia y adjunto. Cambiar el propósito invalida los tickets vivos (inocuo: duran 5 min).
/// </summary>
internal sealed class DataProtectionVisorDocumentoTicketProtector(IDataProtectionProvider provider)
    : IVisorDocumentoTicketProtector
{
    internal const string Purpose = "Flit.VisorDocumento.v1";

    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    public string Issue(VisorDocumentoTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var payload = string.Create(CultureInfo.InvariantCulture,
            $"{ticket.TenantId:N}.{ticket.InstanceId:N}.{ticket.AttachmentId:N}");
        return _protector.Protect(payload, VisorDocumentoTicket.Vida);
    }

    public VisorDocumentoTicket? TryRead(string ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket) || ticket.Length > 512)
            return null;

        try
        {
            var parts = _protector.Unprotect(ticket).Split('.');
            return parts.Length == 3
                && Guid.TryParseExact(parts[0], "N", out var tenant)
                && Guid.TryParseExact(parts[1], "N", out var instance)
                && Guid.TryParseExact(parts[2], "N", out var attachment)
                && tenant != Guid.Empty
                ? new VisorDocumentoTicket(tenant, instance, attachment)
                : null;
        }
        catch (CryptographicException)
        {
            // Alterado, vencido o de otro propósito/llave: indistinguibles a propósito.
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

using System.Net.Mail;
using System.Text.Json;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.ProcedureMessages;

/// <summary>
/// Lectura del correo de contacto de la empresa: <c>admin.tenant_profiles.contact_email</c> TAL CUAL
/// (decisión D-1 de la ola muro-gestor; nunca <c>ExtraEmail</c> de la política de estado).
/// </summary>
internal interface ITenantContactEmailReader
{
    Task<string?> GetAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>
/// <c>admin.tenant_profiles</c> no tiene entidad EF: se lee con SQL parametrizado (interpolación de EF), dentro
/// de la misma conexión y transacción del llamador (el repositorio del muro ya abrió la suya con
/// <c>row_security = off</c>). Sin proveedor relacional (InMemory) no hay tabla ⇒ <c>null</c>.
/// </summary>
internal sealed class TenantProfileContactEmailReader(FlitDbContext db) : ITenantContactEmailReader
{
    public async Task<string?> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
            return null;

        return await db.Database
            .SqlQuery<string?>(
                $"SELECT contact_email AS \"Value\" FROM admin.tenant_profiles WHERE tenant_id = {tenantId} AND deleted_at IS NULL")
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>
/// HU #15075 (A4) y #15080 (B3) — lado destinatario y correos del despacho de un mensaje del muro
/// (diseño de la ola muro-gestor §3.1 y §3.2; SP-12, SP-15, SP-16, G6). Un mensaje = un despacho = un lado.
/// <list type="table">
/// <item><c>organismo-plataforma</c>: OT ⇒ SUPER_ADMIN (<c>admin.procedure_message_settings</c>); SUPER_ADMIN ⇒ OT.</item>
/// <item><c>gestor-organismo</c>: GESTOR ⇒ OT (<c>admin.transit_office_message_recipients</c> del organismo actual); OT ⇒ GESTOR.</item>
/// <item><c>gestor-plataforma</c>: GESTOR ⇒ SUPER_ADMIN; SUPER_ADMIN ⇒ GESTOR.</item>
/// <item>Cualquier otra combinación ⇒ <see cref="InvalidOperationException"/>.</item>
/// </list>
/// Lado GESTOR: gestor efectivo (<c>AssignedToUserId ?? CreatedByUserId</c>) si la empresa no apagó el aviso al
/// radicador y el usuario pertenece al tenant del trámite, está activo y sin suspensión
/// (<see cref="IProcedureInstanceRepository.FindGestorCandidateAsync"/>), más <c>contact_email</c> de la empresa.
/// Todos los correos se normalizan, se validan con <see cref="MailAddress"/> y se deduplican sin distinguir mayúsculas.
/// </summary>
internal sealed class ProcedureMessageRecipientResolver(
    FlitDbContext db,
    IProcedureInstanceRepository procedures,
    ITenantContactEmailReader contactEmails,
    TimeProvider clock) : IProcedureMessageRecipientResolver
{
    public string RecipientSide(string thread, string authorSide) => (thread, authorSide) switch
    {
        (ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.Ot) => ProcedureMessageAuthorSide.SuperAdmin,
        (ProcedureMessageThread.OrganismoPlataforma, ProcedureMessageAuthorSide.SuperAdmin) => ProcedureMessageAuthorSide.Ot,
        (ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Gestor) => ProcedureMessageAuthorSide.Ot,
        (ProcedureMessageThread.GestorOrganismo, ProcedureMessageAuthorSide.Ot) => ProcedureMessageAuthorSide.Gestor,
        (ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.Gestor) => ProcedureMessageAuthorSide.SuperAdmin,
        (ProcedureMessageThread.GestorPlataforma, ProcedureMessageAuthorSide.SuperAdmin) => ProcedureMessageAuthorSide.Gestor,
        _ => throw new InvalidOperationException("Combinación de hilo y lado del autor fuera de la tabla del muro."),
    };

    public async Task<IReadOnlyList<string>> ResolveAsync(
        ProcedureInstance procedure,
        string thread,
        string authorSide,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(procedure);

        var raw = RecipientSide(thread, authorSide) switch
        {
            ProcedureMessageAuthorSide.SuperAdmin => await LoadSuperAdminEmailsAsync(cancellationToken).ConfigureAwait(false),
            ProcedureMessageAuthorSide.Ot => await LoadTransitOfficeEmailsAsync(procedure.TransitOfficeId, cancellationToken).ConfigureAwait(false),
            ProcedureMessageAuthorSide.Gestor => await LoadGestorSideEmailsAsync(procedure, cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException("Lado destinatario desconocido."),
        };

        return Normalize(raw);
    }

    private async Task<IEnumerable<string?>> LoadSuperAdminEmailsAsync(CancellationToken ct)
    {
        var json = await db.ProcedureMessageSettings
            .AsNoTracking()
            .Select(s => s.SuperAdminEmailsJson)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        return ParseEmailsJson(json);
    }

    private async Task<IEnumerable<string?>> LoadTransitOfficeEmailsAsync(Guid? transitOfficeId, CancellationToken ct)
    {
        if (!transitOfficeId.HasValue)
            return [];

        var json = await db.TransitOfficeMessageRecipients
            .AsNoTracking()
            .Where(r => r.TransitOfficeId == transitOfficeId.Value)
            .Select(r => r.EmailsJson)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        return ParseEmailsJson(json);
    }

    private async Task<IEnumerable<string?>> LoadGestorSideEmailsAsync(ProcedureInstance procedure, CancellationToken ct)
    {
        var result = new List<string?>(2);

        var policy = await TramiteStateEmailRecipientPolicyReader.ReadAsync(db, procedure.TenantId, ct).ConfigureAwait(false);
        if (policy.Radicador)
            result.Add(await LoadEffectiveGestorEmailAsync(procedure, ct).ConfigureAwait(false));

        result.Add(await contactEmails.GetAsync(procedure.TenantId, ct).ConfigureAwait(false));
        return result;
    }

    private async Task<string?> LoadEffectiveGestorEmailAsync(ProcedureInstance procedure, CancellationToken ct)
    {
        var gestorId = procedure.AssignedToUserId ?? procedure.CreatedByUserId;
        if (gestorId == Guid.Empty)
            return null;

        var candidate = await procedures
            .FindGestorCandidateAsync(gestorId, procedure.TenantId, clock.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (candidate is null || !candidate.IsAvailable)
            return null;

        return await db.Users
            .AsNoTracking()
            .Where(u => u.Id == gestorId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }

    private static List<string?> ParseEmailsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize<List<string?>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// <c>Trim().ToLowerInvariant()</c>, solo direcciones simples (sin nombre visible, coma ni caracteres de control,
    /// SP-15) y sin duplicados sin distinguir mayúsculas; conserva el orden (gestor primero).
    /// </summary>
    internal static IReadOnlyList<string> Normalize(IEnumerable<string?> emails)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var email in emails)
        {
            if (!TryNormalize(email, out var normalized))
                continue;
            if (seen.Add(normalized))
                result.Add(normalized);
        }

        return result;
    }

    private static bool TryNormalize(string? email, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(email))
            return false;

        var candidate = email.Trim().ToLowerInvariant();
        if (candidate.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is ',' or ';' or '<' or '>' or '"'))
            return false;

        if (!MailAddress.TryCreate(candidate, out var address)
            || !string.IsNullOrEmpty(address.DisplayName)
            || !string.Equals(address.Address, candidate, StringComparison.Ordinal))
        {
            return false;
        }

        normalized = candidate;
        return true;
    }
}

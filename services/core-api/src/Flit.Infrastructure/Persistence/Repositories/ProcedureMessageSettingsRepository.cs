using System.Text.Json;
using Flit.Admin.Domain.ProcedureMessages;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Persistencia de la configuración general del muro de mensajes por trámite (Épica #14775, ADR-0091).
/// </summary>
internal sealed class ProcedureMessageSettingsRepository(FlitDbContext db, TimeProvider clock)
    : IProcedureMessageSettingsRepository
{
    public async Task<ProcedureMessageSettingsSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        var settings = await db.ProcedureMessageSettings
            .AsNoTracking()
            .OrderBy(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var offices = await db.TransitOffices
            .AsNoTracking()
            .Where(o => o.IsActive)
            .OrderBy(o => o.Name)
            .Select(o => new
            {
                o.Id,
                o.Code,
                o.Name,
                o.CityName,
                o.DepartmentName,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var recipientRows = await db.TransitOfficeMessageRecipients
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var byOffice = recipientRows.ToDictionary(r => r.TransitOfficeId);

        var items = offices.Select(o =>
        {
            byOffice.TryGetValue(o.Id, out var row);
            return new TransitOfficeMessageRecipientItem(
                o.Id,
                o.Code,
                o.Name,
                o.CityName,
                o.DepartmentName,
                row is null ? [] : DeserializeEmails(row.EmailsJson),
                row?.UpdatedAt);
        }).ToList();

        return new ProcedureMessageSettingsSnapshot(
            SuperAdminEmails: settings is null ? [] : DeserializeEmails(settings.SuperAdminEmailsJson),
            MaxCharacters: settings?.MaxCharacters ?? ProcedureMessageSettingsRules.DefaultMaxCharacters,
            RowVersion: settings?.RowVersion ?? 0,
            UpdatedAt: settings?.UpdatedAt,
            UpdatedBy: settings?.UpdatedBy,
            TransitOffices: items);
    }

    public async Task<bool> TransitOfficesExistAsync(
        IReadOnlyCollection<Guid> transitOfficeIds,
        CancellationToken cancellationToken = default)
    {
        if (transitOfficeIds.Count == 0)
            return true;

        var existingCount = await db.TransitOffices
            .AsNoTracking()
            .CountAsync(o => transitOfficeIds.Contains(o.Id), cancellationToken)
            .ConfigureAwait(false);

        return existingCount == transitOfficeIds.Count;
    }

    public async Task<SaveProcedureMessageSettingsOutcome> SaveAsync(
        SaveProcedureMessageSettingsCommand command,
        CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();

        var settings = await db.ProcedureMessageSettings
            .OrderBy(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (settings is null)
        {
            settings = new ProcedureMessageSettingsRow
            {
                Id = Guid.CreateVersion7(),
                SuperAdminEmailsJson = SerializeEmails(command.SuperAdminEmails),
                MaxCharacters = command.MaxCharacters,
                RowVersion = 0,
                CreatedAt = now,
                CreatedBy = command.ActorUserId,
                UpdatedAt = now,
                UpdatedBy = command.ActorUserId,
            };
            db.ProcedureMessageSettings.Add(settings);
        }
        else
        {
            if (command.ExpectedRowVersion is { } expected && settings.RowVersion != expected)
            {
                return new SaveProcedureMessageSettingsOutcome(SaveProcedureMessageSettingsStatus.Conflict, null);
            }

            settings.SuperAdminEmailsJson = SerializeEmails(command.SuperAdminEmails);
            settings.MaxCharacters = command.MaxCharacters;
            settings.UpdatedAt = now;
            settings.UpdatedBy = command.ActorUserId;
        }

        if (command.TransitOffices.Count > 0)
        {
            var officeIds = command.TransitOffices.Select(o => o.TransitOfficeId).ToArray();
            var existingRows = await db.TransitOfficeMessageRecipients
                .Where(r => officeIds.Contains(r.TransitOfficeId))
                .ToDictionaryAsync(r => r.TransitOfficeId, cancellationToken)
                .ConfigureAwait(false);

            foreach (var office in command.TransitOffices)
            {
                var serialized = SerializeEmails(office.Emails);
                if (existingRows.TryGetValue(office.TransitOfficeId, out var row))
                {
                    if (!string.Equals(row.EmailsJson, serialized, StringComparison.Ordinal))
                    {
                        row.EmailsJson = serialized;
                        row.UpdatedAt = now;
                        row.UpdatedBy = command.ActorUserId;
                    }
                }
                else if (office.Emails.Count > 0)
                {
                    db.TransitOfficeMessageRecipients.Add(new TransitOfficeMessageRecipientRow
                    {
                        Id = Guid.CreateVersion7(),
                        TransitOfficeId = office.TransitOfficeId,
                        EmailsJson = serialized,
                        RowVersion = 0,
                        CreatedAt = now,
                        CreatedBy = command.ActorUserId,
                        UpdatedAt = now,
                        UpdatedBy = command.ActorUserId,
                    });
                }
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new SaveProcedureMessageSettingsOutcome(SaveProcedureMessageSettingsStatus.Conflict, null);
        }

        var snapshot = await GetAsync(cancellationToken).ConfigureAwait(false);
        return new SaveProcedureMessageSettingsOutcome(SaveProcedureMessageSettingsStatus.Ok, snapshot);
    }

    internal static IReadOnlyList<string> DeserializeEmails(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static string SerializeEmails(IReadOnlyList<string> emails) =>
        JsonSerializer.Serialize(emails);
}

using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.ProcedureMessages;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 (F#15070/F#15071) — escenario común de las pruebas del muro por canal sobre EF InMemory: un trámite de la
/// empresa gestora <see cref="Escenario.CompanyTenantId"/> recibido por el organismo <see cref="Escenario.OfficeId"/>, usuarios
/// de cada lado y el repositorio real con el resolvedor real de destinatarios (<see cref="ProcedureMessageRecipientResolver"/>).
/// <para>Uso de ejemplo: <c>var s = await MuroMensajesTestKit.SeedAsync(db); var repo = MuroMensajesTestKit.NewRepo(db);
/// await repo.GetThreadAsync(s.ProcedureId, "gestor-organismo", s.Gestor());</c></para>
/// </summary>
internal static class MuroMensajesTestKit
{
    public const string NombreEmpresa = "Transportes Andinos SAS";
    public const string NombreOrganismo = "Secretaría de Movilidad Medellín";

    public static FlitDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"muro-canal-{Guid.NewGuid():N}")
            .Options);

    /// <summary>Alcance de cliente OT sin restricción (el registro DI real siempre existe; SP-6 exige que no sea null).</summary>
    public static IOtUserClientScopeResolver ScopeSinRestriccion()
    {
        var scope = Substitute.For<IOtUserClientScopeResolver>();
        scope.GetRestrictionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((OtClientRestriction?)null);
        return scope;
    }

    public static ProcedureMessageRepository NewRepo(FlitDbContext db, IOtUserClientScopeResolver? clientScope = null) =>
        new(
            db,
            TimeProvider.System,
            new ProcedureMessageRecipientResolver(
                db,
                new ProcedureInstanceRepository(db),
                new TenantProfileContactEmailReader(db),
                TimeProvider.System),
            clientScope ?? ScopeSinRestriccion());

    public sealed record Escenario(
        Guid CompanyTenantId,
        Guid OtherCompanyTenantId,
        Guid HeadTenantId,
        Guid OtTenantId,
        Guid OfficeId,
        Guid OtherOfficeId,
        Guid ProcedureId,
        Guid OtUserId,
        Guid SuperAdminId,
        Guid GestorUserId,
        Guid OtherGestorUserId,
        Guid HeadUserId)
    {
        public ProcedureMessageCaller Ot() => ProcedureMessageCaller.ForOt(OtUserId, "Laura", OtTenantId);

        public ProcedureMessageCaller Sa() => ProcedureMessageCaller.ForSuperAdmin(SuperAdminId, "Carlos");

        public ProcedureMessageCaller SaHub() => ProcedureMessageCaller.ForSuperAdmin(SuperAdminId, "Carlos", OfficeId);

        public ProcedureMessageCaller Gestor() => ProcedureMessageCaller.ForGestor(GestorUserId, "Ana", CompanyTenantId);

        public ProcedureMessageCaller OtroGestor() => ProcedureMessageCaller.ForGestor(OtherGestorUserId, "Pedro", CompanyTenantId);

        public ProcedureMessageCaller Red() =>
            ProcedureMessageCaller.ForRed(HeadUserId, TenantScope.Group(HeadTenantId, [CompanyTenantId], GroupKind.MarcaBlanca));

        public ProcedureMessageCaller Por(ProcedureMessageViewer viewer) => viewer switch
        {
            ProcedureMessageViewer.Gestor => Gestor(),
            ProcedureMessageViewer.Ot => Ot(),
            ProcedureMessageViewer.SuperAdmin => Sa(),
            ProcedureMessageViewer.Red => Red(),
            _ => throw new ArgumentOutOfRangeException(nameof(viewer)),
        };
    }

    public static async Task<Escenario> SeedAsync(
        FlitDbContext db,
        string status = TramiteEstado.Entregado,
        bool assignOffice = true,
        int maxChars = 500,
        string superAdminEmailsJson = "[\"ops@flit.co\"]",
        string otEmailsJson = "[\"ot@medellin.gov.co\"]")
    {
        var s = new Escenario(
            CompanyTenantId: Guid.NewGuid(),
            OtherCompanyTenantId: Guid.NewGuid(),
            HeadTenantId: Guid.NewGuid(),
            OtTenantId: Guid.NewGuid(),
            OfficeId: Guid.NewGuid(),
            OtherOfficeId: Guid.NewGuid(),
            ProcedureId: Guid.NewGuid(),
            OtUserId: Guid.NewGuid(),
            SuperAdminId: Guid.NewGuid(),
            GestorUserId: Guid.NewGuid(),
            OtherGestorUserId: Guid.NewGuid(),
            HeadUserId: Guid.NewGuid());

        db.Tenants.AddRange(
            new Tenant { Id = s.CompanyTenantId, Code = "EMP1", LegalName = NombreEmpresa, TaxId = "900000001", TenantType = "CONCESIONARIO" },
            new Tenant { Id = s.OtherCompanyTenantId, Code = "EMP2", LegalName = "Otra Empresa SAS", TaxId = "900000002", TenantType = "CONCESIONARIO" });

        db.TransitOffices.AddRange(
            new TransitOffice
            {
                Id = s.OfficeId,
                Code = "05001",
                Name = NombreOrganismo,
                CityName = "Medellín",
                DepartmentName = "Antioquia",
                IsActive = true,
            },
            new TransitOffice
            {
                Id = s.OtherOfficeId,
                Code = "11001",
                Name = "Secretaría Distrital de Movilidad",
                CityName = "Bogotá",
                DepartmentName = "Cundinamarca",
                IsActive = true,
            });

        db.TransitOfficeProfiles.Add(new TransitOfficeProfile { TenantId = s.OtTenantId, TransitOfficeId = s.OfficeId });

        db.Users.AddRange(
            new User { Id = s.OtUserId, Email = "analista@ot.gov.co", DisplayName = "Laura OT", Status = "active" },
            new User { Id = s.SuperAdminId, Email = "admin@flit.co", DisplayName = "Carlos SuperAdmin", Status = "active" },
            new User
            {
                Id = s.GestorUserId,
                Email = "ana@andinos.co",
                DisplayName = "Ana Gestora",
                Status = "active",
                HomeTenantId = s.CompanyTenantId,
            },
            new User
            {
                Id = s.OtherGestorUserId,
                Email = "pedro@andinos.co",
                DisplayName = "Pedro Gestor",
                Status = "active",
                HomeTenantId = s.CompanyTenantId,
            });

        db.ProcedureMessageSettings.Add(new ProcedureMessageSettingsRow
        {
            Id = Guid.NewGuid(),
            MaxCharacters = maxChars,
            SuperAdminEmailsJson = superAdminEmailsJson,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            RowVersion = 1,
        });

        db.TransitOfficeMessageRecipients.Add(new TransitOfficeMessageRecipientRow
        {
            Id = Guid.NewGuid(),
            TransitOfficeId = s.OfficeId,
            EmailsJson = otEmailsJson,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            RowVersion = 1,
        });

        db.ProcedureInstances.Add(new ProcedureInstance
        {
            Id = s.ProcedureId,
            TenantId = s.CompanyTenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-00014775",
            Consecutivo = 14775,
            Status = status,
            TransitOfficeId = assignOffice ? s.OfficeId : null,
            CreatedByUserId = s.GestorUserId,
            Plate = "ABC123",
            Vin = "9BWZZZ377VT004251",
        });

        await db.SaveChangesAsync();
        return s;
    }

    /// <summary>Inserta un mensaje directo (sin pasar por el repositorio) y, si se pide, una revisión anterior.</summary>
    public static async Task<Guid> AddMessageAsync(
        FlitDbContext db,
        Escenario s,
        string thread,
        string side,
        Guid authorUserId,
        string body,
        Guid? officeId = null,
        bool withRevision = false,
        Guid? procedureId = null,
        Guid? tenantId = null)
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.ProcedureInstanceMessages.Add(new ProcedureInstanceMessageRow
        {
            Id = id,
            TenantId = tenantId ?? s.CompanyTenantId,
            ProcedureInstanceId = procedureId ?? s.ProcedureId,
            TransitOfficeId = officeId ?? s.OfficeId,
            Thread = thread,
            AuthorSide = side,
            AuthorUserId = authorUserId,
            AuthorDisplayName = $"Autor {side}",
            AuthorEntityName = side == ProcedureMessageAuthorSide.SuperAdmin ? null : $"Entidad {side}",
            Body = body,
            IsEdited = withRevision,
            EditedAt = withRevision ? now : null,
            CreatedAt = now,
            UpdatedAt = now,
            RowVersion = 1,
        });

        if (withRevision)
        {
            db.ProcedureInstanceMessageRevisions.Add(new ProcedureInstanceMessageRevisionRow
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId ?? s.CompanyTenantId,
                MessageId = id,
                RevisionNumber = 1,
                PreviousBody = $"{body} (versión anterior)",
                PreviousRecordedAt = now.AddMinutes(-5),
                EditedAt = now,
                EditedBy = authorUserId,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync();
        return id;
    }
}

using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.ProcedureMessages;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.UseCases.ProcedureMessages;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 (HU 2.1) — pruebas unitarias del muro de mensajes por trámite:
/// acceso OT vs SuperAdmin, límite de caracteres dinámico, creación atómica del registro
/// de despacho (pendiente vs omitido), ediciones con revisiones inmutables y restricción de clientes OT.
/// </summary>
public sealed class ProcedureMessageWallTests
{
    private static FlitDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"proc-msg-wall-{Guid.NewGuid():N}")
            .Options);

    private static async Task<(Guid ClientTenantId, Guid OtTenantId, Guid OfficeId, Guid ProcedureId, Guid OtUserId, Guid SuperAdminId)> SeedScenarioAsync(
        FlitDbContext db,
        string status = TramiteEstado.Entregado,
        bool assignOffice = true,
        int maxChars = 500,
        string superAdminEmailsJson = "[\"ops@flit.co\"]",
        string otEmailsJson = "[\"ot@medellin.gov.co\"]")
    {
        var clientTenantId = Guid.NewGuid();
        var otTenantId = Guid.NewGuid();
        var officeId = Guid.NewGuid();
        var procedureId = Guid.NewGuid();
        var otUserId = Guid.NewGuid();
        var superAdminId = Guid.NewGuid();

        db.TransitOffices.Add(new TransitOffice
        {
            Id = officeId,
            Code = "05001",
            Name = "Secretaría de Movilidad Medellín",
            CityName = "Medellín",
            DepartmentName = "Antioquia",
            IsActive = true,
        });

        db.TransitOfficeProfiles.Add(new TransitOfficeProfile
        {
            TenantId = otTenantId,
            TransitOfficeId = officeId,
        });

        db.Users.AddRange(
            new User { Id = otUserId, Email = "analista@ot.gov.co", DisplayName = "Laura OT", Status = "active" },
            new User { Id = superAdminId, Email = "admin@flit.co", DisplayName = "Carlos SuperAdmin", Status = "active" });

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
            TransitOfficeId = officeId,
            EmailsJson = otEmailsJson,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            RowVersion = 1,
        });

        db.ProcedureInstances.Add(new ProcedureInstance
        {
            Id = procedureId,
            TenantId = clientTenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-00014775",
            Consecutivo = 14775,
            Status = status,
            TransitOfficeId = assignOffice ? officeId : null,
            Plate = "ABC123",
            Vin = "9BWZZZ377VT004251",
        });

        await db.SaveChangesAsync();
        return (clientTenantId, otTenantId, officeId, procedureId, otUserId, superAdminId);
    }

    [Fact]
    public async Task PublicarMensaje_OtYSuperAdmin_CreaHiloCronologicoYDespachoPendienteEnHoraColombia()
    {
        await using var db = CreateDb();
        var (_, otTenantId, _, procedureId, otUserId, superAdminId) = await SeedScenarioAsync(db);

        var repo = new ProcedureMessageRepository(db, TimeProvider.System);
        var publish = new PublishProcedureMessageHandler(repo);
        var list = new ListProcedureMessagesHandler(repo);

        var otCaller = new ProcedureMessageCaller(otUserId, "Laura", ProcedureMessageAuthorSide.Ot, false, otTenantId);
        var saCaller = new ProcedureMessageCaller(superAdminId, "Carlos", ProcedureMessageAuthorSide.SuperAdmin, true);

        var r1 = await publish.HandleAsync(procedureId, "  Falta adjuntar poder autenticado  ", otCaller);
        r1.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        r1.Value!.Body.Should().Be("Falta adjuntar poder autenticado");
        r1.Value.AuthorSide.Should().Be(ProcedureMessageAuthorSide.Ot);
        r1.Value.AuthorDisplayName.Should().Be("Laura OT");
        r1.Value.CreatedAt.Offset.Should().Be(TimeSpan.FromHours(-5));

        var r2 = await publish.HandleAsync(procedureId, "Ya lo cargamos al expediente.", saCaller);
        r2.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        r2.Value!.AuthorSide.Should().Be(ProcedureMessageAuthorSide.SuperAdmin);

        var thread = await list.HandleAsync(procedureId, saCaller);
        thread.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        thread.Value!.CanPublish.Should().BeTrue();
        thread.Value.MaxCharacters.Should().Be(500);
        thread.Value.Messages.Should().HaveCount(2);
        thread.Value.Messages[0].IsOwnMessage.Should().BeFalse();
        thread.Value.Messages[1].IsOwnMessage.Should().BeTrue();

        var dispatches = await db.ProcedureMessageEmailDispatches.OrderBy(d => d.CreatedAt).ToListAsync();
        dispatches.Should().HaveCount(2);
        dispatches[0].RecipientSide.Should().Be(ProcedureMessageAuthorSide.SuperAdmin);
        dispatches[0].Status.Should().Be(ProcedureMessageDispatchStatus.Pendiente);
        dispatches[1].RecipientSide.Should().Be(ProcedureMessageAuthorSide.Ot);
        dispatches[1].Status.Should().Be(ProcedureMessageDispatchStatus.Pendiente);
    }

    [Fact]
    public async Task PublicarMensaje_SinCorreoContraparte_GuardaMensajeYRegistraDespachoOmitido()
    {
        await using var db = CreateDb();
        var (_, _, _, procedureId, _, superAdminId) = await SeedScenarioAsync(db, otEmailsJson: "[]");

        var repo = new ProcedureMessageRepository(db, TimeProvider.System);
        var publish = new PublishProcedureMessageHandler(repo);
        var saCaller = new ProcedureMessageCaller(superAdminId, "Carlos", ProcedureMessageAuthorSide.SuperAdmin, true);

        var result = await publish.HandleAsync(procedureId, "Favor revisar liquidación.", saCaller);
        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);

        var dispatch = await db.ProcedureMessageEmailDispatches.SingleAsync();
        dispatch.Status.Should().Be(ProcedureMessageDispatchStatus.Omitido);
        dispatch.FailureReason.Should().Be(ProcedureMessageFailureReasons.SinDestinatarioConfigurado);
        dispatch.NextAttemptAt.Should().BeNull();
    }

    [Fact]
    public async Task PublicarMensaje_EnTramiteBorradorSinOt_RetornaOrganismoNoAsignado()
    {
        await using var db = CreateDb();
        var (_, _, _, procedureId, _, superAdminId) = await SeedScenarioAsync(
            db,
            status: TramiteEstado.Borrador,
            assignOffice: false);

        var repo = new ProcedureMessageRepository(db, TimeProvider.System);
        var list = new ListProcedureMessagesHandler(repo);
        var publish = new PublishProcedureMessageHandler(repo);
        var saCaller = new ProcedureMessageCaller(superAdminId, "Carlos", ProcedureMessageAuthorSide.SuperAdmin, true);

        var thread = await list.HandleAsync(procedureId, saCaller);
        thread.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        thread.Value!.CanPublish.Should().BeFalse();

        var attempt = await publish.HandleAsync(procedureId, "Intento en borrador", saCaller);
        attempt.Status.Should().Be(ProcedureMessageOperationStatus.OrganismoNoAsignado);
        attempt.ErrorCode.Should().Be(ProcedureMessageErrorCodes.OrganismoNoAsignado);
    }

    [Fact]
    public async Task PublicarMensaje_SuperaLimiteConfigurado_RetornaValidationError()
    {
        await using var db = CreateDb();
        var (_, otTenantId, _, procedureId, otUserId, _) = await SeedScenarioAsync(db, maxChars: 10);

        var repo = new ProcedureMessageRepository(db, TimeProvider.System);
        var publish = new PublishProcedureMessageHandler(repo);
        var otCaller = new ProcedureMessageCaller(otUserId, "Laura", ProcedureMessageAuthorSide.Ot, false, otTenantId);

        var res = await publish.HandleAsync(procedureId, "12345678901", otCaller);
        res.Status.Should().Be(ProcedureMessageOperationStatus.ValidationError);
        res.ErrorCode.Should().Be(ProcedureMessageErrorCodes.MaxCharactersExceeded);
        res.MaxCharacters.Should().Be(10);
    }

    [Fact]
    public async Task EditarMensaje_AutorOriginalGuardaRevisionInmutable_OtroUsuarioRecibe403_SinNuevoCorreo()
    {
        await using var db = CreateDb();
        var (_, otTenantId, _, procedureId, otUserId, superAdminId) = await SeedScenarioAsync(db);

        var repo = new ProcedureMessageRepository(db, TimeProvider.System);
        var publish = new PublishProcedureMessageHandler(repo);
        var edit = new EditProcedureMessageHandler(repo);

        var otCaller = new ProcedureMessageCaller(otUserId, "Laura", ProcedureMessageAuthorSide.Ot, false, otTenantId);
        var saCaller = new ProcedureMessageCaller(superAdminId, "Carlos", ProcedureMessageAuthorSide.SuperAdmin, true);

        var published = await publish.HandleAsync(procedureId, "Texto versión 1", otCaller);
        var msgId = published.Value!.Id;

        // Contraparte no puede editar
        var forbidden = await edit.HandleAsync(procedureId, msgId, "Hack", saCaller);
        forbidden.Status.Should().Be(ProcedureMessageOperationStatus.Forbidden);
        forbidden.ErrorCode.Should().Be(ProcedureMessageErrorCodes.NotAuthor);

        // Autor edita dos veces
        var e1 = await edit.HandleAsync(procedureId, msgId, "Texto versión 2", otCaller);
        e1.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        e1.Value!.IsEdited.Should().BeTrue();
        e1.Value.Revisions.Should().ContainSingle();
        e1.Value.Revisions[0].RevisionNumber.Should().Be(1);
        e1.Value.Revisions[0].PreviousBody.Should().Be("Texto versión 1");

        var e2 = await edit.HandleAsync(procedureId, msgId, "Texto versión 3", otCaller);
        e2.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        e2.Value!.Revisions.Should().HaveCount(2);
        e2.Value.Revisions[0].PreviousBody.Should().Be("Texto versión 1");
        e2.Value.Revisions[1].PreviousBody.Should().Be("Texto versión 2");

        // Edición NO crea nuevos despachos de correo (solo el original)
        (await db.ProcedureMessageEmailDispatches.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task AccesoOt_ClienteFueraDeAlcance_LanzaOtProcedureOutOfClientScopeException()
    {
        await using var db = CreateDb();
        var (clientTenantId, otTenantId, officeId, procedureId, otUserId, _) = await SeedScenarioAsync(db);

        var scopeResolver = Substitute.For<IOtUserClientScopeResolver>();
        scopeResolver.GetRestrictionAsync(officeId, Arg.Any<CancellationToken>())
            .Returns(OtClientRestriction.Specific([Guid.NewGuid()]));

        var repo = new ProcedureMessageRepository(db, TimeProvider.System, scopeResolver);
        var otCaller = new ProcedureMessageCaller(otUserId, "Laura", ProcedureMessageAuthorSide.Ot, false, otTenantId);

        var act = () => repo.GetThreadAsync(procedureId, otCaller);
        await act.Should().ThrowAsync<OtProcedureOutOfClientScopeException>();
    }
}

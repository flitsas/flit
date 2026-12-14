using Flit.Admin.Application.Auditing;
using Flit.Admin.Application.ProcedureMessages;
using Flit.Admin.Domain.ProcedureMessages;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 (HU 1.2) — pruebas unitarias de validación, persistencia y auditoría de
/// la configuración general del muro de mensajes por trámite.
/// </summary>
public sealed class ProcedureMessageSettingsTests
{
    private static FlitDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"proc-msg-settings-{Guid.NewGuid():N}")
            .Options);

    [Fact]
    public void NormalizeAndValidateEmails_SeparaPorComaDeduplicaYNormalizaMinusculas()
    {
        var (emails, errors) = ProcedureMessageSettingsRules.NormalizeAndValidateEmails(
            ["Ops@Flit.co, soporte@flit.co", "OPS@FLIT.CO ; mesa@flit.co"],
            "SuperAdmin");

        errors.Should().BeEmpty();
        emails.Should().Equal(["ops@flit.co", "soporte@flit.co", "mesa@flit.co"]);
    }

    [Fact]
    public void NormalizeAndValidateEmails_RechazaFormatoInvalido()
    {
        var (_, errors) = ProcedureMessageSettingsRules.NormalizeAndValidateEmails(
            ["valido@flit.co", "no-es-correo"],
            "SuperAdmin");

        errors.Should().ContainSingle().Which.Should().Contain("formato inválido");
    }

    [Fact]
    public async Task Update_GuardaConfiguracionGeneralYOrganismosYAuditaSinPii()
    {
        await using var db = CreateDb();
        var office1 = new TransitOffice { Id = Guid.NewGuid(), Code = "05001", Name = "Tránsito Medellín", CityName = "Medellín", DepartmentName = "Antioquia", IsActive = true };
        var office2 = new TransitOffice { Id = Guid.NewGuid(), Code = "11001", Name = "Movilidad Bogotá", CityName = "Bogotá", DepartmentName = "Cundinamarca", IsActive = true };
        db.TransitOffices.AddRange(office1, office2);
        await db.SaveChangesAsync();

        var repo = new ProcedureMessageSettingsRepository(db, TimeProvider.System);
        var audit = Substitute.For<IAdminAuditWriter>();
        var updateHandler = new UpdateProcedureMessageSettingsHandler(repo, audit);
        var getHandler = new GetProcedureMessageSettingsHandler(repo);
        var actor = Guid.NewGuid();

        var result = await updateHandler.HandleAsync(new UpdateProcedureMessageSettingsRequest(
            SuperAdminEmails: ["ops@flit.co, soporte@flit.co"],
            MaxCharacters: 1200,
            TransitOffices:
            [
                new TransitOfficeRecipientUpdate(office1.Id, ["ot1@medellin.gov.co", "ot2@medellin.gov.co"]),
                new TransitOfficeRecipientUpdate(office2.Id, []),
            ],
            ActorUserId: actor));

        result.Status.Should().Be(UpdateProcedureMessageSettingsStatus.Ok);
        result.Snapshot.Should().NotBeNull();
        result.Snapshot!.MaxCharacters.Should().Be(1200);
        result.Snapshot.SuperAdminEmails.Should().Equal(["ops@flit.co", "soporte@flit.co"]);

        var loaded = await getHandler.HandleAsync();
        loaded.TransitOffices.Should().HaveCount(2);
        loaded.TransitOffices.Single(o => o.TransitOfficeId == office1.Id).Emails
            .Should().Equal(["ot1@medellin.gov.co", "ot2@medellin.gov.co"]);
        loaded.TransitOffices.Single(o => o.TransitOfficeId == office2.Id).Emails.Should().BeEmpty();

        await audit.Received(1).WriteAsync(
            Arg.Is<AdminAuditEntry>(e =>
                e.Module == AuditVocabulary.Modules.Config
                && e.EntityName == "procedure_message_settings"
                && e.Operation == AuditVocabulary.Operations.Update
                && e.ActorUserId == actor
                && e.NewValue != null
                && !e.NewValue.Contains("ops@flit.co")
                && !e.NewValue.Contains("ot1@medellin.gov.co")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_ConLimiteFueraDeRangoOCorreoInvalido_RetornaValidationError()
    {
        await using var db = CreateDb();
        var repo = new ProcedureMessageSettingsRepository(db, TimeProvider.System);
        var audit = Substitute.For<IAdminAuditWriter>();
        var handler = new UpdateProcedureMessageSettingsHandler(repo, audit);

        var result = await handler.HandleAsync(new UpdateProcedureMessageSettingsRequest(
            SuperAdminEmails: ["malo"],
            MaxCharacters: 0,
            TransitOffices: [],
            ActorUserId: Guid.NewGuid()));

        result.Status.Should().Be(UpdateProcedureMessageSettingsStatus.ValidationError);
        result.Errors.Should().HaveCount(2);
        await audit.DidNotReceiveWithAnyArgs().WriteAsync(default!, default);
    }

    [Fact]
    public async Task Update_ConRowVersionDesactualizado_RetornaConflict()
    {
        await using var db = CreateDb();
        var repo = new ProcedureMessageSettingsRepository(db, TimeProvider.System);
        var audit = Substitute.For<IAdminAuditWriter>();
        var handler = new UpdateProcedureMessageSettingsHandler(repo, audit);

        await handler.HandleAsync(new UpdateProcedureMessageSettingsRequest(
            ["ops@flit.co"], 1000, [], Guid.NewGuid()));

        var conflict = await handler.HandleAsync(new UpdateProcedureMessageSettingsRequest(
            ["ops@flit.co"], 800, [], Guid.NewGuid(), RowVersion: 99));

        conflict.Status.Should().Be(UpdateProcedureMessageSettingsStatus.Conflict);
    }
}

using Flit.Infrastructure.Email;
using Flit.Infrastructure.Notifications.Theme;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Infrastructure.ProcedureMessages;
using Flit.Modules.Notificaciones;
using Flit.Modules.Security.Domain.Auth;
using Flit.Platform.Sdk;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using NSubstitute;
using Xunit;

namespace Flit.Infrastructure.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 (HU 2.2) — pruebas unitarias de soporte multi-Para en SMTP/TrabajoCorreo,
/// compositor de correo con enlaces profundos y worker outbox con reintentos/backoff.
/// </summary>
public sealed class ProcedureMessageEmailDispatchTests
{
    private static readonly string[] ExpectedAdditionalTo = ["ot2@gov.co"];

    private static FlitDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"proc-msg-dispatch-{Guid.NewGuid():N}")
            .Options);

    [Fact]
    public void SmtpBuildMimeMessage_AgregaTodosLosDestinatariosEnEncabezadoParaSinDuplicar()
    {
        var settings = new EmailSettings
        {
            Host = "smtp.test.local",
            DefaultSenderEmail = "notificaciones@flit.co",
            DefaultSenderName = "FLIT",
        };

        var msg = new EmailMessage(
            PlatformTenants.Plataforma,
            ProcedureMessageEmailComposer.TemplateId,
            "uno@flit.co",
            string.Empty,
            "Asunto",
            "<p>Hola</p>")
        {
            AdditionalToEmails = ["dos@flit.co", "UNO@FLIT.CO", "tres@flit.co", "   "],
        };

        var mime = SmtpEmailSender.BuildMimeMessage(settings, msg);

        mime.To.Mailboxes.Select(m => m.Address).Should().Equal(["uno@flit.co", "dos@flit.co", "tres@flit.co"]);
    }

    [Fact]
    public void TrabajoCorreo_PreservaDestinatariosAdicionalesEnIdaYVuelta()
    {
        var original = new EmailMessage(
            PlatformTenants.Plataforma,
            ProcedureMessageEmailComposer.TemplateId,
            "a@flit.co",
            string.Empty,
            "Asunto",
            "<p>Cuerpo</p>")
        {
            AdditionalToEmails = ["b@flit.co", "c@flit.co"],
        };

        var job = TrabajoCorreo.De(original, CanalCorreo.FlitSmtp);
        job.DestinatariosAdicionales.Should().Equal(["b@flit.co", "c@flit.co"]);

        var restored = job.AMensaje(PlatformTenants.Plataforma);
        restored.ToEmail.Should().Be("a@flit.co");
        restored.AdditionalToEmails.Should().Equal(["b@flit.co", "c@flit.co"]);
    }

    [Fact]
    public void Composer_GeneraEnlacesProfundosSegunRolYEscapaHtml()
    {
        var procId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var tenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var officeId = Guid.Parse("33333333-3333-3333-3333-333333333333");

        var toOt = new ProcedureMessageEmailContext(
            procId, tenantId, "FT1-00014775", "ABC123", "VIN999", officeId,
            "Tránsito Medellín", ProcedureMessageAuthorSide.SuperAdmin, "Carlos",
            ProcedureMessageAuthorSide.Ot, "<script>alert(1)</script> Revisar poder",
            new DateTimeOffset(2026, 12, 14, 15, 30, 0, TimeSpan.Zero));

        var (subjectOt, htmlOt) = ProcedureMessageEmailComposer.Compose(toOt, "https://dev.flitsas.online/");
        subjectOt.Should().Be("[FLIT] Nuevo mensaje en el trámite FT1-00014775");
        htmlOt.Should().Contain("https://dev.flitsas.online/admin/transit-offices/33333333-3333-3333-3333-333333333333/client-procedures?procedureId=11111111-1111-1111-1111-111111111111");
        htmlOt.Should().Contain("14/12/2026 10:30 (hora Colombia)");
        htmlOt.Should().NotContain("<script>");
        htmlOt.Should().Contain("&lt;script&gt;");

        var toSa = toOt with { AuthorSide = ProcedureMessageAuthorSide.Ot, RecipientSide = ProcedureMessageAuthorSide.SuperAdmin };
        var (_, htmlSa) = ProcedureMessageEmailComposer.Compose(toSa, "https://dev.flitsas.online");
        htmlSa.Should().Contain("https://dev.flitsas.online/tramites?instanceId=11111111-1111-1111-1111-111111111111&amp;t=22222222-2222-2222-2222-222222222222");
    }

    [Fact]
    public async Task Dispatcher_EnviaPendientesMultiPara_IgnoraOmitidosYReintentaFallos()
    {
        await using var db = CreateDb();
        var tenantId = Guid.NewGuid();
        var officeId = Guid.NewGuid();
        var procId = Guid.NewGuid();
        var msgOkId = Guid.NewGuid();
        var msgFailId = Guid.NewGuid();
        var msgSkipId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        db.TransitOffices.Add(new TransitOffice { Id = officeId, Code = "05001", Name = "OT Test", CityName = "Medellín", DepartmentName = "Antioquia", IsActive = true });
        db.ProcedureInstances.Add(new ProcedureInstance
        {
            Id = procId,
            TenantId = tenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-00014775",
            Consecutivo = 14775,
            Status = TramiteEstado.Entregado,
            TransitOfficeId = officeId,
            Plate = "XYZ789",
        });

        db.ProcedureInstanceMessages.AddRange(
            new ProcedureInstanceMessageRow { Id = msgOkId, TenantId = tenantId, ProcedureInstanceId = procId, AuthorSide = ProcedureMessageAuthorSide.SuperAdmin, AuthorUserId = Guid.NewGuid(), AuthorDisplayName = "SA", Body = "Mensaje OK", CreatedAt = now, UpdatedAt = now },
            new ProcedureInstanceMessageRow { Id = msgFailId, TenantId = tenantId, ProcedureInstanceId = procId, AuthorSide = ProcedureMessageAuthorSide.Ot, AuthorUserId = Guid.NewGuid(), AuthorDisplayName = "OT", Body = "Mensaje FAIL", CreatedAt = now, UpdatedAt = now },
            new ProcedureInstanceMessageRow { Id = msgSkipId, TenantId = tenantId, ProcedureInstanceId = procId, AuthorSide = ProcedureMessageAuthorSide.SuperAdmin, AuthorUserId = Guid.NewGuid(), AuthorDisplayName = "SA", Body = "Mensaje SKIP", CreatedAt = now, UpdatedAt = now });

        var dOk = new ProcedureMessageEmailDispatchRow { Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = procId, MessageId = msgOkId, RecipientSide = ProcedureMessageAuthorSide.Ot, RecipientsJson = "[\"ot1@gov.co\",\"ot2@gov.co\"]", Status = ProcedureMessageDispatchStatus.Pendiente, NextAttemptAt = now.AddMinutes(-1), CreatedAt = now, UpdatedAt = now };
        var dFail = new ProcedureMessageEmailDispatchRow { Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = procId, MessageId = msgFailId, RecipientSide = ProcedureMessageAuthorSide.SuperAdmin, RecipientsJson = "[\"ops@flit.co\"]", Status = ProcedureMessageDispatchStatus.Pendiente, NextAttemptAt = now.AddMinutes(-1), CreatedAt = now, UpdatedAt = now };
        var dSkip = new ProcedureMessageEmailDispatchRow { Id = Guid.NewGuid(), TenantId = tenantId, ProcedureInstanceId = procId, MessageId = msgSkipId, RecipientSide = ProcedureMessageAuthorSide.Ot, RecipientsJson = "[]", Status = ProcedureMessageDispatchStatus.Omitido, FailureReason = ProcedureMessageFailureReasons.SinDestinatarioConfigurado, CreatedAt = now, UpdatedAt = now };

        var ct = TestContext.Current.CancellationToken;
        db.ProcedureMessageEmailDispatches.AddRange(dOk, dFail, dSkip);
        await db.SaveChangesAsync(ct);

        var sender = Substitute.For<IEmailSender>();
        sender.SendAsync(Arg.Is<EmailMessage>(m => m.ToEmail == "ot1@gov.co"), Arg.Any<CancellationToken>())
            .Returns(EmailSendResult.Queued);
        sender.SendAsync(Arg.Is<EmailMessage>(m => m.ToEmail == "ops@flit.co"), Arg.Any<CancellationToken>())
            .Returns(EmailSendResult.Failed(EmailSendOutcome.ProviderUnavailable));

        var dispatcher = new ProcedureMessageEmailDispatcher(
            db,
            sender,
            new EmailThemePublicBrandingOptions { PublicBaseUrl = "https://dev.flitsas.online" },
            Options.Create(new ProcedureMessageEmailOptions { MaxAttempts = 3 }),
            TimeProvider.System,
            NullLogger<ProcedureMessageEmailDispatcher>.Instance);

        var summary = await dispatcher.RunAsync(ct);

        summary.Claimed.Should().Be(2);
        summary.Dispatched.Should().Be(1);
        summary.Retried.Should().Be(1);

        await sender.Received(1).SendAsync(
            Arg.Is<EmailMessage>(m =>
                m.TenantId == PlatformTenants.Plataforma
                && m.TemplateKey == ProcedureMessageEmailComposer.TemplateId
                && m.ToEmail == "ot1@gov.co"
                && m.AdditionalToEmails.SequenceEqual(ExpectedAdditionalTo)),
            Arg.Any<CancellationToken>());

        var reloadedOk = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == dOk.Id, ct);
        reloadedOk.Status.Should().Be(ProcedureMessageDispatchStatus.Encolado);
        reloadedOk.DispatchedAt.Should().NotBeNull();

        var reloadedFail = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == dFail.Id, ct);
        reloadedFail.Status.Should().Be(ProcedureMessageDispatchStatus.Fallido);
        reloadedFail.Attempts.Should().Be(1);
        reloadedFail.NextAttemptAt.Should().NotBeNull();
        reloadedFail.FailureReason.Should().Contain("ProviderUnavailable");

        var reloadedSkip = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == dSkip.Id, ct);
        reloadedSkip.Status.Should().Be(ProcedureMessageDispatchStatus.Omitido);
        reloadedSkip.Attempts.Should().Be(0);
    }
}

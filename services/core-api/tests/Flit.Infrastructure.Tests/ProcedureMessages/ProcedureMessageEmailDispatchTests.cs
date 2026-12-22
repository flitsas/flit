using Flit.Admin.Domain.Companies.Settings;
using Flit.Infrastructure.Email;
using Flit.Infrastructure.Notifications.Routing;
using Flit.Infrastructure.Notifications.Theme;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Infrastructure.ProcedureMessages;
using Flit.Modules.Notificaciones;
using Flit.Modules.Security.Application.Auth.Network;
using Flit.Modules.Security.Domain.Auth;
using Flit.Platform.Sdk;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ProcedureMessages;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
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

    private static FlitDbContext CreateDb(string? databaseName = null, SaveChangesInterceptor? interceptor = null)
    {
        var name = databaseName ?? $"proc-msg-dispatch-{Guid.NewGuid():N}";
        var builder = new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(name);
        if (interceptor is not null)
            builder.AddInterceptors(interceptor);

        return new FlitDbContext(builder.Options);
    }

    /// <summary>
    /// Bug #15095: simula <c>tr_pm_email_dispatches_row_version</c> — sube <c>row_version</c> en el store tras cada UPDATE
    /// sin actualizar el token rastreado del contexto del despachador.
    /// </summary>
    [Fact]
    public async Task Dispatcher_TrasReclamoConTriggerRowVersion_CierraFilaEncolado_SinReencolar()
    {
        var dbName = $"proc-msg-rv-{Guid.NewGuid():N}";
        var ct = TestContext.Current.CancellationToken;
        var tenantId = Guid.NewGuid();
        var officeId = Guid.NewGuid();
        var procId = Guid.NewGuid();
        var msgId = Guid.NewGuid();
        var dispatchId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = CreateDb(dbName))
        {
            seed.TransitOffices.Add(new TransitOffice { Id = officeId, Code = "05001", Name = "OT Test", CityName = "Medellín", DepartmentName = "Antioquia", IsActive = true });
            seed.ProcedureInstances.Add(new ProcedureInstance
            {
                Id = procId,
                TenantId = tenantId,
                ProcedureTypeId = Guid.NewGuid(),
                ReferenceNumber = "FT1-BUG15095",
                Consecutivo = 15095,
                Status = TramiteEstado.Entregado,
                TransitOfficeId = officeId,
                Plate = "ABC123",
            });
            seed.ProcedureInstanceMessages.Add(new ProcedureInstanceMessageRow
            {
                Id = msgId, TenantId = tenantId, ProcedureInstanceId = procId,
                AuthorSide = ProcedureMessageAuthorSide.SuperAdmin, AuthorUserId = Guid.NewGuid(),
                AuthorDisplayName = "SA", Body = "Un solo aviso", CreatedAt = now, UpdatedAt = now,
            });
            seed.ProcedureMessageEmailDispatches.Add(new ProcedureMessageEmailDispatchRow
            {
                Id = dispatchId, TenantId = tenantId, ProcedureInstanceId = procId, MessageId = msgId,
                RecipientSide = ProcedureMessageAuthorSide.Ot, RecipientsJson = "[\"ot1@gov.co\"]",
                Status = ProcedureMessageDispatchStatus.Pendiente, RowVersion = 1,
                NextAttemptAt = now.AddMinutes(-1), CreatedAt = now, UpdatedAt = now,
            });
            await seed.SaveChangesAsync(ct);
        }

        await using var db = CreateDb(dbName, new ProcedureMessageEmailDispatchRowVersionBumpInterceptor(dbName));
        var sender = Substitute.For<IEmailSender>();
        sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>())
            .Returns(EmailSendResult.Queued);

        var channels = Substitute.For<INotificationChannelResolver>();
        var themes = Substitute.For<IEmailThemeResolver>();
        var urls = Substitute.For<INetworkUrlBaseResolver>();
        var dispatcher = NewDispatcher(db, sender, channels, themes, urls, "https://dev.flitsas.online");

        var summary = await dispatcher.RunAsync(ct);

        summary.Dispatched.Should().Be(1);
        await sender.Received(1).SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>());

        await using var verify = CreateDb(dbName);
        var row = await verify.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == dispatchId, ct);
        row.Status.Should().Be(ProcedureMessageDispatchStatus.Encolado);
        row.Attempts.Should().Be(1);
        row.LeaseUntil.Should().BeNull();
        row.NextAttemptAt.Should().BeNull();
        row.DispatchedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Dispatcher_TramiteAnulado_NoEncolaCorreo_MarcaOmitidoTramiteAnulado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        var tenantId = Guid.NewGuid();
        var officeId = Guid.NewGuid();
        var procId = Guid.NewGuid();
        var msgId = Guid.NewGuid();
        var dispatchId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        db.TransitOffices.Add(new TransitOffice { Id = officeId, Code = "05001", Name = "OT Test", CityName = "Medellín", DepartmentName = "Antioquia", IsActive = true });
        db.ProcedureInstances.Add(new ProcedureInstance
        {
            Id = procId,
            TenantId = tenantId,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "FT1-ANUL",
            Consecutivo = 15096,
            Status = TramiteEstado.Anulado,
            TransitOfficeId = officeId,
            Plate = "XYZ789",
        });
        db.ProcedureInstanceMessages.Add(new ProcedureInstanceMessageRow
        {
            Id = msgId, TenantId = tenantId, ProcedureInstanceId = procId,
            AuthorSide = ProcedureMessageAuthorSide.Ot, AuthorUserId = Guid.NewGuid(),
            AuthorDisplayName = "OT", Body = "Mensaje previo a anular", CreatedAt = now, UpdatedAt = now,
        });
        db.ProcedureMessageEmailDispatches.Add(new ProcedureMessageEmailDispatchRow
        {
            Id = dispatchId, TenantId = tenantId, ProcedureInstanceId = procId, MessageId = msgId,
            RecipientSide = ProcedureMessageAuthorSide.SuperAdmin, RecipientsJson = "[\"ops@flit.co\"]",
            Status = ProcedureMessageDispatchStatus.Pendiente, NextAttemptAt = now.AddMinutes(-1),
            CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        var sender = Substitute.For<IEmailSender>();
        var channels = Substitute.For<INotificationChannelResolver>();
        var themes = Substitute.For<IEmailThemeResolver>();
        var urls = Substitute.For<INetworkUrlBaseResolver>();
        var dispatcher = NewDispatcher(db, sender, channels, themes, urls, "https://dev.flitsas.online");

        var summary = await dispatcher.RunAsync(ct);

        summary.Skipped.Should().Be(1);
        summary.Dispatched.Should().Be(0);
        await sender.DidNotReceiveWithAnyArgs().SendAsync(default!, ct);

        var row = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == dispatchId, ct);
        row.Status.Should().Be(ProcedureMessageDispatchStatus.Omitido);
        row.FailureReason.Should().Be(ProcedureMessageFailureReasons.TramiteAnulado);
        row.LeaseUntil.Should().BeNull();
        row.NextAttemptAt.Should().BeNull();
    }

    private sealed class ProcedureMessageEmailDispatchRowVersionBumpInterceptor(string dbName) : SaveChangesInterceptor
    {
        private readonly List<Guid> _modifiedDispatchIds = [];

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            CaptureModifiedDispatches(eventData.Context);
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            CaptureModifiedDispatches(eventData.Context);
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            if (result > 0)
                BumpRowVersionsAsync(CancellationToken.None).GetAwaiter().GetResult();
            return base.SavedChanges(eventData, result);
        }

        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (result > 0)
                await BumpRowVersionsAsync(cancellationToken).ConfigureAwait(false);
            return await base.SavedChangesAsync(eventData, result, cancellationToken).ConfigureAwait(false);
        }

        private void CaptureModifiedDispatches(DbContext? context)
        {
            _modifiedDispatchIds.Clear();
            if (context is not FlitDbContext db)
                return;

            foreach (var entry in db.ChangeTracker.Entries<ProcedureMessageEmailDispatchRow>())
            {
                if (entry.State == EntityState.Modified)
                    _modifiedDispatchIds.Add(entry.Entity.Id);
            }
        }

        private async Task BumpRowVersionsAsync(CancellationToken ct)
        {
            if (_modifiedDispatchIds.Count == 0)
                return;

            await using var sync = CreateDb(dbName);
            foreach (var id in _modifiedDispatchIds)
            {
                var row = await sync.ProcedureMessageEmailDispatches.FirstOrDefaultAsync(d => d.Id == id, ct).ConfigureAwait(false);
                if (row is null)
                    continue;

                row.RowVersion += 1;
            }

            await sync.SaveChangesAsync(ct).ConfigureAwait(false);
            _modifiedDispatchIds.Clear();
        }
    }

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
            new DateTimeOffset(2026, 12, 14, 15, 30, 0, TimeSpan.Zero),
            ProcedureMessageThread.OrganismoPlataforma);

        var (subjectOt, htmlOt) = ProcedureMessageEmailComposer.Compose(toOt, "https://dev.flitsas.online/", EmailTheme.Flit);
        subjectOt.Should().Be("[FLIT] Nuevo mensaje en el trámite FT1-00014775");
        htmlOt.Should().Contain("https://dev.flitsas.online/admin/transit-offices/33333333-3333-3333-3333-333333333333/client-procedures?procedureId=11111111-1111-1111-1111-111111111111&amp;hilo=organismo-plataforma");
        htmlOt.Should().Contain("14/12/2026 10:30 (hora Colombia)");
        htmlOt.Should().NotContain("<script>");
        htmlOt.Should().Contain("&lt;script&gt;");

        var toSa = toOt with { AuthorSide = ProcedureMessageAuthorSide.Ot, RecipientSide = ProcedureMessageAuthorSide.SuperAdmin };
        var (_, htmlSa) = ProcedureMessageEmailComposer.Compose(toSa, "https://dev.flitsas.online", EmailTheme.Flit);
        htmlSa.Should().Contain("https://dev.flitsas.online/tramites?instanceId=11111111-1111-1111-1111-111111111111&amp;t=22222222-2222-2222-2222-222222222222&amp;hilo=organismo-plataforma");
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

        var channels = Substitute.For<INotificationChannelResolver>();
        var themes = Substitute.For<IEmailThemeResolver>();
        var urls = Substitute.For<INetworkUrlBaseResolver>();
        var dispatcher = NewDispatcher(db, sender, channels, themes, urls, "https://dev.flitsas.online", maxAttempts: 3);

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

        // Paridad OT/SA (diseño §3.4): sin canal, tema ni dominio de la empresa.
        await channels.DidNotReceiveWithAnyArgs().ResolveAsync(default, TestContext.Current.CancellationToken);
        await themes.DidNotReceiveWithAnyArgs().ResolveAsync(default, TestContext.Current.CancellationToken);
        await urls.DidNotReceiveWithAnyArgs().ForTenantAsync(default, default!, TestContext.Current.CancellationToken);
    }

    // ---------- HU #15075 (A4) / #15080 (B3): despacho al lado GESTOR (diseño §3.3, D-marca) ----------

    private static readonly Guid GTenantId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid GProcId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid GOfficeId = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private const string PlatformBase = "https://dev.flitsas.online";
    private const string BrandBase = "https://tramites.marca.example.co";

    private static readonly EmailTheme BrandTheme = new(
        EmailThemeKind.Brand, "Movilidad Andina", "https://marca.example.co/logo.png", "#123ABC", "#456DEF", "#FFFFFF", 7);

    [Fact]
    public async Task Gestor_OtPublicaEnGestorOrganismo_CanalTemaYDominioDeLaEmpresa_TenantDelTramite_Cco()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        var dispatchId = await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor,
            "[\"gestor@empresa.co\",\"contacto@empresa.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, BrandTheme, BrandBase);
        var summary = await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        summary.Dispatched.Should().Be(1);
        var sent = SingleSent(sender);
        sent.TenantId.Should().Be(GTenantId);
        sent.TemplateKey.Should().Be(ProcedureMessageEmailComposer.TemplateId);
        sent.ToEmail.Should().Be("gestor@empresa.co");
        sent.BccEmails.Should().Equal("contacto@empresa.co");
        sent.AdditionalToEmails.Should().BeEmpty();
        sent.ThemeKind.Should().Be("brand");
        sent.ThemeVersion.Should().Be(7);
        sent.SenderDisplayName.Should().Be("Movilidad Andina");
        sent.Subject.Should().Be("[Movilidad Andina] Nuevo mensaje en el trámite FT1-00015075");
        sent.HtmlBody.Should().Contain($"href=\"{BrandBase}/tramites/{GProcId:D}?hilo=gestor-organismo\"");
        await channels.Received(1).ResolveAsync(GTenantId, Arg.Any<CancellationToken>());
        await urls.Received(1).ForTenantAsync(GTenantId, PlatformBase, Arg.Any<CancellationToken>());

        var row = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == dispatchId, ct);
        row.Status.Should().Be(ProcedureMessageDispatchStatus.Enviado);
        row.Attempts.Should().Be(1);
    }

    [Fact]
    public async Task Gestor_SaPublicaEnGestorPlataforma_EnlaceAlHiloPlataformaDelGestor()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.TenantId.Should().Be(GTenantId);
        sent.ThemeKind.Should().Be("flit");
        sent.ThemeVersion.Should().BeNull();
        sent.SenderDisplayName.Should().BeNull();
        sent.BccEmails.Should().BeEmpty();
        sent.HtmlBody.Should().Contain($"href=\"{PlatformBase}/tramites/{GProcId:D}?hilo=gestor-plataforma\"");
        sent.HtmlBody.Should().Contain("Laura · Plataforma");
    }

    [Fact]
    public async Task Gestor_CanalTenantApi_NoResuelveTemaDeMarca_ThemeKindNulo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\",\"contacto@empresa.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.TenantApi, BrandTheme, PlatformBase);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.TenantId.Should().Be(GTenantId);
        sent.ThemeKind.Should().BeNull();
        sent.ThemeVersion.Should().BeNull();
        sent.SenderDisplayName.Should().BeNull();
        sent.BccEmails.Should().Equal("contacto@empresa.co");
        await themes.DidNotReceiveWithAnyArgs().ResolveAsync(default, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("http://evil.example.co")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public async Task Gestor_DominioResueltoNoHttps_UsaPublicBaseUrlDePlataforma(string resolved)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, resolved);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.HtmlBody.Should().Contain($"href=\"{PlatformBase}/tramites/{GProcId:D}?hilo=gestor-organismo\"");
        sent.HtmlBody.Should().NotContain("evil.example.co");
    }

    [Fact]
    public async Task Gestor_SinBaseConfigurada_CorreoSinEnlaceNiLocalhost()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, string.Empty);
        await NewDispatcher(db, sender, channels, themes, urls, string.Empty).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.HtmlBody.Should().NotContain("href=");
        sent.HtmlBody.Should().NotContain("localhost");
    }

    [Fact]
    public async Task GestorPublica_AvisaAlOrganismo_ComoHoy_ConHilo_SinCanalDeLaEmpresa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot, "[\"ot1@gov.co\",\"ot2@gov.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, BrandTheme, BrandBase);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.TenantId.Should().Be(PlatformTenants.Plataforma);
        sent.ThemeKind.Should().Be("flit");
        sent.ToEmail.Should().Be("ot1@gov.co");
        sent.AdditionalToEmails.Should().Equal(ExpectedAdditionalTo);
        sent.BccEmails.Should().BeEmpty();
        sent.Subject.Should().StartWith("[FLIT]");
        sent.HtmlBody.Should().Contain($"{PlatformBase}/admin/transit-offices/{GOfficeId:D}/client-procedures?procedureId={GProcId:D}&amp;hilo=gestor-organismo");
        // Respaldo documentado: fila sin author_entity_name ⇒ razón social del tenant del trámite.
        sent.HtmlBody.Should().Contain("Laura · Gestiones SAS");
        await channels.DidNotReceiveWithAnyArgs().ResolveAsync(default, TestContext.Current.CancellationToken);
        await urls.DidNotReceiveWithAnyArgs().ForTenantAsync(default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task GestorPublicaEnGestorPlataforma_AvisaASuperAdmin_EnlaceOperacionConHilo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.SuperAdmin, "[\"ops@flit.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, BrandTheme, BrandBase);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.TenantId.Should().Be(PlatformTenants.Plataforma);
        sent.ToEmail.Should().Be("ops@flit.co");
        sent.HtmlBody.Should().Contain($"{PlatformBase}/tramites?instanceId={GProcId:D}&amp;t={GTenantId:D}&amp;hilo=gestor-plataforma");
    }

    [Fact]
    public async Task Gestor_Omitido_NoSeReclamaNiEnvia()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        var id = await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[]",
            ProcedureMessageDispatchStatus.Omitido);

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        var summary = await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        summary.Claimed.Should().Be(0);
        await sender.DidNotReceiveWithAnyArgs().SendAsync(default!, TestContext.Current.CancellationToken);
        var row = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        row.Status.Should().Be(ProcedureMessageDispatchStatus.Omitido);
        row.FailureReason.Should().Be(ProcedureMessageFailureReasons.SinDestinatarioConfigurado);
    }

    [Fact]
    public async Task Gestor_FalloTransitorio_ReintentaConBackoff_YAlExitoNoDuplica()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        var id = await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]");
        var clock = new MutableClock(DateTimeOffset.UtcNow);

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>())
            .Returns(EmailSendResult.Failed(EmailSendOutcome.ProviderUnavailable), EmailSendResult.Sent);
        var dispatcher = NewDispatcher(db, sender, channels, themes, urls, PlatformBase, clock: clock);

        (await dispatcher.RunAsync(ct)).Retried.Should().Be(1);
        var afterFail = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        afterFail.Status.Should().Be(ProcedureMessageDispatchStatus.Fallido);
        afterFail.Attempts.Should().Be(1);
        afterFail.NextAttemptAt.Should().Be(clock.GetUtcNow().AddMinutes(1));

        (await dispatcher.RunAsync(ct)).Claimed.Should().Be(0, "antes del backoff no se reclama");

        clock.Advance(TimeSpan.FromMinutes(2));
        (await dispatcher.RunAsync(ct)).Dispatched.Should().Be(1);
        (await dispatcher.RunAsync(ct)).Claimed.Should().Be(0, "ya enviado: no hay segundo correo");

        await sender.Received(2).SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>());
        var done = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        done.Status.Should().Be(ProcedureMessageDispatchStatus.Enviado);
        done.Attempts.Should().Be(2);
        (await db.ProcedureInstanceMessages.AsNoTracking().CountAsync(ct)).Should().Be(1, "el mensaje se conserva");
    }

    [Fact]
    public async Task Logs_EnvioOkYExcepcionSmtp_SinCorreosNiCuerpoNiNombre()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]");
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Gestor, "[\"otro@empresa.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        sender.SendAsync(Arg.Is<EmailMessage>(m => m.ToEmail == "gestor@empresa.co"), Arg.Any<CancellationToken>())
            .Returns(EmailSendResult.Sent);
        sender.SendAsync(Arg.Is<EmailMessage>(m => m.ToEmail == "otro@empresa.co"), Arg.Any<CancellationToken>())
            .Returns<EmailSendResult>(_ => throw new InvalidOperationException("550 rejected <otro@empresa.co> Revisar poder Laura"));
        var logger = new CapturingLogger<ProcedureMessageEmailDispatcher>();

        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase, logger: logger).RunAsync(ct);

        logger.Entries.Should().NotBeEmpty();
        foreach (var entry in logger.Entries)
        {
            entry.Message.Should().NotContain("@").And.NotContain("Revisar poder").And.NotContain("Laura");
            entry.Exception.Should().BeNull();
            entry.State.Should().NotContain(kv => kv.Value != null && kv.Value.ToString()!.Contains('@'));
        }
    }

    [Fact]
    public void Processor_LogTickFailure_SoloElTipoDeExcepcion()
    {
        var logger = new CapturingLogger<ProcedureMessageEmailDispatchProcessor>();

        ProcedureMessageEmailDispatchProcessor.ReportTickFailure(
            logger, new InvalidOperationException("23505 duplicate key (recipients)=(x@empresa.co)"));

        var entry = logger.Entries.Should().ContainSingle().Subject;
        entry.Exception.Should().BeNull();
        entry.Message.Should().Contain(nameof(InvalidOperationException));
        entry.Message.Should().NotContain("@");
    }

    // ---------- Tramo de corrección #15075/#15080: hilo y entidad de la fila, CR-1, CR-2 ----------

    [Fact]
    public async Task Dispatcher_HiloYEntidadSalenDeLaFila_NoSeDeducen()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        // Fila sin hilo (vacío): el despachador no lo deduce de (autor, destinatario) ⇒ enlace sin «hilo».
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]",
            thread: string.Empty, authorEntityName: "Organismo de la fila");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.HtmlBody.Should().Contain($"href=\"{PlatformBase}/tramites/{GProcId:D}\"");
        sent.HtmlBody.Should().NotContain("hilo=");
        sent.HtmlBody.Should().Contain("Laura · Organismo de la fila");
    }

    [Fact]
    public async Task Dispatcher_AutorGestor_EntidadDeLaFila_NoConsultaRazonSocial()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot, "[\"ot1@gov.co\"]",
            authorEntityName: "Empresa de la fila");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase).RunAsync(ct);

        var sent = SingleSent(sender);
        sent.HtmlBody.Should().Contain("Laura · Empresa de la fila");
        sent.HtmlBody.Should().NotContain("Gestiones SAS");
        sent.HtmlBody.Should().Contain("hilo=gestor-organismo");
    }

    [Fact]
    public async Task Gestor_FalloAlResolverCanal_RazonErrorComposicion_NoSmtp_SinPii()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        var id = await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]");
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var logger = new CapturingLogger<ProcedureMessageEmailDispatcher>();

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        channels.ResolveAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns<NotificationChannel>(_ => throw new InvalidOperationException("tenant gestor@empresa.co Laura"));

        var summary = await NewDispatcher(db, sender, channels, themes, urls, PlatformBase, clock: clock, logger: logger).RunAsync(ct);

        summary.Retried.Should().Be(1);
        await sender.DidNotReceiveWithAnyArgs().SendAsync(default!, TestContext.Current.CancellationToken);
        var row = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        row.Status.Should().Be(ProcedureMessageDispatchStatus.Fallido);
        row.FailureReason.Should().Be("error_composicion");
        row.FailureReason.Should().NotContain(ProcedureMessageFailureReasons.ErrorEnvioSmtp);
        row.Attempts.Should().Be(1);
        row.NextAttemptAt.Should().Be(clock.GetUtcNow().AddMinutes(1));
        foreach (var entry in logger.Entries)
        {
            entry.Message.Should().NotContain("@").And.NotContain("Laura");
            entry.Exception.Should().BeNull();
        }
    }

    [Fact]
    public async Task Dispatcher_AutorDesconocido_FalloDeComposicion_RazonErrorComposicion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        var id = await SeedGestorDispatchAsync(db, "OTRO", ProcedureMessageAuthorSide.Ot, "[\"ot1@gov.co\"]",
            thread: ProcedureMessageThread.GestorOrganismo);

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        await NewDispatcher(db, sender, channels, themes, urls, PlatformBase, maxAttempts: 1).RunAsync(ct);

        var row = await db.ProcedureMessageEmailDispatches.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        row.Status.Should().Be(ProcedureMessageDispatchStatus.Fallido);
        row.FailureReason.Should().Be("error_composicion");
        row.NextAttemptAt.Should().BeNull("terminal con maxAttempts=1");
    }

    [Theory]
    [InlineData("http://dev.flitsas.online")]
    [InlineData("")]
    public async Task Gestor_RespaldoPublicBaseUrlNoHttps_CorreoSinBoton(string resolved)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor, "[\"gestor@empresa.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, resolved);
        await NewDispatcher(db, sender, channels, themes, urls, "http://dev.flitsas.online").RunAsync(ct);

        var sent = SingleSent(sender);
        sent.HtmlBody.Should().NotContain("href=");
    }

    [Fact]
    public async Task Ot_PublicBaseUrlHttp_ConservaEnlace_SinCambio()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = CreateDb();
        await SeedGestorDispatchAsync(db, ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot, "[\"ot1@gov.co\"]");

        var (sender, channels, themes, urls) = Mocks(NotificationChannel.FlitSmtp, EmailTheme.Flit, PlatformBase);
        await NewDispatcher(db, sender, channels, themes, urls, "http://dev.flitsas.online").RunAsync(ct);

        SingleSent(sender).HtmlBody.Should().Contain("href=\"http://dev.flitsas.online/admin/transit-offices/");
    }

    /// <summary>Hilo que escribe el repositorio al publicar (diseño §3.1); los tests lo fijan en la fila.</summary>
    private static string ThreadOf(string authorSide, string recipientSide) => (authorSide, recipientSide) switch
    {
        (ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.SuperAdmin) or (ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Ot) => ProcedureMessageThread.OrganismoPlataforma,
        (ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.Ot) or (ProcedureMessageAuthorSide.Ot, ProcedureMessageAuthorSide.Gestor) => ProcedureMessageThread.GestorOrganismo,
        (ProcedureMessageAuthorSide.Gestor, ProcedureMessageAuthorSide.SuperAdmin) or (ProcedureMessageAuthorSide.SuperAdmin, ProcedureMessageAuthorSide.Gestor) => ProcedureMessageThread.GestorPlataforma,
        _ => string.Empty,
    };

    private static (IEmailSender Sender, INotificationChannelResolver Channels, IEmailThemeResolver Themes, INetworkUrlBaseResolver Urls) Mocks(
        NotificationChannel channel, EmailTheme theme, string resolvedBase)
    {
        var sender = Substitute.For<IEmailSender>();
        sender.SendAsync(Arg.Any<EmailMessage>(), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent);
        var channels = Substitute.For<INotificationChannelResolver>();
        channels.ResolveAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(channel);
        var themes = Substitute.For<IEmailThemeResolver>();
        themes.ResolveAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(theme);
        var urls = Substitute.For<INetworkUrlBaseResolver>();
        urls.ForTenantAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(resolvedBase);
        return (sender, channels, themes, urls);
    }

    private static ProcedureMessageEmailDispatcher NewDispatcher(
        FlitDbContext db,
        IEmailSender sender,
        INotificationChannelResolver channels,
        IEmailThemeResolver themes,
        INetworkUrlBaseResolver urls,
        string publicBaseUrl,
        int maxAttempts = 5,
        TimeProvider? clock = null,
        ILogger<ProcedureMessageEmailDispatcher>? logger = null) =>
        new(
            db,
            sender,
            channels,
            themes,
            urls,
            new EmailThemePublicBrandingOptions { PublicBaseUrl = publicBaseUrl },
            Options.Create(new ProcedureMessageEmailOptions { MaxAttempts = maxAttempts }),
            clock ?? TimeProvider.System,
            logger ?? NullLogger<ProcedureMessageEmailDispatcher>.Instance);

    private static EmailMessage SingleSent(IEmailSender sender) =>
        sender.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IEmailSender.SendAsync))
            .Select(c => (EmailMessage)c.GetArguments()[0]!)
            .Should().ContainSingle().Subject;

    private static async Task<Guid> SeedGestorDispatchAsync(
        FlitDbContext db,
        string authorSide,
        string recipientSide,
        string recipientsJson,
        string status = ProcedureMessageDispatchStatus.Pendiente,
        string? thread = null,
        string? authorEntityName = null)
    {
        var now = DateTimeOffset.UtcNow;
        if (!await db.ProcedureInstances.AnyAsync(p => p.Id == GProcId, TestContext.Current.CancellationToken))
        {
            db.TransitOffices.Add(new TransitOffice { Id = GOfficeId, Code = "05266", Name = "Tránsito Envigado", CityName = "Envigado", DepartmentName = "Antioquia", IsActive = true });
            db.Tenants.Add(new Flit.Infrastructure.Persistence.Entities.Identity.Tenant { Id = GTenantId, Code = "GEST", LegalName = "Gestiones SAS", TaxId = "900000001", TenantType = "EMPRESA" });
            db.ProcedureInstances.Add(new ProcedureInstance
            {
                Id = GProcId,
                TenantId = GTenantId,
                ProcedureTypeId = Guid.NewGuid(),
                ReferenceNumber = "FT1-00015075",
                Consecutivo = 15075,
                Status = TramiteEstado.Entregado,
                TransitOfficeId = GOfficeId,
                Plate = "XYZ789",
            });
        }

        var messageId = Guid.NewGuid();
        db.ProcedureInstanceMessages.Add(new ProcedureInstanceMessageRow
        {
            Id = messageId, TenantId = GTenantId, ProcedureInstanceId = GProcId, AuthorSide = authorSide,
            AuthorUserId = Guid.NewGuid(), AuthorDisplayName = "Laura", Body = "Revisar poder", CreatedAt = now, UpdatedAt = now,
            Thread = thread ?? ThreadOf(authorSide, recipientSide), AuthorEntityName = authorEntityName,
        });

        var dispatchId = Guid.NewGuid();
        var omitted = status == ProcedureMessageDispatchStatus.Omitido;
        db.ProcedureMessageEmailDispatches.Add(new ProcedureMessageEmailDispatchRow
        {
            Id = dispatchId, TenantId = GTenantId, ProcedureInstanceId = GProcId, MessageId = messageId,
            RecipientSide = recipientSide, RecipientsJson = recipientsJson, Status = status,
            NextAttemptAt = omitted ? null : now.AddMinutes(-1),
            FailureReason = omitted ? ProcedureMessageFailureReasons.SinDestinatarioConfigurado : null,
            CreatedAt = now, UpdatedAt = now,
        });

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return dispatchId;
    }

    private sealed class MutableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception, IReadOnlyList<KeyValuePair<string, object?>> State);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var kvs = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            Entries.Add(new LogEntry(logLevel, formatter(state, exception), exception, kvs));
        }
    }
}

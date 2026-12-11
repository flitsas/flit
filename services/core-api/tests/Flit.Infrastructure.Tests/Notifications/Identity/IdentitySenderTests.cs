using Flit.Infrastructure.Notifications;
using Flit.Infrastructure.Notifications.Identity;
using Flit.Infrastructure.Notifications.Theme;
using Flit.Modules.Notificaciones;
using Flit.Modules.Security.Domain.Auth;
using Flit.Tramites.Application.Identity;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Flit.Infrastructure.Tests.Notifications.Identity;

/// <summary>
/// Épica #14777 — remitente configurable (<c>Notifications:IdentitySender:Email/Name</c>) de los correos FLIT de identidad. Configurado
/// se aplica; vacío deja el remitente del canal sin ningún cambio; las demás plantillas no lo reciben nunca; y el transporte SMTP solo
/// usa la dirección si es válida.
/// <para>Uso: <c>IdentitySender.Apply(message, options)</c> y <c>SmtpEmailSender.ResolveSenderEmail(settings, message)</c>.</para>
/// </summary>
public sealed class IdentitySenderTests
{
    private static readonly Guid Tenant = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EmailMessage Message(string? themeKind = "flit") =>
        new(Tenant, "identidad.captura-manual", "titular@example.test", "Ana", "Asunto", "<p>hola</p>") { ThemeKind = themeKind };

    // ── IdentitySender.Apply ────────────────────────────────────────────────────────────────

    [Fact]
    public void Configurado_aplica_correo_y_nombre_al_mensaje()
    {
        var result = IdentitySender.Apply(Message(), new IdentitySenderOptions { Email = " identidad@flitsas.test ", Name = " FLIT Identidad " });

        result.SenderEmail.Should().Be("identidad@flitsas.test");
        result.SenderDisplayName.Should().Be("FLIT Identidad");
        result.Subject.Should().Be("Asunto");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("  ", "  ")]
    public void Vacio_deja_el_mensaje_exactamente_igual_remitente_del_canal(string? email, string? name)
    {
        var original = Message();

        var result = IdentitySender.Apply(original, new IdentitySenderOptions { Email = email, Name = name });

        result.Should().BeSameAs(original);
        result.SenderEmail.Should().BeNull();
        result.SenderDisplayName.Should().BeNull();
    }

    [Fact]
    public void Sin_opciones_registradas_no_cambia_nada()
    {
        var original = Message();

        IdentitySender.Apply(original, null).Should().BeSameAs(original);
    }

    [Fact]
    public void Solo_el_correo_configurado_no_toca_el_nombre()
    {
        var result = IdentitySender.Apply(Message(), new IdentitySenderOptions { Email = "identidad@flitsas.test" });

        result.SenderEmail.Should().Be("identidad@flitsas.test");
        result.SenderDisplayName.Should().BeNull();
    }

    [Fact]
    public void Con_tema_de_marca_el_nombre_de_la_marca_se_conserva_y_el_correo_de_FLIT_se_aplica()
    {
        var brand = Message("brand") with { SenderDisplayName = "Marca de la Empresa" };

        var result = IdentitySender.Apply(brand, new IdentitySenderOptions { Email = "identidad@flitsas.test", Name = "FLIT Identidad" });

        result.SenderDisplayName.Should().Be("Marca de la Empresa");
        result.SenderEmail.Should().Be("identidad@flitsas.test");
    }

    // ── Notificadores de identidad ──────────────────────────────────────────────────────────

    [Fact]
    public async Task El_correo_de_captura_manual_sale_con_el_remitente_configurado()
    {
        var sender = Substitute.For<IEmailSender>();
        var themes = Substitute.For<IEmailThemeResolver>();
        themes.ResolveAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(EmailTheme.Flit);
        EmailMessage? enviado = null;
        sender.SendAsync(Arg.Do<EmailMessage>(m => enviado = m), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent);
        var notifier = Notifier(sender, themes, new IdentitySenderOptions { Email = "identidad@flitsas.test", Name = "FLIT Identidad" });

        var ok = await notifier.NotifyAsync(new ManualCaptureLink(Guid.NewGuid(), Tenant, "tok", DateTimeOffset.UtcNow.AddDays(1), "titular@example.test", "Ana"), Ct);

        ok.Should().BeTrue();
        enviado!.SenderEmail.Should().Be("identidad@flitsas.test");
        enviado.SenderDisplayName.Should().Be("FLIT Identidad");
        enviado.TemplateKey.Should().Be("identidad.captura-manual");
    }

    [Fact]
    public async Task Sin_configurar_el_correo_de_captura_manual_no_cambia_de_remitente()
    {
        var sender = Substitute.For<IEmailSender>();
        var themes = Substitute.For<IEmailThemeResolver>();
        themes.ResolveAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(EmailTheme.Flit);
        EmailMessage? enviado = null;
        sender.SendAsync(Arg.Do<EmailMessage>(m => enviado = m), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent);

        // Sin el registro de opciones (como antes de la Épica) y con opciones vacías: mismo resultado.
        foreach (var options in new IdentitySenderOptions?[] { null, new IdentitySenderOptions() })
        {
            enviado = null;
            await Notifier(sender, themes, options).NotifyAsync(
                new ManualCaptureLink(Guid.NewGuid(), Tenant, "tok", DateTimeOffset.UtcNow.AddDays(1), "titular@example.test", "Ana"), Ct);

            enviado!.SenderEmail.Should().BeNull();
            enviado.SenderDisplayName.Should().BeNull();
        }
    }

    [Fact]
    public async Task El_correo_de_rechazo_tambien_usa_el_remitente_configurado()
    {
        var sender = Substitute.For<IEmailSender>();
        var themes = Substitute.For<IEmailThemeResolver>();
        themes.ResolveAsync(Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(EmailTheme.Flit);
        EmailMessage? enviado = null;
        sender.SendAsync(Arg.Do<EmailMessage>(m => enviado = m), Arg.Any<CancellationToken>()).Returns(EmailSendResult.Sent);

        await Notifier(sender, themes, new IdentitySenderOptions { Email = "identidad@flitsas.test" }).NotifyAsync(
            new ManualCaptureLink(Guid.NewGuid(), Tenant, "tok", DateTimeOffset.UtcNow.AddDays(1), "titular@example.test", "Ana", "Imagen borrosa"), Ct);

        enviado!.TemplateKey.Should().Be("identidad.captura-manual-rechazo");
        enviado.SenderEmail.Should().Be("identidad@flitsas.test");
    }

    private static EmailManualCaptureLinkNotifier Notifier(IEmailSender sender, IEmailThemeResolver themes, IdentitySenderOptions? options) =>
        new(sender, themes, new EmailThemePublicBrandingOptions { PublicBaseUrl = "https://app.flit.example/" },
            Options.Create(new NotificationEmailAssetsOptions { BaseUrl = "https://app.flit.example/email-assets" }),
            NullLogger<EmailManualCaptureLinkNotifier>.Instance,
            options is null ? null : Options.Create(options));

    // ── Transporte ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Smtp_usa_la_direccion_solicitada_si_es_valida_y_la_del_canal_si_no()
    {
        var settings = new Flit.Infrastructure.Email.EmailSettings { DefaultSenderEmail = "canal@flitsas.test" };

        Flit.Infrastructure.Email.SmtpEmailSender.ResolveSenderEmail(settings, Message() with { SenderEmail = "identidad@flitsas.test" })
            .Should().Be("identidad@flitsas.test");
        Flit.Infrastructure.Email.SmtpEmailSender.ResolveSenderEmail(settings, Message())
            .Should().Be("canal@flitsas.test", "sin remitente solicitado, el del canal de siempre");
        foreach (var invalida in new[] { "no-es-un-correo", "  ", "a@b.test\r\nBcc: x@y.test" })
        {
            Flit.Infrastructure.Email.SmtpEmailSender.ResolveSenderEmail(settings, Message() with { SenderEmail = invalida })
                .Should().Be("canal@flitsas.test", $"'{invalida.Trim()}' no es una dirección válida");
        }
    }

    [Fact]
    public void El_remitente_viaja_en_el_trabajo_de_correo_y_vuelve_igual_en_core_notificaciones()
    {
        var message = Message() with { SenderEmail = "identidad@flitsas.test", SenderDisplayName = "FLIT Identidad" };

        var trabajo = TrabajoCorreo.De(message, CanalCorreo.FlitSmtp);
        var json = System.Text.Json.JsonSerializer.Serialize(trabajo);
        var vuelta = System.Text.Json.JsonSerializer.Deserialize<TrabajoCorreo>(json)!.AMensaje(Tenant);

        vuelta.SenderEmail.Should().Be("identidad@flitsas.test");
        vuelta.SenderDisplayName.Should().Be("FLIT Identidad");
    }

    [Fact]
    public void Un_trabajo_de_correo_anterior_a_la_Epica_sin_remitente_se_lee_sin_cambios()
    {
        const string json = """{"Plantilla":"security.invitation","Canal":"flit_smtp","Destinatario":{"Email":"a@b.test","Nombre":"A"},"Asunto":"s","Html":"<p/>"}""";

        var mensaje = System.Text.Json.JsonSerializer.Deserialize<TrabajoCorreo>(json)!.AMensaje(Tenant);

        mensaje.SenderEmail.Should().BeNull();
    }
}

using Flit.Infrastructure.Notifications.Identity;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using Xunit;

namespace Flit.Infrastructure.Tests.Notifications.Identity;

/// <summary>Bug #14720 — el correo al titular lleva el enlace nuevo y no el documento.</summary>
public sealed class KyverumActorEmailComposerTests
{
    [Fact]
    public void ConEnlace_IncluyeLaUrl_YNoElDocumento()
    {
        var (subject, html) = KyverumActorEmailComposer.ComposeConEnlace(
            "Ana Ríos", "https://captura.example/nuevo", EmailTheme.Flit, "https://app.flit.example/email-assets");

        subject.Should().Contain("no fue aprobada");
        html.Should().Contain("https://captura.example/nuevo");
        html.Should().NotContain("1020304050");
    }

    [Fact]
    public void SinEnlace_ExplicaQueNoHayOtroIntento_YNoPideUnDocumento()
    {
        var (subject, html) = KyverumActorEmailComposer.ComposeSinEnlace("Ana Ríos", EmailTheme.Flit);

        subject.Should().Contain("no fue aprobada");
        html.Should().Contain(IdentityVerificationEmailLayout.SupportEmail);
        html.Should().NotContain("1020304050");
    }
}

using System.Security.Claims;
using System.Security.Cryptography;
using Flit.Api.Identity;
using Flit.Infrastructure.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Identity;

/// <summary>HU #14826 (Épica #14492, ADR-0097 A1) — el token anterior a la marca de corte deja de servir.</summary>
public sealed class SessionCutoffCheckTests
{
    private static readonly DateTimeOffset Cutoff = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();

    private static TokenValidatedContext Context(ISessionCutoffReader? reader, DateTimeOffset? iat, string? sub = null)
    {
        var services = new ServiceCollection();
        if (reader is not null)
            services.AddSingleton(reader);
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var claims = new List<Claim> { new("sub", sub ?? UserId.ToString()) };
        if (iat is { } at)
            claims.Add(new Claim("iat", at.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64));
        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));
        return new TokenValidatedContext(http, scheme, new JwtBearerOptions())
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
        };
    }

    private static ISessionCutoffReader ReaderWith(DateTimeOffset? cutoff)
    {
        var reader = Substitute.For<ISessionCutoffReader>();
        reader.GetAsync(UserId, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(cutoff);
        return reader;
    }

    [Fact]
    public async Task Token_anterior_a_la_marca_se_rechaza_con_PERMISSIONS_CHANGED()
    {
        var ctx = Context(ReaderWith(Cutoff), Cutoff.AddMinutes(-5));

        await SessionCutoffCheck.ValidateAsync(ctx);

        ctx.Result!.Failure.Should().BeOfType<SessionCutoffException>()
            .Which.Reason.Should().Be("PERMISSIONS_CHANGED");
    }

    [Fact]
    public async Task Token_posterior_a_la_marca_sirve()
    {
        var ctx = Context(ReaderWith(Cutoff), Cutoff.AddMinutes(5));

        await SessionCutoffCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Login_en_el_mismo_segundo_de_la_marca_sirve_por_redondeo_a_segundos()
    {
        var ctx = Context(ReaderWith(Cutoff.AddMilliseconds(400)), Cutoff);

        await SessionCutoffCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Marca_recien_escrita_se_ve_aunque_la_cache_aun_no_la_tenga()
    {
        var reader = Substitute.For<ISessionCutoffReader>();
        reader.GetAsync(UserId, false, Arg.Any<CancellationToken>()).Returns((DateTimeOffset?)null);
        reader.GetAsync(UserId, true, Arg.Any<CancellationToken>()).Returns(Cutoff);
        var ctx = Context(reader, Cutoff.AddMinutes(-5));

        await SessionCutoffCheck.ValidateAsync(ctx);

        ctx.Result!.Failure.Should().BeOfType<SessionCutoffException>()
            .Which.Reason.Should().Be("PERMISSIONS_CHANGED");
    }

    [Fact]
    public async Task Sin_marca_no_cambia_nada()
    {
        var ctx = Context(ReaderWith(null), Cutoff.AddDays(-30));

        await SessionCutoffCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Token_cerrado_no_vuelve_a_servir_aunque_la_marca_siga_igual()
    {
        var reader = ReaderWith(Cutoff);
        var viejo = Context(reader, Cutoff.AddHours(-1));
        await SessionCutoffCheck.ValidateAsync(viejo);
        var otraVez = Context(reader, Cutoff.AddHours(-1));
        await SessionCutoffCheck.ValidateAsync(otraVez);

        viejo.Result!.Failure.Should().BeOfType<SessionCutoffException>();
        otraVez.Result!.Failure.Should().BeOfType<SessionCutoffException>();
    }

    [Fact]
    public async Task Sin_lector_registrado_como_core_ict_no_se_ejecuta_el_chequeo()
    {
        var ctx = Context(reader: null, Cutoff.AddDays(-30));

        await SessionCutoffCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Token_de_servicio_sin_usuario_no_se_consulta()
    {
        var reader = ReaderWith(Cutoff);
        var ctx = Context(reader, Cutoff.AddDays(-1), sub: "cliente-servicio");

        await SessionCutoffCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
        await reader.DidNotReceiveWithAnyArgs().GetAsync(default, default, default);
    }

    [Fact]
    public void El_emisor_de_la_plataforma_incluye_iat()
    {
        using var rsa = RSA.Create(2048);
        var material = new JwtKeyMaterial { SigningKey = new RsaSecurityKey(rsa) };
        var issuer = new RsaJwtTokenIssuer(material, Options.Create(new JwtSettings()));

        var issued = issuer.IssueToken(UserId, "u@flit.local", Guid.NewGuid(), "T", "1", "COMPANY", "STANDALONE", false, [], [], "flit");

        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(issued.Token);
        jwt.Payload.Iat.Should().NotBeNull();
        DateTimeOffset.FromUnixTimeSeconds(jwt.Payload.Iat!.Value).Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(10));
    }
}

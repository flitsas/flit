using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Api.Identity;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.Integrations;

/// <summary>Épica #14780 — solo svc-iruc, con su scope y la audiencia de core-api, gestiona los clientes de API de IRUC.</summary>
public sealed class IrucIntegracionesServicioAuthorizationTests
{
    [Fact]
    public void Svc_iruc_con_su_scope_y_la_audiencia_de_core_api_pasa()
    {
        Identidad("svc-iruc", ServiceAudiences.Tramites, IrucIntegracionesServicioAuthorization.Scope)
            .Should().BeTrue();
    }

    [Fact]
    public void Otro_cliente_de_servicio_con_el_mismo_scope_no_pasa()
    {
        Identidad("svc-tramites", ServiceAudiences.Tramites, IrucIntegracionesServicioAuthorization.Scope)
            .Should().BeFalse();
    }

    [Fact]
    public void Svc_iruc_sin_el_scope_no_pasa()
    {
        Identidad("svc-iruc", ServiceAudiences.Tramites, "platform.consultas")
            .Should().BeFalse();
    }

    [Fact]
    public void Svc_iruc_con_otra_audiencia_no_pasa()
    {
        Identidad("svc-iruc", ServiceAudiences.Iruc, IrucIntegracionesServicioAuthorization.Scope)
            .Should().BeFalse();
    }

    private static bool Identidad(string sub, string audiencia, string scope)
    {
        var identidad = new ClaimsIdentity(
        [
            new Claim("sub", sub),
            new Claim("aud", audiencia),
            new Claim("scope", scope),
        ], "prueba");
        return IrucIntegracionesServicioAuthorization.EsCoreIrucConScope(identidad);
    }
}

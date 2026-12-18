using Flit.Api.Identity;
using FluentAssertions;
using Xunit;

namespace Flit.Identity.Tests;

/// <summary>
/// HU #13333 (Epic #13316, contrato v1.3 §3): el <c>aud</c> de un token de servicio es el servicio que atiende sus scopes.
/// </summary>
public sealed class ServiceTokenAudienceTests
{
    [Theory]
    [InlineData("platform.manifest", "plataforma")]
    [InlineData("platform.me.read", "plataforma")]
    [InlineData("platform.identidad.read", "plataforma")]
    [InlineData("platform.identidad.empresas", "plataforma")]
    [InlineData("platform.identidad.credenciales.impuesto", "plataforma")]
    [InlineData("platform.consultas", "consultas")]
    [InlineData("platform.notificaciones.send", "notificaciones")]
    [InlineData("platform.tramites.ict", "tramites")]
    [InlineData("platform.tramites.catalogos", "tramites")]
    [InlineData("platform.tramites.persona_natural", "tramites")]
    [InlineData("platform.tramites.derivacion", "tramites")]
    [InlineData("platform.usuarios.diagnostico", "tramites")]
    [InlineData("platform.usuarios.diagnostico.conteos", "tramites")]
    [InlineData("platform.ia.diagnostico", "tramites")]
    [InlineData("platform.personanatural.leer", "personanatural")]
    [InlineData("platform.personanatural.caja", "personanatural")]
    [InlineData("platform.iruc.consulta.externa", "iruc")]
    [InlineData("platform.iruc.integraciones", "tramites")]
    public void CadaScopeVaASuServicio(string scope, string audiencia) =>
        OidcDefaults.AudiencesForServiceScopes([scope]).Should().Equal(audiencia);

    [Fact]
    public void VariosScopesLlevanTodasSusAudienciasSinRepetir() =>
        OidcDefaults.AudiencesForServiceScopes(["platform.consultas", "platform.identidad.read", "platform.manifest"])
            .Should().Equal("consultas", "plataforma");

    [Fact]
    public void SinScopesDeServicioQuedaPlataformaComoAntes() =>
        OidcDefaults.AudiencesForServiceScopes(["openid"]).Should().Equal("plataforma");

    [Fact]
    public void LosScopesRegistradosSonExactamenteLosDelMapa() =>
        OidcDefaults.ServiceScopes.Should().BeEquivalentTo(
            ["platform.manifest", "platform.me.read", "platform.identidad.read", "platform.identidad.empresas", "platform.identidad.credenciales.impuesto", "platform.consultas", "platform.consultas.admin", "platform.iruc.consulta.externa", "platform.iruc.integraciones", "platform.notificaciones.send", "platform.notificaciones.admin", "platform.tramites.ict", "platform.tramites.catalogos", "platform.tramites.persona_natural", "platform.tramites.derivacion", "platform.usuarios.diagnostico", "platform.usuarios.diagnostico.conteos", "platform.ia.diagnostico", "platform.personanatural.leer", "platform.personanatural.caja"]);
}

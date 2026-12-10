using System.Security.Claims;
using Flit.Iruc.Api.Seguridad;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>Épica #14780 — la consulta por API solo la hace el servicio de la fachada, con su alcance.</summary>
public sealed class PoliticaConsumoExternoIrucTests
{
    [Fact]
    public void Servicio_con_el_alcance_de_consulta_externa_cumple()
    {
        var user = Principal("svc-api-externa", PoliticaConsumoExternoIruc.Scope);
        PoliticaConsumoExternoIruc.Cumple(user).Should().BeTrue();
    }

    [Fact]
    public void Servicio_sin_el_alcance_no_cumple()
    {
        var user = Principal("svc-tramites", "platform.consultas");
        PoliticaConsumoExternoIruc.Cumple(user).Should().BeFalse();
    }

    [Fact]
    public void Un_usuario_no_cumple_aunque_traiga_el_alcance()
    {
        var user = Principal(Guid.NewGuid().ToString("D"), PoliticaConsumoExternoIruc.Scope);
        PoliticaConsumoExternoIruc.Cumple(user).Should().BeFalse();
    }

    private static ClaimsPrincipal Principal(string sub, string scope)
    {
        var identity = new ClaimsIdentity(
            [new Claim("sub", sub), new Claim("scope", scope)], authenticationType: "Bearer");
        return new ClaimsPrincipal(identity);
    }
}

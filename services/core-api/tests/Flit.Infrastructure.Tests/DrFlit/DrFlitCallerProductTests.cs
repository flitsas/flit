using System.Security.Claims;
using Flit.Api.Endpoints;
using FluentAssertions;
using Xunit;

namespace Flit.Infrastructure.Tests.DrFlit;

/// <summary>
/// Épica #14791 · HU #14923 — de qué producto es el token (<see cref="DrFlitCallerProduct.Resolve"/>). Reglas de JULES:
/// el JWT de siempre se reconoce por el EMISOR (no por el <c>aud</c>); un token de servicio, uno con varios <c>aud</c>
/// de producto o uno de Caja no son de un usuario de un producto con DR. FLIT.
/// </summary>
public sealed class DrFlitCallerProductTests
{
    private const string Legacy = "https://api.flit.co";
    private const string Hub = "https://flitsas.online/";

    private static ClaimsPrincipal Token(string issuer, string[] audiences, params string[] products)
    {
        var claims = new List<Claim> { new("iss", issuer), new("sub", Guid.NewGuid().ToString()) };
        claims.AddRange(audiences.Select(a => new Claim("aud", a)));
        claims.AddRange(products.Select(p => new Claim("product", p)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    [Theory]
    [InlineData("comparendos")]
    [InlineData("diagnostico")]
    // QA: Flotas aún no es producto en staging (ProductCodes sin «flotas»). Volver a agregarlo cuando llegue.
    [InlineData("impuestos")]
    [InlineData("iruc")]
    [InlineData("plataforma")]
    [InlineData("tramites")]
    public void TokenDeUsuarioDelHub_ElProductoEsElDelToken(string product) =>
        DrFlitCallerProduct.Resolve(Token(Hub, [product], product), Legacy).Should().Be(product);

    [Fact]
    public void JwtDeSiempre_PorElEmisor_EsTramites() =>
        DrFlitCallerProduct.Resolve(Token(Legacy, ["flit-api"]), Legacy).Should().Be("tramites");

    [Fact]
    public void TokenSinProducto_DeOtroEmisor_NoEntra() =>
        DrFlitCallerProduct.Resolve(Token(Hub, ["comparendos"]), Legacy).Should().BeNull("un token de servicio también trae aud");

    [Fact]
    public void SinEmisorDeSiempreConfigurado_UnTokenSinProductoNoEntra() =>
        DrFlitCallerProduct.Resolve(Token(Legacy, ["flit-api"]), null).Should().BeNull();

    [Fact]
    public void ProductoDistintoAlAud_NoEntra() =>
        DrFlitCallerProduct.Resolve(Token(Hub, ["comparendos"], "tramites"), Legacy).Should().BeNull();

    [Fact]
    public void VariosAudDeProducto_NoEntra() =>
        DrFlitCallerProduct.Resolve(Token(Hub, ["comparendos", "tramites"], "comparendos"), Legacy).Should().BeNull();

    [Fact]
    public void VariosClaimsDeProducto_NoEntra() =>
        DrFlitCallerProduct.Resolve(Token(Hub, ["comparendos"], "comparendos", "comparendos"), Legacy).Should().BeNull();

    [Fact]
    public void Caja_NoEntra() =>
        DrFlitCallerProduct.Resolve(Token(Hub, ["caja"], "caja"), Legacy).Should().BeNull();

    [Theory]
    [InlineData(null, "comparendos", null)]
    [InlineData("comparendos", "comparendos", null)]
    [InlineData("tramites", "comparendos", "El producto no coincide con la sesión.")]
    [InlineData("caja", "comparendos", "El producto no es válido.")]
    [InlineData("Comparendos", "comparendos", "El producto no es válido.")]
    public void ProductoDelBody_SoloSiCoincideConElDelToken(string? body, string token, string? error) =>
        DrFlitCallerProduct.ValidateBodyProduct(body, token).Should().Be(error);
}

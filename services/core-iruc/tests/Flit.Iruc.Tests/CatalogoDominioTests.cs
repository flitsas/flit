using Flit.Iruc.Api.Catalogo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #14838 — reglas del dominio del catálogo (sin base de datos).</summary>
public sealed class CatalogoDominioTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Servicio_NormalizaElCodigo_YNaceActivo()
    {
        var s = ServicioCatalogo.Crear("  consulta-prueba ", " Consulta de prueba ", "Consultas", Guid.NewGuid(), "sistema", Ahora);

        s.Codigo.Should().Be("CONSULTA-PRUEBA");
        s.Nombre.Should().Be("Consulta de prueba");
        s.Estado.Should().Be(EstadoServicio.Activo);
        s.Id.Should().NotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("con espacio")]
    [InlineData("-inicia-con-guion")]
    public void Servicio_CodigoInvalido_Rechaza(string codigo)
    {
        var act = () => ServicioCatalogo.Crear(codigo, "Nombre", "Cat", Guid.NewGuid(), "sistema", Ahora);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Servicio_SinProveedor_Rechaza()
    {
        var act = () => ServicioCatalogo.Crear("COD-1", "Nombre", "Cat", Guid.Empty, "sistema", Ahora);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Proveedor_GuardaSoloLaReferenciaDelSecreto()
    {
        var p = Proveedor.Crear("Proveedor de prueba", "https://api.proveedor.test/", TipoAutenticacion.ApiKey, "secretos/proveedor-prueba", "sistema", Ahora);

        p.ReferenciaSecreto.Should().Be("secretos/proveedor-prueba");
        p.TipoAutenticacion.Should().Be(TipoAutenticacion.ApiKey);
    }

    [Theory]
    [InlineData("no-es-url")]
    [InlineData("ftp://host.test")]
    [InlineData("")]
    public void Proveedor_UrlInvalida_Rechaza(string url)
    {
        var act = () => Proveedor.Crear("Prov", url, TipoAutenticacion.Ninguna, null, "sistema", Ahora);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Proveedor_SinNombre_Rechaza()
    {
        var act = () => Proveedor.Crear(" ", "https://api.proveedor.test", TipoAutenticacion.Ninguna, null, "sistema", Ahora);
        act.Should().Throw<ArgumentException>();
    }
}

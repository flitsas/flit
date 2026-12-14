using FluentAssertions;
using Flit.Iruc.Api.Catalogo;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>Endpoint, método y mapeo de la respuesta de un servicio (lo que la consulta necesita además de la credencial).</summary>
public sealed class ServicioEndpointMapeoTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly ParametroServicio ParametroEnCuerpo = new("dato", ParametroServicio.OrigenUsuario, "Dato", string.Empty, ParametroServicio.UbicacionCuerpo);
    private static readonly ParametroServicio ParametroEnUrl = new("placa", ParametroServicio.OrigenUsuario, "Placa", string.Empty, ParametroServicio.UbicacionUrl);

    [Fact]
    public void SinMetodo_SeDeduceGetSiTodosVanEnLaUrl_YPostSiAlgunoVaEnElCuerpo()
    {
        ServicioCatalogo.Crear("A-1", "A", "C", Guid.NewGuid(), "sistema", Ahora, [ParametroEnUrl]).Metodo.Should().Be("GET");
        ServicioCatalogo.Crear("A-2", "A", "C", Guid.NewGuid(), "sistema", Ahora, [ParametroEnCuerpo]).Metodo.Should().Be("POST");
    }

    [Fact]
    public void GetConParametroEnElCuerpo_SeRechaza()
    {
        var act = () => ServicioCatalogo.Crear("A-3", "A", "C", Guid.NewGuid(), "sistema", Ahora, [ParametroEnCuerpo], "https://api.test/v1", "GET");
        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("metodo");
    }

    [Theory]
    [InlineData("ftp://api.test/v1")]
    [InlineData("https://usuario:clave@api.test/v1")]
    [InlineData("no es una url")]
    public void UrlQueNoEsHttpOSllevaCredenciales_SeRechaza(string url)
    {
        var act = () => ServicioCatalogo.Crear("A-4", "A", "C", Guid.NewGuid(), "sistema", Ahora, [ParametroEnUrl], url, "GET");
        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("url");
    }

    [Fact]
    public void Mapeo_NoPuedeRepetirElNombreQueSeMuestra_NiTenerRutasInvalidas()
    {
        CampoMapeo.Validar([new("placa", "Placa"), new("marca", "placa")]).Should().Contain("No repita");
        CampoMapeo.Validar([new("placa;drop", "Placa")]).Should().Contain("solo puede tener");
        CampoMapeo.Validar([new("vehiculo.placa", "Placa")]).Should().BeNull();
    }

    [Fact]
    public void Aplicar_ExtraeLosCamposPedidos_YRespetaLaRutaAnidada()
    {
        const string cuerpo = """{"vehiculo":{"placa":"ABC123","marca":"Mazda"},"estado":"activo"}""";
        var datos = CampoMapeo.Aplicar([new("vehiculo.placa", "Placa"), new("estado", "Estado"), new("no.existe", "Falta")], cuerpo, out var motivo);

        motivo.Should().BeNull();
        datos.Should().Be("""{"Placa":"ABC123","Estado":"activo","Falta":null}""");
    }

    [Fact]
    public void Aplicar_SinMapeo_DevuelveElCuerpoCompleto()
    {
        const string cuerpo = "respuesta libre";
        CampoMapeo.Aplicar([], cuerpo, out var motivo).Should().Be(cuerpo);
        motivo.Should().BeNull();
    }

    [Fact]
    public void Aplicar_ConMapeoYRespuestaNoJson_DaMotivoSinResultado()
    {
        var datos = CampoMapeo.Aplicar([new("placa", "Placa")], "<html>error</html>", out var motivo);
        datos.Should().BeNull();
        motivo.Should().Contain("no es JSON");
    }

    [Fact]
    public void Editar_CambiaTodoLoQueSeDaDeAlta_YConservaElCodigo()
    {
        var servicio = ServicioCatalogo.Crear("EDIT-1", "Original", "Cat", Guid.NewGuid(), "sistema", Ahora, [ParametroEnUrl], "https://a.test/v1", "GET");
        var nuevoProveedor = Proveedor.Crear("Proveedor Nuevo", "https://p.test", TipoAutenticacion.Ninguna, null, "sistema", Ahora);

        servicio.Editar("Nuevo nombre", "Otra", EstadoServicio.Inactivo, nuevoProveedor, "https://b.test/v2", "POST",
            [ParametroEnCuerpo], [new CampoMapeo("vehiculo.placa", "Placa")], "admin-2", Ahora.AddDays(1));

        servicio.Codigo.Should().Be("EDIT-1");
        servicio.Nombre.Should().Be("Nuevo nombre");
        servicio.Estado.Should().Be(EstadoServicio.Inactivo);
        servicio.ProveedorId.Should().Be(nuevoProveedor.Id);
        servicio.Url.Should().Be("https://b.test/v2");
        servicio.Metodo.Should().Be("POST");
        servicio.Parametros.Should().ContainSingle().Which.Nombre.Should().Be("dato");
        servicio.Mapeo.Should().ContainSingle().Which.CampoIruc.Should().Be("Placa");
    }

    [Fact]
    public void Editar_InvalidoNoCambiaNada()
    {
        var servicio = ServicioCatalogo.Crear("EDIT-2", "Original", "Cat", Guid.NewGuid(), "sistema", Ahora, [ParametroEnUrl], "https://a.test/v1", "GET");

        var proveedor = Proveedor.Crear("Proveedor", "https://p.test", TipoAutenticacion.Ninguna, null, "sistema", Ahora);
        var act = () => servicio.Editar("Otro", "Cat", EstadoServicio.Activo, proveedor, "https://b.test/v2", "GET",
            [ParametroEnCuerpo], [], "admin-2", Ahora);

        act.Should().Throw<ArgumentException>().WithParameterName("metodo");
        servicio.Nombre.Should().Be("Original");
        servicio.Url.Should().Be("https://a.test/v1");
        servicio.Metodo.Should().Be("GET");
    }
}

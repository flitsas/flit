using FluentAssertions;
using Flit.Iruc.Api.Catalogo;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>Parámetros que IRUC envía a la API externa de un servicio (validación previa al alta).</summary>
public sealed class ParametrosServicioTests
{
    private static ParametroServicio Usuario(string nombre = "placa") =>
        new(nombre, ParametroServicio.OrigenUsuario, "Placa", string.Empty, ParametroServicio.UbicacionUrl);

    private static ParametroServicio Fijo(string nombre = "tipo") =>
        new(nombre, ParametroServicio.OrigenFijo, string.Empty, "vehiculo", ParametroServicio.UbicacionCuerpo);

    [Fact]
    public void UnaListaValidaNoTieneMotivo()
    {
        ParametroServicio.Validar([Usuario(), Fijo()]).Should().BeNull();
    }

    [Fact]
    public void SinParametrosLaListaNoSirve()
    {
        ParametroServicio.Validar([]).Should().Contain("al menos un parámetro");
    }

    [Fact]
    public void NoSeRepiteElNombreDeUnParametro_SinImportarMayusculas()
    {
        ParametroServicio.Validar([Usuario("placa"), Fijo("PLACA")]).Should().Contain("repita");
    }

    [Fact]
    public void UnParametroDeUsuarioNecesitaSuEtiqueta()
    {
        var sinEtiqueta = new ParametroServicio("placa", ParametroServicio.OrigenUsuario, " ", string.Empty, ParametroServicio.UbicacionUrl);
        ParametroServicio.Validar([sinEtiqueta]).Should().Contain("cómo lo llama");
    }

    [Fact]
    public void UnParametroFijoNecesitaSuValor()
    {
        var sinValor = new ParametroServicio("tipo", ParametroServicio.OrigenFijo, string.Empty, " ", ParametroServicio.UbicacionUrl);
        ParametroServicio.Validar([sinValor]).Should().Contain("valor fijo");
    }

    [Fact]
    public void OrigenYUbicacionDesconocidosSeRechazan()
    {
        ParametroServicio.Validar([new ParametroServicio("placa", "sistema", "Placa", string.Empty, ParametroServicio.UbicacionUrl)])
            .Should().Contain("origen");
        ParametroServicio.Validar([new ParametroServicio("placa", ParametroServicio.OrigenUsuario, "Placa", string.Empty, "cabecera")])
            .Should().Contain("ubicación");
    }
}

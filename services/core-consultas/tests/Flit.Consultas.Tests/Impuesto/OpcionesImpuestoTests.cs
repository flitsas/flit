using Flit.Consultas.Api.Impuesto;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Flit.Consultas.Tests.Impuesto;

public sealed class OpcionesImpuestoTests
{
    [Theory]
    [InlineData("http://host", "api/v1/tax/detail")]
    [InlineData("http://host/", "api/v1/tax/detail")]
    [InlineData("http://host", "/api/v1/tax/detail")]
    [InlineData("http://host/", "/api/v1/tax/detail")]
    public void La_url_queda_con_una_sola_barra(string baseUrl, string ruta) =>
        OpcionesImpuesto.Unir(baseUrl, ruta).Should().Be("http://host/api/v1/tax/detail");

    [Theory]
    [InlineData("http://localhost:8080", "api/v1/consultas", "http://localhost:8080/api/v1/files/abc-1/download")]
    [InlineData("http://localhost:8080/", "/api/v1/consultas", "http://localhost:8080/api/v1/files/abc-1/download")]
    [InlineData("http://fuente.invalid/api/v1", "consultas", "http://fuente.invalid/api/v1/files/abc-1/download")]
    [InlineData("http://fuente.invalid/api/v1/", "/consultas", "http://fuente.invalid/api/v1/files/abc-1/download")]
    public void La_descarga_queda_junto_a_consultas(string baseUrl, string ruta, string esperada) =>
        OpcionesImpuesto.Unir(baseUrl, OpcionesImpuesto.RutaArchivo(ruta, "abc-1")).Should().Be(esperada);

    [Fact]
    public void La_variable_vieja_de_departamentos_no_impide_arrancar()
    {
        var opciones = OpcionesImpuesto.Desde(Config(("IMPUESTO_DEPARTAMENTOS", "99")));
        opciones.TieneRuta.Should().BeFalse();
    }

    [Fact]
    public void Sin_base_ni_ruta_el_transporte_no_esta_listo()
    {
        var opciones = OpcionesImpuesto.Desde(Config());
        opciones.TieneRuta.Should().BeFalse();
    }

    // Ajuste 2026-12-09 — el presupuesto de espera por defecto es 120 s; IMPUESTO_API_TIMEOUT_SECONDS sigue mandando y debe
    // quedar por debajo de 300.
    [Fact]
    public void Sin_variable_el_presupuesto_de_espera_es_120_segundos()
    {
        OpcionesImpuesto.TimeoutPorDefecto.Should().Be(120);
        OpcionesImpuesto.Desde(Config()).TimeoutSegundos.Should().Be(120);
        OpcionesImpuesto.Desde(Config((OpcionesImpuesto.VariableTimeout, "no-numero"))).TimeoutSegundos.Should().Be(120);
    }

    [Fact]
    public void La_variable_de_timeout_manda_y_no_puede_llegar_a_300()
    {
        OpcionesImpuesto.Desde(Config((OpcionesImpuesto.VariableTimeout, "200"))).TimeoutSegundos.Should().Be(200);
        var act = () => OpcionesImpuesto.Desde(Config((OpcionesImpuesto.VariableTimeout, "300")));
        act.Should().Throw<InvalidOperationException>().WithMessage("*300*");
    }

    private static IConfiguration Config(params (string Clave, string Valor)[] pares)
    {
        var datos = pares.ToDictionary(p => p.Clave, p => (string?)p.Valor);
        return new ConfigurationBuilder().AddInMemoryCollection(datos).Build();
    }
}

using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dominio;

/// <summary>Frente 2 (HU #15036): coactivo, cartera, señales de pago, intereses y curso de la fuente en el comparendo.</summary>
public sealed class ReconciliadorDatosFuenteTests
{
    private const string Numero = "11001000000041234567";

    private static ItemFuente Completo() => new()
    {
        Numero = Numero,
        NumeroCoactivo = " 070 ",
        FechaCoactivo = new DateOnly(2017, 3, 15),
        EstadoCartera = "Cobro coactivo",
        EstadoCarteraCodigo = "12",
        EstadoPago = "En proceso",
        ReferenciaPago = "987654321",
        LiquidacionImpresa = false,
        ValorIntereses = 577387.15m,
        PoseeCurso = true,
    };

    [Fact]
    public void AC1_LosDatosNuevos_SeGuardanEnElComparendo()
    {
        var c = new Comparendo { NumeroNormalizado = Numero };

        Reconciliador.AplicarCampos(c, Completo());

        (c.NumeroCoactivo, c.FechaCoactivo, c.EstadoCartera, c.EstadoCarteraCodigo).Should().Be(("070", new DateOnly(2017, 3, 15), "Cobro coactivo", "12"));
        (c.EstadoPago, c.ReferenciaPago, c.LiquidacionImpresa, c.ValorIntereses, c.PoseeCurso).Should().Be(("En proceso", "987654321", false, 577387.15m, true));
    }

    [Fact]
    public void AC2_UnaFuenteQueNoLosTrae_NoBorraLoGuardado()
    {
        var c = new Comparendo { NumeroNormalizado = Numero };
        Reconciliador.AplicarCampos(c, Completo());

        Reconciliador.AplicarCampos(c, new ItemFuente { Numero = Numero, EstadoPago = "   ", FechaCoactivo = new DateOnly(2000, 1, 1) });

        (c.NumeroCoactivo, c.FechaCoactivo, c.EstadoCartera, c.EstadoPago, c.LiquidacionImpresa, c.PoseeCurso)
            .Should().Be(("070", new DateOnly(2017, 3, 15), "Cobro coactivo", "En proceso", false, true), "ausente, en blanco o 01-01-2000 no es un dato");
    }

    [Fact]
    public void AC1_TextoMasLargoQueLaColumna_SeRecortaSinRomperElGuardado()
    {
        var c = new Comparendo { NumeroNormalizado = Numero };

        Reconciliador.AplicarCampos(c, new ItemFuente { Numero = Numero, EstadoCarteraCodigo = new string('9', 30), ReferenciaPago = new string('R', 90) });

        (c.EstadoCarteraCodigo!.Length, c.ReferenciaPago!.Length).Should().Be((10, 60));
    }

    [Theory]
    [InlineData("Pendiente de pago", "Cobro coactivo", null, true)]
    [InlineData("Vigente", null, "070", true)]
    [InlineData("COBRO COACTIVO", null, null, true)]
    [InlineData("Pendiente de pago", "Pendiente de pago", null, false)]
    [InlineData(null, null, "  ", false)]
    public void AC3_CobroCoactivo_PorEstadoCarteraONumero(string? estado, string? cartera, string? numeroCoactivo, bool esperado)
    {
        var c = new Comparendo { EstadoFuente = estado, EstadoCartera = cartera, NumeroCoactivo = numeroCoactivo };

        Reconciliador.EsCobroCoactivo(c).Should().Be(esperado);
    }

    [Theory]
    [InlineData("EMPRESA DE PRUEBA S.A.S.", "NO*** FI***", "EMPRESA DE PRUEBA S.A.S.")]
    [InlineData(null, "NO*** FI***", "NO*** FI***")]
    [InlineData("NO*** FI***", "NOMBRE FICTICIO", "NOMBRE FICTICIO")]
    [InlineData("NO*** FI***", "OT*** FI***", "OT*** FI***")]
    [InlineData("NOMBRE ANTERIOR", "NOMBRE NUEVO", "NOMBRE NUEVO")]
    public void AC4_ElNombreEnmascarado_NoPisaUnNombreCompleto(string? guardado, string traeLaFuente, string esperado)
    {
        var c = new Comparendo { NumeroNormalizado = Numero, NombreInfractor = guardado };

        Reconciliador.AplicarCampos(c, new ItemFuente { Numero = Numero, NombreInfractor = traeLaFuente });

        c.NombreInfractor.Should().Be(esperado);
    }

    [Fact]
    public void AC5_SinLosCamposNuevos_LaFotoSerializaIgualQueAntes_YNoCuentanParaElMasCompleto()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var item = new ItemFuente { Numero = Numero, Placa = "ABC123", EstadoFuente = "Pendiente" };

        var json = JsonSerializer.Serialize(item, web);

        json.Should().NotContainAny("numeroCoactivo", "fechaCoactivo", "estadoCartera", "estadoPago", "referenciaPago", "liquidacionImpresa", "valorIntereses", "poseeCurso");
        (item with { NumeroCoactivo = "070", PoseeCurso = true }).CamposConValor.Should().Be(item.CamposConValor);
        var leido = JsonSerializer.Deserialize<ItemFuente>(JsonSerializer.Serialize(Completo(), web), web)!;
        leido.Should().BeEquivalentTo(Completo(), "la foto guardada se vuelve a leer igual al cambiar la fuente principal");
    }
}

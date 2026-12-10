using Flit.Tramites.Application.EnvioOtMasivo;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.EnvioOtMasivo;

/// <summary>HU #14910 — parser del texto pegado (cabecera + líneas Guid&lt;TAB&gt;radicado).</summary>
public sealed class EnvioOtMasivoLoteParserTests
{
    private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void LoteValido_ParseaCabeceraYLineas_ConNumeroDeLineaDelTexto()
    {
        var (lote, error) = EnvioOtMasivoLoteParser.Parse($"LOTE LT-0042 · destino=entregado · n=2\n{A}\tTRM-1\n{B}\tTRM-2");

        error.Should().BeNull();
        lote!.Clave.Should().Be("LT-0042");
        lote.Destino.Should().Be("entregado");
        lote.Declarados.Should().Be(2);
        lote.Lineas.Should().Equal(new EnvioOtMasivoLinea(2, A, "TRM-1"), new EnvioOtMasivoLinea(3, B, "TRM-2"));
    }

    [Fact]
    public void AceptaCrLf_EspaciosExtra_YLineasVaciasAlFinal()
    {
        var texto = $"  LOTE   LT-0001  ·  destino = entregado  ·  n = 1  \r\n  {A}  \t  TRM-9  \r\n\r\n   \r\n";

        var (lote, error) = EnvioOtMasivoLoteParser.Parse(texto);

        error.Should().BeNull();
        lote!.Clave.Should().Be("LT-0001");
        lote.Lineas.Should().ContainSingle().Which.Should().Be(new EnvioOtMasivoLinea(2, A, "TRM-9"));
    }

    [Fact]
    public void SeparadorSinEspacios_SeAcepta() =>
        EnvioOtMasivoLoteParser.Parse($"LOTE LT-1·destino=entregado·n=1\n{A}\tR1").Error.Should().BeNull();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    [InlineData("LT-0001 · destino=entregado · n=1")]
    [InlineData("LOTE LT-0001 · destino=entregado")]
    [InlineData("LOTE LT-0001 · destino=entregado · n=abc")]
    [InlineData("LOTE LT-0001 · destino=entregado · n=0")]
    [InlineData("LOTE LT-0001 · destino=entregado · n=-3")]
    public void CabeceraInvalida(string? texto)
    {
        var (lote, error) = EnvioOtMasivoLoteParser.Parse(texto);

        lote.Should().BeNull();
        error!.Error.Should().Be("cabecera_invalida");
    }

    [Fact]
    public void ClaveMuyLarga_EsCabeceraInvalida() =>
        EnvioOtMasivoLoteParser.Parse($"LOTE {new string('X', 65)} · destino=entregado · n=1\n{A}\tR").Error!.Error
            .Should().Be("cabecera_invalida");

    [Theory]
    [InlineData("aprobado")]
    [InlineData("rechazado")]
    public void DestinoDistintoDeEntregado_EsDestinoInvalido(string destino) =>
        EnvioOtMasivoLoteParser.Parse($"LOTE LT-1 · destino={destino} · n=1\n{A}\tR").Error!.Error.Should().Be("destino_invalido");

    [Fact]
    public void ConteoDistinto_EsConteoNoCoincide()
    {
        var (_, error) = EnvioOtMasivoLoteParser.Parse($"LOTE LT-1 · destino=entregado · n=3\n{A}\tR1\n{B}\tR2");

        error!.Error.Should().Be("conteo_no_coincide");
    }

    [Theory]
    [InlineData("no-es-guid\tR1", 2)]
    [InlineData("11111111-1111-1111-1111-111111111111 R1", 2)]
    [InlineData("11111111-1111-1111-1111-111111111111\t", 2)]
    [InlineData("00000000-0000-0000-0000-000000000000\tR1", 2)]
    public void LineaInvalida_IndicaElNumeroDeLinea(string linea, int esperada)
    {
        var (_, error) = EnvioOtMasivoLoteParser.Parse($"LOTE LT-1 · destino=entregado · n=1\n{linea}");

        error!.Error.Should().Be("linea_invalida");
        error.Linea.Should().Be(esperada);
    }

    [Fact]
    public void LineaVaciaEnElMedio_EsLineaInvalida()
    {
        var (_, error) = EnvioOtMasivoLoteParser.Parse($"LOTE LT-1 · destino=entregado · n=3\n{A}\tR1\n\n{B}\tR2");

        error!.Error.Should().Be("linea_invalida");
        error.Linea.Should().Be(3);
    }

    [Fact]
    public void GuidRepetido_InvalidaElLoteCompleto_ConLaLineaDeLaSegundaAparicion()
    {
        var (lote, error) = EnvioOtMasivoLoteParser.Parse($"LOTE LT-1 · destino=entregado · n=2\n{A}\tR1\n{A}\tR1");

        lote.Should().BeNull();
        error!.Error.Should().Be("linea_duplicada");
        error.Linea.Should().Be(3);
    }

    [Fact]
    public void SinTope_AceptaMilesDeLineas()
    {
        var lineas = Enumerable.Range(0, 20_000).Select(i => $"{Guid.NewGuid()}\tR{i}");
        var texto = "LOTE LT-9 · destino=entregado · n=20000\n" + string.Join("\n", lineas);

        var (lote, error) = EnvioOtMasivoLoteParser.Parse(texto);

        error.Should().BeNull();
        lote!.Lineas.Should().HaveCount(20_000);
    }
}

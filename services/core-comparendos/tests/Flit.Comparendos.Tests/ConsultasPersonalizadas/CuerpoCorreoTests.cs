using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.ConsultasPersonalizadas;

/// <summary>Frente 7 — el cuerpo y el asunto editables del reporte: lo que el cliente escribe nunca llega como HTML sin sanear.</summary>
public sealed class CuerpoCorreoTests
{
    [Fact]
    public void Texto_PlanoSeConvierteEnParrafos_YSeCodifica()
    {
        var html = CuerpoCorreo.Sanear("Hola,\n\nTotal < 5 & más\nsegunda línea\n\n{{tabla}}");

        html.Should().Be("<p>Hola,</p><p>Total &lt; 5 &amp; más<br>segunda línea</p><p>{{tabla}}</p>");
    }

    [Theory]
    [InlineData("<script>alert(1)</script>Hola")]
    [InlineData("<SCRIPT SRC=//x.test/a.js></SCRIPT>Hola")]
    [InlineData("<scr<script>ipt>alert(1)</script>Hola")]
    [InlineData("<img src=x onerror=alert(1)>Hola")]
    [InlineData("<iframe src=\"https://x.test\"></iframe>Hola")]
    [InlineData("<style>body{display:none}</style>Hola")]
    [InlineData("<svg onload=alert(1)><circle/></svg>Hola")]
    [InlineData("<form action=\"https://x.test\"><input name=a></form>Hola")]
    [InlineData("<!-- <script>alert(1)</script> -->Hola")]
    public void Html_SinScriptsNiEtiquetasPeligrosas(string entrada)
    {
        var html = CuerpoCorreo.Sanear(entrada);

        html.Should().NotContainAny("<script", "<img", "<iframe", "<style", "<svg", "<form", "<input", "onerror", "onload", "alert(1)</script>");
        html.Should().Contain("Hola");
        html.Should().NotContain("<scr");
    }

    [Fact]
    public void Html_ConservaLoBasico_YQuitaTodoAtributoMenosElEnlaceSeguro()
    {
        var html = CuerpoCorreo.Sanear("<p style=\"color:red\" onclick=\"x()\">Hola <b class=a>mundo</b></p><ul><li>uno</li></ul>"
            + "<a href=\"https://flit.test/x?a=1&b=2\" onclick=\"x()\" target=\"_blank\">ver</a>");

        html.Should().Be("<p>Hola <b>mundo</b></p><ul><li>uno</li></ul><a href=\"https://flit.test/x?a=1&amp;b=2\">ver</a>");
    }

    [Theory]
    [InlineData("<a href=\"javascript:alert(1)\">ver</a>")]
    [InlineData("<a href=\" JaVaScRiPt:alert(1)\">ver</a>")]
    [InlineData("<a href=\"data:text/html,<script>alert(1)</script>\">ver</a>")]
    [InlineData("<a href=\"java&#115;cript:alert(1)\">ver</a>")]
    [InlineData("<a href=\"//x.test\">ver</a>")]
    [InlineData("<a>ver</a>")]
    public void Enlaces_SoloHttpHttpsOMailto(string entrada)
    {
        var html = CuerpoCorreo.Sanear(entrada);

        html.Should().NotContain("<a ").And.NotContain("<script");
        html.Should().Contain("ver");
    }

    [Fact]
    public void Html_CierraLoQueQuedoAbierto_YIgnoraCierresSueltos()
    {
        CuerpoCorreo.Sanear("<p>uno <b>dos</i></p> tres</b>").Should().Be("<p>uno <b>dos</b></p> tres");
        CuerpoCorreo.Sanear("<ul><li>uno").Should().Be("<ul><li>uno</li></ul>");
    }

    [Fact]
    public void Armar_PoneLaTablaDondeDiceLaMarca_UnaSolaVez_YReemplazaLasVariables()
    {
        var html = CuerpoCorreo.Armar("Hola {{empresa}},\n\n{{ Tabla }}\n\nSon {{total}} el {{fecha}}.", "<table>T</table>", "ACME <S.A.>", "2 comparendos", "9 de octubre de 2026", "");

        html.Should().Be("<p>Hola ACME &lt;S.A.&gt;,</p><table>T</table><p>Son 2 comparendos el 9 de octubre de 2026.</p>");
    }

    [Fact]
    public void Armar_MarcaRepetida_PoneLaTablaUnaSolaVez_YNoDejaMarcasEnEnlaces()
    {
        CuerpoCorreo.Armar("{{tabla}}\n\n{{tabla}}\n\n{{tabla}}", "<table>T</table>", "E", "0", "hoy", "").Should().Be("<table>T</table>");
        CuerpoCorreo.Sanear("<a href=\"https://x.test/{{tabla}}\">ver</a>").Should().Be("ver");
        CuerpoCorreo.LimpiarAsunto("uno\u2028dos\u0085tres").Should().Be("uno dos tres");
    }

    [Fact]
    public void Armar_ElAnalisisSeExpandeAlArmar_ConLoDeEseEnvio_YNoSeReinterpreta()
    {
        const string cuerpo = "{{tabla}}\n\n{{ Analisis }}";

        var uno = CuerpoCorreo.Armar(cuerpo, "<table>T</table>", "E", "1 comparendo", "hoy", "Análisis. Son 1 comparendo.");
        var seis = CuerpoCorreo.Armar(cuerpo, "<table>T</table>", "E", "6 comparendos", "hoy", "Análisis. Son 6 comparendos <b>{{tabla}}</b>.");

        uno.Should().Be("<table>T</table><p>Análisis. Son 1 comparendo.</p>");
        seis.Should().Be("<table>T</table><p>Análisis. Son 6 comparendos &lt;b&gt;{{tabla}}&lt;/b&gt;.</p>", "lo insertado se codifica y no se vuelve a interpretar");
        CuerpoCorreo.ArmarAsunto("Reporte {{analisis}}", "por defecto", "E", "0", "hoy").Should().Be("Reporte", "el asunto no lleva análisis");
    }

    [Fact]
    public void Armar_SinMarca_LaTablaVaAlFinal()
    {
        CuerpoCorreo.Armar("Hola", "<table>T</table>", "E", "0", "hoy", "").Should().Be("<p>Hola</p><table>T</table>");
    }

    [Fact]
    public void Armar_LoQueSeInsertaNoSeVuelveAInterpretar()
    {
        // Un nombre de empresa con una marca, o una tabla con una variable: no se expanden de nuevo.
        var html = CuerpoCorreo.Armar("{{empresa}} {{tabla}}", "<td>{{empresa}}</td>", "{{tabla}}", "0", "hoy", "");

        html.Should().Be("<p>{{tabla}} <td>{{empresa}}</td></p>");
    }

    [Fact]
    public void Asunto_UnaSolaLinea_SinSaltosParaInyectarEncabezados()
    {
        CuerpoCorreo.LimpiarAsunto("Reporte\r\nBcc: otro@x.test").Should().Be("Reporte Bcc: otro@x.test");
        CuerpoCorreo.LimpiarAsunto("   ").Should().BeNull();
        CuerpoCorreo.ArmarAsunto("Reporte — {{empresa}}\n({{total}})", "por defecto", "ACME", "3 comparendos", "hoy").Should().Be("Reporte — ACME (3 comparendos)");
        CuerpoCorreo.ArmarAsunto(null, "por defecto", "ACME", "0", "hoy").Should().Be("por defecto");
    }
}

using System.Text;
using FluentAssertions;
using Flit.Impuestos.Api.Modulos.Carga;
using Flit.Impuestos.Api.Plataforma;
using Xunit;

namespace Flit.Impuestos.Tests.Carga;

/// <summary>
/// HU #14959 (A1) — topes técnicos coherentes: 100 000 placas y 150 000 filas leídas. 35 000 placas con ruido pasan; más de
/// 150 000 filas responde 415 FILAS_SUPERAN_TOPE con su literal. El tope de negocio sigue siendo el de la compañía.
/// </summary>
public sealed class TopesCargaTests
{
    [Fact]
    public void Los_topes_son_100000_placas_y_150000_filas()
    {
        AnalizadorCarga.MaximoPlacas.Should().Be(100_000);
        AnalizadorCarga.MaximoFilasLeidas.Should().Be(150_000);
    }

    [Fact]
    public void Treinta_y_cinco_mil_placas_con_dos_mil_filas_vacias_se_aceptan()
    {
        var lineas = new List<string> { "placa" };
        lineas.AddRange(Enumerable.Range(1, 35_000).Select(Placa));
        lineas.AddRange(Enumerable.Repeat(string.Empty, 2_000));

        var carga = AnalizadorCarga.Analizar(new ArchivoCarga("placas.csv", Csv(lineas)));

        carga.Placas.Should().HaveCount(35_000);
    }

    [Fact]
    public void Cien_mil_placas_exactas_se_aceptan()
    {
        var lineas = new List<string> { "placa" };
        lineas.AddRange(Enumerable.Range(1, 100_000).Select(Placa));

        AnalizadorCarga.Analizar(new ArchivoCarga("placas.csv", Csv(lineas))).Placas.Should().HaveCount(100_000);
    }

    [Fact]
    public void Mas_de_cien_mil_placas_responde_limite_superado_con_el_tope_tecnico()
    {
        var lineas = new List<string> { "placa" };
        lineas.AddRange(Enumerable.Range(1, 100_001).Select(Placa));

        var accion = () => AnalizadorCarga.Analizar(new ArchivoCarga("placas.csv", Csv(lineas)));

        var ex = accion.Should().Throw<ReglaException>().Which;
        ex.Codigo.Should().Be(ErroresCarga.LimiteSuperado);
        ex.Tope.Should().Be(100_000);
    }

    [Fact]
    public void Un_archivo_de_150001_filas_responde_415_con_el_literal_de_filas()
    {
        var lineas = new List<string> { "placa" };
        lineas.AddRange(Enumerable.Repeat(string.Empty, 150_000));
        lineas.Add(string.Empty); // termina la última fila con su salto: el archivo tiene 150.001 filas

        var accion = () => AnalizadorCarga.Analizar(new ArchivoCarga("placas.csv", Csv(lineas)));

        var ex = accion.Should().Throw<ReglaException>().Which;
        ex.Codigo.Should().Be("FILAS_SUPERAN_TOPE");
        ex.Status.Should().Be(415);
        ex.Message.Should().Be("El archivo pasa de 150.000 filas. Pártelo en varios archivos.");
    }

    private static string Placa(int i) => $"Q{i:D6}";

    private static byte[] Csv(IEnumerable<string> lineas) => Encoding.UTF8.GetBytes(string.Join("\r\n", lineas));
}

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Documents.OtTariffs;
using FluentAssertions;
using Xunit;
using Libro = Flit.Admin.Tests.Plataforma.OtTariffXlsxBuilder;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15293 — lector de la plantilla del tarifario OT frente a archivos hostiles o mal diligenciados
/// (security-previa SP-1 a SP-7 y SP-16) y dinero según el contrato §3.3. Sin base de datos.
/// </summary>
public sealed class OtTariffXlsxParserTests
{
    private const string Titulo = "Tarifas Organismo sintetico 2093 (código T1)";

    private static OtTariffParseResult Leer(byte[] xlsx, CancellationToken ct = default) =>
        new OtTariffXlsxParser().Parse(new MemoryStream(xlsx), ct);

    private static OtTariffParseResult LeerFila(params (string Columna, Cell Celda)[] cambios) =>
        Leer(Libro.Libro(Titulo, [Libro.Fila(cambios)]));

    // ── Dinero, §3.3 ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("123000", 123_000)]
    [InlineData("1.23E5", 123_000)]
    [InlineData("122999.99999999999", 123_000)]
    [InlineData("123000.004", 123_000)]
    [InlineData("0", 0)]
    [InlineData("999999999999", 999_999_999_999)]
    public void Dinero_CeldaNumerica_SeLeeConPuntoDecimal(string xml, long esperado)
    {
        var result = LeerFila(("G", Libro.Numero(xml)), ("Q", Libro.Numero(xml)));
        result.Error.Should().BeNull();
        result.Rows.Single().OrganismRightsCop.Should().Be(esperado);
        result.Rows.Single().TotalCop.Should().Be(esperado);
    }

    [Theory]
    [InlineData("123000", 123_000)]
    [InlineData("$ 1.234.567", 1_234_567)]
    [InlineData("1,234,567", 1_234_567)]
    [InlineData("123.000,00", 123_000)]
    [InlineData("123,000.0", 123_000)]
    public void Dinero_CeldaDeTexto_AceptaMilesConUnSoloSeparador(string texto, long esperado)
    {
        var result = LeerFila(("Q", Libro.Texto(texto)));
        result.Error.Should().BeNull();
        result.Rows.Single().TotalCop.Should().Be(esperado);
    }

    [Theory]
    [InlineData("123000.5", "con_centavos")]
    [InlineData("123000.005", "con_centavos")]
    [InlineData("-1", "negativo")]
    [InlineData("1000000000000", "fuera_de_rango")]
    [InlineData("1E300", "fuera_de_rango")]
    public void Dinero_CeldaNumericaInvalida_CeldaInvalidaConSuMotivo(string xml, string motivo)
    {
        EsperarCeldaInvalida(LeerFila(("Q", Libro.Numero(xml))), "Q", motivo);
        EsperarCeldaInvalida(LeerFila(("P", Libro.Numero(xml))), "P", motivo);
    }

    [Theory]
    [InlineData("123.000,50", "no_numerico")]
    [InlineData("12.34", "no_numerico")]
    [InlineData("1.234,567", "no_numerico")]
    [InlineData("1.23.456", "no_numerico")]
    [InlineData("gratis", "no_numerico")]
    [InlineData("-100", "negativo")]
    [InlineData("1000000000000", "fuera_de_rango")]
    [InlineData("99999999999999999999999999999999999", "fuera_de_rango")]
    public void Dinero_TextoInvalido_CeldaInvalidaConSuMotivo(string texto, string motivo) =>
        EsperarCeldaInvalida(LeerFila(("Q", Libro.Texto(texto))), "Q", motivo);

    [Fact]
    public void Dinero_NoAplicaOVacio_EsNulo()
    {
        var result = LeerFila(("G", Libro.Texto("no aplica")), ("H", Libro.Texto(" ")), ("Q", Libro.Texto("")));
        result.Error.Should().BeNull();
        result.Rows.Single().OrganismRightsCop.Should().BeNull();
        result.Rows.Single().MinistryRightsCop.Should().BeNull();
        result.Rows.Single().TotalCop.Should().BeNull();
    }

    // ── Fórmulas y errores de Excel, SP-7 ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("Q")]
    [InlineData("F")]
    [InlineData("A")]
    public void Formula_SinResultadoGuardado_CeldaInvalida(string columna)
    {
        EsperarCeldaInvalida(LeerFila((columna, Libro.Formula(null))), columna, "formula_sin_valor");
        EsperarCeldaInvalida(LeerFila((columna, Libro.Formula(""))), columna, "formula_sin_valor");
    }

    [Fact]
    public void Formula_ConResultado_UsaElValorGuardadoSinEvaluar()
    {
        var result = LeerFila(("Q", Libro.Formula("179000")));
        result.Error.Should().BeNull();
        result.Rows.Single().TotalCop.Should().Be(179_000);
    }

    [Theory]
    [InlineData("Q")]
    [InlineData("G")]
    [InlineData("D")]
    [InlineData("F")]
    public void ErrorDeExcel_EnColumnaUsada_CeldaInvalida(string columna) =>
        EsperarCeldaInvalida(LeerFila((columna, Libro.ErrorExcel("#REF!"))), columna, "error_excel");

    [Theory]
    [InlineData("A")]
    [InlineData("D")]
    [InlineData("F")]
    public void DatoObligatorioVacio_CeldaInvalida(string columna) =>
        EsperarCeldaInvalida(LeerFila((columna, Libro.Texto("  "))), columna, "obligatorio");

    [Fact]
    public void ControlFueraDeLista_CeldaInvalida() =>
        EsperarCeldaInvalida(LeerFila(("S", Libro.Texto("INVENTADO"))), "S", "fuera_de_lista");

    [Fact]
    public void Detalles_Maximo50_ConHojaFilaYColumna()
    {
        var filas = Enumerable.Range(0, 60).Select(_ => Libro.Fila(("Q", Libro.Texto("x"))));
        var result = Leer(Libro.Libro(Titulo, filas), TestContext.Current.CancellationToken);
        result.Error.Should().Be("celda_invalida");
        result.Issues.Should().HaveCount(50);
        result.Issues[0].Should().Be(new OtTariffCellIssue("Tarifas", 5, "Q", "no_numerico"));
    }

    // ── Topes, SP-1 a SP-3 ──────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(800)]
    [InlineData(5000)]
    public async Task SP1_TituloQueDisparaLaExpresionRegular_SeRechazaEnMenosDeUnSegundo(int espacios)
    {
        var ct = TestContext.Current.CancellationToken;
        var xlsx = Libro.Libro("Tarifas" + new string(' ', espacios) + "x", [Libro.Fila()]);
        Leer(Libro.Libro("Tarifas x", [Libro.Fila()]), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido", "calienta el lector");

        var reloj = Stopwatch.StartNew();
        var result = await Task.Run(() => Leer(xlsx), ct).WaitAsync(TimeSpan.FromSeconds(30), ct);
        reloj.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        result.Error.Should().Be("archivo_invalido");
    }

    [Fact]
    public void SP16_TituloDeMasDe200Caracteres_ArchivoInvalido()
    {
        var titulo = "Tarifas " + new string('a', 180) + " 2093 (código T1)";
        titulo.Length.Should().BeGreaterThan(200);
        Leer(Libro.Libro(titulo, [Libro.Fila()]), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    [Fact]
    public void SP16_TextoLargoConEmojiEnElCorte_NoParteElPar()
    {
        var result = LeerFila(("U", Libro.Texto(new string('a', 499) + "\U0001F697 fin")));
        result.Error.Should().BeNull();
        result.Rows.Single().Observation.Should().Be(new string('a', 499));
    }

    [Fact]
    public void LimiteFilas_2000SeAceptan_2001No()
    {
        Leer(Libro.Libro(Titulo, Filas(2_000)), TestContext.Current.CancellationToken).Rows.Should().HaveCount(2_000);
        Leer(Libro.Libro(Titulo, Filas(2_001)), TestContext.Current.CancellationToken).Error.Should().Be("limite_filas");

        static IEnumerable<Cell[]> Filas(int n) =>
            Enumerable.Range(1, n).Select(i => Libro.Fila(("C", Libro.Texto("V" + i))));
    }

    [Fact]
    public void SP3_MasDe10000FilasVacias_ArchivoInvalido() =>
        Leer(Libro.Libro(Titulo, Enumerable.Range(0, 10_001).Select(_ => Array.Empty<Cell>())), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");

    [Fact]
    public void SP3_FilaConMasCeldasDeLasAdmitidas_ArchivoInvalido()
    {
        var ancha = Libro.Fila().Concat(Enumerable.Range(0, 100_000).Select(_ => Libro.Numero("1"))).ToArray();
        Leer(Libro.Libro(Titulo, [ancha]), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    [Fact]
    public void SP3_Cancelacion_DetieneLaLectura()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var leer = () => Leer(Libro.Libro(Titulo, [Libro.Fila()]), cts.Token);
        leer.Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public void SP2_TamanoComprimidoDescomprimidoYEntradas_ArchivoInvalido()
    {
        Leer(new byte[(5 * 1024 * 1024) + 1], TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");

        var valido = Libro.Libro(Titulo, [Libro.Fila()]);
        Leer(Libro.EditarPaquete(valido, zip =>
        {
            using var relleno = zip.CreateEntry("relleno.bin").Open();
            relleno.Write(new byte[(20 * 1024 * 1024) + 1]);
        }), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
        Leer(Libro.EditarPaquete(valido, zip =>
        {
            for (var i = zip.Entries.Count; i < 201; i++)
                zip.CreateEntry($"extra/{i}.bin");
        }), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    // ── Hojas, macros y XML, C-3, SP-5 y SP-6 ───────────────────────────────────────────────────

    [Fact]
    public void C3_DosHojasQueCoincidenConTarifas_ArchivoInvalido()
    {
        Leer(Libro.Libro(Titulo, [Libro.Fila()], hojasExtra: ["TARIFAS "]), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
        Leer(Libro.Libro(Titulo, [Libro.Fila()], hojasExtra: ["Revision"]), TestContext.Current.CancellationToken).Error.Should().BeNull();
    }

    [Fact]
    public void C3_LaHojaSeBuscaSinMayusculasNiEspaciosSobrantes() =>
        Leer(Libro.Libro(Titulo, [Libro.Fila()], sheetName: " TARIFAS "), TestContext.Current.CancellationToken).Rows.Should().ContainSingle();

    [Fact]
    public void SP6_LibroConMacrosRenombrado_ArchivoInvalido()
    {
        var xlsm = Libro.EditarPaquete(Libro.Libro(Titulo, [Libro.Fila()]), zip =>
            Libro.EditarEntrada(zip, "[Content_Types].xml", xml => xml.Replace(
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
                "application/vnd.ms-excel.sheet.macroEnabled.main+xml",
                StringComparison.Ordinal)));
        Leer(xlsm, TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    [Fact]
    public void SP5_DoctypeConEntidadExterna_SeRechazaSinPeticiones()
    {
        using var servidor = new TcpListener(IPAddress.Loopback, 0);
        servidor.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)servidor.LocalEndpoint).Port}/x";
        var hostil = Libro.EditarPaquete(Libro.Libro(Titulo, [Libro.Fila()]), zip =>
        {
            var hoja = zip.Entries.Single(e => e.FullName.Contains("worksheets/", StringComparison.Ordinal)).FullName;
            Libro.EditarEntrada(zip, hoja, xml =>
            {
                var raiz = xml.IndexOf("<x:worksheet", StringComparison.Ordinal);
                raiz.Should().BeGreaterThanOrEqualTo(0);
                return xml.Insert(raiz, $"<!DOCTYPE x [<!ENTITY e SYSTEM \"{url}\">]>")
                    .Replace("Matricula<", "&e;<", StringComparison.Ordinal);
            });
        });

        Leer(hostil, TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
        servidor.Pending().Should().BeFalse("SP-5: no se resuelve la entidad externa");
    }

    [Fact]
    public void SP6_RelacionExterna_NoSeSigue()
    {
        using var servidor = new TcpListener(IPAddress.Loopback, 0);
        servidor.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)servidor.LocalEndpoint).Port}/libro.xlsx";
        var conEnlace = Libro.EditarPaquete(Libro.Libro(Titulo, [Libro.Fila()]), zip =>
            Libro.EditarEntrada(zip, "xl/_rels/workbook.xml.rels", xml => xml.Replace(
                "</Relationships>",
                "<Relationship Id=\"rExt\" TargetMode=\"External\" "
                + "Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLinkPath\" "
                + $"Target=\"{url}\"/></Relationships>",
                StringComparison.Ordinal)));

        Leer(conEnlace, TestContext.Current.CancellationToken).Rows.Should().ContainSingle();
        servidor.Pending().Should().BeFalse("SP-6: las relaciones externas no se siguen");
    }

    // ── Archivos reales del repo ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Barbosa", 40)]
    [InlineData("Envigado", 122)]
    [InlineData("Funza", 125)]
    [InlineData("Guarne", 39)]
    [InlineData("La_Dorada", 87)]
    [InlineData("Medellin", 116)]
    [InlineData("Piedecuesta", 61)]
    [InlineData("Sabaneta", 98)]
    public void ExcelRealDeUnaHoja_SeLeeCompleto(string organismo, int filas)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "cotizacion-tramite")))
            dir = dir.Parent;
        var ruta = Path.Combine(
            dir!.FullName, "docs", "cotizacion-tramite", "tarifas-por-ot", $"Tarifas_{organismo}_2025.xlsx");

        var result = Leer(File.ReadAllBytes(ruta), TestContext.Current.CancellationToken);
        result.Error.Should().BeNull();
        result.Rows.Should().HaveCount(filas);
    }

    private static void EsperarCeldaInvalida(OtTariffParseResult result, string columna, string motivo)
    {
        result.Succeeded.Should().BeFalse();
        result.Error.Should().Be("celda_invalida");
        result.Issues.Should().ContainSingle()
            .Which.Should().Be(new OtTariffCellIssue("Tarifas", 5, columna, motivo));
    }
}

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

    /// <summary>D-4: SUMA y CONTROL los calcula el servidor; lo que traiga el archivo no se lee.</summary>
    [Fact]
    public void SP7_SumaYControlDelArchivo_SeIgnoran_YLosCalculaElServidor()
    {
        var falsos = LeerFila(("Q", Libro.Numero("500000")), ("R", Libro.Numero("1")), ("S", Libro.Texto("OK")));
        falsos.Error.Should().BeNull();
        falsos.Rows.Single().ConceptsSumCop.Should().Be(179_000);
        falsos.Rows.Single().ControlStatus.Should().Be("REVISAR");

        var ilegibles = LeerFila(("R", Libro.ErrorExcel("#REF!")), ("S", Libro.Texto("INVENTADO")));
        ilegibles.Error.Should().BeNull();
        ilegibles.Rows.Single().ControlStatus.Should().Be("OK");
    }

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
    [InlineData(5000)]
    public async Task SP1_TituloQueDisparaLaExpresionRegular_SeRechazaSinQuedarseEnElla(int espacios)
    {
        var ct = TestContext.Current.CancellationToken;
        var xlsx = Libro.Libro("Tarifas" + new string(' ', espacios) + "x", [Libro.Fila()]);

        // Sin el tope de largo ni el de la expresión regular, 5000 espacios tardan minutos: 20 s distingue
        // los dos casos aunque la máquina de CI vaya cargada.
        var result = await Task.Run(() => Leer(xlsx), ct).WaitAsync(TimeSpan.FromSeconds(20), ct);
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

    // ── Paquete hostil: se rechaza antes de que la librería cargue ninguna parte (S-N1 a S-N3) ──

    /// <summary>
    /// Sin la verificación previa, la librería recorre el XML de forma recursiva, desborda la pila y tumba
    /// el proceso de pruebas entero, no solo esta prueba.
    /// </summary>
    [Theory]
    [InlineData("hoja")]
    [InlineData("cadenas")]
    [InlineData("libro")]
    [InlineData("hoja con extension bin")]
    public void SN1_VeinteMilNivelesAnidados_ArchivoInvalido(string parte)
    {
        const int Niveles = 20_000;
        var anidado = string.Concat(Enumerable.Repeat("<x:is>", Niveles))
            + string.Concat(Enumerable.Repeat("</x:is>", Niveles));
        Leer(ConXmlEn(parte, anidado), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    [Theory]
    [InlineData("hoja")]
    [InlineData("cadenas")]
    [InlineData("libro")]
    [InlineData("hoja con extension bin")]
    public void SN3_MasDe300000Elementos_ArchivoInvalido(string parte)
    {
        var elementos = string.Concat(Enumerable.Repeat("<x:t/>", 300_001));
        Leer(ConXmlEn(parte, elementos), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    /// <summary>
    /// Por debajo del tope por parte, pero todo dentro de un valor que la librería carga entero: con
    /// 298 000 elementos en una celda el lector tardaba 16 s.
    /// </summary>
    [Theory]
    [InlineData("hoja", 1_001)]
    [InlineData("cadenas", 1_001)]
    [InlineData("libro", 10_001)]
    public void SN3_ValorDesmesurado_ArchivoInvalido(string parte, int elementos)
    {
        var xml = string.Concat(Enumerable.Repeat("<x:t/>", elementos));
        Leer(ConXmlEn(parte, xml), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    [Theory]
    [InlineData(299_000, true)]
    [InlineData(300_001, false)]
    public void SN3_TopePorParte_FueraDeLasCeldas(int elementos, bool seguro)
    {
        var xlsx = Libro.EditarPaquete(Libro.Libro(Titulo, [Libro.Fila()]), zip =>
        {
            var hoja = zip.Entries.Single(e => e.FullName.Contains("worksheets/", StringComparison.Ordinal)).FullName;
            Libro.EditarEntrada(zip, hoja, s => s.Replace(
                "</x:sheetData>",
                "</x:sheetData><x:extLst>" + string.Concat(Enumerable.Repeat("<x:ext/>", elementos)) + "</x:extLst>",
                StringComparison.Ordinal));
        });
        OtTariffPackageGuard.IsSafe(new MemoryStream(xlsx), TestContext.Current.CancellationToken).Should().Be(seguro);
    }

    [Fact]
    public void SN3_ComentariosEInstruccionesTambienCuentan_ArchivoInvalido()
    {
        var nodos = string.Concat(Enumerable.Repeat("<!----><?a?>", 150_001));
        Leer(ConXmlEn("hoja", nodos), TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    [Fact]
    public void SN3_CancelarDespuesDeRecibirElArchivo_DetieneLaVerificacion()
    {
        using var cts = new CancellationTokenSource();
        var sinHoja = Libro.Libro(Titulo, [Libro.Fila()], sheetName: "Otra");
        using var xlsx = new CancelaAlTerminar(sinHoja, cts);

        var leer = () => new OtTariffXlsxParser().Parse(xlsx, cts.Token);
        leer.Should().Throw<OperationCanceledException>("la verificación del paquete mira el token");
    }

    [Theory]
    [InlineData(new[] { -1L })]
    [InlineData(new[] { -30L * 1024 * 1024, 21L * 1024 * 1024 })]
    public void SN2_TamanoDeclaradoNegativo_NoEvadeElTopeDescomprimido(long[] declarados)
    {
        var xlsx = Libro.EditarPaquete(Libro.Libro(Titulo, [Libro.Fila()]), zip =>
        {
            for (var i = 0; i < declarados.Length; i++)
            {
                using var relleno = zip.CreateEntry($"relleno{i}.bin").Open();
                relleno.Write(new byte[21 * 1024 * 1024]);
            }
        });
        for (var i = 0; i < declarados.Length; i++)
            xlsx = Libro.DeclararTamano(xlsx, $"relleno{i}.bin", declarados[i]);

        xlsx.Length.Should().BeLessThan(200_000, "comprimido es pequeño");
        Leer(xlsx, TestContext.Current.CancellationToken).Error.Should().Be("archivo_invalido");
    }

    [Fact]
    public void SN1_PartesBinariasYXmlNormal_SeSiguenAceptando()
    {
        var xlsx = Libro.EditarPaquete(Libro.Libro(Titulo, [Libro.Fila()]), zip =>
        {
            using (var imagen = zip.CreateEntry("xl/media/image1.png").Open())
                imagen.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]);
            using (var impresora = zip.CreateEntry("xl/printerSettings/printerSettings1.bin").Open())
                impresora.Write([0x48, 0x00, 0x50, 0x00, 0x00, 0x00]);
            zip.CreateEntry("xl/vacia.bin");
        });
        Leer(xlsx, TestContext.Current.CancellationToken).Rows.Should().ContainSingle();
    }

    /// <summary>Inserta el XML en una celda (o en las cadenas o el libro) sin que la librería lo escriba.</summary>
    private static byte[] ConXmlEn(string parte, string xml) =>
        Libro.EditarPaquete(Libro.Libro(Titulo, [Libro.Fila()]), zip =>
        {
            var hoja = zip.Entries.Single(e => e.FullName.Contains("worksheets/", StringComparison.Ordinal)).FullName;
            switch (parte)
            {
                case "hoja":
                    Libro.EditarEntrada(zip, hoja, s => EnLaPrimeraCelda(s, xml));
                    break;
                case "hoja con extension bin":
                    Libro.EditarEntrada(zip, hoja, s => EnLaPrimeraCelda(s, xml));
                    Libro.Renombrar(zip, hoja, hoja.Replace(".xml", ".bin", StringComparison.Ordinal));
                    foreach (var indice in new[] { "[Content_Types].xml", "xl/_rels/workbook.xml.rels" })
                    {
                        Libro.EditarEntrada(zip, indice, s =>
                            s.Replace(Path.GetFileName(hoja), Path.GetFileName(hoja).Replace(".xml", ".bin", StringComparison.Ordinal), StringComparison.Ordinal));
                    }

                    break;
                case "cadenas":
                    Libro.AgregarCadenasCompartidas(zip, $"<x:si>{xml}</x:si>");
                    break;
                case "libro":
                    Libro.EditarEntrada(zip, "xl/workbook.xml", s =>
                        s.Replace("</x:workbook>", $"<x:extLst>{xml}</x:extLst></x:workbook>", StringComparison.Ordinal));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(parte));
            }
        });

    private static string EnLaPrimeraCelda(string hoja, string xml)
    {
        var fin = hoja.IndexOf("</x:c>", StringComparison.Ordinal);
        fin.Should().BeGreaterThan(0);
        return hoja.Insert(fin, xml);
    }

    /// <summary>Cancela cuando el archivo ya se recibió entero, antes de abrirlo.</summary>
    private sealed class CancelaAlTerminar(byte[] contenido, CancellationTokenSource cts) : MemoryStream(contenido)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            var leidos = base.Read(buffer, offset, count);
            if (leidos == 0)
                cts.Cancel();
            return leidos;
        }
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
        var result = Leer(
            Libro.ExcelReal("tarifas-por-ot", $"Tarifas_{organismo}_2025.xlsx"), TestContext.Current.CancellationToken);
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

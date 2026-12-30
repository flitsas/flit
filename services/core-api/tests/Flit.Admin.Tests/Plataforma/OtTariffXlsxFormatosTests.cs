using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Documents.OtTariffs;
using FluentAssertions;
using Xunit;
using Libro = Flit.Admin.Tests.Plataforma.OtTariffXlsxBuilder;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15316 — el lector acepta el Excel de una hoja y el de varias hojas, y lee la hoja de cobros
/// adicionales (contrato §3.1 a §3.6). Sin base de datos.
/// Uso de ejemplo: <c>new OtTariffXlsxParser().Parse(stream).SourceFormat</c> → <c>workbook</c>.
/// </summary>
public sealed class OtTariffXlsxFormatosTests
{
    private static OtTariffParseResult Leer(byte[] xlsx) =>
        new OtTariffXlsxParser().Parse(new MemoryStream(xlsx), TestContext.Current.CancellationToken);

    private static Libro.Hoja Organismo(string marca = "SI") =>
        Libro.HojaOrganismo(Libro.Texto("T1"), Libro.Numero("2083"), Libro.Texto(marca));

    private static OtTariffParseResult LeerCobros(params Cell?[][] cobros) =>
        Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(Libro.Fila()), Libro.HojaCobros(cobros)));

    // ── AC1: los dos formatos ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Barbosa", 40, 37, 3, 0, 0, "SI", 0, 1)]
    [InlineData("Envigado", 122, 122, 0, 0, 0, "POR_CONFIRMAR", 15, 0)]
    [InlineData("Funza", 125, 0, 124, 1, 0, "POR_CONFIRMAR", 41, 0)]
    [InlineData("Guarne", 39, 0, 39, 0, 0, "POR_CONFIRMAR", 8, 0)]
    [InlineData("La_Dorada", 87, 87, 0, 0, 0, "POR_CONFIRMAR", 57, 0)]
    [InlineData("Medellin", 116, 116, 0, 0, 0, "POR_CONFIRMAR", 21, 0)]
    [InlineData("Piedecuesta", 61, 0, 60, 0, 1, "POR_CONFIRMAR", 24, 0)]
    [InlineData("Sabaneta", 98, 0, 98, 0, 0, "SI", 13, 5)]
    public void AC1_ExcelReal_LosDosFormatosDanLasMismasFilas(
        string organismo, int filas, int ok, int sinDesglose, int totalEnCero, int faltaTotal,
        string marca, int otrosServicios, int cobrosQueAplican)
    {
        var una = Leer(Libro.ExcelReal("tarifas-por-ot", $"Tarifas_{organismo}_2025.xlsx"));
        var varias = Leer(Libro.ExcelReal("plantillas", $"Plantilla_Tarifas_{organismo}_2025.xlsx"));

        una.Error.Should().BeNull();
        varias.Error.Should().BeNull();
        una.SourceFormat.Should().Be("single_sheet");
        varias.SourceFormat.Should().Be("workbook");
        varias.Year.Should().Be(una.Year).And.Be(2025);
        varias.OfficeCode.Should().Be(una.OfficeCode).And.NotBeEmpty();
        varias.Title.Should().StartWith("Tarifas ").And.EndWith($" 2025 (código {una.OfficeCode})");

        varias.Rows.Should().HaveCount(filas);
        varias.Rows.Should().BeEquivalentTo(una.Rows, o => o.WithStrictOrdering());
        varias.Rows.CountBy(r => r.ControlStatus).ToDictionary()
            .Should().BeEquivalentTo(new Dictionary<string, int>
            {
                ["OK"] = ok,
                ["SIN DESGLOSE"] = sinDesglose,
                ["TOTAL EN CERO"] = totalEnCero,
                ["FALTA TOTAL"] = faltaTotal,
            }.Where(x => x.Value > 0).ToDictionary());

        una.TaxFlag.Should().BeNull();
        una.Charges.Should().BeNull();
        una.OmittedServiceCount.Should().Be(0);
        varias.TaxFlag.Should().Be(marca);
        varias.OmittedServiceCount.Should().Be(otrosServicios);
        varias.OmittedRetentionCount.Should().Be(1);
        varias.Charges.Should().NotContain(c => c.Concept.StartsWith("Retención", StringComparison.Ordinal));
        varias.Charges!.Count(c => c.Applies == "SI").Should().Be(cobrosQueAplican);
    }

    [Fact]
    public void AC2_ExcelRealDeSabaneta_LeeSusCobros()
    {
        var cobros = Leer(Libro.ExcelReal("plantillas", "Plantilla_Tarifas_Sabaneta_2025.xlsx")).Charges!;

        cobros.Should().HaveCount(6);
        cobros.Where(c => c.Concept == "Derechos municipales")
            .Select(c => (c.VehicleClassCode, c.ValueType, c.AmountCop))
            .Should().Equal(("CARRO", "FIJO", 58_600L), ("MOTO", "FIJO", 45_600L), ("MOTOCARRO", "FIJO", 58_600L));
        cobros.Single(c => c.Concept == "Derechos de facturación").Should().Match<OtTariffParsedCharge>(c =>
            c.Applies == "SI" && c.VehicleClassCode == "TODAS" && c.AmountCop == null && c.Rate == null);
        cobros.Single(c => c.Concept == "Impuesto vehicular").ValueType.Should().Be("SEGUN_LIQUIDACION");
        cobros.Single(c => c.Concept == "Señalización o semaforización").Should().Match<OtTariffParsedCharge>(c =>
            c.Applies == "NO_APLICA" && c.AmountCop == null);
    }

    [Fact]
    public void AC7_PlantillaEnBlanco_PideOrganismo_YConOrganismoNoTraeFilas()
    {
        Leer(Libro.ExcelReal("plantillas", "Plantilla_Tarifas_EN_BLANCO.xlsx")).Error.Should().Be("hoja_organismo_incompleta");

        // Las 200 filas de la plantilla solo traen fórmulas con resultado "": no son datos.
        var fila = Libro.FilaVacia();
        foreach (var columna in new[] { 1, 5, 17, 18 })
            fila[columna] = Libro.FormulaTexto("");
        var result = Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(fila), Libro.HojaCobros()));
        result.Error.Should().BeNull();
        result.Rows.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, "2083")]
    [InlineData("T1", null)]
    [InlineData("T1", "20A3")]
    [InlineData("T1", "2083.5")]
    public void SP8_OrganismoSinCodigoOSinAnio_NoRecurreAlTituloDeTarifas(string? codigo, string? anio)
    {
        var tarifas = Libro.HojaTarifas(Libro.Fila());
        tarifas = tarifas with { Filas = [(1, [Libro.Texto("Tarifas X 2083 (código T1)")]), .. tarifas.Filas.Skip(1)] };
        Leer(Libro.VariasHojas(
                Libro.HojaOrganismo(
                    codigo is null ? null : Libro.Texto(codigo),
                    anio is null ? null : Libro.Texto(anio),
                    Libro.Texto("SI")),
                tarifas))
            .Error.Should().Be("hoja_organismo_incompleta");
    }

    [Fact]
    public void AC1_CodigoYAnio_AdmitenNumeroOTexto_YLasEtiquetasNoDependenDeLaFila()
    {
        var organismo = Libro.HojaOrganismo(Libro.Numero("5631000"), Libro.Texto(" 2083 "), Libro.Texto("no"));
        organismo = organismo with
        {
            Nombre = " ORGANISMO ",
            Filas = organismo.Filas.Select((f, i) => ((uint)(i * 3) + 2, f.Celdas)).ToList(),
        };
        var result = Leer(Libro.VariasHojas(Libro.HojaTarifas(Libro.Fila()), organismo));
        result.Error.Should().BeNull();
        (result.OfficeCode, result.Year, result.TaxFlag).Should().Be(("5631000", (short)2083, "NO"));
        result.Title.Should().Be("Tarifas Organismo sintetico 2083 (código 5631000)");
    }

    [Fact]
    public void SP16_NombreDeOrganismoLargo_ElTituloCabeEn200YConservaElCodigo()
    {
        var titulo = Leer(Libro.VariasHojas(
            Libro.HojaOrganismo(Libro.Texto("T1"), Libro.Numero("2083"), null, new string('a', 400)),
            Libro.HojaTarifas(Libro.Fila()))).Title;
        titulo.Length.Should().BeLessThanOrEqualTo(200);
        titulo.Should().EndWith(" 2083 (código T1)");
    }

    [Theory]
    [InlineData("SI", "SI")]
    [InlineData("No", "NO")]
    [InlineData("por confirmar", "POR_CONFIRMAR")]
    [InlineData("", "POR_CONFIRMAR")]
    public void AC4_MarcaDeImpuestoDelArchivo(string celda, string esperada) =>
        Leer(Libro.VariasHojas(Organismo(celda), Libro.HojaTarifas(Libro.Fila()))).TaxFlag.Should().Be(esperada);

    [Fact]
    public void AC7_MarcaDeImpuestoFueraDeLista_CeldaInvalida()
    {
        var result = Leer(Libro.VariasHojas(Organismo("quizas"), Libro.HojaTarifas(Libro.Fila())));
        result.Error.Should().Be("celda_invalida");
        result.Issues.Should().Equal(new OtTariffCellIssue("Organismo", 10, "B", "fuera_de_lista"));
    }

    [Fact]
    public void AC7_VariasHojasSinTarifasOSinSus21Columnas_ArchivoInvalido()
    {
        Leer(Libro.VariasHojas(Organismo(), Libro.HojaCobros())).Error.Should().Be("archivo_invalido");
        var sinEncabezado = Libro.HojaTarifas(Libro.Fila());
        sinEncabezado.Filas[1].Celdas[20] = null;
        Leer(Libro.VariasHojas(Organismo(), sinEncabezado)).Error.Should().Be("archivo_invalido");
    }

    [Theory]
    [InlineData("ORGANISMO")]
    [InlineData("cobros  adicionales")]
    [InlineData("Otros Servicios ")]
    public void C3_DosHojasConElMismoNombreUsado_ArchivoInvalido(string repetida) =>
        Leer(Libro.VariasHojas(
                Organismo(), Libro.HojaTarifas(Libro.Fila()), Libro.HojaCobros(), Libro.HojaOtrosServicios(),
                new Libro.Hoja(repetida, [])))
            .Error.Should().Be("archivo_invalido");

    // ── Reglas de fila, §3.2 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void ConVariante_ElTipoEsSiempreVariante_YSinElLaFormulaVaciaSeRechaza()
    {
        Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(
                Libro.Fila(("C", Libro.Texto("Servicio público")), ("F", Libro.Texto("MATRICULA_NUEVA"))))))
            .Rows.Single().FlitTypeRaw.Should().Be("VARIANTE");

        var sinCalcular = Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(Libro.Fila(("F", Libro.FormulaTexto(""))))));
        sinCalcular.Issues.Should().Equal(new OtTariffCellIssue("Tarifas", 5, "F", "formula_sin_valor"));
    }

    [Fact]
    public void NombreDeTramiteNoValido_NoSeGuarda_YLosConceptosVaciosSeCuentan()
    {
        var result = Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(
            Libro.Fila(("B", Libro.Texto("CÓDIGO NO VÁLIDO")), ("G", Libro.Texto("")), ("J", Libro.Texto(" "))))));
        result.Error.Should().BeNull();
        result.Rows.Single().ProcedureName.Should().BeNull();
        result.EmptyConceptCount.Should().Be(2);
    }

    [Theory]
    [InlineData("179002", "OK")]
    [InlineData("178998", "OK")]
    [InlineData("179003", "REVISAR")]
    [InlineData("178997", "REVISAR")]
    [InlineData("0", "TOTAL EN CERO")]
    [InlineData("", "FALTA TOTAL")]
    public void AC6_Control_ToleraDosPesos(string total, string control)
    {
        var fila = Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(Libro.Fila(("Q", Libro.Texto(total)))))).Rows.Single();
        fila.ControlStatus.Should().Be(control);
        fila.ConceptsSumCop.Should().Be(179_000);
    }

    [Fact]
    public void AC6_SinConceptos_SinDesglose_YSumaCero()
    {
        var fila = Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(Libro.Fila(
            ("G", Libro.Texto("NO APLICA")), ("H", Libro.Texto("NO APLICA")), ("I", Libro.Texto("NO APLICA")))))).Rows.Single();
        (fila.ControlStatus, fila.ConceptsSumCop).Should().Be(("SIN DESGLOSE", 0L));
    }

    // ── Cobros adicionales, §2.4 y §3.6 ─────────────────────────────────────────────────────────

    [Fact]
    public void AC2_Cobros_TiposDeValorYValoresAusentes()
    {
        var cobros = LeerCobros(
            Libro.Cobro("Retención en la fuente", "SI", "Traspaso", "TODAS", "cualquiera", Libro.Texto("x")),
            Libro.Cobro("  Señalización  vial ", "Sí", "Traspaso", "todas", "POR AÑO", Libro.Numero("38800"), " nota "),
            Libro.Cobro("Avalúo", "SI", "", "CARRO", "Porcentaje del avalúo", Libro.Numero("1.4999999999999999E-2")),
            Libro.Cobro("Impuesto", "POR CONFIRMAR", "", "", "SEGÚN LIQUIDACIÓN", null),
            Libro.Cobro("Papelería", "NO APLICA", "", "TODAS", "FIJO", Libro.Numero("0")),
            Libro.Cobro("Facturación", "SI", "", "TODAS", "FIJO", null)).Charges!;

        cobros.Select(c => (c.Concept, c.Applies, c.ProceduresText, c.VehicleClassCode, c.ValueType, c.AmountCop, c.Rate, c.Observation))
            .Should().Equal(
                ("Señalización vial", "SI", "Traspaso", "TODAS", "POR_ANIO", 38_800L, null, "nota"),
                ("Avalúo", "SI", "", "CARRO", "PORCENTAJE_AVALUO", null, 0.015m, null),
                ("Impuesto", "POR_CONFIRMAR", "", "TODAS", "SEGUN_LIQUIDACION", null, null, null),
                ("Papelería", "NO_APLICA", "", "TODAS", "FIJO", null, null, null),
                ("Facturación", "SI", "", "TODAS", "FIJO", null, null, null));
    }

    [Theory]
    [InlineData("B", "quizas", "fuera_de_lista")]
    [InlineData("B", "", "obligatorio")]
    [InlineData("A", "", "obligatorio")]
    [InlineData("E", "GRATIS", "fuera_de_lista")]
    [InlineData("E", "", "obligatorio")]
    [InlineData("F", "gratis", "no_numerico")]
    [InlineData("F", "-5", "negativo")]
    public void AC7_CobroConCeldaInvalida_DiceHojaFilaYColumna(string columna, string valor, string motivo)
    {
        var fila = Libro.Cobro("Papelería", "SI", "", "TODAS", "FIJO", Libro.Numero("5000"));
        fila[columna[0] - 'A'] = Libro.Texto(valor);
        var result = LeerCobros(fila);
        result.Error.Should().Be("celda_invalida");
        result.Issues.Should().Equal(new OtTariffCellIssue("Cobros adicionales", 5, columna, motivo));
    }

    [Theory]
    [InlineData("PORCENTAJE DEL AVALÚO", "5000", "fuera_de_rango")]
    [InlineData("PORCENTAJE DEL AVALÚO", "-0.01", "negativo")]
    [InlineData("SEGÚN LIQUIDACIÓN", "5000", "fuera_de_lista")]
    [InlineData("FIJO", "5000.5", "con_centavos")]
    [InlineData("POR AÑO", "1000000000000", "fuera_de_rango")]
    public void AC7_ValorNoValidoParaSuTipo_CeldaInvalida(string tipo, string valor, string motivo) =>
        LeerCobros(Libro.Cobro("Papelería", "SI", "", "TODAS", tipo, Libro.Numero(valor)))
            .Issues.Should().Equal(new OtTariffCellIssue("Cobros adicionales", 5, "F", motivo));

    [Fact]
    public void AC7_HojaDeCobrosConOtrosEncabezados_NoSeLeeMal()
    {
        var hoja = Libro.HojaCobros(Libro.Cobro("Papelería", "SI", "", "TODAS", "FIJO", Libro.Numero("5000")));
        hoja.Filas[1].Celdas[5] = Libro.Texto("PRECIO");
        Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas(Libro.Fila()), hoja))
            .Issues.Should().Equal(new OtTariffCellIssue("Cobros adicionales", 4, "F", "fuera_de_lista"));
    }

    [Fact]
    public void AC7_TextosDelCobroPorEncimaDelLargo_SeRechazanLosQueLoIdentifican()
    {
        LeerCobros(Libro.Cobro(new string('a', 121), "SI", "", "TODAS", "FIJO", null))
            .Issues.Single().Reason.Should().Be("fuera_de_rango");
        LeerCobros(Libro.Cobro("Papelería", "SI", new string('b', 301), "TODAS", "FIJO", null))
            .Issues.Single().Column.Should().Be("C");
        LeerCobros(Libro.Cobro("Papelería", "SI", "", "TODAS", "FIJO", null, new string('c', 499) + "\U0001F697"))
            .Charges!.Single().Observation.Should().Be(new string('c', 499));
    }

    [Fact]
    public void SP4_200CobrosSeAceptan_201No()
    {
        LeerCobros(Cobros(200)).Charges.Should().HaveCount(200);
        LeerCobros(Cobros(201)).Error.Should().Be("limite_cobros");

        static Cell?[][] Cobros(int n) => Enumerable.Range(1, n)
            .Select(i => Libro.Cobro("Cobro " + i, "SI", "", "TODAS", "FIJO", Libro.Numero("1"))).ToArray();
    }

    [Fact]
    public void SP3_ElTopeDeFilasEsCompartidoEntreHojas()
    {
        static Libro.Hoja Otros(int n) => Libro.HojaOtrosServicios(Enumerable.Repeat<Cell?[]>([], n).ToArray());

        Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas([Libro.Fila(), .. Vacias(4_900)]), Otros(4_900)))
            .Error.Should().BeNull();
        Leer(Libro.VariasHojas(Organismo(), Libro.HojaTarifas([Libro.Fila(), .. Vacias(5_000)]), Otros(5_000)))
            .Error.Should().Be("archivo_invalido");

        static IEnumerable<Cell[]> Vacias(int n) => Enumerable.Repeat(Array.Empty<Cell>(), n);
    }
}

using System.Diagnostics;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.InformeGerencial;

/// <summary>
/// HU #14984 — informe gerencial en PDF, sin base de datos: <see cref="InformeGerencialConstructor"/> redacta (función pura) y
/// <see cref="InformeGerencialPdfGenerador"/> dibuja. Los datos de ejemplo toman como referencia las cifras de QA del prototipo.
/// Con <c>INFORME_GERENCIAL_MUESTRA=/ruta/carpeta</c> deja los PDF de ejemplo en esa carpeta para revisarlos a ojo.
/// </summary>
public sealed class InformeGerencialPdfTests
{
    private static readonly byte[] PdfMagic = [0x25, 0x50, 0x44, 0x46];
    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];
    private static readonly DateTimeOffset Generado = new(2026, 12, 1, 14, 30, 0, TimeSpan.Zero); // 9:30 en Colombia

    private static EnlaceReporte Bandeja(string k, string v) => new("bandeja", "/bandeja", new Dictionary<string, string> { [k] = v });

    internal static InformeGerencialDatos Ejemplo(ConjuntoPlantillas conjunto = ConjuntoPlantillas.Flit)
    {
        var serie = new[] { 598, 642, 611, 700, 655, 690, 640, 702, 660, 640, 665, 812 }
            .Select((n, i) => new MesInfraccion($"{(i < 1 ? 2025 : 2026)}-{(i < 1 ? 12 : i):00}", n, n * 610_000m)).ToList();
        return new InformeGerencialDatos(
            "Renting Colombia SAS", "NIT 900123456-7", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), Generado, conjunto,
            new Kpis(4_012_000_000m, 5_975, 18, 11, 0.6207m, 4, 9_800_000m, 421, 288_100_000m, new DateOnly(2026, 12, 22)),
            new Dinero(new DateOnly(2026, 12, 1), [], new Monto(4_791, 3_400_000_000m), new Monto(1_183, 630_900_000m), new Monto(137, 126_000_000m),
                new DineroDescuento(new MontoConAhorro(800, 300_000_000m, 150_000_000m), new MontoConAhorro(323, 548_000_000m, 137_000_000m)),
                [
                    new DineroOrganismo(Guid.NewGuid(), "SECRETARIA DISTRITAL DE MOVILIDAD DE BOGOTA", 1_310, 920_000_000m, 800_000_000m),
                    new DineroOrganismo(Guid.NewGuid(), "SECRETARIA DE MOVILIDAD DE CALI", 640, 438_000_000m, 400_000_000m),
                    new DineroOrganismo(null, "Sin organismo identificado", 588, 396_000_000m, 300_000_000m),
                    new DineroOrganismo(Guid.NewGuid(), "SECRETARIA DE MOVILIDAD DE ITAGUI", 210, 155_000_000m, 150_000_000m),
                ],
                new DineroPagado(0, 0, 0, 0, 0), new DineroFrentes(new Monto(162, 110_700_000m), new Monto(5_344, 3_700_000_000m), new Monto(0, 0), new Monto(5_329, 3_700_000_000m), new Monto(3_381, 2_400_000_000m), new Monto(595, 371_800_000m), new Monto(137, 126_000_000m)),
                0, []),
            new Operacion(new DateOnly(2026, 12, 1), true, new ResumenOperacion(5_975, 4_012_000_000m, 4_542, 812, 1_328), new GestionOperacion([], 0.5m),
                new VehiculosOperacion(258, 0.31m, []), [], new EvitablesOperacion(new Cifra(434, 542_800_000m), new Cifra(392, 245_900_000m)),
                [new("2026-12", 36, 6, 26_000_000m), new("2027-01", 77, 15, 58_000_000m), new("2027-02", 73, 5, 47_000_000m), new("2027-03", 101, 4, 66_000_000m), new("2027-04", 130, 7, 86_000_000m), new("2027-05", 230, 11, 151_000_000m)], [], []),
            new ReporteDp(0.6207m, 9_800_000m, 18, 11, 4, 29,
                [
                    new FilaDp("bog", "SECRETARIA DISTRITAL DE MOVILIDAD DE BOGOTA", 14, 7, 4, 3, 19m, 0.6364m),
                    new FilaDp("med", "SECRETARIA DE MOVILIDAD DE MEDELLIN", 9, 5, 2, 2, 12m, 0.7143m),
                    new FilaDp("cal", "SECRETARIA DE MOVILIDAD DE CALI", 6, 1, 2, 3, 27m, 0.3333m),
                ], [], [], [], 0, [], [], 0, null),
            [
                new Hallazgo("cobroCoactivo", "alerta", 137, "cantidad", "comparendos están en cobro coactivo", "$ 126 M con riesgo de embargo.", 126_000_000m, Bandeja("cobroCoactivo", "true")),
                new Hallazgo("plazosProximoMes", "alerta", 92, "cantidad", "cumplen plazo legal en enero de 2027", "77 caducan y 15 prescriben · $ 58 M. Ahí se puede pedir que no se cobren.", 58_000_000m, null),
                new Hallazgo("autoridadPrincipal", "info", 23, "porcentaje", "de la deuda está en Bogotá", "$ 920 M en 1.310 comparendos ante la Secretaría Distrital de Movilidad.", 920_000_000m, null),
                new Hallazgo("concentracion", "info", 31, "porcentaje", "de la deuda está en el 10 % de los vehículos", "258 vehículos tienen tres o más pendientes.", null, null),
                new Hallazgo("evitables", "info", 826, "cantidad", "comparendos se podían evitar", "SOAT y técnico-mecánica vencidos: $ 788 M.", 788_700_000m, null),
                new Hallazgo("tendencia", "alerta", 24, "porcentaje", "más infracciones en noviembre", "812 frente a un promedio de 655 en agosto, septiembre y octubre.", null, null),
            ],
            new CarteraGerente(5_975, 4_542, new ParteCartera(4_243, 2_850_000_000m, 0.71m, null), new ParteCartera(826, 788_700_000m, 0.138m, null),
                new ParteCartera(137, 126_000_000m, null, null), 880_000m, Generado),
            serie,
            new OperacionGerente(
                [
                    new InfraccionFrecuente("C29", "Velocidad superior a la máxima permitida", 3_414, 2_100_000_000m),
                    new InfraccionFrecuente("D02", "Conducir sin SOAT vigente", 434, 542_800_000m),
                    new InfraccionFrecuente("C14", "Transitar por sitios u horas prohibidas", 848, 524_900_000m),
                    new InfraccionFrecuente("C35", "Sin revisión técnico-mecánica", 392, 245_900_000m),
                ], 0.31m, new Cifra(891, 656_200_000m), new HoraDia([], 312)),
            new DpGerente(29, 12, [new("bog", 11, 5), new("med", 7, 6), new("cal", 3, 1)],
                [
                    new TipologiaAlegada("DCI", "Caducidad", 12, 7_400_000m, 9, 3, 0.75m),
                    new TipologiaAlegada("DBN", "Falta de notificación", 9, 5_100_000m, 5, 4, 0.5556m),
                    new TipologiaAlegada("DPR", "Prescripción", 5, 2_900_000m, 3, 2, 0.6m),
                ], new EdadRadicar(334m, [])),
            new VehiculosGerente(
                [new("GZL987", 33, 2, 31_500_000m), new("LLX518", 23, 1, 15_500_000m), new("IXN714", 11, 2, 14_400_000m), new("KTP221", 9, 1, 8_100_000m)], 4_542, 1));
    }

    private static InformeGerencialDatos Vacio() =>
        Ejemplo() with
        {
            Kpis = new Kpis(0, 0, 0, 0, null, 0, 0, 0, 0, new DateOnly(2026, 12, 22)),
            Cartera = Ejemplo().Cartera with { Pendientes = 0, Vehiculos = 0 },
            Dinero = Ejemplo().Dinero with { Organismos = [] },
            Operacion = Ejemplo().Operacion with { Resumen = new ResumenOperacion(0, 0, 0, 0, 0), Calendario = [new("2026-12", 0, 0), new("2027-01", 0, 0)] },
            Dp = Ejemplo().Dp with { PorOrganismo = [], Enviados = 0, TasaExito = null },
            Hallazgos = [],
            Serie = [new MesInfraccion("2026-11", 0, 0)],
            OperacionGerente = Ejemplo().OperacionGerente with { InfraccionesCostosas = [] },
            DpGerente = new DpGerente(0, 0, [], [], new EdadRadicar(null, [])),
            Vehiculos = new VehiculosGerente([], 0, 1),
        };

    private static int Paginas(byte[] pdf) => Regex.Count(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page(?![A-Za-z])");

    internal static string? Pdftotext(byte[] pdf)
    {
        var exe = PdftotextRutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null; // Solo local: en CI el texto se verifica con Construir().
        var dir = Directory.CreateTempSubdirectory("informe-gerencial-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            using var p = Process.Start(new ProcessStartInfo(exe, [archivo, "-"]) { RedirectStandardOutput = true })!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return texto;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static byte[] Generar(InformeGerencialDatos d, string? muestra = null)
    {
        var pdf = new InformeGerencialPdfGenerador().Generar(InformeGerencialConstructor.Construir(d));
        if (muestra is not null && Environment.GetEnvironmentVariable("INFORME_GERENCIAL_MUESTRA") is { Length: > 0 } carpeta)
            File.WriteAllBytes(Path.Combine(carpeta, muestra), pdf);
        return pdf;
    }

    [Fact]
    public void Portada_FraseYOchoIndicadores_ConLasCifrasDeLaPantalla()
    {
        var c = InformeGerencialConstructor.Construir(Ejemplo());

        c.Frase.Should().Be("A hoy, Renting Colombia SAS tiene 5.975 comparendos pendientes en 4.542 vehículos, con una deuda sin pagar de $ 4 mil M. "
            + "En noviembre de 2026 ocurrieron 812 infracciones. En el periodo, el 62 % de los derechos de petición respondidos salió favorable.");
        c.Indicadores.Should().HaveCount(8);
        c.Indicadores.Select(i => (i.Etiqueta, i.Valor)).Should().Equal(
            ("Deuda sin pagar", "$ 4 mil M"), ("Promedio por vehículo", "$ 880.000"), ("En cobro coactivo", "137"), ("Ahorro en el periodo", "$ 9,8 M"),
            ("Nuevos en 30 días", "812"), ("Detectados por cámara", "71 %"), ("Evitables", "826"), ("Vehículos reincidentes", "258"));
        c.Indicadores[0].Nota.Should().Be("$ 3,4 mil M se puede cobrar");
        c.Alcance.Should().Be("Renting Colombia SAS · NIT 900123456-7 · 1 al 30 de noviembre de 2026");
        c.Generado.Should().Be("01/12/2026 09:30");
    }

    [Fact]
    public void Hallazgos_SalenTalCual_ConLaCifraEnSuUnidad()
    {
        var c = InformeGerencialConstructor.Construir(Ejemplo());

        c.Hallazgos.Select(h => h.Cifra).Should().Equal("137", "92", "23 %", "31 %", "826", "+24 %");
        c.Hallazgos[0].Titulo.Should().Be("comparendos están en cobro coactivo");
        c.Hallazgos[0].Alerta.Should().BeTrue();
        c.Hallazgos[2].Alerta.Should().BeFalse();
        c.LecturaSerie.Should().StartWith("+24 % más infracciones en noviembre.");
    }

    [Fact]
    public void GraficasYTablas_OrdenadasYConLaBaseDicha()
    {
        var c = InformeGerencialConstructor.Construir(Ejemplo());

        c.Serie.Should().HaveCount(12);
        c.Serie[^1].Should().Be(new ColumnaMes("Nov 26", 812, true));
        c.Serie.Take(11).Should().OnlyContain(m => !m.Destacada);
        c.Organismos[0].Etiqueta.Should().Be("Secretaria Distrital de Movilidad de Bogota");
        c.Organismos[0].Proporcion.Should().Be(1);
        c.Organismos[0].Texto.Should().Be("$ 920 M · 1.310 comparendos");
        c.Calendario.Should().HaveCount(6);
        c.LecturaCalendario.Should().Be("695 comparendos caducan o prescriben en los próximos seis meses por $ 434 M: ahí se puede pedir que no se cobren.");
        c.Calendario[1].Should().Be(new MesLegal("Ene 27", 77, 15, 92m / 241m, 58_000_000m));
        c.Juridica.Filas[0].Should().Equal("Secretaria Distrital de Movilidad de Bogota", "14", "7", "64 %", "5 de 11", "19");
        c.LecturaJuridica.Should().Be("En el periodo: 29 derechos de petición enviados, con una tasa de éxito de 62 %. 12 de 29 respondidos llegaron en término. "
            + "En promedio se radican 11 meses después de la infracción.");
        c.Tipologias.Filas[0].Should().Equal("Caducidad (DCI)", "12", "$ 7,4 M", "9", "75 %");
        c.Placas.Filas[0].Should().Equal("GZL987", "33", "2", "$ 31,5 M");
        c.Infracciones.Filas[0].Should().Equal("C29 · Velocidad superior a la máxima permitida", "3.414", "$ 2,1 mil M");
    }

    [Fact]
    public void Plural_YUnSoloComparendo()
    {
        var d = Ejemplo();
        d = d with { Cartera = d.Cartera with { Pendientes = 1, Vehiculos = 1 }, Kpis = d.Kpis with { DeudaActivaTotal = 604_000m, TasaExitoDp = null }, Operacion = d.Operacion with { Resumen = new ResumenOperacion(1, 604_000m, 1, 0, 1) }, Serie = [new MesInfraccion("2026-11", 1, 604_000m)] };

        InformeGerencialConstructor.Construir(d).Frase.Should().Be("A hoy, Renting Colombia SAS tiene 1 comparendo pendiente en 1 vehículo, con una deuda sin pagar de $ 604.000. En noviembre de 2026 ocurrió 1 infracción.");
        InformeGerencialConstructor.Construir(d).Indicadores[4].Nota.Should().Be("1 resuelto en 30 días");
    }

    [Theory]
    [InlineData(999_950_000, "$ 1 mil M")]
    [InlineData(960_000_000, "$ 960 M")]
    [InlineData(126_200_000, "$ 126,2 M")]
    [InlineData(880_000, "$ 880.000")]
    [InlineData(0, "$ 0")]
    public void Pesos_ComoLaPantalla(decimal valor, string esperado) => InformeFormato.Pesos(valor).Should().Be(esperado);

    [Fact]
    public void Generar_Flit_CartaConTresPaginasYElPieEnCadaUna()
    {
        var pdf = Generar(Ejemplo(), "informe-gerencial-flit.pdf");

        pdf.Take(4).Should().Equal(PdfMagic);
        Paginas(pdf).Should().BeGreaterThanOrEqualTo(3);
        System.Text.Encoding.Latin1.GetString(pdf).Should().Contain("612 792", "carta mide 612 × 792 puntos");
        if (Pdftotext(pdf) is { } texto)
        {
            texto.Should().Contain("Informe gerencial de comparendos").And.Contain("Lo que hay que saber").And.Contain("comparendos están en cobro coactivo")
                .And.Contain("Cómo evoluciona").And.Contain("Dónde está la deuda").And.Contain("Calendario legal").And.Contain("Gestión jurídica")
                .And.Contain("Tipologías alegadas").And.Contain("Derechos de petición radicados en el periodo, por tipología alegada").And.Contain("Placas con más deuda").And.Contain("Infracciones más costosas").And.Contain("GZL987");
            texto.Should().Contain($"Página 1 de {Paginas(pdf)}").And.Contain($"Página {Paginas(pdf)} de {Paginas(pdf)}");
            texto.Should().Contain("Generado el 01/12/2026 09:30 · Página 1 de");
        }
    }

    [Fact]
    public void Generar_Renting_EnA4ConSuMembrete()
    {
        var pdf = Generar(Ejemplo(ConjuntoPlantillas.Renting), "informe-gerencial-renting.pdf");

        pdf.Take(4).Should().Equal(PdfMagic);
        System.Text.Encoding.Latin1.GetString(pdf).Should().MatchRegex(@"/MediaBox\s*\[\s*0\s+0\s+595(\.\d+)?\s+842(\.\d+)?", "A4 mide 595 × 842 puntos");
        if (Pdftotext(pdf) is { } texto)
            texto.Should().NotContain("FLIT");
    }

    [Fact]
    public void Generar_SinDatos_CadaSeccionLoDiceConUnaFrase()
    {
        var c = InformeGerencialConstructor.Construir(Vacio());
        c.Frase.Should().Be("A hoy, Renting Colombia SAS no tiene comparendos pendientes.");
        c.Serie.Should().BeEmpty();
        c.Calendario.Should().BeEmpty();

        var pdf = Generar(Vacio(), "informe-gerencial-vacio.pdf");

        pdf.Take(4).Should().Equal(PdfMagic);
        if (Pdftotext(pdf) is { } texto)
        {
            foreach (var frase in new[]
            {
                InformeGerencialConstructor.SinHallazgos, InformeGerencialConstructor.SinSerie, InformeGerencialConstructor.SinOrganismos, InformeGerencialConstructor.SinCalendario,
                InformeGerencialConstructor.SinJuridica, InformeGerencialConstructor.SinTipologias, InformeGerencialConstructor.SinPlacas, InformeGerencialConstructor.SinInfracciones,
            })
                Regex.Replace(texto, @"\s+", " ").Should().Contain(frase);
        }
    }

    /// <summary>Repaso de calidad: nombres muy largos, todas las tablas al tope de filas, textos largos y sin NIT.</summary>
    internal static InformeGerencialDatos Estres()
    {
        const string largo = "SECRETARIA DE TRANSITO Y TRANSPORTE DEL MUNICIPIO DE SAN JOSE DE CUCUTA NORTE DE SANTANDER";
        var d = Ejemplo();
        return d with
        {
            Empresa = "Compañía Colombiana de Arrendamiento Operativo de Vehículos y Flotas Empresariales S.A.S.",
            Nit = null,
            Dinero = d.Dinero with { Organismos = Enumerable.Range(1, 10).Select(i => new DineroOrganismo(Guid.NewGuid(), $"{largo} {i}", 100 * i, 10_000_000m * i, 0)).ToList() },
            Dp = d.Dp with { PorOrganismo = Enumerable.Range(1, 14).Select(i => new FilaDp($"o{i}", $"{largo} {i}", 20 - i, 5, 3, 2, 18.5m, 0.5m)).ToList() },
            DpGerente = d.DpGerente with { Tipologias = Enumerable.Range(1, 14).Select(i => new TipologiaAlegada($"T{i:00}", "Indebida notificación del comparendo por correo certificado sin constancia de entrega", 10, 1_000_000m * i, 5, 5, 0.5m)).ToList() },
            Vehiculos = new VehiculosGerente(Enumerable.Range(1, 20).Select(i => new PlacaValor($"ABC{i:000}", 40 - i, 3, 50_000_000m - (i * 1_000_000m))).ToList(), 20, 1),
            OperacionGerente = d.OperacionGerente with { InfraccionesCostosas = Enumerable.Range(1, 12).Select(i => new InfraccionFrecuente($"C{i:00}", "Conducir un vehículo a velocidad superior a la máxima permitida en zonas escolares, residenciales u hospitalarias", 100 * i, 1_000_000_000m / i)).ToList() },
            Hallazgos = d.Hallazgos.Select(h => h with { Detalle = h.Detalle + " " + h.Detalle + " " + h.Detalle }).ToList(),
        };
    }

    [Fact]
    public void Generar_Estres_NombresLargosYTablasAlTope_SinNit()
    {
        var c = InformeGerencialConstructor.Construir(Estres());
        c.Alcance.Should().NotContain("NIT").And.EndWith("1 al 30 de noviembre de 2026");
        c.Organismos.Should().HaveCount(InformeGerencialConstructor.TopeOrganismos);
        new[] { c.Juridica, c.Tipologias, c.Placas, c.Infracciones }.Should().OnlyContain(t => t.Filas.Count == InformeGerencialConstructor.TopeFilas);

        var pdf = Generar(Estres(), "informe-gerencial-estres.pdf");

        pdf.Take(4).Should().Equal(PdfMagic);
        if (Pdftotext(pdf) is { } texto)
            texto.Should().Contain($"Página {Paginas(pdf)} de {Paginas(pdf)}").And.Contain("ABC010").And.NotContain("ABC011");
    }

    [Fact]
    public void Calendario_SinModuloDeReportes_NoDiceValor()
    {
        var d = Ejemplo();
        d = d with { Operacion = d.Operacion with { Calendario = [new("2026-12", 36, 6), new("2027-01", 77, 15)] } };

        var c = InformeGerencialConstructor.Construir(d);

        c.LecturaCalendario.Should().Be("134 comparendos caducan o prescriben en los próximos seis meses: ahí se puede pedir que no se cobren.");
        c.Calendario.Should().OnlyContain(m => m.Valor == null);
    }

    [Fact]
    public void Juridica_UnoATiempo_ConcuerdaElVerbo()
    {
        var d = Ejemplo();
        d = d with { DpGerente = d.DpGerente with { Respondidos = 1, ATiempo = 1 } };

        InformeGerencialConstructor.Construir(d).LecturaJuridica.Should().Contain("1 de 1 respondido llegó en término.");
    }

    [Theory]
    [InlineData("Renting Colombia S.A.S.", "informe-gerencial-renting-colombia-s-a-s-2026-11-01-2026-11-30.pdf")]
    [InlineData("Logística Ñandú & Cía", "informe-gerencial-logistica-nandu-cia-2026-11-01-2026-11-30.pdf")]
    [InlineData("../../etc/passwd", "informe-gerencial-etc-passwd-2026-11-01-2026-11-30.pdf")]
    [InlineData("", "informe-gerencial-empresa-2026-11-01-2026-11-30.pdf")]
    public void NombreArchivo_Seguro(string empresa, string esperado) =>
        InformeGerencialServicio.NombreArchivo(empresa, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)).Should().Be(esperado);
}

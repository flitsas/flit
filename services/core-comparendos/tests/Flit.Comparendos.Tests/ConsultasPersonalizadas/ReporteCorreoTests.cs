using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.ConsultasPersonalizadas;

/// <summary>Frente 7 — la tabla del correo, el texto sugerido (reglas fijas, sin IA) y las reglas de la programación ampliada.</summary>
public sealed class ReporteCorreoTests
{
    private static ComparendoQueryRow Fila(string numero, string placa, decimal valor, DateOnly ingreso, string? etapa = null, DateOnly? cambio = null,
        string ventana = "SinDescuento", bool pagado = false, string? ultimoCambio = null, bool fotomulta = true) =>
        new(Guid.NewGuid(), numero, placa, null, null, null, null, null, null, fotomulta, null, null, null, "Medellín", "Antioquia", "Medellín",
            new DateOnly(2026, 9, 28), new DateOnly(2026, 10, 1), ingreso, null, null, null, null, null, null, null, valor, true, "EnTiempo", ventana,
            false, "SinGestion", false, pagado, false, null, null, null, null, null, null, null, "SinNotificar", false, "SinSolicitar", "NoAplica", null, null, null,
            etapa, null, cambio, ultimoCambio);

    [Fact]
    public void Tabla_LlevaElNumeralMasLasColumnas_ConPesosYSinNombresDeProveedor()
    {
        var filas = new[] { Fila("050010001111", "AAA101", 604100m, new DateOnly(2026, 10, 8), "Multa", new DateOnly(2026, 10, 8), "Descuento50",
            ultimoCambio: "Etapa: Multa desde el 8 oct 2026") };
        string[] columnas = ["placa", "municipio", "numero", "fechaImposicion", "fechaIngreso", "valorTotal", "etapaSimit", "pagado", "ventanaDescuento", "esFotomulta"];

        var html = ReporteCorreo.Tabla(columnas, filas, 1, porCorte: true);

        html.Split("<th ").Length.Should().Be(12, "«#» y las 10 columnas son 11 encabezados");
        html.Should().Contain("AAA101").And.Contain("$ 604.100").And.Contain("Etapa: Multa desde el 8 oct 2026").And.Contain("Cambio de estado").And.Contain("Descuento 50&#160;%", "con espacio duro: «50 %» no se parte en dos líneas").And.Contain("Pendiente").And.Contain("Fotomulta");
        html.Should().NotContainAny("Verifik", "SmartCloud", "API");
    }

    [Fact]
    public void Tabla_EsUnaMuestraDe10Filas_YDiceCuantasVanEnElExcel()
    {
        ReporteCorreo.MaxFilasEnCorreo.Should().Be(10);
        List<ComparendoQueryRow> Filas(int n) => Enumerable.Range(0, n).Select(i => Fila($"N{i:D5}", "AAA101", 1000m, new DateOnly(2026, 10, 8))).ToList();

        var veinticinco = ReporteCorreo.Tabla(["numero"], Filas(25), 25, porCorte: false);
        veinticinco.Split("<tr>").Length.Should().Be(1 + 10 + 1, "encabezado + 10 de muestra");
        veinticinco.Should().Contain("Y 15 más, en el Excel adjunto.").And.NotContain("Reportes");

        ReporteCorreo.Tabla(["numero"], Filas(11), 11, porCorte: false).Should().Contain("Y 1 más, en el Excel adjunto.");

        var tres = ReporteCorreo.Tabla(["numero"], Filas(3), 3, porCorte: false);
        tres.Split("<tr>").Length.Should().Be(1 + 3 + 1);
        tres.Should().NotContain("más, en");
        ReporteCorreo.Tabla(["numero"], Filas(10), 10, porCorte: false).Should().NotContain("más, en", "con exactamente 10 no sobra nada");
    }

    [Fact]
    public void Tabla_UsaLosEncabezadosYLosTextosDeLaEpica()
    {
        var filas = new[]
        {
            Fila("1", "AAA101", 1m, new DateOnly(2026, 10, 8), ventana: "Descuento50"),
            Fila("2", "BBB202", 1m, new DateOnly(2026, 10, 8), ventana: "Descuento25", fotomulta: false),
            Fila("3", "CCC303", 1m, new DateOnly(2026, 10, 8), ventana: "SinDescuento"),
            Fila("4", "DDD404", 1m, new DateOnly(2026, 10, 8), ventana: "Descuento50", pagado: true),
        };
        string[] columnas = ["placa", "municipio", "numero", "fechaImposicion", "fechaIngreso", "valorTotal", "etapaSimit", "pagado", "ventanaDescuento", "esFotomulta"];

        var html = ReporteCorreo.Tabla(columnas, filas, 4, porCorte: true);

        // Encabezados, en el orden de la épica.
        var encabezados = System.Text.RegularExpressions.Regex.Matches(html, "<th [^>]*>([^<]*)</th>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
        encabezados.Should().Equal("#", "Placa", "Ciudad / OT", "Número", "Fecha del comparendo", "Fecha sistema", "Valor a pagar", "Cambio de estado", "Estado de pago", "Beneficio", "Tipo");
        // Beneficio: descuento vigente, o «Sin beneficio» (ventana cerrada o pagado). Tipo: «Fotomulta» o «Comparendo físico».
        var celdas = System.Text.RegularExpressions.Regex.Matches(html, "<td [^>]*>([^<]*)</td>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
        celdas.Should().Contain(["Descuento 50\u00a0%", "Descuento 25\u00a0%"]);
        celdas.Count(c => c == "Sin beneficio").Should().Be(2, "ventana cerrada y pagado");
        celdas.Should().Contain("Comparendo físico").And.Contain("Fotomulta");
        celdas.Should().NotContain("Físico");
    }

    [Fact]
    public void Tabla_YMasLlevaSeparadorDeMiles()
    {
        var filas = Enumerable.Range(0, 1234).Select(i => Fila($"N{i:D5}", "AAA101", 1000m, new DateOnly(2026, 10, 8))).ToList();

        ReporteCorreo.Tabla(["numero"], filas, 1234, porCorte: false).Should().Contain("Y 1.224 más, en el Excel adjunto.");
    }

    [Fact]
    public void Tabla_LaColumnaDeEtapa_SoloSeLlamaCambioDeEstadoEnElReportePorCorte()
    {
        var filas = new[] { Fila("1", "AAA101", 1m, new DateOnly(2026, 10, 8), "Multa", new DateOnly(2026, 10, 8), ultimoCambio: "Etapa: Multa desde el 8 oct 2026") };

        var porCorte = ReporteCorreo.Tabla(["placa", "etapaSimit"], filas, 1, porCorte: true);
        porCorte.Should().Contain("Cambio de estado").And.Contain("Etapa: Multa desde el 8 oct 2026").And.NotContain("Etapa en SIMIT");

        var porImposicion = ReporteCorreo.Tabla(["placa", "etapaSimit"], filas, 1, porCorte: false);
        porImposicion.Should().Contain("Etapa en SIMIT").And.NotContain("Cambio de estado").And.NotContain("Etapa: Multa desde");
        porImposicion.Should().Contain(">Multa<", "con la etapa sola");
    }

    [Fact]
    public void AsuntoPorDefecto_SeLimpia_YSinNadaEsReporteDeComparendos()
    {
        CuerpoCorreo.ArmarAsunto(null, "Mi consulta\r\nBcc: otro@x.test — ACME", "ACME", "0", "hoy").Should().Be("Mi consulta Bcc: otro@x.test — ACME");
        CuerpoCorreo.ArmarAsunto(null, " \r\n ", "ACME", "0", "hoy").Should().Be("Reporte de comparendos");
        CuerpoCorreo.ArmarAsunto("   ", "x\u2028y", "ACME", "0", "hoy").Should().Be("x y");
    }

    [Fact]
    public void LimiteVistaPrevia_Son30PorMinutoPorUsuario()
    {
        var usuario = Guid.NewGuid();
        var otro = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 10, 9, 14, 0, 0, TimeSpan.Zero);

        Enumerable.Range(0, LimiteVistaPrevia.Maximo).Should().OnlyContain(i => LimiteVistaPrevia.Permitir(usuario, t0.AddSeconds(i)));
        LimiteVistaPrevia.Permitir(usuario, t0.AddSeconds(31)).Should().BeFalse("el 31.º en el mismo minuto");
        LimiteVistaPrevia.Permitir(otro, t0.AddSeconds(31)).Should().BeTrue("es por usuario");
        LimiteVistaPrevia.Permitir(usuario, t0.AddSeconds(61)).Should().BeTrue("pasó un minuto desde el primero");
    }

    [Fact]
    public void TextoSugerido_TraeLasVariables_NoElAnalisisYaEscrito()
    {
        var (asunto, cuerpo) = ReporteCorreo.TextoSugerido();

        asunto.Should().Be("Reporte de comparendos — {{empresa}}");
        cuerpo.Should().Be("Hola,\n\nEstos son los comparendos que quedaron en la cuenta de {{empresa}}.\n\n{{tabla}}\n\n{{analisis}}");
        cuerpo.Should().NotContainAny("Son ", "mayor valor", "$");
    }

    [Fact]
    public void Analisis_AplicaLasCuatroReglasFijas_ConLasFilasDelEnvio()
    {
        var filas = new[]
        {
            Fila("1", "CCC330", 2_500_000m, new DateOnly(2026, 10, 8)),
            Fila("2", "BBB210", 1_208_200m, new DateOnly(2026, 9, 1), "Multa", new DateOnly(2026, 10, 8)),
            Fila("3", "AAA101", 604_100m, new DateOnly(2026, 10, 8), ventana: "Descuento50"),
            Fila("4", "AAA101", 604_100m, new DateOnly(2026, 10, 8)),
        };

        var cuerpo = ReporteCorreo.Analisis(filas, filas.Length);

        cuerpo.Should().StartWith("Análisis. Son 4 comparendos por un total de $ 4.916.400.");
        cuerpo.Should().Contain("El de mayor valor es CCC330 ($ 2.500.000).", "mayor valor");
        cuerpo.Should().Contain("La placa AAA101 aparece en 2 comparendos.", "placa repetida");
        cuerpo.Should().Contain("BBB210 ya existía y su estado cambió el 8 oct.", "cambio de estado");
        cuerpo.Should().EndWith("Actúe primero sobre lo pendiente de pago que todavía tiene descuento.", "frase de cierre");
        cuerpo.Should().NotContain("CCC330 ya existía", "una fila nueva no es un cambio de estado");
        cuerpo.Should().NotContain("multa", "no habla de multas: la etapa es solo un dato más");
    }

    [Fact]
    public void Analisis_CambiaConLasFilasDeCadaEnvio()
    {
        var una = new[] { Fila("1", "AAA101", 90_000m, new DateOnly(2026, 10, 8)) };
        var seis = Enumerable.Range(0, 6).Select(i => Fila($"N{i}", $"PL{i}", 1_000m * (i + 1), new DateOnly(2026, 10, 8))).ToList();

        ReporteCorreo.Analisis(una, 1).Should().Contain("Es 1 comparendo por un total de $ 90.000.").And.Contain("AAA101");
        ReporteCorreo.Analisis(seis, 6).Should().Contain("Son 6 comparendos por un total de $ 21.000.").And.Contain("El de mayor valor es PL5")
            .And.NotContain("AAA101");
    }

    [Fact]
    public void Analisis_ConcuerdaElVerbo_EsConUno_SonDesdeDos()
    {
        var una = new[] { Fila("1", "AAA101", 90_000m, new DateOnly(2026, 10, 8)) };
        var dos = new[] { una[0], Fila("2", "BBB210", 10_000m, new DateOnly(2026, 10, 8)) };

        ReporteCorreo.Analisis(una, 1).Should().StartWith("Análisis. Es 1 comparendo por un total de $ 90.000.");
        ReporteCorreo.Analisis(dos, 2).Should().StartWith("Análisis. Son 2 comparendos por un total de $ 100.000.");
        ReporteCorreo.Analisis(una, 1).Should().NotContain("Son 1");
    }

    [Fact]
    public void Analisis_SinFilas_EsNeutro_YSinDescuentoCierraDistinto()
    {
        ReporteCorreo.Analisis([], 0).Should().Be("Análisis. No hay comparendos nuevos ni con cambio de estado en este periodo.");
        ReporteCorreo.Analisis([Fila("1", "AAA101", 1m, new DateOnly(2026, 10, 8))], 1).Should().EndWith("Actúe primero sobre lo pendiente de pago que todavía tiene descuento.", "la frase de cierre es siempre la de la épica");
    }

    [Fact]
    public void QueCambio_DiceSiFueNuevo_CambioDeEtapa_OPago()
    {
        var creado = new DateTimeOffset(2026, 10, 1, 15, 0, 0, TimeSpan.Zero);
        var nuevo = new Comparendo { CreadoEn = creado, EtapaSimit = EtapaSimit.Comparendo, EtapaSimitCambiadaEn = creado };
        var multa = new Comparendo { CreadoEn = creado, EtapaSimit = EtapaSimit.Multa, EtapaSimitCambiadaEn = creado.AddDays(7) };
        var pago = new Pago { RegistradoEn = creado.AddDays(14) };

        ServicioConsultasPersonalizadas.QueCambio(nuevo, null).Should().Be("Nuevo", "la etapa sellada al crear no es un cambio");
        ServicioConsultasPersonalizadas.QueCambio(multa, null).Should().Be("Etapa: Multa desde el 8 oct 2026");
        ServicioConsultasPersonalizadas.QueCambio(multa, pago).Should().Be("Pago registrado el 15 oct 2026", "el pago es lo último");
        ServicioConsultasPersonalizadas.QueCambio(multa, new Pago { RegistradoEn = creado.AddDays(2) }).Should().Be("Etapa: Multa desde el 8 oct 2026");
    }

    // ── Programación ampliada ─────────────────────────────────────────────────────────────────

    private static GuardarProgramacionRequest Pedido(string periodicidad = "semanal", int? diaSemana = null, int? diaMes = null, IReadOnlyList<int>? dias = null,
        IReadOnlyList<string>? cc = null, string? asunto = null, string? cuerpo = null) =>
        new(null, Guid.NewGuid(), periodicidad, diaSemana, diaMes, "08:00", ["Para@Cliente.test"], true, cc, dias, asunto, cuerpo);

    [Fact]
    public void Validar_VariosDias_SeOrdenanSinRepetir_YElDiaSueltoSigueValiendo()
    {
        var varios = Programaciones.Validar(Pedido(dias: [4, 1, 4]));
        varios.DiasSemana.Should().Equal(1, 4);
        varios.DiaSemana.Should().Be(1);

        var suelto = Programaciones.Validar(Pedido(diaSemana: 5));
        suelto.DiasSemana.Should().Equal(5);
        suelto.DiaSemana.Should().Be(5);
    }

    [Theory]
    [InlineData("semanal", null, null, new int[0])]
    [InlineData("semanal", null, null, new[] { 0 })]
    [InlineData("semanal", null, null, new[] { 1, 8 })]
    [InlineData("semanal", null, 3, new[] { 1 })]
    [InlineData("mensual", null, 3, new[] { 1 })]
    [InlineData("mensual", 2, 3, new int[0])]
    public void Validar_Rechaza_LosDiasQueNoCuadran(string periodicidad, int? diaSemana, int? diaMes, int[] dias)
    {
        var accion = () => Programaciones.Validar(Pedido(periodicidad, diaSemana, diaMes, dias));

        accion.Should().Throw<ReglaException>().Which.Codigo.Should().Be("PROGRAMACION_INVALIDA");
    }

    [Fact]
    public void Validar_Cc_SinRepetirAlPara_ConTope_YAsuntoYCuerpoLimpios()
    {
        var ok = Programaciones.Validar(Pedido(diaSemana: 1, cc: ["para@cliente.test", "Jefe@Cliente.test"], asunto: " Reporte\r\n de hoy ", cuerpo: "  "));
        ok.Cc.Should().Equal("jefe@cliente.test");
        ok.Asunto.Should().Be("Reporte de hoy");
        ok.Cuerpo.Should().BeNull("un cuerpo en blanco es «el de siempre»");
        ok.AdjuntarExcel.Should().BeTrue();

        var muchos = () => Programaciones.Validar(Pedido(diaSemana: 1, cc: Enumerable.Range(0, 11).Select(i => $"c{i}@x.test").ToList()));
        muchos.Should().Throw<ReglaException>();
        var largo = () => Programaciones.Validar(Pedido(diaSemana: 1, cuerpo: new string('a', CuerpoCorreo.MaxCuerpo + 1)));
        largo.Should().Throw<ReglaException>();
        var asuntoLargo = () => Programaciones.Validar(Pedido(diaSemana: 1, asunto: new string('a', Programaciones.MaxAsunto + 1)));
        asuntoLargo.Should().Throw<ReglaException>();
    }

    [Fact]
    public void ProgramacionVieja_SoloConDiaSemana_SeLeeComoLista_YSeProgramaIgual()
    {
        var vieja = new ConsultaProgramada { Periodicidad = Programaciones.Semanal, DiaSemana = 5, Hora = new TimeOnly(8, 0), Destinatarios = ["a@b.test"] };

        Programaciones.Dto(vieja, "Mi consulta").DiasSemana.Should().Equal(5);
        var ahora = new DateTimeOffset(2026, 10, 9, 10, 0, 0, TimeSpan.FromHours(-5)).ToUniversalTime();
        Programaciones.Proxima(vieja, ahora).Should().Be(new DateTimeOffset(2026, 10, 16, 8, 0, 0, TimeSpan.FromHours(-5)).ToUniversalTime());
    }

    [Fact]
    public void ProximaConDias_ElDiaMasCercanoDeTodos()
    {
        // Viernes 9-oct-2026, 10:00 de Colombia: lunes (1) y jueves (4) → el lunes 12; con viernes (5) a las 18:00, hoy mismo.
        var ahora = new DateTimeOffset(2026, 10, 9, 10, 0, 0, TimeSpan.FromHours(-5)).ToUniversalTime();
        Programaciones.ProximaConDias(Programaciones.Semanal, [4, 1], null, new TimeOnly(8, 0), ahora)
            .Should().Be(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.FromHours(-5)).ToUniversalTime());
        Programaciones.ProximaConDias(Programaciones.Semanal, [1, 5], null, new TimeOnly(18, 0), ahora)
            .Should().Be(new DateTimeOffset(2026, 10, 9, 18, 0, 0, TimeSpan.FromHours(-5)).ToUniversalTime());
    }
}

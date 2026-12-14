using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.ConsultasPersonalizadas;

/// <summary>Frente 7 — la tabla del correo, el texto sugerido (reglas fijas, sin IA) y las reglas de la programación ampliada.</summary>
public sealed class ReporteCorreoTests
{
    private static ComparendoQueryRow Fila(string numero, string placa, decimal valor, DateOnly ingreso, string? etapa = null, DateOnly? cambio = null,
        string ventana = "SinDescuento", bool pagado = false) =>
        new(Guid.NewGuid(), numero, placa, null, null, null, null, null, null, true, null, null, null, "Medellín", "Antioquia", "Medellín",
            new DateOnly(2026, 9, 28), new DateOnly(2026, 10, 1), ingreso, null, null, null, null, null, null, null, valor, true, "EnTiempo", ventana,
            false, "SinGestion", false, pagado, false, null, null, null, null, null, null, null, "SinNotificar", false, "SinSolicitar", "NoAplica", null, null, null,
            etapa, null, cambio);

    [Fact]
    public void Tabla_LlevaElNumeralMasLasColumnas_ConPesosYSinNombresDeProveedor()
    {
        var filas = new[] { Fila("050010001111", "AAA101", 604100m, new DateOnly(2026, 10, 8), "Multa", new DateOnly(2026, 10, 8), "Descuento50") };
        string[] columnas = ["placa", "municipio", "numero", "fechaImposicion", "fechaIngreso", "valorTotal", "etapaSimit", "pagado", "ventanaDescuento", "esFotomulta"];

        var html = ReporteCorreo.Tabla(columnas, filas, 1, excelAdjunto: true);

        html.Split("<th ").Length.Should().Be(12, "«#» y las 10 columnas son 11 encabezados");
        html.Should().Contain("AAA101").And.Contain("$ 604.100").And.Contain("Multa desde el 8 oct 2026").And.Contain("Descuento del 50 % vigente");
        html.Should().NotContainAny("Verifik", "SmartCloud", "API");
    }

    [Fact]
    public void Tabla_ConMuchasFilas_MuestraElTope_YDiceDondeEstaElResto()
    {
        var filas = Enumerable.Range(0, ReporteCorreo.MaxFilasEnCorreo + 5).Select(i => Fila($"N{i:D5}", "AAA101", 1000m, new DateOnly(2026, 10, 8))).ToList();

        var html = ReporteCorreo.Tabla(["numero"], filas, filas.Count, excelAdjunto: true);

        html.Split("<tr>").Length.Should().Be(1 + ReporteCorreo.MaxFilasEnCorreo + 1, "encabezado + tope");
        html.Should().Contain("Y 5 comparendos más, en el Excel adjunto.");
        ReporteCorreo.Tabla(["numero"], filas, filas.Count, excelAdjunto: false).Should().Contain("más, en Reportes.");
    }

    [Fact]
    public void TextoSugerido_AplicaLasCuatroReglasFijas()
    {
        var filas = new[]
        {
            Fila("1", "CCC330", 2_500_000m, new DateOnly(2026, 10, 8)),
            Fila("2", "BBB210", 1_208_200m, new DateOnly(2026, 9, 1), "Multa", new DateOnly(2026, 10, 8)),
            Fila("3", "AAA101", 604_100m, new DateOnly(2026, 10, 8), ventana: "Descuento50"),
            Fila("4", "AAA101", 604_100m, new DateOnly(2026, 10, 8)),
        };

        var (asunto, cuerpo) = ReporteCorreo.TextoSugerido(filas, filas.Length);

        asunto.Should().Be("Reporte de comparendos — {{empresa}}");
        cuerpo.Should().StartWith("Hola,").And.Contain("{{tabla}}");
        cuerpo.Should().Contain("Son 4 comparendos por un total de $ 4.916.400.");
        cuerpo.Should().Contain("El de mayor valor es CCC330 ($ 2.500.000).", "mayor valor");
        cuerpo.Should().Contain("La placa AAA101 aparece en 2 comparendos.", "placa repetida");
        cuerpo.Should().Contain("BBB210 ya existía y su estado cambió el 8 oct.", "cambio de estado");
        cuerpo.Should().EndWith("Actúe primero sobre lo pendiente de pago que todavía tiene descuento.", "frase de cierre");
        cuerpo.Should().NotContain("CCC330 ya existía", "una fila nueva no es un cambio de estado");
    }

    [Fact]
    public void TextoSugerido_SinFilas_YSinDescuento()
    {
        ReporteCorreo.TextoSugerido([], 0).Cuerpo.Should().EndWith("No hay comparendos nuevos ni con cambio de estado en este periodo.");
        var sinDescuento = ReporteCorreo.TextoSugerido([Fila("1", "AAA101", 1m, new DateOnly(2026, 10, 8))], 1).Cuerpo;
        sinDescuento.Should().EndWith("Revise en FLIT los que siguen pendientes de pago.");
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

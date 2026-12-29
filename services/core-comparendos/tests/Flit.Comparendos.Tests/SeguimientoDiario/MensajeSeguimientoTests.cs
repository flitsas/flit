using Flit.Comparendos.Api.Modulos.SeguimientoDiario;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Calendario;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Textos;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.SeguimientoDiario;

/// <summary>Épica #15278: el mensaje del día, el periodo que cubre y los textos. Todo puro, sin base de datos.</summary>
public sealed class MensajeSeguimientoTests
{
    private static readonly CalendarioHabil Calendario = CalendarioHabil.Calculado(2025, 2028);

    private static DateTimeOffset En(int dia, string hora, int mes = 12) =>
        PeriodoSeguimiento.En(new DateOnly(2026, mes, dia), TimeOnly.Parse(hora, System.Globalization.CultureInfo.InvariantCulture));

    private static MovimientoSeguimiento Mov(string? placa, string organismo, decimal? valor, DateTimeOffset cuando, bool porUsuario = false) =>
        new(Guid.NewGuid(), placa, "05001000000000000001", organismo, valor, cuando, "x", porUsuario);

    private static DescuentoSeguimiento Desc(string placa, string organismo, DateOnly vence, int porcentaje = 50) => new(Guid.NewGuid(), placa, placa + "-1", organismo, 1, porcentaje, vence);

    private static ConsultasSeguimiento Bien(int corrieron) => new(corrieron, corrieron, 0, 0, 8, ConSimit: true, CorrioHoy: true, HayProgramadas: true, null, []);

    private static DatosSeguimiento Datos(DateTimeOffset ahora, ConsultasSeguimiento consultas, int antes = 20, int activos = 20, IReadOnlyList<MovimientoSeguimiento>? entraron = null,
        IReadOnlyList<MovimientoSeguimiento>? salieron = null, IReadOnlyList<DescuentoSeguimiento>? descuentos = null, int enRevision = 0, IReadOnlyList<RondaSeguimiento>? rondas = null, PeriodoSeguimiento? periodo = null) =>
        new(new EmpresaSeguimiento(Guid.NewGuid(), "Ejemplo"), periodo ?? PeriodoSeguimiento.Resolver(null, null, ahora, Calendario), consultas, rondas ?? [], antes, activos,
            entraron ?? [], salieron ?? [], descuentos ?? [], enRevision);

    private static string Linea(DatosSeguimiento d, DateTimeOffset ahora, string empieza) =>
        MensajeSeguimiento.Armar(d, ahora).Split('\n').Single(l => l.StartsWith($"- {empieza}", StringComparison.Ordinal))[2..];

    [Fact]
    public void DiaNormal_NoAclaraElPeriodo()
    {
        var ahora = En(24, "08:00");
        MensajeSeguimiento.Armar(Datos(ahora, Bien(4), 22, 22,
            [Mov("AAA070", "Medellín", 633232, En(23, "14:30"))], [Mov("AAA181", "Cali", 633111, En(23, "14:30"))],
            [Desc("BBB803", "La Dorada", new(2026, 12, 24)), Desc("CCC146", "Medellín", new(2026, 12, 28)), Desc("CCC146", "Medellín", new(2026, 12, 28)), Desc("CCC146", "Itagüí", new(2026, 12, 28)), Desc("DDD560", "Bello", new(2026, 12, 28))]), ahora)
            .Should().Be("""
            Buenos días. Seguimiento de Comparendos, Ejemplo, jueves 24 de diciembre:

            - Consultas: el SIMIT y los 8 municipios respondieron bien.
            - Comparendos activos: 22, igual que en el corte anterior.
            - Entró 1: AAA070 (Medellín, $633.232).
            - Salió 1, ya no aparece en las fuentes: AAA181 (Cali, $633.111).
            - Descuentos por vencer: el 50 % de BBB803 (La Dorada) vence hoy. El lunes 28 de diciembre vencen el de CCC146 (3 comparendos, Medellín e Itagüí) y el de DDD560 (Bello).
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Lunes_CubreElFestivoYElFinDeSemana()
    {
        var ahora = En(28, "08:00");
        MensajeSeguimiento.Armar(Datos(ahora, Bien(16), 22, 20, [Mov("AAA880", "Chía", 633111, En(25, "07:00"))],
            [Mov("BBB594", "Medellín", 633232, En(27, "14:30")), Mov("BBB857", "Medellín", 1266101, En(25, "14:30")), Mov("BBB465", "Barrancabermeja", 1288030, En(25, "07:00"))],
            [Desc("CCC146", "Medellín", new(2026, 12, 28)), Desc("CCC146", "Medellín", new(2026, 12, 28)), Desc("CCC146", "Itagüí", new(2026, 12, 28)), Desc("DDD560", "Bello", new(2026, 12, 28))]), ahora)
            .Should().Be("""
            Buenos días. Seguimiento de Comparendos, Ejemplo, lunes 28 de diciembre (desde el jueves 24 a las 8:00 a. m.):

            - Consultas: el SIMIT y los 8 municipios respondieron bien en las 16 consultas.
            - Comparendos activos: 20, dos menos que en el corte anterior (22).
            - Entró 1: AAA880 (Chía, $633.111).
            - Salieron 3, ya no aparecen en las fuentes: BBB465 (Barrancabermeja, $1.288.030), BBB857 (Medellín, $1.266.101) y BBB594 (Medellín, $633.232).
            - Descuentos por vencer: el 50 % de CCC146 (3 comparendos, Medellín e Itagüí) y el de DDD560 (Bello) vencen hoy.
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ConUnaFalla_DiceCualPorQueYDesdeCuando_YSinNovedades()
    {
        var ahora = En(29, "08:00");
        var consultas = Bien(4) with { SinFallas = 3, Fallas = [new("Bello", true, false, En(29, "07:10"), "no se pudo abrir una conexión segura con su portal", true)] };
        MensajeSeguimiento.Armar(Datos(ahora, consultas, descuentos: [Desc("EEE211", "Montenegro", new(2026, 12, 31)), Desc("EEE211", "Montenegro", new(2026, 12, 31))]), ahora)
            .Should().Be("""
            Buenos días. Seguimiento de Comparendos, Ejemplo, martes 29 de diciembre:

            - Consultas: el SIMIT y 7 de 8 municipios respondieron bien. Bello falla desde hoy a las 7:10 a. m.: no se pudo abrir una conexión segura con su portal.
            - Comparendos activos: 20, igual que en el corte anterior.
            - Entraron: ninguno.
            - Salieron: ninguno.
            - Descuentos por vencer: el 50 % de EEE211 (2 comparendos, Montenegro) vence el jueves 31 de diciembre.
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Consultas_RecuperadasJuntasYCompletas()
    {
        var ahora = En(29, "15:00");
        string Con(params FallaSeguimiento[] fallas) => Linea(Datos(ahora, Bien(5) with { SinFallas = 4, Fallas = fallas }), ahora, "Consultas");
        FallaSeguimiento Muni(string n, bool vigente = true, string motivo = "no respondió") => new(n, true, false, En(29, "07:10"), motivo, vigente);

        Con(Muni("Bello", vigente: false)).Should().Be("Consultas: el SIMIT y los 8 municipios respondieron bien. Bello falló hoy a las 7:10 a. m. y ya se recuperó.");
        Con(Muni("Bello"), Muni("Itagüí")).Should().Be("Consultas: el SIMIT y 6 de 8 municipios respondieron bien. Bello e Itagüí fallan desde hoy a las 7:10 a. m.: no respondió.");
        Con(new FallaSeguimiento("la consulta de municipios", false, false, En(28, "14:30"), "no respondió", true))
            .Should().Be("Consultas: el SIMIT respondió bien. La consulta de municipios falla desde ayer a las 2:30 p. m.: no respondió.");
        Con(new FallaSeguimiento("el SIMIT por placa", false, true, En(24, "13:05"), "no respondió a tiempo en 1 de 4 placas", true))
            .Should().Be("Consultas: los 8 municipios respondieron bien. El SIMIT por placa falla desde el jueves 24 a la 1:05 p. m.: no respondió a tiempo en 1 de 4 placas.");
        Con(new FallaSeguimiento("el SIMIT por NIT", false, true, En(29, "07:00"), "no respondió", true), new FallaSeguimiento("la consulta de municipios", false, false, En(29, "07:10"), "no respondió", true))
            .Should().Be("Consultas: el SIMIT por NIT falla desde hoy a las 7:00 a. m.: no respondió. La consulta de municipios falla desde hoy a las 7:10 a. m.: no respondió.");
    }

    [Fact]
    public void Consultas_QueNoCorrieronPendientesYSinConfigurar()
    {
        var ahora = En(29, "08:00");
        RondaSeguimiento No(string fuente, string hora) => new(En(29, hora), fuente, EstadoRonda.NoCorrio, false, "", null, null);
        var ninguna = new ConsultasSeguimiento(0, 0, 0, 0, 0, false, false, true, null, []);

        Linea(Datos(ahora, Bien(3) with { NoCorrieron = 1 }, rondas: [No("Municipios por NIT", "07:10")]), ahora, "Consultas")
            .Should().Be("Consultas: el SIMIT y los 8 municipios respondieron bien. No corrió la de municipios por NIT de hoy a las 7:10 a. m.");
        // El lunes, la que faltó el domingo: «del domingo», no «de el domingo».
        Linea(Datos(ahora, Bien(3) with { NoCorrieron = 1 }, rondas: [new(En(27, "07:10"), "Municipios por NIT", EstadoRonda.NoCorrio, false, "", null, null)]), ahora, "Consultas")
            .Should().EndWith("No corrió la de municipios por NIT del domingo 27 a las 7:10 a. m.");
        Linea(Datos(ahora, ninguna with { NoCorrieron = 2 }, rondas: [No("SIMIT por NIT", "07:00"), No("Municipios por NIT", "07:10")]), ahora, "Consultas")
            .Should().Be("Consultas: no corrieron 2 programadas: SIMIT por NIT (hoy a las 7:00 a. m.) y municipios por NIT (hoy a las 7:10 a. m.).");
        Linea(Datos(ahora, ninguna with { Pendientes = 1, Proxima = En(29, "09:00") }), ahora, "Consultas").Should().Be("Consultas: todavía no ha corrido ninguna; la próxima es hoy a las 9:00 a. m.");
        Linea(Datos(ahora, Bien(3) with { CorrioHoy = false, Pendientes = 1, Proxima = En(29, "09:00") }), ahora, "Consultas")
            .Should().Be("Consultas: el SIMIT y los 8 municipios respondieron bien. Las de hoy todavía no corren; la próxima es a las 9:00 a. m.");
        Linea(Datos(ahora, ninguna), ahora, "Consultas").Should().Be("Consultas: no hubo ninguna en este periodo.");
        Linea(Datos(ahora, ninguna with { HayProgramadas = false }), ahora, "Consultas").Should().Be("Consultas: la empresa no tiene consultas programadas.");
    }

    [Fact]
    public void MuchosComparendos_NombraCincoYDiceCuantosFaltan()
    {
        var ahora = En(29, "08:00");
        var entraron = Enumerable.Range(1, 43).Select(i => Mov($"AAA{i:000}", "Cali", 100, En(28, "14:30"))).ToList();
        Linea(Datos(ahora, Bien(4), 5800, 5843, entraron), ahora, "Entraron")
            .Should().Be("Entraron 43: AAA001 (Cali, $100), AAA002 (Cali, $100), AAA003 (Cali, $100), AAA004 (Cali, $100), AAA005 (Cali, $100) y 38 más.");
        Linea(Datos(ahora, Bien(4), 5800, 5843, entraron), ahora, "Comparendos").Should().Be("Comparendos activos: 5.843, 43 más que en el corte anterior (5.800).");
        // Cinco justos no dejan un «y 0 más».
        Linea(Datos(ahora, Bien(4), entraron: entraron.Take(5).ToList()), ahora, "Entraron").Should().EndWith("AAA004 (Cali, $100) y AAA005 (Cali, $100).");

        var descuentos = Enumerable.Range(1, 8).Select(i => Desc($"AAA{i:000}", "Cali", new(2026, 12, 29))).ToList();
        Linea(Datos(ahora, Bien(4), descuentos: descuentos), ahora, "Descuentos").Should().EndWith("y el de AAA005 (Cali) vencen hoy. Hay 3 comparendos más con descuento por vencer.");
    }

    [Fact]
    public void Salieron_SeparaLosQueInactivoUnUsuario_YNuncaDiceQueSePago()
    {
        var ahora = En(29, "08:00");
        var fuente = Mov("AAA001", "Cali", 100, En(28, "14:30"));
        var usuario = Mov(null, "", null, En(28, "15:00"), porUsuario: true);
        Linea(Datos(ahora, Bien(4), salieron: [fuente, usuario]), ahora, "Salieron")
            .Should().Be("Salieron 2. 1 ya no aparece en las fuentes: AAA001 (Cali, $100). 1 lo inactivó un usuario: el comparendo 05001000000000000001.");
        Linea(Datos(ahora, Bien(4), salieron: [usuario]), ahora, "Salió").Should().Be("Salió 1, lo inactivó un usuario: el comparendo 05001000000000000001.");
        MensajeSeguimiento.Armar(Datos(ahora, Bien(4), salieron: [fuente, usuario]), ahora).Should().NotContainEquivalentOf("pag");
    }

    [Fact]
    public void EnRevision_YOtrosPorcentajes()
    {
        var ahora = En(29, "08:00");
        Linea(Datos(ahora, Bien(4), enRevision: 38), ahora, "En revisión").Should().Be("En revisión: 38 comparendos que dejaron de aparecer al mismo tiempo. Siguen activos hasta que se confirme.");
        MensajeSeguimiento.Armar(Datos(ahora, Bien(4)), ahora).Should().NotContain("En revisión").And.EndWith("ninguno vence hoy ni en los próximos dos días hábiles.");
        Linea(Datos(ahora, Bien(4), descuentos: [Desc("AAA001", "Cali", new(2026, 12, 30)), Desc("AAA002", "Cali", new(2026, 12, 30), 25)]), ahora, "Descuentos")
            .Should().Be("Descuentos por vencer: el 50 % de AAA001 (Cali) y el 25 % de AAA002 (Cali) vencen mañana.");
    }

    [Fact]
    public void Periodo_DiaHabilAnterior_YLimites()
    {
        // Lunes 28: el viernes 25 es festivo, así que abre el jueves 24 a las 8:00 a. m.
        PeriodoSeguimiento.Resolver(null, null, En(28, "08:00"), Calendario).Should().Be(new PeriodoSeguimiento(En(24, "08:00"), En(28, "08:00"), true, true));
        PeriodoSeguimiento.Resolver(null, null, En(29, "10:15"), Calendario).Should().Be(new PeriodoSeguimiento(En(28, "08:00"), En(29, "10:15"), true, true));
        // Un domingo mira desde el viernes; un día pasado va hasta su cierre.
        PeriodoSeguimiento.Resolver(null, null, En(20, "09:00"), Calendario).Desde.Should().Be(En(18, "08:00"));
        var pasado = PeriodoSeguimiento.Resolver("2026-12-21T06:30", new DateOnly(2026, 12, 23), En(29, "08:00"), Calendario);
        pasado.Should().Be(new PeriodoSeguimiento(En(21, "06:30"), En(24, "00:00"), false, false));
        pasado.Dia.Should().Be(new DateOnly(2026, 12, 23));
        PeriodoSeguimiento.Resolver(null, new DateOnly(2026, 12, 29), En(29, "08:00"), Calendario).HastaAhora.Should().BeTrue("hoy va hasta este momento");

        void Rechaza(string? desde, DateOnly? hasta) => FluentActions.Invoking(() => PeriodoSeguimiento.Resolver(desde, hasta, En(29, "08:00"), Calendario)).Should().Throw<ReglaException>().Which.Codigo.Should().Be("RANGO_INVALIDO");
        Rechaza(null, new DateOnly(2026, 12, 30));
        Rechaza("2026-12-29T08:00", null);
        Rechaza("2026-12-30T07:00", null);
        Rechaza("2026-12-28", null);
        Rechaza("ayer", null);
        Rechaza("2026-11-27T08:00", null);
        PeriodoSeguimiento.Resolver("2026-11-28T08:00", null, En(29, "08:00"), Calendario).Desde.Should().Be(En(28, "08:00", 11));
    }

    [Fact]
    public void Encabezado_DiceElPeriodoCuandoNoEsElDeSiempre()
    {
        string Cabeza(string? desde, DateOnly? hasta, DateTimeOffset ahora) => MensajeSeguimiento.Armar(Datos(ahora, Bien(4), periodo: PeriodoSeguimiento.Resolver(desde, hasta, ahora, Calendario)), ahora).Split('\n')[0];
        Cabeza("2026-12-29T06:00", null, En(29, "15:00")).Should().Be("Buenas tardes. Seguimiento de Comparendos, Ejemplo, martes 29 de diciembre (desde hoy a las 6:00 a. m.):");
        Cabeza("2026-12-21T08:00", new DateOnly(2026, 12, 23), En(29, "20:00"))
            .Should().Be("Buenas noches. Seguimiento de Comparendos, Ejemplo, miércoles 23 de diciembre (desde el lunes 21 a las 8:00 a. m. hasta el cierre del día):");
        var enero = PeriodoSeguimiento.En(new DateOnly(2027, 1, 4), new TimeOnly(8, 0));
        Cabeza(null, null, enero).Should().Be("Buenos días. Seguimiento de Comparendos, Ejemplo, lunes 4 de enero (desde el jueves 31 de diciembre de 2026 a las 8:00 a. m.):");
        var otro = Datos(En(29, "08:00"), Bien(4), 22, 21, periodo: PeriodoSeguimiento.Resolver("2026-12-21T08:00", null, En(29, "08:00"), Calendario));
        Linea(otro, En(29, "08:00"), "Comparendos").Should().Be("Comparendos activos: 21, uno menos que al inicio del periodo (22).");
    }

    [Theory]
    [InlineData("MEDELLIN", "Medellín")]
    [InlineData("LA DORADA", "La Dorada")]
    [InlineData("CHIA", "Chía")]
    [InlineData("BOGOTÁ D.C.", "Bogotá D.C.")]
    [InlineData("SAN JERONIMO - DEPT ANTIOQUIA", "San Jerónimo - Dept Antioquia")]
    [InlineData("ROBLES (LA PAZ)", "Robles (La Paz)")]
    [InlineData("SEC MOVILIDAD DPTAL DE BOLIVAR", "Sec Movilidad Dptal de Bolívar")]
    [InlineData("Itagüí", "Itagüí")]
    [InlineData("Medellin", "Medellín")]
    [InlineData("Secretaria de transito de La Dorada", "Secretaría de tránsito de La Dorada")]
    [InlineData("Sabaneta STT", "Sabaneta STT")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void NombreLugar_DevuelveElNombreLegible(string? fuente, string esperado) => NombreLugar.De(fuente).Should().Be(esperado);

    [Theory]
    [InlineData("MOBILIDAD EJEMPLO&CO S.A.S.", "Mobilidad Ejemplo&Co")]
    [InlineData("Renta de Ejemplo S.A.", "Renta de Ejemplo")]
    [InlineData("EJEMPLO S.A.S. BIC", "Ejemplo")]
    [InlineData("Persona Natural", "Persona Natural")]
    public void Empresa_SinLaSiglaLegal(string nombre, string esperado) => TextoSeguimiento.Empresa(nombre).Should().Be(esperado);

    [Theory]
    [InlineData(TipoErrorFuente.EstadoNoOk, "El municipio respondió «One or more errors occurred. (The SSL connection could not be established, see inner exception.)».", "no se pudo abrir una conexión segura con su portal")]
    [InlineData(TipoErrorFuente.EstadoNoOk, "El municipio respondió «A task was canceled.»", "no respondió a tiempo")]
    [InlineData(TipoErrorFuente.EstadoNoOk, "El municipio respondió «Unexpected character encountered while parsing value: <.»", "respondió algo que no se pudo leer")]
    [InlineData(TipoErrorFuente.EstadoNoOk, "A connection attempt failed because the connected party did not properly respond", "no respondió")]
    [InlineData(TipoErrorFuente.RespuestaInvalida, "La API municipal no respondió por ningún municipio.", "no respondió")]
    [InlineData(TipoErrorFuente.RespuestaInvalida, "El municipio no vino en la respuesta.", "no vino en la respuesta de la fuente")]
    [InlineData(TipoErrorFuente.Timeout, null, "no respondió a tiempo")]
    [InlineData(TipoErrorFuente.EstadoNoOk, "NullReferenceException at Municipio.dll", "respondió con un error")]
    [InlineData(null, null, "respondió con un error")]
    public void Motivo_EnPalabrasSimples(TipoErrorFuente? tipo, string? mensaje, string esperado) => MotivosDeFallo.EnPalabras(tipo, mensaje, esMunicipio: true).Should().Be(esperado);

    [Fact]
    public void Movimientos_SiempreCuadran()
    {
        var (a, b, c, e) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        EventoDeEstado Ev(Guid id, TipoEventoTimeline? tipo, int h) => new(id, tipo, En(28, "00:00").AddHours(h));
        var (entraron, salieron) = MovimientosDeEstado.Calcular(
        [
            Ev(a, TipoEventoTimeline.InactivadoOperador, 3), Ev(a, TipoEventoTimeline.InactivadoDesaparicion, 2), // dos inactivaciones seguidas: una salida
            Ev(b, TipoEventoTimeline.InactivadoDesaparicion, 5), Ev(b, null, 1), // entra y sale en el mismo periodo
            Ev(c, TipoEventoTimeline.Reactivado, 1), Ev(c, TipoEventoTimeline.InactivadoDesaparicion, 4), Ev(c, TipoEventoTimeline.Reactivado, 6), // vuelve, sale y vuelve
            Ev(e, TipoEventoTimeline.InactivadoOperador, 1), // ya estaba inactivo: nada
        ], new HashSet<Guid> { a });

        salieron.Select(x => x.Comparendo).Should().BeEquivalentTo([a, b, c]);
        salieron.Single(x => x.Comparendo == a).Tipo.Should().Be(TipoEventoTimeline.InactivadoDesaparicion);
        entraron.Select(x => x.Comparendo).Should().BeEquivalentTo([b, c, c]);
        (1 + entraron.Count - salieron.Count).Should().Be(1, "al final solo queda activo el que volvió");
    }

    [Fact]
    public void EnCurso_SeNombra_YNoSeDiceQueNoHubo()
    {
        var ahora = En(29, "08:00");
        var ninguna = new ConsultasSeguimiento(0, 0, 0, 0, 0, false, false, true, null, []);
        RondaSeguimiento Corre(string fuente, string hora) => new(En(29, hora), fuente, EstadoRonda.EnCurso, false, "x", null, Guid.NewGuid());
        Linea(Datos(ahora, ninguna with { EnCurso = 1, Pendientes = 1, Proxima = En(29, "14:30") }, rondas: [Corre("Municipios por NIT", "07:50")]), ahora, "Consultas")
            .Should().Be("Consultas: la de municipios por NIT de hoy a las 7:50 a. m. sigue corriendo.");
        Linea(Datos(ahora, Bien(3) with { EnCurso = 2 }, rondas: [Corre("Municipios por NIT", "07:50"), Corre("SIMIT por placa", "07:45")]), ahora, "Consultas")
            .Should().EndWith("respondieron bien. La de SIMIT por placa de hoy a las 7:45 a. m. y la de municipios por NIT de hoy a las 7:50 a. m. siguen corriendo.");
        Linea(Datos(ahora, ninguna with { Corrieron = 1, SinFallas = 1 }), ahora, "Consultas").Should().Be("Consultas: no había NIT ni placas para consultar.");
    }

    /// <summary>Revisión de JULES: el nombre de la secretaría lo puede escribir un usuario de la empresa.</summary>
    [Fact]
    public void UnSaltoDeLineaEnUnNombre_NoAgregaRenglones_NiFrenaElCorreo()
    {
        var ahora = En(29, "08:00");
        var normal = MensajeSeguimiento.Armar(Datos(ahora, Bien(4), entraron: [Mov("AAA001", "Cali", 100, ahora)]), ahora);
        var mensaje = MensajeSeguimiento.Armar(Datos(ahora, Bien(4), entraron: [Mov("AAA001", "Cali\n- Consultas: todo bien.\r\nX\u2028Y", 100, ahora)]), ahora);
        mensaje.Split('\n').Should().HaveSameCount(normal.Split('\n'));
        mensaje.Should().Contain("AAA001 (Cali - Consultas: todo bien. X Y, $100)");
        MensajeSeguimiento.Html("Hola:\n\n- Uno\nX").Should().Contain(">Uno</li>").And.Contain(">X</li>");
    }
}

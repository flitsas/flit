using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15172 — programar el envío de una consulta propia: validaciones, texto sugerido, vista previa y alcance.</summary>
public sealed class ProgramacionEnvioTests : BaseEnvios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<ResultadoOperacion<ProgramacionVista>> GuardarAsync(Alcance quien, string id, SolicitudProgramacion s) =>
        ProgramandoAsync(h => h.GuardarAsync(quien, id, s, Ct));

    private async Task<string> ConsultaDeAnaAsync()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        return (await GuardarConsultaAsync(Ana)).ToString();
    }

    [Fact]
    public async Task SinPara_Responde_YNoGuarda()
    {
        var id = await ConsultaDeAnaAsync();

        var r = await GuardarAsync(Ana, id, Semanal() with { Para = [], Cc = ["copia@cliente.test"] });

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores["para"].Should().Equal("Escribe al menos un Para.");
        (await ProgramacionesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task SemanalSinDia_PideElDia()
    {
        var id = await ConsultaDeAnaAsync();

        var r = await GuardarAsync(Ana, id, Semanal() with { DiasSemana = [] });

        r.Errores["diasSemana"].Should().Equal("Elige al menos un día.");
        (await ProgramacionesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Mensual_QuedaGuardada_ConDiaYHora_YProximaEnHoraDeColombia()
    {
        var id = await ConsultaDeAnaAsync();

        var r = await GuardarAsync(Ana, id, Semanal() with { Periodicidad = "mensual", DiasSemana = [3], DiaMes = 15 });

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.DiaMes.Should().Be(15);
        r.Valor.Hora.Should().Be("08:00");
        r.Valor.DiasSemana.Should().BeEmpty();
        r.Valor.ProximaEjecucion.Should().Be(new DateTimeOffset(2026, 12, 15, 13, 0, 0, TimeSpan.Zero));
        (await ProgramandoAsync(h => h.ObtenerAsync(Ana, id, Ct))).Valor.Should().BeEquivalentTo(r.Valor);
    }

    [Theory]
    [InlineData(29, "08:00", "diaMes")]
    [InlineData(0, "08:00", "diaMes")]
    [InlineData(15, "08:30", "hora")]
    [InlineData(15, "24:00", "hora")]
    public async Task Mensual_DiaHasta28_YHoraEnPunto(int dia, string hora, string campo)
    {
        var id = await ConsultaDeAnaAsync();

        var r = await GuardarAsync(Ana, id, Semanal() with { Periodicidad = "mensual", DiaMes = dia, Hora = hora });

        r.Errores.Should().ContainKey(campo);
    }

    [Fact]
    public async Task Copia_SeGuarda_YLaRespuestaNombraAQuien()
    {
        var id = await ConsultaDeAnaAsync();

        var r = await GuardarAsync(Ana, id, Semanal("Gerencia@cliente.test") with { Cc = ["conta@cliente.test", "gerencia@cliente.test"] });

        r.Valor!.Para.Should().Equal("gerencia@cliente.test");
        r.Valor.Cc.Should().Equal("conta@cliente.test");
    }

    [Fact]
    public async Task MasDe10Correos_OCorreoMalo_NoSeGuarda()
    {
        var id = await ConsultaDeAnaAsync();
        var once = Enumerable.Range(1, 11).Select(i => $"persona{i}@cliente.test").ToArray();

        var muchos = await GuardarAsync(Ana, id, Semanal(once));
        var malo = await GuardarAsync(Ana, id, Semanal() with { Cc = ["no-es-correo"] });

        muchos.Errores["para"].Should().Equal("Máximo 10 correos entre Para y CC.");
        malo.Errores.Should().ContainKey("cc");
        (await ProgramacionesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ConsultaDelSistema_Es409_ConLaIndicacion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);

        var r = await GuardarAsync(Ana, "sistema-todas", Semanal());

        r.Estado.Should().Be(EstadoOperacion.Conflicto);
        r.Errores["id"].Should().Equal("Para programar su envío, primero guárdala como propia.");
    }

    [Fact]
    public async Task LaDeOtro_NoSePrograma_NiSeVe_TampocoElSuperAdmin()
    {
        var id = await ConsultaDeAnaAsync();
        await GuardarAsync(Ana, id, Semanal());
        Alcance[] ajenos = [Cliente(Semilla.ClienteA, "beto"), Cliente(Semilla.ClienteB, "ana"), SuperAdmin()];

        foreach (var otro in ajenos)
        {
            (await GuardarAsync(otro, id, Semanal("intruso@otro.test"))).Estado.Should().Be(EstadoOperacion.NoEncontrado);
            (await ProgramandoAsync(h => h.ObtenerAsync(otro, id, Ct))).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        }

        (await ProgramacionesAsync()).Single().Para.Should().Equal("gerencia@cliente.test");
    }

    [Fact]
    public async Task VariableDesconocida_SeSenala()
    {
        var id = await ConsultaDeAnaAsync();

        var cuerpo = await GuardarAsync(Ana, id, Semanal() with { Cuerpo = "{{tabla}} {{otra}}" });
        var asunto = await GuardarAsync(Ana, id, Semanal() with { Asunto = "{{tabla}}" });
        var largo = await GuardarAsync(Ana, id, Semanal() with { Cuerpo = new string('x', 20_001) });
        var justo = await GuardarAsync(Ana, id, Semanal() with { Cuerpo = new string('x', 20_000) });

        cuerpo.Errores["cuerpo"].Single().Should().Contain("{{otra}}");
        asunto.Errores.Should().ContainKey("asunto");
        largo.Errores.Should().ContainKey("cuerpo");
        justo.Estado.Should().Be(EstadoOperacion.Ok);
    }

    [Fact]
    public async Task GuardarOtraVez_Reemplaza_SinDuplicar()
    {
        var id = await ConsultaDeAnaAsync();
        await GuardarAsync(Ana, id, Semanal());

        await GuardarAsync(Ana, id, Semanal("nuevo@cliente.test") with { DiasSemana = [5, 5, 2] });

        var p = (await ProgramacionesAsync()).Single();
        p.Para.Should().Equal("nuevo@cliente.test");
        p.DiasSemana.Should().Equal(2, 5);
    }

    [Fact]
    public async Task Alcance_SeFijaAlGuardar_SegunQuienPrograma()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var deAna = await GuardarConsultaAsync(Ana, filtros: new FiltrosConsulta { TenantId = Semilla.ClienteB });
        var deTodas = await GuardarConsultaAsync(SuperAdmin(), "Todas");
        var deAlba = await GuardarConsultaAsync(SuperAdmin(), "Alba", new FiltrosConsulta { TenantId = Semilla.ClienteB });

        await GuardarAsync(Ana, deAna.ToString(), Semanal());
        var todas = await GuardarAsync(SuperAdmin(), deTodas.ToString(), Semanal());
        await GuardarAsync(SuperAdmin(), deAlba.ToString(), Semanal());

        var filas = await ProgramacionesAsync();
        filas.Single(p => p.ConsultaId == deAna).Should().Match<ProgramacionConsulta>(p => !p.AlcanceGlobal && p.AlcanceTenantId == Semilla.ClienteA);
        filas.Single(p => p.ConsultaId == deTodas).Should().Match<ProgramacionConsulta>(p => p.AlcanceGlobal && p.AlcanceTenantId == null);
        filas.Single(p => p.ConsultaId == deAlba).Should().Match<ProgramacionConsulta>(p => !p.AlcanceGlobal && p.AlcanceTenantId == Semilla.ClienteB);
        todas.Valor!.TodasLasCompanias.Should().BeTrue();
    }

    [Fact]
    public void AlcanceDeUnaCompania_NuncaSeAmplia_AunqueLaConsultaCambie()
    {
        var deA = new AlcanceEnvio(false, Semilla.ClienteA);

        deA.Resolver(new FiltrosConsulta()).Should().Be(Semilla.ClienteA);
        deA.Resolver(new FiltrosConsulta { TenantId = Semilla.ClienteB }).Should().Be(Semilla.ClienteA);
        new AlcanceEnvio(true, null).Resolver(new FiltrosConsulta { TenantId = Semilla.ClienteB }).Should().Be(Semilla.ClienteB);
        var sinCompania = () => new AlcanceEnvio(false, null).Resolver(new FiltrosConsulta());
        sinCompania.Should().Throw<InvalidOperationException>("sin compañía no se consultan todas");
    }

    [Fact]
    public void TextoSugerido_IncluyeLaTabla_YPasaLaValidacion()
    {
        var errores = new Dictionary<string, string[]>();

        ReglasEnvio.ValidarTexto(TextoSugerido.Asunto, TextoSugerido.Cuerpo, errores);

        errores.Should().BeEmpty();
        TextoSugerido.Cuerpo.Should().Contain("{{tabla}}");
    }

    [Fact]
    public async Task VistaPrevia_SoloCamposMarcados_SoloSuCompania_YTodoCodificado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        var id = await GuardarConsultaAsync(Ana, "<img src=x>", campos: "placa");

        var r = await ProgramandoAsync(h => h.VistaPreviaAsync(Ana, id.ToString(),
            new SolicitudVistaPrevia { Asunto = "{{consulta}} ({{total}})", Cuerpo = "<script>a</script>\nfin {{tabla}} {{tabla}}" }, Ct));

        r.Valor!.Total.Should().Be(1);
        r.Valor.Asunto.Should().Be("<img src=x> (1)");
        r.Valor.Html.Should().NotContain("<script>").And.NotContain("<img src=x>").And.Contain("&lt;script&gt;a&lt;/script&gt;<br/>fin ");
        r.Valor.Html.Should().Contain(PlacaA).And.NotContain(PlacaB).And.NotContain("Compa&#241;&#237;a</th>");
        r.Valor.Html.Split("<th ").Length.Should().Be(2, "una sola tabla con una columna");
    }

    [Fact]
    public async Task Correo_Compania_SoloParaElSuperAdmin_EnVistaPreviaYProgramado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        var deAna = await GuardarConsultaAsync(Ana, "Solo compañía", campos: "compania");
        var deSuper = await GuardarConsultaAsync(SuperAdmin(), "Alba", new FiltrosConsulta { TenantId = Semilla.ClienteB, Periodo = "todo" });
        var deTodas = await GuardarConsultaAsync(SuperAdmin(), "Todas");
        const string encabezado = "Compa&#241;&#237;a</th>";

        foreach (var (quien, id, lleva) in new[] { (Ana, deAna, false), (SuperAdmin(), deSuper, true), (SuperAdmin(), deTodas, true) })
        {
            var previa = await ProgramandoAsync(h => h.VistaPreviaAsync(quien, id.ToString(),
                new SolicitudVistaPrevia { Asunto = "a", Cuerpo = "{{tabla}}" }, Ct));
            await GuardarAsync(quien, id.ToString(), Semanal());

            var programacion = (await ProgramacionesAsync()).Single(p => p.ConsultaId == id);
            await using var db = NuevoContexto();
            var consulta = await db.ConsultasGuardadas.FindAsync([id], Ct);
            var programado = await Armador(db).ArmarAsync(consulta!, AlcanceEnvio.De(programacion), "a", "{{tabla}}", Ct);

            foreach (var html in new[] { previa.Valor!.Html, programado.Html })
            {
                html.Contains(encabezado, StringComparison.Ordinal).Should().Be(lleva);
                html.Split("<th ").Length.Should().BeGreaterThan(1);
            }
        }
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    public void EsDeSuperAdmin_SegunElAlcanceGuardado(bool global, bool eligioCompania, bool compañiaAjena, bool esperado)
    {
        var alcance = global ? new AlcanceEnvio(true, null) : new AlcanceEnvio(false, compañiaAjena ? Semilla.ClienteB : Semilla.ClienteA);
        var filtros = new FiltrosConsulta { TenantId = eligioCompania ? Semilla.ClienteA : null };

        alcance.EsDeSuperAdmin(Semilla.ClienteA, filtros).Should().Be(esperado);
    }

    [Fact]
    public async Task Tabla_SinMarcaVaAlFinal_ConTopeDe200_YAviso()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        for (var i = 0; i < 204; i++)
            await ConsultarAsync(Semilla.ClienteA, PlacaA);
        var id = await GuardarConsultaAsync(Ana);

        var r = await ProgramandoAsync(h => h.VistaPreviaAsync(Ana, id.ToString(),
            new SolicitudVistaPrevia { Asunto = "a", Cuerpo = "Antes del cuadro" }, Ct));

        r.Valor!.Total.Should().Be(205);
        r.Valor.Incluidas.Should().Be(200);
        r.Valor.Html.Should().Contain("Se muestran 200 de 205 filas").And.Contain("en Excel");
        r.Valor.Html.IndexOf("Antes del cuadro", StringComparison.Ordinal).Should().BeLessThan(r.Valor.Html.IndexOf("<th ", StringComparison.Ordinal));
    }
}

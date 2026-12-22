using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15165 — «Mis consultas»: del sistema (solo lectura) y propias, con aislamiento por compañía y usuario. Postgres real.</summary>
public sealed class MisConsultasTests : BaseConsulta
{
    private static readonly string[] CamposBasicos = ["fecha", "servicio"];
    private static readonly string[] NombresDelSistema = ["Todas las consultas", "Fallidas", "Por servicio", "Fallidas por motivo"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Alcance Ana => Cliente(Semilla.ClienteA, "ana");

    private async Task<T> ConAsync<T>(Func<MisConsultasHandler, Task<T>> accion)
    {
        await using var db = NuevoContexto();
        return await accion(new MisConsultasHandler(new ConsultasGuardadasRepositorio(db), Reloj));
    }

    private static SolicitudGuardarConsulta Solicitud(string? nombre, FiltrosConsulta? filtros = null) =>
        new() { Nombre = nombre, Filtros = filtros ?? new FiltrosConsulta { Periodo = "30dias" }, Campos = CamposBasicos };

    private Task<ResultadoOperacion<ConsultaDeLista>> GuardarAsync(Alcance quien, string? nombre, FiltrosConsulta? filtros = null) =>
        ConAsync(h => h.CrearAsync(quien, Solicitud(nombre, filtros), Ct));

    private Task<ResultadoOperacion<ListaDeConsultas>> ListarAsync(Alcance quien) => ConAsync(h => h.ListarAsync(quien, Ct));

    [Fact]
    public async Task Guardar_QuedaEnMisConsultas_ComoPropia_ConSusFiltrosYCampos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);

        var r = await GuardarAsync(Ana, "  Fallidas de Alba  ", new FiltrosConsulta
        {
            TenantId = Semilla.ClienteB, Periodo = "propio", Desde = new DateOnly(2026, 12, 1), Hasta = new DateOnly(2026, 12, 15),
            Servicios = ["iruc-consulta"], Resultados = ["fallida"], Placas = "aaa-123,\nAAA12A",
        });
        var lista = await ListarAsync(Ana);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var propia = lista.Valor!.Consultas.Single(c => c.Tipo == "Propia");
        propia.Id.Should().Be(r.Valor!.Id);
        propia.Nombre.Should().Be("Fallidas de Alba");
        propia.SoloLectura.Should().BeFalse();
        propia.Campos.Should().Equal(CamposBasicos);
        propia.Filtros.Placas.Should().Be("AAA123 AAA12A");
        propia.Filtros.Servicios.Should().Equal("IRUC-CONSULTA");
        propia.Filtros.Resultados.Should().Equal("Fallida");
        propia.Filtros.Desde.Should().Be(new DateOnly(2026, 12, 1));
        propia.Filtros.TenantId.Should().BeNull("un cliente no puede dejar guardada otra compañía");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task NombreVacio_PideElNombre_YNoCrea(string? nombre)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);

        var r = await GuardarAsync(Ana, nombre);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores["nombre"].Should().Equal("Escribe un nombre.");
        (await ListarAsync(Ana)).Valor!.Consultas.Should().OnlyContain(c => c.Tipo == "Sistema");
    }

    [Fact]
    public async Task NombreDeMasDe80_OSinCampos_NoSeGuarda()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);

        var largo = await GuardarAsync(Ana, new string('x', 81));
        var sinCampos = await ConAsync(h => h.CrearAsync(Ana, new SolicitudGuardarConsulta { Nombre = "Vacía", Campos = [] }, Ct));
        var justo = await GuardarAsync(Ana, new string('x', 80));

        largo.Estado.Should().Be(EstadoOperacion.Invalido);
        sinCampos.Errores["campos"].Should().Equal("Deja al menos una columna.");
        justo.Estado.Should().Be(EstadoOperacion.Ok);
    }

    [Fact]
    public async Task NombreRepetido_EsConflicto_YNoDuplica_TambienAlRenombrar()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await GuardarAsync(Ana, "Mensual");
        var otra = await GuardarAsync(Ana, "Semanal");

        var repetida = await GuardarAsync(Ana, "mensual");
        var renombrada = await ConAsync(h => h.ActualizarAsync(Ana, otra.Valor!.Id, Solicitud("Mensual"), Ct));

        repetida.Estado.Should().Be(EstadoOperacion.Conflicto);
        repetida.Errores["nombre"].Should().Equal("Ya tienes una consulta con ese nombre.");
        renombrada.Estado.Should().Be(EstadoOperacion.Conflicto);
        (await ListarAsync(Ana)).Valor!.Consultas.Where(c => c.Tipo == "Propia").Select(c => c.Nombre).Should().Equal("Mensual", "Semanal");
    }

    [Fact]
    public async Task Carrera_DeNombreRepetido_LaDetieneElIndiceUnico()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await GuardarAsync(Ana, "Mensual");
        await using var db = NuevoContexto();
        var repo = new ConsultasGuardadasRepositorio(db);

        repo.Agregar(ConsultaGuardada.Crear(Semilla.ClienteA, "ana", "Mensual", "{}", "[]", Semilla.T0));

        (await repo.GuardarAsync(Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task Sistema_SonCuatroParaUnUsuarioComun_SoloLectura_YSeGuardanComoPropias()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);

        var sistema = (await ListarAsync(Ana)).Valor!.Consultas;
        var editar = await ConAsync(h => h.ActualizarAsync(Ana, "sistema-fallidas", Solicitud("Otra"), Ct));
        var borrar = await ConAsync(h => h.BorrarAsync(Ana, "sistema-todas", Ct));
        var fallidas = (await ConAsync(h => h.ObtenerAsync(Ana, "sistema-fallidas", Ct))).Valor!;
        var copia = await ConAsync(h => h.CrearAsync(Ana, new SolicitudGuardarConsulta { Nombre = "Mis fallidas", Filtros = fallidas.Filtros, Campos = fallidas.Campos }, Ct));

        sistema.Select(c => c.Nombre).Should().Equal(NombresDelSistema);
        sistema.Should().OnlyContain(c => c.Tipo == "Sistema" && c.SoloLectura);
        editar.Estado.Should().Be(EstadoOperacion.Conflicto);
        borrar.Estado.Should().Be(EstadoOperacion.Conflicto);
        borrar.Errores["id"].Single().Should().Contain("Guárdala como propia");
        copia.Valor!.Tipo.Should().Be("Propia");
        copia.Valor.Filtros.Resultados.Should().Equal("Fallida");
    }

    [Fact]
    public async Task LaDeOtro_NoSeVe_NiSeEdita_NiSeBorra_TampocoElSuperAdmin()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var deAna = (await GuardarAsync(Ana, "De Ana")).Valor!.Id;
        Alcance[] ajenos = [Cliente(Semilla.ClienteA, "beto"), Cliente(Semilla.ClienteB, "ana"), SuperAdmin()];

        foreach (var otro in ajenos)
        {
            (await ListarAsync(otro)).Valor!.Consultas.Should().OnlyContain(c => c.Tipo == "Sistema");
            (await ConAsync(h => h.ObtenerAsync(otro, deAna, Ct))).Estado.Should().Be(EstadoOperacion.NoEncontrado);
            (await ConAsync(h => h.ActualizarAsync(otro, deAna, Solicitud("Robada"), Ct))).Estado.Should().Be(EstadoOperacion.NoEncontrado);
            (await ConAsync(h => h.BorrarAsync(otro, deAna, Ct))).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        }

        (await ListarAsync(Ana)).Valor!.Consultas.Should().Contain(c => c.Id == deAna && c.Nombre == "De Ana");
    }

    [Fact]
    public async Task ElDueno_EditaYBorra()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = (await GuardarAsync(Ana, "Borrador")).Valor!.Id;
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        var editada = await ConAsync(h => h.ActualizarAsync(Ana, id, Solicitud("Final", new FiltrosConsulta { Periodo = "7dias" }), Ct));
        var borrada = await ConAsync(h => h.BorrarAsync(Ana, id, Ct));

        editada.Valor!.Nombre.Should().Be("Final");
        editada.Valor.Filtros.Periodo.Should().Be("7dias");
        editada.Valor.Actualizada.Should().Be(Semilla.T0.AddMinutes(5));
        borrada.Estado.Should().Be(EstadoOperacion.Ok);
        (await ListarAsync(Ana)).Valor!.Consultas.Should().HaveCount(NombresDelSistema.Length);
    }

    [Fact]
    public async Task Propia_NoNombraColumnasQueElRolActualNoPuedeEjecutar()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var admin = new Alcance(false, Semilla.ClienteA, "ana") { EsAdminCompania = true };
        var creada = await ConAsync(h => h.CrearAsync(admin, new SolicitudGuardarConsulta
        {
            Nombre = "Con dinero", Filtros = new FiltrosConsulta { Periodo = "30dias" }, Campos = ["fecha", "valorCobrado", "ciclo"],
        }, Ct));

        var comoAdmin = await ListarAsync(admin);
        var comoComun = await ListarAsync(Ana);
        var obtenida = await ConAsync(h => h.ObtenerAsync(Ana, creada.Valor!.Id, Ct));

        comoAdmin.Valor!.Consultas.Single(c => c.Tipo == "Propia").Campos.Should().Equal("fecha", "valorCobrado", "ciclo");
        comoComun.Valor!.Consultas.Single(c => c.Tipo == "Propia").Campos.Should().Equal("fecha");
        obtenida.Valor!.Campos.Should().Equal("fecha");
    }

    [Fact]
    public async Task SuperAdminSinCompania_GuardaLaCompaniaElegidaEnLosFiltros()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);

        var r = await GuardarAsync(SuperAdmin(), "Alba", new FiltrosConsulta { TenantId = Semilla.ClienteA, Periodo = "30dias" });
        var lista = await ListarAsync(SuperAdmin());
        var sinCompania = await ListarAsync(new Alcance(false, null, "x"));

        r.Valor!.Filtros.TenantId.Should().Be(Semilla.ClienteA);
        lista.Valor!.Consultas.Should().Contain(c => c.Nombre == "Alba");
        sinCompania.Estado.Should().Be(EstadoOperacion.Prohibido);
    }
}

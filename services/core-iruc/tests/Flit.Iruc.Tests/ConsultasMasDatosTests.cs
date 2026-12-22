using System.Text.Json;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// Más datos en «Consultas»: motivo, ciclo, duración, proveedor, costo y margen por rol; filtros por usuario, origen, motivo y
/// proveedor; opciones de los desplegables; consultas del sistema por rol; retrocompatibilidad. Postgres real salvo lo marcado.
/// </summary>
public sealed class ConsultasMasDatosTests : BaseEnvios
{
    private static readonly string[] Restringidos = ["ciclo", "duracion", "proveedor", "costoProveedor", "margen"];
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Alcance AdminA => new(false, Semilla.ClienteA, "admin-a") { EsAdminCompania = true };

    private static Alcance ComunA => new(false, Semilla.ClienteA, "comun-a");

    private static string[] Todos => [.. CamposConsulta.Todos];

    /// <summary>Cliente A: 3 exitosas web y 1 api de «ana», fallidas de «beto» (no encontrado y sin respuesta). Cliente B: una de «carla».</summary>
    private async Task SembrarAsync()
    {
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 100, precio: 900m, nombre: "Cliente Uno SAS");
        await HabilitarAsync(Semilla.ClienteB, cupo: 100, precio: 900m, nombre: "Cliente Dos SAS");
        for (var i = 0; i < 4; i++)
        {
            await ConsultarAsync(Semilla.ClienteA, $"AAA{i:000}", i == 3 ? "api" : "web", "ana");
            Reloj.Avanzar(TimeSpan.FromMinutes(1));
        }

        Proveedor.Respuesta = new RespuestaProveedor(false, null, 404);
        await ConsultarAsync(Semilla.ClienteA, "BBB001", "web", "beto");
        Proveedor.Respuesta = new RespuestaProveedor(false, null, 500);
        await ConsultarAsync(Semilla.ClienteA, "BBB002", "api", "beto");
        Proveedor.Respuesta = new RespuestaProveedor(true, "{}", 200);
        await ConsultarAsync(Semilla.ClienteB, "CCC001", "web", "carla");
    }

    private async Task<ResultadoOperacion<ResultadoConsultaPersonalizada>> BuscarAsync(Alcance quien, FiltrosConsulta? filtros = null, string[]? campos = null)
    {
        await using var db = NuevoContexto();
        return await new ConsultaPersonalizadaHandler(new ConsumosRepositorio(db), Reloj).EjecutarAsync(
            quien, new SolicitudConsultaPersonalizada { Filtros = filtros ?? new FiltrosConsulta { Periodo = "todo" }, Campos = campos ?? Todos }, Ct);
    }

    private async Task<ResultadoOperacion<OpcionesConsulta>> OpcionesAsync(Alcance quien, Guid? tenant = null)
    {
        await using var db = NuevoContexto();
        return await new ConsultaPersonalizadaHandler(new ConsumosRepositorio(db), Reloj).OpcionesAsync(quien, tenant, Ct);
    }

    private async Task<T> MisAsync<T>(Func<MisConsultasHandler, Task<T>> accion)
    {
        await using var db = NuevoContexto();
        return await accion(new MisConsultasHandler(new ConsultasGuardadasRepositorio(db), Reloj));
    }

    private static List<string?> Col(ResultadoConsultaPersonalizada r, string campo) => [.. r.Filas.Select(f => f[campo] as string)];

    // ---- Sin base de datos ----

    [Fact]
    public void Visibles_CadaCampoNuevoSoloParaQuienCorresponde()
    {
        string[] nuevos = ["motivo", "ciclo", "duracion", "proveedor", "costoProveedor", "margen"];
        CamposConsulta.Visibles(nuevos, false, false).Should().Equal("motivo");
        CamposConsulta.Visibles(nuevos, false, true).Should().Equal("motivo", "ciclo");
        CamposConsulta.Visibles(nuevos, true, true).Should().Equal(nuevos);
        CamposConsulta.Visibles(["margen", "costoProveedor", "fecha"], true, false).Should().Equal("costoProveedor", "fecha");
    }

    [Fact]
    public void Criterio_FiltrosNuevos_SeValidanSoloSiElRolLosUsa()
    {
        var f = new FiltrosConsulta
        {
            Usuarios = [" u1 ", "u1", "u2"], Origenes = ["WEB"], Motivos = ["dato_no_encontrado", "sin_motivo"],
            Proveedores = ["11111111-1111-4111-8111-111111111111"], Orden = "usuario",
        };

        var comun = ReglasConsulta.Criterio(f, Reloj.GetUtcNow()).Criterio!;
        var admin = ReglasConsulta.Criterio(f, Reloj.GetUtcNow(), veUsuarios: true).Criterio!;
        var super = ReglasConsulta.Criterio(f, Reloj.GetUtcNow(), true, true).Criterio!;

        comun.Usuarios.Should().BeEmpty();
        comun.Proveedores.Should().BeEmpty();
        comun.Origenes.Should().Equal("web");
        comun.Motivos.Should().Equal("dato_no_encontrado", "sin_motivo");
        admin.Usuarios.Should().Equal("u1", "u2");
        admin.Proveedores.Should().BeEmpty();
        super.Proveedores.Should().ContainSingle();
        super.Orden.Should().Be("usuario");
    }

    [Theory]
    [InlineData("origenes", "ftp")]
    [InlineData("motivos", "inventado")]
    [InlineData("proveedores", "no-es-guid")]
    [InlineData("orden", "contenido")]
    public void Criterio_ValorDesconocido_EsError(string campo, string valor)
    {
        var f = campo switch
        {
            "origenes" => new FiltrosConsulta { Origenes = [valor] },
            "motivos" => new FiltrosConsulta { Motivos = [valor] },
            "proveedores" => new FiltrosConsulta { Proveedores = [valor] },
            _ => new FiltrosConsulta { Orden = valor },
        };

        var r = ReglasConsulta.Criterio(f, Reloj.GetUtcNow(), true, true);

        r.Criterio.Should().BeNull();
        r.Campo.Should().Be(campo);
    }

    [Fact]
    public void Criterio_ListasMuyLargas_SeRechazan_YOrdenProveedorSoloSuperAdmin()
    {
        var usuarios = new FiltrosConsulta { Usuarios = [.. Enumerable.Range(0, ReglasConsulta.UsuariosMaximos + 1).Select(i => $"u{i}")] };

        ReglasConsulta.Criterio(usuarios, Reloj.GetUtcNow(), true).Campo.Should().Be("usuarios");
        ReglasConsulta.Criterio(usuarios, Reloj.GetUtcNow()).Criterio.Should().NotBeNull("sin permiso el filtro se ignora");
        ReglasConsulta.Criterio(new FiltrosConsulta { Orden = "proveedor" }, Reloj.GetUtcNow(), true).Criterio!.Orden.Should().Be("fecha");
        ReglasConsulta.Criterio(new FiltrosConsulta { Orden = "proveedor" }, Reloj.GetUtcNow(), true, true).Criterio!.Orden.Should().Be("proveedor");
    }

    [Fact]
    public void Criterio_OrdenCiclo_SoloParaQuienVeDinero_YElMensajeListaLosValidosDeQuienPide()
    {
        var ciclo = new FiltrosConsulta { Orden = "ciclo" };
        ReglasConsulta.Criterio(ciclo, Reloj.GetUtcNow()).Criterio!.Orden.Should().Be("fecha");
        ReglasConsulta.Criterio(ciclo, Reloj.GetUtcNow(), true).Criterio!.Orden.Should().Be("ciclo");

        var malo = new FiltrosConsulta { Orden = "zzz" };
        ReglasConsulta.Criterio(malo, Reloj.GetUtcNow()).Error.Should().Be("El orden debe ser fecha, servicio, usuario o motivo.");
        ReglasConsulta.Criterio(malo, Reloj.GetUtcNow(), true).Error.Should().Be("El orden debe ser fecha, servicio, usuario, motivo o ciclo.");
        ReglasConsulta.Criterio(malo, Reloj.GetUtcNow(), true, true).Error.Should().Be("El orden debe ser fecha, servicio, usuario, motivo, ciclo o proveedor.");
    }

    [Fact]
    public void FiltrosViejos_SinLosNuevos_SeLeenIgual()
    {
        var f = JsonSerializer.Deserialize<FiltrosConsulta>("""{"periodo":"todo","servicios":["A"],"orden":"servicio"}""", Web)!;

        f.Usuarios.Should().BeNull();
        var c = ReglasConsulta.Criterio(f, Reloj.GetUtcNow()).Criterio!;
        c.Usuarios.Should().BeEmpty();
        c.Origenes.Should().BeEmpty();
        c.Motivos.Should().BeEmpty();
        c.Proveedores.Should().BeEmpty();
        c.PorServicio.Should().BeTrue();
    }

    [Fact]
    public void SistemaPorRol_LasExclusivasNoSeListanNiSeBuscan()
    {
        var comun = ConsultasDelSistema.Para(ComunA).Select(c => c.Nombre);
        var admin = ConsultasDelSistema.Para(AdminA).Select(c => c.Nombre);
        var super = ConsultasDelSistema.Para(SuperAdmin()).Select(c => c.Nombre);

        comun.Should().Equal("Todas las consultas", "Fallidas", "Por servicio", "Fallidas por motivo");
        admin.Should().Equal("Todas las consultas", "Fallidas", "Por servicio", "Fallidas por motivo", "Por persona", "Consumo por ciclo");
        super.Should().Equal(
            "Todas las consultas", "Fallidas", "Por servicio", "Fallidas por motivo", "Por persona", "Consumo por ciclo", "Rendimiento de proveedores", "Costo y margen");
        ConsultasDelSistema.Buscar(AdminA, "sistema-costo-y-margen").Should().BeNull();
        ConsultasDelSistema.Buscar(ComunA, "sistema-por-persona").Should().BeNull();
        ConsultasDelSistema.Buscar(SuperAdmin(), "sistema-costo-y-margen").Should().NotBeNull();
        foreach (var rol in new[] { ComunA, AdminA })
            ConsultasDelSistema.Para(rol).SelectMany(c => c.Campos).Should().NotContain(["duracion", "proveedor", "costoProveedor", "margen"]);
        ConsultasDelSistema.Para(ComunA).SelectMany(c => c.Campos).Should().NotContain(["ciclo", "valorCobrado", "compania"]);
    }

    // ---- Con base de datos ----

    [Fact]
    public async Task CamposNuevos_CadaRolSoloRecibeLosSuyos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var comun = (await BuscarAsync(ComunA)).Valor!;
        var admin = (await BuscarAsync(AdminA)).Valor!;
        var super = (await BuscarAsync(SuperAdmin(), new FiltrosConsulta { Periodo = "todo", TenantId = Semilla.ClienteA })).Valor!;

        comun.Campos.Should().Contain("motivo").And.NotContain(Restringidos);
        comun.Filas.Should().OnlyContain(f => !Restringidos.Any(f.ContainsKey));
        admin.Campos.Should().Contain(["motivo", "ciclo", "valorCobrado"]).And.NotContain(["duracion", "proveedor", "costoProveedor", "margen"]);
        admin.Filas.Should().OnlyContain(f => f.ContainsKey("ciclo") && !f.ContainsKey("proveedor") && !f.ContainsKey("margen"));
        super.Campos.Should().Contain(Restringidos);
        super.Filas.Should().OnlyContain(f => f.ContainsKey("duracion") && f.ContainsKey("costoProveedor"));
        JsonSerializer.Serialize(comun, Web).Should().NotContain("costoProveedor").And.NotContain("\"totalCosto\":0").And.Contain("\"totalCosto\":null");
    }

    [Fact]
    public async Task Valores_MotivoSoloSiFallo_ProveedorCostoMargenYTotales()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var super = (await BuscarAsync(SuperAdmin(), new FiltrosConsulta { Periodo = "todo", TenantId = Semilla.ClienteA })).Valor!;
        var admin = (await BuscarAsync(AdminA)).Valor!;
        var comun = (await BuscarAsync(ComunA)).Valor!;

        var porPlaca = super.Filas.ToDictionary(f => (string)f["placa"]!);
        porPlaca["AAA000"]["motivo"].Should().BeNull();
        porPlaca["BBB001"]["motivo"].Should().Be(MotivosFallo.Texto(MotivosFallo.DatoNoEncontrado));
        porPlaca["BBB002"]["motivo"].Should().Be(MotivosFallo.Texto(MotivosFallo.ProveedorSinRespuesta));
        porPlaca["AAA000"]["ciclo"].Should().Be(1);
        porPlaca["AAA000"]["proveedor"].Should().BeOfType<string>().Which.Should().NotBeNullOrEmpty();
        var costo = (decimal)porPlaca["AAA000"]["costoProveedor"]!;
        costo.Should().BeGreaterThan(0m);
        porPlaca["AAA000"]["margen"].Should().Be(900m - costo);
        porPlaca["BBB001"]["costoProveedor"].Should().Be(0m);
        super.TotalCobrado.Should().Be(3600m);
        super.TotalCosto.Should().Be(4 * costo);
        super.TotalMargen.Should().Be(3600m - 4 * costo);
        admin.TotalCosto.Should().BeNull();
        admin.TotalMargen.Should().BeNull();
        comun.TotalCosto.Should().BeNull();
        Col(comun, "motivo").Count(m => m is not null).Should().Be(2);
    }

    [Fact]
    public async Task Filtros_UsuarioOrigenMotivo_SoloDentroDeLaCompania()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var ana = await BuscarAsync(AdminA, new FiltrosConsulta { Periodo = "todo", Usuarios = ["ana"] });
        var carlaDesdeA = await BuscarAsync(AdminA, new FiltrosConsulta { Periodo = "todo", Usuarios = ["carla"] });
        var comunIgnora = await BuscarAsync(ComunA, new FiltrosConsulta { Periodo = "todo", Usuarios = ["ana"] });
        var api = await BuscarAsync(AdminA, new FiltrosConsulta { Periodo = "todo", Origenes = ["api"] });
        var noEncontrado = await BuscarAsync(ComunA, new FiltrosConsulta { Periodo = "todo", Motivos = ["dato_no_encontrado"] });
        var dos = await BuscarAsync(ComunA, new FiltrosConsulta { Periodo = "todo", Motivos = ["dato_no_encontrado", "proveedor_sin_respuesta"] });
        var combinado = await BuscarAsync(AdminA, new FiltrosConsulta { Periodo = "todo", Usuarios = ["beto"], Origenes = ["api"] });
        var todo = await BuscarAsync(SuperAdmin());

        ana.Valor!.Total.Should().Be(4);
        carlaDesdeA.Valor!.Total.Should().Be(0, "carla es de otra compañía");
        comunIgnora.Valor!.Total.Should().Be(6, "el usuario común no filtra por persona");
        api.Valor!.Total.Should().Be(2);
        noEncontrado.Valor!.Total.Should().Be(1);
        dos.Valor!.Total.Should().Be(2);
        combinado.Valor!.Total.Should().Be(1);
        todo.Valor!.Total.Should().Be(7);
    }

    [Fact]
    public async Task Filtro_Proveedores_SoloSuperAdmin_ElAdminLoIgnora()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var propio = await BuscarAsync(SuperAdmin(), new FiltrosConsulta { Periodo = "todo", Proveedores = [ProveedorId.ToString()] });
        var otro = await BuscarAsync(SuperAdmin(), new FiltrosConsulta { Periodo = "todo", Proveedores = [Guid.NewGuid().ToString()] });
        var admin = await BuscarAsync(AdminA, new FiltrosConsulta { Periodo = "todo", Proveedores = [Guid.NewGuid().ToString()] });

        propio.Valor!.Total.Should().Be(7);
        otro.Valor!.Total.Should().Be(0);
        admin.Valor!.Total.Should().Be(6);
    }

    [Fact]
    public async Task Orden_PorUsuario_YPorMotivo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var usuario = await BuscarAsync(AdminA, new FiltrosConsulta { Periodo = "todo", Orden = "usuario" }, ["placa"]);
        var motivo = await BuscarAsync(AdminA, new FiltrosConsulta { Periodo = "todo", Resultados = ["fallida"], Orden = "motivo" }, ["motivo"]);

        Col(usuario.Valor!, "placa").Should().Equal("AAA003", "AAA002", "AAA001", "AAA000", "BBB002", "BBB001");
        Col(motivo.Valor!, "motivo").Should().Equal(MotivosFallo.Texto(MotivosFallo.DatoNoEncontrado), MotivosFallo.Texto(MotivosFallo.ProveedorSinRespuesta));
    }

    [Fact]
    public async Task Opciones_PorRol()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var comun = (await OpcionesAsync(ComunA)).Valor!;
        var admin = (await OpcionesAsync(AdminA, Semilla.ClienteB)).Valor!;
        var superB = (await OpcionesAsync(SuperAdmin(), Semilla.ClienteB)).Valor!;
        var superTodas = (await OpcionesAsync(SuperAdmin())).Valor!;
        var sinCompania = await OpcionesAsync(new Alcance(false, null, "x"));

        comun.Usuarios.Should().BeEmpty();
        comun.Proveedores.Should().BeEmpty();
        comun.Origenes.Select(o => o.Codigo).Should().Equal("web", "api");
        comun.Origenes[0].Texto.Should().Be("Portal web");
        comun.Motivos.Select(m => m.Codigo).Should().Contain(["dato_no_encontrado", "dato_invalido", "sin_motivo"]);
        comun.Motivos.Should().OnlyContain(m => m.Texto.Length > 0);
        admin.Usuarios.Select(u => u.Id).Should().Equal("ana", "beto");
        admin.Proveedores.Should().BeEmpty();
        superB.Usuarios.Select(u => u.Id).Should().Equal("carla");
        superB.Proveedores.Should().ContainSingle().Which.Codigo.Should().Be(ProveedorId.ToString("D"));
        superTodas.Usuarios.Select(u => u.Id).Should().BeEquivalentTo("ana", "beto", "carla");
        sinCompania.Estado.Should().Be(EstadoOperacion.Prohibido);
    }

    [Fact]
    public async Task Sistema_ExclusivasPorRol_NoSeObtienenPorId()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);

        var lista = (await MisAsync(h => h.ListarAsync(AdminA, Ct))).Valor!.Consultas;
        var admin = await MisAsync(h => h.ObtenerAsync(AdminA, "sistema-costo-y-margen", Ct));
        var comun = await MisAsync(h => h.ObtenerAsync(ComunA, "sistema-consumo-por-ciclo", Ct));
        var super = await MisAsync(h => h.ObtenerAsync(SuperAdmin(), "sistema-costo-y-margen", Ct));
        var porPersona = (await MisAsync(h => h.ObtenerAsync(AdminA, "sistema-por-persona", Ct))).Valor!;

        lista.Select(c => c.Nombre).Should().NotContain(["Costo y margen", "Rendimiento de proveedores"]);
        admin.Estado.Should().Be(EstadoOperacion.NoEncontrado);
        comun.Estado.Should().Be(EstadoOperacion.NoEncontrado);
        super.Valor!.Campos.Should().Equal("servicio", "valorCobrado", "costoProveedor", "margen", "compania", "fecha");
        porPersona.Filtros.Orden.Should().Be("usuario");
    }

    [Fact]
    public async Task Sistema_TodasYFallidas_ConUsuarioComun_NoTraenCamposRestringidos_Y_SeEjecutan()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        foreach (var id in new[] { "sistema-todas", "sistema-fallidas", "sistema-fallidas-por-motivo" })
        {
            var c = (await MisAsync(h => h.ObtenerAsync(ComunA, id, Ct))).Valor!;
            c.Campos.Should().NotContain(Restringidos).And.NotContain(["valorCobrado", "compania"]);
            var r = await BuscarAsync(ComunA, c.Filtros, [.. c.Campos]);
            r.Estado.Should().Be(EstadoOperacion.Ok);
            r.Valor!.Filas.Should().NotBeEmpty().And.OnlyContain(f => !Restringidos.Any(f.ContainsKey));
        }
    }

    [Fact]
    public async Task Sistema_ConsumoPorCicloYCostoYMargen_SeEjecutan()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var ciclo = (await MisAsync(h => h.ObtenerAsync(AdminA, "sistema-consumo-por-ciclo", Ct))).Valor!;
        var costo = (await MisAsync(h => h.ObtenerAsync(SuperAdmin(), "sistema-costo-y-margen", Ct))).Valor!;
        var rendimiento = (await MisAsync(h => h.ObtenerAsync(SuperAdmin(), "sistema-rendimiento-proveedores", Ct))).Valor!;

        var a = await BuscarAsync(AdminA, ciclo.Filtros, [.. ciclo.Campos]);
        var b = await BuscarAsync(SuperAdmin(), costo.Filtros, [.. costo.Campos]);
        var c = await BuscarAsync(SuperAdmin(), rendimiento.Filtros, [.. rendimiento.Campos]);

        a.Valor!.Total.Should().Be(6);
        b.Valor!.Total.Should().Be(5, "solo las exitosas de ambas compañías");
        b.Valor.Filas.Should().OnlyContain(f => f.ContainsKey("margen") && f.ContainsKey("compania"));
        c.Valor!.Total.Should().Be(7);
        c.Valor.Filas.Should().OnlyContain(f => f.ContainsKey("duracion") && f.ContainsKey("proveedor"));
    }

    [Fact]
    public async Task Guardar_NoDejaCamposNiFiltrosQueElRolNoUsa_ElAdminSi()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        var filtros = new FiltrosConsulta { Periodo = "todo", Usuarios = ["ana"], Proveedores = [ProveedorId.ToString()], Origenes = ["WEB"], Motivos = ["otro"], Orden = "motivo" };
        string[] campos = ["fecha", "motivo", "ciclo", "duracion", "margen"];

        var comun = (await MisAsync(h => h.CrearAsync(ComunA, new SolicitudGuardarConsulta { Nombre = "C", Filtros = filtros, Campos = campos }, Ct))).Valor!;
        var admin = (await MisAsync(h => h.CrearAsync(AdminA, new SolicitudGuardarConsulta { Nombre = "A", Filtros = filtros, Campos = campos }, Ct))).Valor!;
        var super = (await MisAsync(h => h.CrearAsync(SuperAdmin(), new SolicitudGuardarConsulta { Nombre = "S", Filtros = filtros, Campos = campos }, Ct))).Valor!;

        comun.Campos.Should().Equal("fecha", "motivo");
        comun.Filtros.Usuarios.Should().BeNull();
        comun.Filtros.Proveedores.Should().BeNull();
        comun.Filtros.Origenes.Should().Equal("web");
        comun.Filtros.Motivos.Should().Equal("otro");
        comun.Filtros.Orden.Should().Be("motivo");
        admin.Campos.Should().Equal("fecha", "motivo", "ciclo");
        admin.Filtros.Usuarios.Should().Equal("ana");
        admin.Filtros.Proveedores.Should().BeNull();
        super.Campos.Should().Equal(campos);
        super.Filtros.Proveedores.Should().Equal(ProveedorId.ToString("D"));
    }

    [Fact]
    public async Task Correo_ColumnasNuevasConSusEncabezados_SegunElRol_YLasViejasSiguenIgual()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();
        var nueva = ConsultaGuardada.Crear(
            Semilla.ClienteA, "admin-a", "Nueva", $$"""{"periodo":"todo","tenantId":"{{Semilla.ClienteA}}"}""",
            """["fecha","motivo","ciclo","duracion","proveedor","costoProveedor","margen","valorCobrado"]""", Semilla.T0);
        var delCliente = ConsultaGuardada.Crear(
            Semilla.ClienteA, "admin-a", "Nueva", """{"periodo":"todo"}""",
            """["fecha","motivo","ciclo","duracion","proveedor","costoProveedor","margen","valorCobrado"]""", Semilla.T0);
        var vieja = ConsultaGuardada.Crear(Semilla.ClienteA, "admin-a", "Vieja", """{"periodo":"todo"}""", """["fecha","placa","valorCobrado"]""", Semilla.T0);
        var sinFiltros = new FiltrosConsulta { TenantId = Semilla.ClienteA };

        var super = await Armador(db).ArmarAsync(nueva, AlcanceEnvio.De(SuperAdmin(), sinFiltros), "R", "{{tabla}}", Ct);
        var admin = await Armador(db).ArmarAsync(delCliente, AlcanceEnvio.De(AdminA, sinFiltros), "R", "{{tabla}}", Ct);
        var comun = await Armador(db).ArmarAsync(delCliente, AlcanceEnvio.De(ComunA, sinFiltros), "R", "{{tabla}}", Ct);
        var antigua = await Armador(db).ArmarAsync(vieja, AlcanceEnvio.De(AdminA, new FiltrosConsulta()), "R", "{{tabla}}", Ct);

        super.Html.Should().Contain("Motivo").And.Contain("Ciclo").And.Contain("Duraci&#243;n").And.Contain("Proveedor")
            .And.Contain("Costo del proveedor").And.Contain("Margen").And.Contain(" ms");
        admin.Html.Should().Contain("Motivo").And.Contain("Ciclo").And.NotContain("Duraci&#243;n").And.NotContain("Proveedor").And.NotContain("Margen");
        comun.Html.Should().Contain("Motivo").And.NotContain("Ciclo").And.NotContain("Valor cobrado").And.NotContain("Costo del proveedor");
        antigua.Html.Should().Contain("Placa").And.Contain("Valor cobrado").And.NotContain("Motivo").And.NotContain("Ciclo");
    }

    [Fact]
    public async Task Correo_ConFiltroDeUsuario_SoloLoAplicaElAdmin()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();
        var c = ConsultaGuardada.Crear(Semilla.ClienteA, "admin-a", "Ana", """{"periodo":"todo","usuarios":["ana"]}""", """["fecha"]""", Semilla.T0);

        var admin = await Armador(db).ArmarAsync(c, AlcanceEnvio.De(AdminA, new FiltrosConsulta()), "R", "{{tabla}}", Ct);
        var comun = await Armador(db).ArmarAsync(c, AlcanceEnvio.De(ComunA, new FiltrosConsulta()), "R", "{{tabla}}", Ct);

        admin.Total.Should().Be(4);
        comun.Total.Should().Be(6);
    }
}

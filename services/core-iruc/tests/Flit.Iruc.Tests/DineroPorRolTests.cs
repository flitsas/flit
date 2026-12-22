using System.Security.Claims;
using System.Text.Json;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// Dinero solo para el administrador de la compañía (Super Admin o AdminCompany): consulta personalizada con «Valor cobrado» y
/// «Desde», historial y reporte sin valores para el usuario común, consumo por usuario, «Mi cupo» y recargas. Postgres real.
/// </summary>
public sealed class DineroPorRolTests : BaseEnvios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static Alcance AdminA => new(false, Semilla.ClienteA, "admin-a") { EsAdminCompania = true };

    private static Alcance AdminB => new(false, Semilla.ClienteB, "admin-b") { EsAdminCompania = true };

    private static Alcance ComunA => new(false, Semilla.ClienteA, "comun-a");

    private ConsultaPersonalizadaHandler Personalizada(IrucDb db) => new(new ConsumosRepositorio(db), Reloj);

    private ReportesHandler Reportes(IrucDb db) => new(new ConsumosRepositorio(db), Reloj);

    private static HistorialHandler Historial(IrucDb db) => new(new ConsumosRepositorio(db), Cifrador);

    private MiCupoHandler MiCupo(IrucDb db) =>
        new(new CatalogoRepositorio(db), new HabilitacionesRepositorio(db), new ConsumosRepositorio(db), Contador, Reloj, Semilla.Log<MiCupoHandler>());

    private static ClaimsPrincipal Token(string sub, params (string Tipo, string Valor)[] claims) =>
        new(new ClaimsIdentity(
            [new Claim("sub", sub), new Claim("tenant_id", Semilla.ClienteA.ToString()), .. claims.Select(c => new Claim(c.Tipo, c.Valor))],
            "prueba"));

    /// <summary>Cliente A: 12 consultas exitosas a 900 (6 por web de «ana», 6 por api) y una fallida de «beto». Cliente B: una.</summary>
    private async Task SembrarAsync()
    {
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 100, precio: 900m, nombre: "Cliente Uno SAS");
        await HabilitarAsync(Semilla.ClienteB, cupo: 100, precio: 900m, nombre: "Cliente Dos SAS");
        for (var i = 0; i < 12; i++)
        {
            await ConsultarAsync(Semilla.ClienteA, $"AAA{i:000}", i % 2 == 0 ? "web" : "api", "ana");
            Reloj.Avanzar(TimeSpan.FromMinutes(1));
        }

        Proveedor.Respuesta = new RespuestaProveedor(false, null, 500);
        await ConsultarAsync(Semilla.ClienteA, "BBB001", "web", "beto");
        Proveedor.Respuesta = new RespuestaProveedor(true, "{}", 200);
        await ConsultarAsync(Semilla.ClienteB, "CCC001", "web", "carla");
    }

    private async Task<ResultadoOperacion<ResultadoConsultaPersonalizada>> BuscarAsync(Alcance quien, string[] campos, int? tamano = null, FiltrosConsulta? filtros = null)
    {
        await using var db = NuevoContexto();
        return await Personalizada(db).EjecutarAsync(
            quien, new SolicitudConsultaPersonalizada { Filtros = filtros ?? new FiltrosConsulta { Periodo = "todo" }, Campos = campos, Tamano = tamano }, Ct);
    }

    // ---- Quién ve dinero ----

    [Fact]
    public void Alcance_AdminCompanyYSuperAdminVenDinero_ElUsuarioComunNo_ElTokenDeServicioTampoco()
    {
        Alcance.De(Token("11111111-1111-4111-8111-aaaaaaaaaaaa", ("role", "AdminCompany"))).VeDinero.Should().BeTrue();
        Alcance.De(Token("11111111-1111-4111-8111-aaaaaaaaaaaa", ("role_code", "admincompany"))).VeDinero.Should().BeTrue();
        Alcance.De(Token("11111111-1111-4111-8111-aaaaaaaaaaaa", ("role", "SuperAdmin"))).VeDinero.Should().BeTrue();
        Alcance.De(Token("11111111-1111-4111-8111-aaaaaaaaaaaa", ("role", "Radicador"))).VeDinero.Should().BeFalse();
        // Revisión del commit 11157f5c7 (I-2): el administrador de IRUC cuenta como administrador de la compañía, igual que en integraciones.
        Alcance.De(Token("11111111-1111-4111-8111-aaaaaaaaaaaa", ("role_code", "admin_iruc"))).VeDinero.Should().BeTrue();
        Alcance.De(Token("11111111-1111-4111-8111-aaaaaaaaaaaa")).VeDinero.Should().BeFalse();
        Alcance.De(Token("svc-core-api", ("role", "AdminCompany"))).VeDinero.Should().BeFalse();
    }

    [Fact]
    public void Visibles_QuitaValorCobradoSinDinero_YCompaniaSinSuperAdmin_ConRespaldo()
    {
        CamposConsulta.Visibles(["fecha", "valorCobrado", "compania"], false, false).Should().Equal("fecha");
        CamposConsulta.Visibles(["fecha", "valorCobrado", "compania"], false, true).Should().Equal("fecha", "valorCobrado");
        CamposConsulta.Visibles(["fecha", "valorCobrado", "compania"], true, true).Should().Equal("fecha", "valorCobrado", "compania");
        CamposConsulta.Visibles(["valorCobrado"], false, false).Should().Equal("fecha", "servicio", "resultado", "quienConsulto", "placa", "desde", "motivo");
    }

    private static List<string> Columnas(ConsultaGuardada c) => JsonSerializer.Deserialize<List<string>>(c.Columnas, Web)!;

    // ---- Consulta personalizada ----

    [Fact]
    public async Task ConsultaPersonalizada_ValorCobradoYDesde_SoloElAdminVeElValor_Y_TotalCobradoSumaTodoElFiltro()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        string[] campos = ["placa", "valorCobrado", "desde"];

        var admin = await BuscarAsync(AdminA, campos, tamano: 10);
        var super = await BuscarAsync(SuperAdmin(), campos, tamano: 10, filtros: new FiltrosConsulta { Periodo = "todo", TenantId = Semilla.ClienteA });
        var comun = await BuscarAsync(ComunA, campos, tamano: 10);

        admin.Valor!.Total.Should().Be(13);
        admin.Valor.Filas.Should().HaveCount(10, "la página trae 10, pero el total cubre las 13 filas");
        admin.Valor.TotalCobrado.Should().Be(12 * 900m);
        admin.Valor.Campos.Should().Equal("placa", "valorCobrado", "desde");
        super.Valor!.TotalCobrado.Should().Be(12 * 900m);
        comun.Valor!.TotalCobrado.Should().BeNull();
        comun.Valor.Campos.Should().Equal("placa", "desde");
        comun.Valor.Filas.Should().OnlyContain(f => !f.ContainsKey("valorCobrado") && f.ContainsKey("desde"));
        JsonSerializer.Serialize(comun.Valor).Should().NotContain("valorCobrado").And.NotContain("\"TotalCobrado\":9");
    }

    [Fact]
    public async Task ConsultaPersonalizada_ValorEsCeroSiFallo_YDesdeEsLegible()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var r = await BuscarAsync(AdminA, ["placa", "valorCobrado", "desde"], filtros: new FiltrosConsulta { Periodo = "todo", Placas = "BBB001,AAA000,AAA001" });

        var filas = r.Valor!.Filas.ToDictionary(f => (string)f["placa"]!);
        filas["BBB001"]["valorCobrado"].Should().Be(0m);
        filas["AAA000"]["valorCobrado"].Should().Be(900m);
        filas["AAA000"]["desde"].Should().Be("Portal web");
        filas["AAA001"]["desde"].Should().Be("Integración (API)");
        r.Valor.TotalCobrado.Should().Be(1800m);
    }

    [Fact]
    public async Task ConsultaPersonalizada_SinPedirValorCobrado_ElAdminIgualRecibeElTotal_Y_ComunSigueRecibiendoLosCamposViejos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var admin = await BuscarAsync(AdminB, ["fecha", "placa"]);
        var comun = await BuscarAsync(ComunA, ["fecha", "placa"]);

        admin.Valor!.Campos.Should().Equal("fecha", "placa");
        admin.Valor.TotalCobrado.Should().Be(900m);
        comun.Valor!.Campos.Should().Equal("fecha", "placa");
        comun.Valor.TotalCobrado.Should().BeNull();
    }

    [Fact]
    public async Task ConsultaGuardada_DelUsuarioComun_NoGuardaValorCobrado_ElAdminSi()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();

        var comun = await GuardarConsultaAsync(ComunA, "Comun", null, "placa", "valorCobrado", "desde");
        var admin = await GuardarConsultaAsync(AdminA, "Admin", null, "placa", "valorCobrado", "desde");

        await using var db = NuevoContexto();
        var repo = new ConsultasGuardadasRepositorio(db);
        Columnas((await repo.ObtenerAsync(comun, Semilla.ClienteA, "comun-a", Ct))!).Should().Equal("placa", "desde");
        Columnas((await repo.ObtenerAsync(admin, Semilla.ClienteA, "admin-a", Ct))!).Should().Equal("placa", "valorCobrado", "desde");
    }

    // ---- Correo / Excel ----

    [Fact]
    public async Task Correo_LlevaValorCobradoDesdeYTotalCobrado_SoloParaQuienVeDinero()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        var id = await GuardarConsultaAsync(AdminA, "Con dinero", null, "placa", "valorCobrado", "desde");
        await using var db = NuevoContexto();
        var consulta = (await new ConsultasGuardadasRepositorio(db).ObtenerAsync(id, Semilla.ClienteA, "admin-a", Ct))!;

        var admin = await Armador(db).ArmarAsync(consulta, AlcanceEnvio.De(AdminA, new FiltrosConsulta()), "Reporte", "{{tabla}}", Ct);
        var comun = await Armador(db).ArmarAsync(consulta, AlcanceEnvio.De(ComunA, new FiltrosConsulta()), "Reporte", "{{tabla}}", Ct);

        admin.Html.Should().Contain("Valor cobrado").And.Contain("Desde").And.Contain("Portal web").And.Contain("Integraci&#243;n (API)")
            .And.Contain("$ 900").And.Contain("Total cobrado: $ 10.800");
        admin.Total.Should().Be(13);
        comun.Html.Should().Contain("Desde").And.NotContain("Valor cobrado").And.NotContain("Total cobrado").And.NotContain("$ 900");
    }

    [Fact]
    public async Task Correo_ConsultaGuardadaAntigua_SigueIgual_SinColumnasNuevasNiTotal()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();
        var antigua = ConsultaGuardada.Crear(Semilla.ClienteA, "admin-a", "Vieja", """{"periodo":"todo"}""", """["fecha","placa","quienConsulto"]""", Semilla.T0);

        var correo = await Armador(db).ArmarAsync(antigua, AlcanceEnvio.De(AdminA, new FiltrosConsulta()), "Vieja", "{{tabla}}", Ct);

        correo.Html.Should().Contain("Placa").And.Contain("Qui&#233;n consult&#243;").And.NotContain("Valor cobrado").And.NotContain("Desde").And.NotContain("Total cobrado");
        (await BuscarAsync(AdminA, ["fecha", "placa", "quienConsulto"])).Valor!.Filas.Should().HaveCount(13);
    }

    // ---- Historial y detalle ----

    [Fact]
    public async Task Historial_ExponePlacaYDesde_Y_ElPrecioSoloAlAdmin()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var admin = await Historial(db).ListarAsync(AdminA, null, null, null, null, null, 1, 50, Ct);
        var comun = await Historial(db).ListarAsync(ComunA, null, null, null, null, null, 1, 50, Ct);

        admin.Valor!.Should().HaveCount(13);
        admin.Valor!.Where(i => i.Resultado == "Exitosa").Should().OnlyContain(i => i.PrecioCobrado == 900m);
        admin.Valor.Should().OnlyContain(i => i.Placa != null && (i.Desde == "Portal web" || i.Desde == "Integración (API)"));
        comun.Valor!.Should().HaveCount(13).And.OnlyContain(i => i.PrecioCobrado == null && i.Placa != null);
        JsonSerializer.Serialize(comun.Valor, Web)
            .Should().NotContain("\"precioCobrado\":900", "el usuario común no recibe el precio (los GUID pueden contener «900»)");
    }

    [Fact]
    public async Task Detalle_PrecioSoloAlAdmin_YTraePlacaYDesde()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();
        var id = (await Historial(db).ListarAsync(AdminA, null, null, null, null, "Exitosa", 1, 50, Ct)).Valor![0].Id;

        var admin = await Historial(db).DetalleAsync(AdminA, id, Ct);
        var comun = await Historial(db).DetalleAsync(ComunA, id, Ct);

        admin.Valor!.PrecioCobrado.Should().Be(900m);
        admin.Valor.Placa.Should().NotBeNull();
        admin.Valor.Desde.Should().NotBeNullOrEmpty();
        comun.Valor!.PrecioCobrado.Should().BeNull();
        comun.Valor.Placa.Should().Be(admin.Valor.Placa);
    }

    // ---- Resumen (/reportes) ----

    [Fact]
    public async Task Resumen_UsuarioComun_NuncaRecibeDinero_ElAdminSi_YCostoYMargenSiguenSoloDelSuperAdmin()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();
        var desde = Semilla.T0;
        var hasta = Semilla.T0.AddDays(5);

        var comun = (await Reportes(db).ResumenAsync(ComunA, null, desde, hasta, Ct)).Valor!;
        var admin = (await Reportes(db).ResumenAsync(AdminA, null, desde, hasta, Ct)).Valor!;
        var super = (await Reportes(db).ResumenAsync(SuperAdmin(), Semilla.ClienteA, desde, hasta, Ct)).Valor!;

        comun.Filas.Should().OnlyContain(f => f.Ingreso == null && f.Costo == null && f.Margen == null);
        comun.Totales.Ingreso.Should().BeNull();
        comun.Totales.Consultas.Should().Be(13);
        admin.Totales.Ingreso.Should().Be(12 * 900m);
        admin.Totales.Costo.Should().BeNull();
        admin.Filas.Should().OnlyContain(f => f.Ingreso != null && f.Costo == null && f.Margen == null);
        super.Totales.Costo.Should().NotBeNull();
        super.Totales.Margen.Should().NotBeNull();
    }

    [Fact]
    public async Task Resumen_RangoMaximoDe366Dias_YElLimiteSuperiorEsInclusivo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();
        var ultima = Semilla.T0.AddMinutes(11); // la consulta número 12 del cliente A

        var exacto = await Reportes(db).ResumenAsync(AdminA, null, Semilla.T0, ultima, Ct);
        var largo = await Reportes(db).ResumenAsync(AdminA, null, Semilla.T0, Semilla.T0.AddDays(367), Ct);
        var limite = await Reportes(db).ResumenAsync(AdminA, null, Semilla.T0, Semilla.T0.AddDays(366), Ct);

        exacto.Valor!.Totales.Exitosas.Should().Be(12, "la fila que ocurre justo en «hasta» entra");
        largo.Estado.Should().Be(EstadoOperacion.Invalido);
        largo.Errores["desde"].Should().Equal("El rango máximo es de 366 días.");
        limite.Estado.Should().Be(EstadoOperacion.Ok);
    }

    // ---- Por usuario ----

    [Fact]
    public async Task PorUsuario_AdminVeLosDeSuCompania_Agregados_ConTotales()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var r = await Reportes(db).PorUsuarioAsync(AdminA, null, Semilla.T0, Semilla.T0.AddDays(5), Ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Filas.Select(f => f.Usuario).Should().Equal("ana", "beto");
        var ana = r.Valor.Filas[0];
        (ana.Consultas, ana.Exitosas, ana.Fallidas, ana.Gasto).Should().Be((12, 12, 0, 10800m));
        var beto = r.Valor.Filas[1];
        (beto.Consultas, beto.Exitosas, beto.Fallidas, beto.Gasto).Should().Be((1, 0, 1, 0m));
        r.Valor.Totales.Should().Be(new TotalesPorUsuario(13, 12, 1, 10800m));
        r.Valor.Filas.Select(f => f.Usuario).Should().NotContain("carla");
    }

    [Fact]
    public async Task PorUsuario_UsuarioComun_Es403ConMensajeEnTu_YOtraCompaniaTambien()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var comun = await Reportes(db).PorUsuarioAsync(ComunA, null, null, null, Ct);
        var otra = await Reportes(db).PorUsuarioAsync(AdminA, Semilla.ClienteB, null, null, Ct);

        comun.Estado.Should().Be(EstadoOperacion.Prohibido);
        comun.Valor.Should().BeNull();
        comun.Errores.Values.SelectMany(v => v).Should().ContainSingle().Which.Should().Contain("Solo el administrador");
        otra.Estado.Should().Be(EstadoOperacion.Prohibido);
        otra.Valor.Should().BeNull();
    }

    [Fact]
    public async Task PorUsuario_SuperAdminFiltraCompania_O_VeTodas_Y_ValidaElRango()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var b = await Reportes(db).PorUsuarioAsync(SuperAdmin(), Semilla.ClienteB, Semilla.T0, Semilla.T0.AddDays(5), Ct);
        var todas = await Reportes(db).PorUsuarioAsync(SuperAdmin(), null, Semilla.T0, Semilla.T0.AddDays(5), Ct);
        var malo = await Reportes(db).PorUsuarioAsync(AdminA, null, Semilla.T0.AddDays(2), Semilla.T0, Ct);
        var largo = await Reportes(db).PorUsuarioAsync(AdminA, null, Semilla.T0, Semilla.T0.AddDays(400), Ct);

        b.Valor!.Filas.Select(f => f.Usuario).Should().Equal("carla");
        todas.Valor!.Filas.Select(f => f.Usuario).Should().BeEquivalentTo("ana", "beto", "carla");
        malo.Estado.Should().Be(EstadoOperacion.Invalido);
        largo.Estado.Should().Be(EstadoOperacion.Invalido);
    }

    // ---- Mi cupo ----

    [Fact]
    public async Task MiCupo_AdminVeSaldoPrecioYCuantoAlcanza_AlRitmoDeLos30Dias()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var r = await MiCupo(db).ObtenerAsync(AdminA, null, Ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var s = r.Valor!.Servicios.Should().ContainSingle().Subject;
        s.ServicioCodigo.Should().Be(Semilla.Servicio);
        (s.CuposDisponibles, s.CupoTotal, s.Consumido, s.PrecioUnitario).Should().Be((88L, 100L, 12L, 900m));
        s.Saldo.Should().Be(88 * 900m);
        s.Estado.Should().Be("Activa");
        s.PeriodoFin.Should().BeNull();
        s.DiasParaVencer.Should().BeNull();
        // Gasto de 30 días: 12 × 900 = 10.800 → 360 por día; saldo 79.200 → 220 días.
        s.AlcanzaDias.Should().Be(220);
    }

    [Fact]
    public async Task MiCupo_SinConsumo_AlcanzaDiasEsNulo_Y_ConFinFuturoCuentaLosDias()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await using (var db = NuevoContexto())
        {
            await Habilitaciones(db).HabilitarAsync(new HabilitarSolicitud
            {
                TenantId = Semilla.ClienteA, NombreCliente = "Cliente Uno SAS", Servicio = Semilla.Servicio, Precio = 900m, Cupo = 10,
                Inicio = new DateOnly(2026, 12, 1), Fin = new DateOnly(2026, 12, 12),
            }, "admin-1", Ct);
        }

        await using var db2 = NuevoContexto();
        var s = (await MiCupo(db2).ObtenerAsync(AdminA, null, Ct)).Valor!.Servicios.Single();

        s.AlcanzaDias.Should().BeNull();
        s.DiasParaVencer.Should().Be(10, "hoy es 2026-12-02");
    }

    [Fact]
    public async Task MiCupo_PeriodoVencido_DiasParaVencerNulo_YEstadoVencida()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await using (var db = NuevoContexto())
        {
            await Habilitaciones(db).HabilitarAsync(new HabilitarSolicitud
            {
                TenantId = Semilla.ClienteA, NombreCliente = "Cliente Uno SAS", Servicio = Semilla.Servicio, Precio = 900m, Cupo = 10,
                Inicio = new DateOnly(2026, 11, 1), Fin = new DateOnly(2026, 11, 30),
            }, "admin-1", Ct);
        }

        await using var db2 = NuevoContexto();
        var s = (await MiCupo(db2).ObtenerAsync(AdminA, null, Ct)).Valor!.Servicios.Single();

        s.Estado.Should().Be("Vencida");
        s.DiasParaVencer.Should().BeNull();
        s.PeriodoFin.Should().Be(new DateOnly(2026, 11, 30));
    }

    [Fact]
    public async Task MiCupo_UsuarioComun_Es403_OtraCompaniaEs403_SuperAdminDebeElegirCompania()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var comun = await MiCupo(db).ObtenerAsync(ComunA, null, Ct);
        var otra = await MiCupo(db).ObtenerAsync(AdminA, Semilla.ClienteB, Ct);
        var superSin = await MiCupo(db).ObtenerAsync(SuperAdmin(), null, Ct);
        var superCon = await MiCupo(db).ObtenerAsync(SuperAdmin(), Semilla.ClienteB, Ct);
        var comunRecargas = await MiCupo(db).RecargasAsync(ComunA, null, null, null, null, null, Ct);

        comun.Estado.Should().Be(EstadoOperacion.Prohibido);
        comun.Errores.Values.SelectMany(v => v).Should().ContainSingle().Which.Should().Contain("Solo el administrador");
        comun.Valor.Should().BeNull();
        otra.Estado.Should().Be(EstadoOperacion.Prohibido);
        superSin.Estado.Should().Be(EstadoOperacion.Invalido);
        superCon.Valor!.Servicios.Should().ContainSingle().Which.CupoTotal.Should().Be(100);
        comunRecargas.Estado.Should().Be(EstadoOperacion.Prohibido);
    }

    // ---- Recargas ----

    private async Task RecargarAsync(Guid habilitacion, decimal valor)
    {
        await using var db = NuevoContexto();
        var r = await Habilitaciones(db).RecargarAsync(
            habilitacion, new RecargarSolicitud { Valor = valor, Destinatarios = ["avisos@cliente.test"] }, "admin-1-secreto", Ct);
        r.Estado.Should().Be(EstadoOperacion.Ok);
    }

    [Fact]
    public async Task Recargas_MasRecientePrimero_Paginadas_FiltradasYSinQuienLaHizoNiCosto()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        var a = await HabilitarAsync(Semilla.ClienteA, cupo: 10, precio: 900m);
        var b = await HabilitarAsync(Semilla.ClienteB, cupo: 10, precio: 900m, nombre: "Cliente Dos SAS");
        await RecargarAsync(a, 9000m);
        Reloj.Avanzar(TimeSpan.FromDays(1));
        await RecargarAsync(a, 1800m);
        Reloj.Avanzar(TimeSpan.FromDays(1));
        await RecargarAsync(a, 2000m);
        await RecargarAsync(b, 900m);
        await using var db = NuevoContexto();

        var todas = (await MiCupo(db).RecargasAsync(AdminA, null, null, null, null, null, Ct)).Valor!;
        var pagina2 = (await MiCupo(db).RecargasAsync(AdminA, null, null, null, 2, 2, Ct)).Valor!;
        var filtradas = (await MiCupo(db).RecargasAsync(AdminA, null, Semilla.T0.AddDays(1), Semilla.T0.AddDays(1), null, null, Ct)).Valor!;

        todas.Total.Should().Be(3);
        todas.Filas.Select(f => f.ValorPagado).Should().Equal(2000m, 1800m, 9000m);
        todas.Filas.Select(f => f.Cupos).Should().Equal(2L, 2L, 10L);
        todas.Filas[0].ServicioCodigo.Should().Be(Semilla.Servicio);
        todas.Filas[0].PrecioUnitario.Should().Be(900m);
        todas.Filas[2].SaldoNuevo.Should().Be(0m);
        (pagina2.Total, pagina2.Pagina, pagina2.Tamano).Should().Be((3, 2, 2));
        pagina2.Filas.Should().ContainSingle().Which.ValorPagado.Should().Be(9000m);
        filtradas.Total.Should().Be(1);
        filtradas.Filas.Single().ValorPagado.Should().Be(1800m, "«hasta» es inclusivo");
        var json = JsonSerializer.Serialize(todas);
        json.Should().NotContain("admin-1-secreto").And.NotContainEquivalentOf("recargadoPor").And.NotContain("Costo").And.NotContain("Margen");
    }

    [Fact]
    public async Task Recargas_ValidaPaginaTamanoYFechas()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await using var db = NuevoContexto();

        (await MiCupo(db).RecargasAsync(AdminA, null, null, null, 0, null, Ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await MiCupo(db).RecargasAsync(AdminA, null, null, null, 1, 500, Ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await MiCupo(db).RecargasAsync(AdminA, null, Semilla.T0.AddDays(1), Semilla.T0, null, null, Ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await MiCupo(db).RecargasAsync(AdminA, null, null, null, null, null, Ct)).Valor!.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(1000, 1000, 30)]
    [InlineData(0, 3000, 0)]
    [InlineData(999, 3000, 9)]
    public void AlcanzaDias_EsElSaldoSobreElGastoDiarioPromedio(int saldo, int gasto30, int esperado)
    {
        MiCupoHandler.AlcanzaDias(saldo, gasto30).Should().Be(esperado);
        MiCupoHandler.AlcanzaDias(saldo, 0m).Should().BeNull();
    }
}

using Flit.Iruc.Api.Catalogo;
using System.Text.Json;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>Datos nuevos del Inicio (Épica #15134): motivo del fallo, tiempo de respuesta, envíos programados y avisos enviados.</summary>
public sealed class InicioDatosTests : BaseEnvios
{
    private const string Secreto = "CUERPO-SECRETO-DEL-PROVEEDOR";
    private const string MigracionAnterior = "20261221134922_HU15173_EnvioOmitido";
    private const string MigracionNueva = "20261221225826_HU15134_MotivoFalloDuracionYDinero";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Alcance AdminCompania(Guid tenant) => new(false, tenant, "admin-cliente") { EsAdminCompania = true };

    private ReportesHandler Reportes(IrucDb db) => new(new ConsumosRepositorio(db), Reloj);

    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);

    private static string Json(object? valor) => JsonSerializer.Serialize(valor, OpcionesJson);

    private static int Comandos(RegistroCapturado log) => log.Lineas.Count(l => l.Contains("Executed DbCommand", StringComparison.Ordinal));

    // ---------- Motivo del fallo: catálogo y clasificación (sin base) ----------

    [Theory]
    [InlineData(null, "proveedor_sin_respuesta")]
    [InlineData(500, "proveedor_sin_respuesta")]
    [InlineData(503, "proveedor_sin_respuesta")]
    [InlineData(408, "proveedor_sin_respuesta")]
    [InlineData(429, "proveedor_sin_respuesta")]
    [InlineData(404, "dato_no_encontrado")]
    [InlineData(410, "dato_no_encontrado")]
    [InlineData(400, "dato_invalido")]
    [InlineData(422, "dato_invalido")]
    [InlineData(401, "credencial_rechazada")]
    [InlineData(403, "credencial_rechazada")]
    [InlineData(418, "otro")]
    [InlineData(200, "otro")]
    public void Clasificar_SegunElEstadoHttp(int? estado, string esperado) =>
        MotivosFallo.Clasificar(estado).Should().Be(esperado);

    [Fact]
    public void TodoCodigoDelCatalogoTieneTexto_YUnoDesconocidoPasaAOtro()
    {
        foreach (var codigo in MotivosFallo.Codigos)
            MotivosFallo.Texto(codigo).Should().NotBe("Sin motivo registrado", codigo);
        MotivosFallo.Texto(null).Should().Be("Sin motivo registrado");
        MotivosFallo.Texto("inventado").Should().Be("Sin motivo registrado");
        MotivosFallo.Normalizar("inventado").Should().Be("otro");
        MotivosFallo.Normalizar("dato_invalido").Should().Be("dato_invalido");
    }

    [Fact]
    public void FilaDelHistorial_DiceElMotivoSoloSiFallo()
    {
        var fallida = new ItemHistorial(Guid.NewGuid(), Semilla.T0, "S", "Servicio", "u", "web", "Fallida", null, "U", Semilla.ClienteA, "C", null, "dato_invalido");
        var antigua = fallida with { Motivo = null };
        var exitosa = fallida with { Resultado = "Exitosa", Motivo = null };

        fallida.MotivoTexto.Should().Be("El dato consultado no es válido");
        antigua.MotivoTexto.Should().Be("Sin motivo registrado");
        exitosa.MotivoTexto.Should().BeNull();
    }

    [Theory]
    [InlineData(Periodicidad.Semanal, new[] { 1 }, null, "8:00", "Lunes 8:00")]
    [InlineData(Periodicidad.Semanal, new[] { 1, 4 }, null, "14:00", "Lunes y jueves 14:00")]
    [InlineData(Periodicidad.Semanal, new[] { 1, 3, 5 }, null, "8:00", "Lunes, miércoles y viernes 8:00")]
    [InlineData(Periodicidad.Mensual, new int[0], 1, "8:00", "Día 1 de cada mes, 8:00")]
    public void FrecuenciaLegible(Periodicidad periodicidad, int[] dias, int? diaMes, string hora, string esperado) =>
        ProgramacionesListaHandler.Frecuencia(periodicidad, dias, diaMes, TimeOnly.Parse(hora, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(esperado);

    // ---------- Motivo y duración al registrar la consulta ----------

    private async Task PrepararAsync(params Guid[] clientes)
    {
        await SembrarServicioAsync();
        foreach (var c in clientes)
            await HabilitarAsync(c, cupo: 50, nombre: c == Semilla.ClienteA ? "Cliente Uno SAS" : "Cliente Dos SAS");
    }

    private async Task<List<Consumo>> ConsumosAsync()
    {
        await using var db = NuevoContexto();
        return await db.Consumos.AsNoTracking().OrderBy(c => c.OcurridoEn).ThenBy(c => c.Id).ToListAsync(Ct);
    }

    [Fact]
    public async Task ConsultaFallida_GuardaElMotivoSegunElError_YLaDuracion_SinElCuerpoDelProveedor()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await PrepararAsync(Semilla.ClienteA);

        Proveedor.Respuesta = new RespuestaProveedor(false, Secreto, 404, Secreto);
        await ConsultarAsync(Semilla.ClienteA, "A-1");
        Proveedor.Respuesta = new RespuestaProveedor(false, Secreto, 401);
        await ConsultarAsync(Semilla.ClienteA, "A-2");
        Proveedor.Lanza = new HttpRequestException(Secreto);
        await ConsultarAsync(Semilla.ClienteA, "A-3");

        var consumos = await ConsumosAsync();
        consumos.Select(c => c.MotivoFallo).Should().BeEquivalentTo("dato_no_encontrado", "credencial_rechazada", "proveedor_sin_respuesta");
        consumos.Should().OnlyContain(c => c.Resultado == ResultadoConsumo.Fallida && c.DuracionMs != null && c.DuracionMs >= 0);
        await using var db = NuevoContexto();
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, $"SELECT count(*) FROM iruc.usage_records WHERE failure_reason LIKE '%{Secreto}%'", Ct)).Should().Be(0);
        (await new HistorialHandler(new ConsumosRepositorio(db), Cifrador).ListarAsync(Cliente(Semilla.ClienteA), null, null, null, null, null, 1, 20, Ct))
            .Valor!.Should().HaveCount(3).And.OnlyContain(i => !string.IsNullOrEmpty(i.Motivo));
    }

    [Fact]
    public async Task ConsultaExitosa_NoTieneMotivo_PeroSiDuracion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await PrepararAsync(Semilla.ClienteA);

        await ConsultarAsync(Semilla.ClienteA);

        var c = (await ConsumosAsync()).Single();
        c.MotivoFallo.Should().BeNull();
        c.DuracionMs.Should().NotBeNull().And.BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task RespuestaQueNoSePuedeLeer_QuedaComoRespuestaInesperada()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await PrepararAsync(Semilla.ClienteA);
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, """UPDATE iruc.catalog_services SET response_map = '[{"campoProveedor":"a","campoIruc":"Uno"}]'::jsonb""", Ct);
        Proveedor.Respuesta = new RespuestaProveedor(true, "esto no es json " + Secreto, 200);

        var r = await ConsultarAsync(Semilla.ClienteA);

        r.Resultado.Should().Be(ResultadoConsulta.ProveedorFallo);
        var c = (await ConsumosAsync()).Single();
        c.Resultado.Should().Be(ResultadoConsumo.Fallida);
        c.MotivoFallo.Should().Be("respuesta_inesperada");
    }

    [Fact]
    public void UnMotivoFueraDelCatalogo_SeGuardaComoOtro_YEnUnaExitosaSeIgnora()
    {
        var h = Habilitacion.Crear(Semilla.ClienteA, "Cliente", Guid.NewGuid(), 900m, 10, new DateOnly(2026, 12, 1), null, null, "admin", Semilla.T0);
        var fallida = Consumo.Registrar(h, "u", "web", ResultadoConsumo.Fallida, 0m, Semilla.T0);
        var exitosa = Consumo.Registrar(h, "u", "web", ResultadoConsumo.Exitosa, 500m, Semilla.T0);

        fallida.AsignarMedicion(-5, "cualquier cosa");
        exitosa.AsignarMedicion(120, "dato_invalido");

        (fallida.MotivoFallo, fallida.DuracionMs).Should().Be(("otro", 0));
        (exitosa.MotivoFallo, exitosa.DuracionMs).Should().Be((null, 120));
    }

    [Fact]
    public async Task HistorialDeFallosAnteriores_DiceSinMotivoRegistrado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await PrepararAsync(Semilla.ClienteA);
        Proveedor.Respuesta = new RespuestaProveedor(false, Secreto, 400);
        await ConsultarAsync(Semilla.ClienteA);
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, "UPDATE iruc.usage_records SET failure_reason = NULL, duration_ms = NULL", Ct);

        await using var db = NuevoContexto();
        var filas = (await new HistorialHandler(new ConsumosRepositorio(db), Cifrador).ListarAsync(Cliente(Semilla.ClienteA), null, null, null, null, null, 1, 20, Ct)).Valor!;

        filas.Single().Motivo.Should().BeNull();
        filas.Single().MotivoTexto.Should().Be("Sin motivo registrado");
        var reporte = (await Reportes(db).FallosAsync(Cliente(Semilla.ClienteA), null, null, null, Ct)).Valor!;
        reporte.PorMotivo.Should().ContainSingle().Which.Should().Be(new FilaMotivoFallo("sin_motivo", "Sin motivo registrado", 1));
    }

    // ---------- Reporte de fallos y latencia ----------

    /// <summary>A: ok, ok, 404, 500 (durations 100..400). B: ok, 401 (500 y 600).</summary>
    private async Task SembrarFallosAsync()
    {
        await PrepararAsync(Semilla.ClienteA, Semilla.ClienteB);
        await ConsultarAsync(Semilla.ClienteA, "A-1");
        await ConsultarAsync(Semilla.ClienteA, "A-2");
        Proveedor.Respuesta = new RespuestaProveedor(false, Secreto, 404, Secreto);
        await ConsultarAsync(Semilla.ClienteA, "A-3");
        Proveedor.Respuesta = new RespuestaProveedor(false, Secreto, 500);
        await ConsultarAsync(Semilla.ClienteA, "A-4");
        Proveedor.Respuesta = new RespuestaProveedor(true, "{}", 200);
        await ConsultarAsync(Semilla.ClienteB, "B-1");
        Proveedor.Respuesta = new RespuestaProveedor(false, Secreto, 401);
        await ConsultarAsync(Semilla.ClienteB, "B-2");
        // Duraciones fijas (100 a 600 ms) en el orden en que se hicieron, para verificar promedio y percentil 95.
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, """
            UPDATE iruc.usage_records u SET duration_ms = x.rn * 100
            FROM (SELECT id, row_number() OVER (ORDER BY id) AS rn FROM iruc.usage_records) x WHERE x.id = u.id
            """, Ct);
    }

    [Fact]
    public async Task Fallos_ElClienteVeMotivosYServicios_PeroNoProveedorNiLatencia()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarFallosAsync();
        await using var db = NuevoContexto();

        var r = await Reportes(db).FallosAsync(Cliente(Semilla.ClienteA), null, null, null, Ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var v = r.Valor!;
        v.Global.Should().BeFalse();
        v.Totales.Should().Be(new TotalesFallos(4, 2, 2, 50m));
        v.PorMotivo.Select(m => (m.Motivo, m.Cantidad)).Should().BeEquivalentTo([("dato_no_encontrado", 1), ("proveedor_sin_respuesta", 1)]);
        v.PorMotivo.Should().OnlyContain(m => m.MotivoTexto.Length > 0);
        v.PorServicio.Should().ContainSingle().Which.Should().Be(new FilaServicioFallos("Consulta IRUC-CONSULTA", 4, 2, 2, 50m));
        v.PorProveedor.Should().BeNull();
        v.MasLenta.Should().BeNull();
        Json(v).Should().NotContain(Secreto).And.NotContain("A-3").And.NotContain("duracion").And.NotContain("Proveedor IRUC");
    }

    [Fact]
    public async Task Fallos_NoDejaVerOtraCompania_YUnaSinCompaniaNoVeNada()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarFallosAsync();
        await using var db = NuevoContexto();

        var ajena = await Reportes(db).FallosAsync(Cliente(Semilla.ClienteB), Semilla.ClienteA, null, null, Ct);
        var sinCompania = await Reportes(db).FallosAsync(new Alcance(false, null, "u"), null, null, null, Ct);
        var propia = await Reportes(db).FallosAsync(Cliente(Semilla.ClienteB), Semilla.ClienteB, null, null, Ct);

        ajena.Estado.Should().Be(EstadoOperacion.Prohibido);
        ajena.Valor.Should().BeNull();
        sinCompania.Estado.Should().Be(EstadoOperacion.Prohibido);
        propia.Valor!.Totales.Should().Be(new TotalesFallos(2, 1, 1, 50m));
        propia.Valor.PorMotivo.Should().ContainSingle().Which.Motivo.Should().Be("credencial_rechazada");
    }

    [Fact]
    public async Task Fallos_SuperAdmin_VeProveedorPromedioP95YLaMasLenta()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarFallosAsync();
        await using var db = NuevoContexto();

        var todas = (await Reportes(db).FallosAsync(SuperAdmin(), null, null, null, Ct)).Valor!;
        var soloA = (await Reportes(db).FallosAsync(SuperAdmin(), Semilla.ClienteA, null, null, Ct)).Valor!;

        todas.Global.Should().BeTrue();
        todas.Totales.Should().Be(new TotalesFallos(6, 3, 3, 50m));
        var p = todas.PorProveedor!.Should().ContainSingle().Subject;
        (p.Proveedor, p.Consultas, p.Exitosas, p.Fallidas, p.TasaExito).Should().Be(("Proveedor IRUC-CONSULTA", 6, 3, 3, 50m));
        (p.DuracionPromedioMs, p.DuracionP95Ms).Should().Be((350, 575));
        todas.MasLenta!.DuracionMs.Should().Be(600);
        todas.MasLenta.Servicio.Should().Be("Consulta IRUC-CONSULTA");

        soloA.Global.Should().BeFalse();
        soloA.Totales.Consultas.Should().Be(4);
        (soloA.PorProveedor!.Single().DuracionPromedioMs, soloA.PorProveedor!.Single().DuracionP95Ms).Should().Be((250, 385));
        soloA.MasLenta!.DuracionMs.Should().Be(400);
    }

    [Fact]
    public async Task Fallos_DuracionPorServicio_SoloSuperAdmin_ExcluyeLasSinMedir_YElClienteNoRecibeDuraciones()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarFallosAsync();
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, "UPDATE iruc.usage_records SET duration_ms = NULL WHERE duration_ms = 600", Ct);
        await using var db = NuevoContexto();

        var super = (await Reportes(db).FallosAsync(SuperAdmin(), null, null, null, Ct)).Valor!;
        var cliente = (await Reportes(db).FallosAsync(Cliente(Semilla.ClienteA), null, null, null, Ct)).Valor!;
        var admin = (await Reportes(db).FallosAsync(AdminCompania(Semilla.ClienteA), null, null, null, Ct)).Valor!;

        // 100..500 medidas: promedio 300, p95 480 (la de 600 ms quedó sin medir y no cuenta).
        super.PorServicioDuracion.Should().ContainSingle().Which.Should().Be(new FilaServicioDuracion("Consulta IRUC-CONSULTA", 5, 300, 480));
        foreach (var v in new[] { cliente, admin })
        {
            v.PorServicioDuracion.Should().BeNull();
            var json = Json(v);
            json.Should().NotContain("duracionPromedioMs").And.NotContain("duracionP95Ms").And.NotContain("duracionMs").And.NotContain("\"consultas\":5");
        }
    }

    [Fact]
    public async Task Fallos_ProveedorPorMotivo_SoloSuperAdmin_OrdenadoYConTope()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarFallosAsync();
        await using var db = NuevoContexto();
        var super = (await Reportes(db).FallosAsync(SuperAdmin(), null, null, null, Ct)).Valor!;
        var cliente = (await Reportes(db).FallosAsync(Cliente(Semilla.ClienteA), null, null, null, Ct)).Valor!;
        var admin = (await Reportes(db).FallosAsync(AdminCompania(Semilla.ClienteA), null, null, null, Ct)).Valor!;

        super.PorProveedorMotivo!.Select(f => (f.Proveedor, f.Motivo, f.Cantidad)).Should().Equal(
            ("Proveedor IRUC-CONSULTA", "credencial_rechazada", 1), ("Proveedor IRUC-CONSULTA", "dato_no_encontrado", 1),
            ("Proveedor IRUC-CONSULTA", "proveedor_sin_respuesta", 1));
        super.PorProveedorMotivo!.Select(f => f.MotivoTexto).Should().OnlyContain(t => t.Length > 0);
        foreach (var v in new[] { cliente, admin })
        {
            v.PorProveedorMotivo.Should().BeNull();
            Json(v).Should().NotContain("Proveedor IRUC").And.NotContain("porProveedorMotivo\":[");
        }

        // Tope de 30 filas: 35 proveedores con un fallo cada uno.
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, """
            WITH pr AS (INSERT INTO iruc.providers (id, name, base_url, auth_type, created_at, created_by)
                        SELECT gen_random_uuid(), 'P' || g, 'https://x.test', 'ApiKey', now(), 't' FROM generate_series(1, 35) g RETURNING id, name),
                 sv AS (INSERT INTO iruc.catalog_services (id, code, name, category, status, provider_id, parameters, response_map, created_at, created_by)
                        SELECT gen_random_uuid(), 'S' || name, 'S' || name, 'C', 'Activo', id, '[]', '[]', now(), 't' FROM pr RETURNING id)
            INSERT INTO iruc.usage_records (id, tenant_id, service_id, enablement_id, cycle, user_id, user_name, origin, status, charged_amount, unit_cost, occurred_at, failure_reason)
            SELECT gen_random_uuid(), t.tenant_id, sv.id, t.enablement_id, t.cycle, 'x', '', 'web', 2, 0, 0, t.occurred_at, 'otro'
            FROM sv CROSS JOIN (SELECT * FROM iruc.usage_records LIMIT 1) t
            """, Ct);
        await using var db2 = NuevoContexto();
        (await Reportes(db2).FallosAsync(SuperAdmin(), null, null, null, Ct)).Valor!.PorProveedorMotivo.Should().HaveCount(30);
    }

    [Fact]
    public async Task Fallos_RespetaElRango_YRechazaUnoInvalido()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarFallosAsync();
        await using var db = NuevoContexto();

        var vacio = await Reportes(db).FallosAsync(Cliente(Semilla.ClienteA), null, Semilla.T0.AddDays(1), Semilla.T0.AddDays(2), Ct);
        var invertido = await Reportes(db).FallosAsync(Cliente(Semilla.ClienteA), null, Semilla.T0.AddDays(2), Semilla.T0.AddDays(1), Ct);

        vacio.Valor!.Totales.Should().Be(new TotalesFallos(0, 0, 0, 0m));
        vacio.Valor.PorMotivo.Should().BeEmpty();
        invertido.Estado.Should().Be(EstadoOperacion.Invalido);
    }

    // ---------- Envíos programados ----------

    private async Task<ListaProgramaciones> ProgramacionesDeAsync(Alcance quien, Guid? tenant = null, RegistroCapturado? log = null)
    {
        await using var db = NuevoContexto(log?.ComoFabrica());
        var r = await new ProgramacionesListaHandler(new ProgramacionesRepositorio(db)).ListarAsync(quien, tenant, Ct);
        r.Estado.Should().Be(EstadoOperacion.Ok);
        return r.Valor!;
    }

    private async Task<Guid> ProgramarAsync(Alcance quien, string nombre, string[] para, params string[] cc)
    {
        var id = await GuardarConsultaAsync(quien, nombre);
        var r = await ProgramandoAsync(h => h.GuardarAsync(quien, id.ToString(), Semanal(para) with { Cc = cc }, Ct));
        r.Estado.Should().Be(EstadoOperacion.Ok);
        return id;
    }

    [Fact]
    public async Task Programaciones_MuestraFrecuenciaEstadoYDestinatarios_SinCorreos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await ProgramarAsync(Ana, "Mis placas", ["gerencia@cliente.test"], "copia@cliente.test");

        var lista = await ProgramacionesDeAsync(Ana);

        var p = lista.Programaciones.Should().ContainSingle().Subject;
        (lista.Total, lista.Activas, lista.EnPausa).Should().Be((1, 1, 0));
        (p.ConsultaId, p.Nombre, p.Frecuencia, p.Estado, p.Activa, p.Destinatarios, p.EsMia).Should().Be((id, "Mis placas", "Lunes 8:00", "Activa", true, 2, true));
        p.ProximoEnvio.Should().NotBeNull();
        p.UltimoEnvio.Should().BeNull();
        Json(lista).Should().NotContain("@").And.NotContain("gerencia").And.NotContain("copia");
    }

    [Fact]
    public async Task Programaciones_EnPausa_SinProximo_YElUltimoEnvioDiceSiSeEntrego()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await ProgramarAsync(Ana, "Mis placas", ["gerencia@cliente.test"]);
        await ProgramandoAsync(h => h.PausarAsync(Ana, id.ToString(), Ct));
        var programacionId = await ApoyoMigraciones.EscalarAsync<Guid>(ConexionBase, "SELECT id FROM iruc.programaciones_consulta", Ct);
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, $"""
            INSERT INTO iruc.envios_consulta (id, tenant_id, programacion_id, programada_para, estado, intentos, enviado_en) VALUES
              ('{Guid.NewGuid()}', '{Semilla.ClienteA}', '{programacionId}', '2026-11-30 13:00+00', 2, 1, '2026-11-30 13:00:05+00'),
              ('{Guid.NewGuid()}', '{Semilla.ClienteA}', '{programacionId}', '2026-12-01 13:00+00', 3, 5, NULL),
              ('{Guid.NewGuid()}', '{Semilla.ClienteA}', '{programacionId}', '2026-12-01 14:00+00', 4, 0, NULL)
            """, Ct);

        var p = (await ProgramacionesDeAsync(Ana)).Programaciones.Single();

        (p.Activa, p.Estado, p.ProximoEnvio).Should().Be((false, "En pausa", null));
        p.UltimoEnvio.Should().Be(new UltimoEnvioVista(new DateTimeOffset(2026, 12, 1, 13, 0, 0, TimeSpan.Zero), false));
        (await ProgramacionesDeAsync(Ana)).EnPausa.Should().Be(1);
    }

    [Fact]
    public async Task Programaciones_CadaUsuarioVeLasSuyas_ElAdminDeLaCompaniaTodas_YOtraCompaniaNada()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await ProgramarAsync(Ana, "De Ana", ["a@cliente.test"]);
        await ProgramarAsync(Cliente(Semilla.ClienteA, "beto"), "De Beto", ["b@cliente.test"]);
        await ProgramarAsync(Cliente(Semilla.ClienteB, "carla"), "De Carla", ["c@otra.test"]);

        var ana = await ProgramacionesDeAsync(Ana);
        var admin = await ProgramacionesDeAsync(AdminCompania(Semilla.ClienteA));
        var superAdmin = await ProgramacionesDeAsync(SuperAdmin(), Semilla.ClienteB);

        ana.Programaciones.Select(p => p.Nombre).Should().Equal("De Ana");
        admin.Programaciones.Select(p => (p.Nombre, p.EsMia)).Should().Equal(("De Ana", false), ("De Beto", false));
        superAdmin.Programaciones.Select(p => p.Nombre).Should().Equal("De Carla");

        await using var db = NuevoContexto();
        var ajena = await new ProgramacionesListaHandler(new ProgramacionesRepositorio(db)).ListarAsync(Ana, Semilla.ClienteB, Ct);
        var sinCompania = await new ProgramacionesListaHandler(new ProgramacionesRepositorio(db)).ListarAsync(new Alcance(false, null, "u"), null, Ct);
        ajena.Estado.Should().Be(EstadoOperacion.Prohibido);
        ajena.Valor.Should().BeNull();
        sinCompania.Estado.Should().Be(EstadoOperacion.Prohibido);
    }

    [Fact]
    public async Task Programaciones_SeLeenEnUnaSolaConsulta_SinImportarCuantasHay()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        for (var i = 1; i <= 5; i++)
            await ProgramarAsync(Ana, $"Consulta {i}", [$"u{i}@cliente.test"]);
        var log = new RegistroCapturado();

        var lista = await ProgramacionesDeAsync(Ana, log: log);

        lista.Total.Should().Be(5);
        Comandos(log).Should().Be(1);
    }

    // ---------- Avisos enviados ----------

    private sealed class EmisorFalso : IEmisorAvisos
    {
        public List<CorreoAviso> Enviados { get; } = [];

        public void Enviar(CorreoAviso correo) => Enviados.Add(correo);
    }

    /// <summary>Compañía A: cupo al 80 % enviado (3 correos), cupo agotado pendiente, recarga con 2 correos entregados y otra con uno pendiente.</summary>
    private async Task SembrarAvisosAsync(Guid tenant, Guid habilitacionId, string prefijo)
    {
        await using var db = NuevoContexto();
        var h = await db.Habilitaciones.FirstAsync(x => x.Id == habilitacionId, Ct);
        var ahora = Reloj.GetUtcNow();
        var a80 = AvisoCupo.Crear(h, 80, 40, ahora);
        a80.MarcarEnviado(ahora, 3);
        db.AvisosCupo.AddRange(a80, AvisoCupo.Crear(h, 100, 50, ahora));
        var recarga1 = h.Recargar(900m * 5, "admin", ahora);
        var recarga2 = h.Recargar(900m * 2, "admin", ahora);
        db.Recargas.AddRange(recarga1, recarga2);
        var avisos = new[]
        {
            AvisoRecarga.Crear(recarga1, $"{prefijo}1@cliente.test", ahora), AvisoRecarga.Crear(recarga1, $"{prefijo}2@cliente.test", ahora),
            AvisoRecarga.Crear(recarga2, $"{prefijo}3@cliente.test", ahora),
        };
        avisos[0].MarcarEnviado(ahora);
        avisos[1].MarcarEnviado(ahora);
        db.AvisosRecarga.AddRange(avisos);
        await db.SaveChangesAsync(Ct);
    }

    private async Task SembrarAvisosDosCompaniasAsync()
    {
        await PrepararAsync(Semilla.ClienteA);
        var a = await IdHabilitacionAsync(Semilla.ClienteA);
        await SembrarAvisosAsync(Semilla.ClienteA, a, "a");
        await HabilitarAsync(Semilla.ClienteB, nombre: "Cliente Dos SAS");
        await SembrarAvisosAsync(Semilla.ClienteB, await IdHabilitacionAsync(Semilla.ClienteB), "b");
    }

    private async Task<Guid> IdHabilitacionAsync(Guid tenant)
    {
        await using var db = NuevoContexto();
        return await db.Habilitaciones.AsNoTracking().Where(h => h.TenantId == tenant).Select(h => h.Id).SingleAsync(Ct);
    }

    private async Task<ResultadoOperacion<HistorialAvisos>> AvisosAsync(Alcance quien, Guid? tenant = null, DateTimeOffset? desde = null, DateTimeOffset? hasta = null, RegistroCapturado? log = null)
    {
        await using var db = NuevoContexto(log?.ComoFabrica());
        return await new AvisosEnviadosHandler(new AvisosEnviadosRepositorio(db), Reloj).ListarAsync(quien, tenant, desde, hasta, Ct);
    }

    [Fact]
    public async Task AvisosEnviados_ListaCupoYRecarga_ConEstadoYCantidadDeCorreos_SinDirecciones()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAvisosDosCompaniasAsync();

        var r = await AvisosAsync(AdminCompania(Semilla.ClienteA));

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var avisos = r.Valor!.Avisos;
        avisos.Should().HaveCount(4);
        avisos.Should().OnlyContain(a => a.TenantId == Semilla.ClienteA && a.Cliente == "Cliente Uno SAS" && a.Servicio == "Consulta IRUC-CONSULTA");
        avisos.Single(a => a.Tipo == "cupo_80").Should().Match<AvisoEnviadoVista>(a => a.Entregado && a.Correos == 3 && a.TipoTexto == "Cupo al 80 %" && a.Estado == "Entregado");
        avisos.Single(a => a.Tipo == "cupo_100").Should().Match<AvisoEnviadoVista>(a => !a.Entregado && a.Correos == null && a.Estado == "Pendiente de entrega");
        avisos.Where(a => a.Tipo == "recarga").Select(a => (a.Entregado, a.Correos)).Should().BeEquivalentTo([(true, (int?)2), (false, (int?)1)]);
        Json(r.Valor).Should().NotContain("@").And.NotContain("cliente.test");
    }

    [Fact]
    public async Task AvisosEnviados_ReglasDeRolYCompania()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAvisosDosCompaniasAsync();

        var empleado = await AvisosAsync(Cliente(Semilla.ClienteA));
        var otra = await AvisosAsync(AdminCompania(Semilla.ClienteA), Semilla.ClienteB);
        var todas = await AvisosAsync(SuperAdmin());
        var soloB = await AvisosAsync(SuperAdmin(), Semilla.ClienteB);

        empleado.Estado.Should().Be(EstadoOperacion.Prohibido);
        empleado.Valor.Should().BeNull();
        otra.Estado.Should().Be(EstadoOperacion.Prohibido);
        otra.Valor.Should().BeNull();
        todas.Valor!.Avisos.Select(a => a.TenantId).Distinct().Should().BeEquivalentTo([Semilla.ClienteA, Semilla.ClienteB]);
        todas.Valor.Total.Should().Be(8);
        soloB.Valor!.Avisos.Should().HaveCount(4).And.OnlyContain(a => a.TenantId == Semilla.ClienteB);
    }

    [Fact]
    public async Task AvisosEnviados_RespetaElRango_YSeLeeEnDosConsultasComoMucho()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAvisosDosCompaniasAsync();
        var log = new RegistroCapturado();

        var enRango = await AvisosAsync(AdminCompania(Semilla.ClienteA), log: log);
        var fuera = await AvisosAsync(AdminCompania(Semilla.ClienteA), desde: Semilla.T0.AddDays(1), hasta: Semilla.T0.AddDays(2));
        var invertido = await AvisosAsync(AdminCompania(Semilla.ClienteA), desde: Semilla.T0.AddDays(2), hasta: Semilla.T0.AddDays(1));

        enRango.Valor!.Total.Should().Be(4);
        Comandos(log).Should().Be(2);
        fuera.Valor!.Avisos.Should().BeEmpty();
        invertido.Estado.Should().Be(EstadoOperacion.Invalido);
    }

    [Fact]
    public async Task AlEnviarUnAvisoDeCupo_QuedaCuantosCorreosSalieron()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await PrepararAsync(Semilla.ClienteA);
        var habilitacion = await IdHabilitacionAsync(Semilla.ClienteA);
        await using (var db = NuevoContexto())
        {
            var h = await db.Habilitaciones.FirstAsync(x => x.Id == habilitacion, Ct);
            db.AvisosCupo.Add(AvisoCupo.Crear(h, 80, 40, Reloj.GetUtcNow()));
            db.PlantillasAviso.Add(PlantillaAviso.Crear(80, "Aviso", "<p>{{cliente}}</p>", ["ops1@flit.test", "ops2@flit.test"], "admin", Reloj.GetUtcNow()));
            await db.SaveChangesAsync(Ct);
        }

        var emisor = new EmisorFalso();
        await using (var db = NuevoContexto())
            await new AvisosHandler(new AvisosRepositorio(db), emisor, Reloj, Semilla.Log<AvisosHandler>()).DespacharPendientesAsync(10, Ct);

        // Los dos de operaciones y el del cliente (contacto@cliente.test).
        emisor.Enviados.Should().HaveCount(3);
        var r = await AvisosAsync(AdminCompania(Semilla.ClienteA));
        r.Valor!.Avisos.Should().ContainSingle().Which.Should().Match<AvisoEnviadoVista>(a => a.Entregado && a.Correos == 3);
    }

    // ---------- Vencimiento (HU Inicio del admin) ----------

    [Fact]
    public async Task ListadoDeHabilitaciones_TraeElFinDelPeriodoYLosDiasParaVencer()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await using (var db = NuevoContexto())
        {
            var r = await Habilitaciones(db).HabilitarAsync(new HabilitarSolicitud
            {
                TenantId = Semilla.ClienteA, NombreCliente = "Cliente Uno SAS", Servicio = Semilla.Servicio, Precio = 900m, Cupo = 10,
                Inicio = new DateOnly(2026, 12, 1), Fin = new DateOnly(2026, 12, 12),
            }, "admin-1", Ct);
            r.Estado.Should().Be(EstadoOperacion.Ok);
        }

        await HabilitarServicioSinFinAsync();
        await using var db2 = NuevoContexto();
        var lista = await Habilitaciones(db2).ListarAsync(null, false, 1, 50, Ct);

        var conFin = lista.Single(v => v.TenantId == Semilla.ClienteA);
        (conFin.Fin, conFin.DiasParaVencer).Should().Be((new DateOnly(2026, 12, 12), 10));
        lista.Single(v => v.TenantId == Semilla.ClienteB).DiasParaVencer.Should().BeNull();
    }

    private async Task HabilitarServicioSinFinAsync()
    {
        await using var db = NuevoContexto();
        await Habilitaciones(db).HabilitarAsync(new HabilitarSolicitud
        {
            TenantId = Semilla.ClienteB, NombreCliente = "Cliente Dos SAS", Servicio = Semilla.Servicio, Precio = 900m, Cupo = 10, Inicio = new DateOnly(2026, 12, 1),
        }, "admin-1", Ct);
    }

    // ---------- Migración ----------

    [Fact]
    public async Task Migracion_SeDescubre_AgregaLasColumnasYSeRevierte()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await using var db = NuevoContexto();

        db.GetService<IMigrationsAssembly>().Migrations.Keys.Should().Contain(MigracionNueva);
        (await db.Database.GetAppliedMigrationsAsync(Ct)).Should().Contain(MigracionNueva);
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "usage_records", "failure_reason", Ct)).Should().BeTrue();
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "usage_records", "duration_ms", Ct)).Should().BeTrue();
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "quota_alerts", "emails_count", Ct)).Should().BeTrue();
        (await ApoyoMigraciones.ExisteIndiceAsync(ConexionBase, "ix_quota_alerts_tenant_id_created_at", Ct)).Should().BeTrue();

        await ApoyoMigraciones.IrAAsync(db, MigracionAnterior, Ct);
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "usage_records", "failure_reason", Ct)).Should().BeFalse();
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "usage_records", "duration_ms", Ct)).Should().BeFalse();
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "quota_alerts", "emails_count", Ct)).Should().BeFalse();

        await ApoyoMigraciones.IrAAsync(db, null, Ct);
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "usage_records", "duration_ms", Ct)).Should().BeTrue();
    }
}

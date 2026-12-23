using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.InformesProgramados;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using Flit.Comparendos.Tests.ConsultasPersonalizadas;
using Flit.Comparendos.Tests.InformeGerencial;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Comparendos.Tests.InformesProgramados;

/// <summary>Frente 6 — reglas puras del informe gerencial programado: periodo, fecha del envío y textos.</summary>
public sealed class ReglasInformesTests
{
    private static DateOnly D(string iso) => DateOnly.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    // Octubre de 2026: el 5 es lunes, el 9 viernes, el 11 domingo.
    [InlineData("semanal", new[] { 1 }, "2026-10-05", "2026-09-29", "Los últimos 7 días")] // el lunes cubre 7 días, no solo ese lunes
    [InlineData("semanal", new[] { 5 }, "2026-10-09", "2026-10-03", "Los últimos 7 días")]
    [InlineData("semanal", new[] { 7 }, "2026-10-11", "2026-10-05", "Los últimos 7 días")]
    [InlineData("semanal", new[] { 4 }, "2027-01-02", "2026-12-27", "Los últimos 7 días")] // cruza de año
    [InlineData("semanal", new[] { 1, 5 }, "2026-10-09", "2026-09-10", "Los últimos 30 días")]
    [InlineData("semanal", new[] { 1, 2, 3, 4, 5, 6, 7 }, "2026-10-09", "2026-09-10", "Los últimos 30 días")]
    [InlineData("mensual", new int[0], "2026-10-01", "2026-09-02", "Los últimos 30 días")] // el día 1 cubre 30 días, no solo ese día
    [InlineData("mensual", new int[0], "2026-03-01", "2026-01-31", "Los últimos 30 días")] // febrero corto
    public void Periodo_SegunLosDias(string periodicidad, int[] dias, string hoy, string desde, string texto)
    {
        ReglasInformes.PeriodoDelInforme(periodicidad, dias, D(hoy)).Should().Be((D(desde), D(hoy)));
        ReglasInformes.PeriodoTexto(periodicidad, dias).Should().Be(texto);
    }

    [Theory]
    // Programado el domingo 11 a las 23:50 de Colombia: sale a las 00:00 del lunes y sigue siendo el informe del domingo.
    [InlineData("2026-10-11T23:50:00-05:00", "2026-10-12T00:00:00-05:00", "2026-10-11")]
    [InlineData("2026-10-31T23:50:00-05:00", "2026-11-01T05:50:00-05:00", "2026-10-31")]
    [InlineData("2026-10-31T23:50:00-05:00", "2026-11-01T05:51:00-05:00", "2026-11-01")] // más de 6 horas parado: hoy
    [InlineData("2026-10-09T08:00:00-05:00", "2026-10-09T08:14:00-05:00", "2026-10-09")]
    public void FechaDelEnvio_EsElDiaEnQueLeTocaba(string programado, string ahora, string esperada)
    {
        ReglasInformes.FechaDelEnvio(DateTimeOffset.Parse(programado, System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime(),
            DateTimeOffset.Parse(ahora, System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime()).Should().Be(D(esperada));
    }

    [Fact]
    public void Textos_PorDefecto()
    {
        ReglasInformes.Asunto(null, "Renting", D("2026-10-01"), D("2026-10-09")).Should().Be("Informe gerencial · Renting · 9 de octubre de 2026");
        ReglasInformes.Cuerpo(null, "Renting", D("2026-10-01"), D("2026-10-09")).Should().Be("<p>Adjuntamos el informe gerencial de Renting (del 1 de octubre de 2026 al 9 de octubre de 2026).</p>");
        ReglasInformes.PeriodoEnPalabras(D("2026-10-05"), D("2026-10-05")).Should().Be("el 5 de octubre de 2026");
    }

    [Fact]
    public void Textos_LasVariablesVanCodificadasEnElCuerpo_YElAsuntoQuedaEnUnaLinea()
    {
        const string empresa = "Malo <script>x</script>\r\nBcc: otro@x.test {{periodo}}";
        var asunto = ReglasInformes.Asunto("Para {{ EMPRESA }}", empresa, D("2026-10-01"), D("2026-10-09"));
        asunto.Should().NotContainAny("\r", "\n").And.Contain("{{periodo}}", "lo que se inserta no se vuelve a interpretar");
        var cuerpo = ReglasInformes.Cuerpo("<b>{{empresa}}</b><script>robar()</script> al {{fecha}}", empresa, D("2026-10-01"), D("2026-10-09"));
        cuerpo.Should().NotContain("<script").And.NotContain("robar").And.Contain("&lt;script&gt;").And.Contain("{{periodo}}").And.Contain("al 9 de octubre de 2026");
    }
}

/// <summary>Frente 6 — rutas, permisos, límites, trabajo y aislamiento del informe gerencial programado, contra la API y Postgres.</summary>
public sealed class InformesProgramadosTests(ApiConAlmacenQueSeVence api) : IClassFixture<ApiConAlmacenQueSeVence>
{
    private const string Ruta = "/api/v1/comparendos/reportes/informes-programados";
    private const string Correo = "samuel.cardenas@flitsas.com";
    private static readonly DateOnly Hoy = new(2026, 10, 9); // viernes
    private static readonly string[] Permisos2 = [Permisos.ReportesProgramar, Permisos.ReportesVer];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset Col(int anio, int mes, int dia, int hora, int minuto = 0) =>
        new DateTimeOffset(anio, mes, dia, hora, minuto, 0, TimeSpan.FromHours(-5)).ToUniversalTime();

    private sealed record Empresa(Guid Id, UsuarioDePrueba Dueno, HttpClient Cliente);

    private HttpClient Super() => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private async Task<Empresa> EmpresaAsync(string nombre = "Gestora", bool reportes = true)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(Hoy);
        var id = await ComparendosDePrueba.EmpresaAsync(api, reportes: reportes);
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == id).ExecuteUpdateAsync(s => s.SetProperty(e => e.EmpresaNombre, nombre), Ct));
        var dueno = new UsuarioDePrueba(id, Permisos2);
        return new Empresa(id, dueno, api.Cliente(dueno));
    }

    private static object Pedido(int[]? dias = null, Guid? id = null, bool activa = true, string hora = "08:00", string[]? destinatarios = null, string[]? cc = null) =>
        new { id, periodicidad = "semanal", diasSemana = dias ?? [5], hora, destinatarios = destinatarios ?? [Correo], cc, activa };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<Guid> CrearAsync(HttpClient cliente, object? pedido = null, string query = "")
    {
        var r = await cliente.PostAsJsonAsync($"{Ruta}{query}", pedido ?? Pedido(), Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await JsonAsync(r)).GetProperty("id").GetGuid();
    }

    private static async Task RechazaAsync(HttpResponseMessage r, HttpStatusCode estado, string codigo)
    {
        r.StatusCode.Should().Be(estado);
        (await JsonAsync(r)).GetProperty("code").GetString().Should().Be(codigo);
    }

    private Task<InformeProgramado> FilaAsync(Guid id) => api.EnDbAsync(db => db.InformesProgramados.AsNoTracking().SingleAsync(x => x.Id == id, Ct));

    private Task<int> CorreosAsync(Guid empresa) => api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.InformeProgramado, Ct));

    private Task<int> VencerAsync(Guid id) =>
        api.EnDbAsync(db => db.InformesProgramados.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, api.Reloj.Ahora.AddMinutes(-1)), Ct));

    /// <summary>El trabajo de verdad, por su ejecutor (el de «consultas programadas»), acotado a una empresa.</summary>
    private async Task CorrerTrabajoAsync(Guid empresa)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var ejecutor = scope.ServiceProvider.GetServices<IEjecutorTrabajo>().Single(e => e.Atiende(TipoTrabajo.ConsultasProgramadas));
        await ejecutor.EjecutarAsync(new SolicitudTrabajo(TipoTrabajo.ConsultasProgramadas, Disparo.Programado, empresa), CancellationToken.None);
    }

    private static EnvioInformesProgramados Envio(AsyncServiceScope scope) => new(scope.ServiceProvider.GetRequiredService<ComparendosDb>(), scope.ServiceProvider.GetRequiredService<ConsultaBandeja>(),
        scope.ServiceProvider.GetRequiredService<ServicioCorreo>(), scope.ServiceProvider.GetRequiredService<Reloj>(), scope.ServiceProvider.GetRequiredService<IProductosHabilitados>(),
        scope.ServiceProvider.GetRequiredService<IUsuariosEmpresa>(), scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Modulos.Marca.IMarcaEmpresa>(), NullLogger.Instance);

    /// <summary>La pasada de informes con el generador reemplazado.</summary>
    private async Task CorrerConAsync(Guid empresa, Func<Alcance, CancellationToken, Task<(byte[], string)>> generar)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var envio = Envio(scope);
        envio.GenerarInforme = generar;
        await envio.EjecutarAsync(empresa, CancellationToken.None);
    }

    private static Func<Alcance, CancellationToken, Task<(byte[], string)>> Anota(List<Alcance> pedidos) => (a, _) =>
    {
        pedidos.Add(a);
        return Task.FromResult<(byte[], string)>(("%PDF-prueba"u8.ToArray(), "informe.pdf"));
    };

    // ── CRUD y validación ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Crea_Lista_Edita_YBorra()
    {
        var e = await EmpresaAsync();
        var r = await e.Cliente.PostAsJsonAsync(Ruta, Pedido(destinatarios: ["Samuel.Cardenas@flitsas.com"], cc: ["samuel.cardenas@flitsas.com", "copia@flitsas.com"]), Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var creado = await JsonAsync(r);
        var id = creado.GetProperty("id").GetGuid();
        creado.GetProperty("proximaEjecucion").GetDateTimeOffset().Should().Be(Col(2026, 10, 16, 8), "el viernes 9 a las 9:00 ya pasaron las 8:00");
        creado.GetProperty("periodoTexto").GetString().Should().Be("Los últimos 7 días");
        creado.GetProperty("destinatarios").EnumerateArray().Select(x => x.GetString()).Should().Equal(Correo);
        creado.GetProperty("cc").EnumerateArray().Select(x => x.GetString()).Should().Equal(["copia@flitsas.com"], "quien va en «Para» no se repite en copia");
        (await e.Cliente.GetFromJsonAsync<JsonElement>(Ruta, Ct)).GetArrayLength().Should().Be(1);

        var editado = await JsonAsync(await e.Cliente.PostAsJsonAsync(Ruta, Pedido([1, 5], id, activa: false), Ct));
        (editado.GetProperty("id").GetGuid(), editado.GetProperty("periodoTexto").GetString(), editado.GetProperty("proximaEjecucion").ValueKind)
            .Should().Be((id, "Los últimos 30 días", JsonValueKind.Null));
        var reactivado = await JsonAsync(await e.Cliente.PostAsJsonAsync(Ruta, Pedido([1, 5], id), Ct));
        reactivado.GetProperty("proximaEjecucion").GetDateTimeOffset().Should().Be(Col(2026, 10, 12, 8), "el más próximo de los dos días");

        var mensual = await JsonAsync(await e.Cliente.PostAsJsonAsync(Ruta, new { periodicidad = "mensual", diaMes = 28, hora = "07:30", destinatarios = new[] { Correo } }, Ct));
        mensual.GetProperty("proximaEjecucion").GetDateTimeOffset().Should().Be(Col(2026, 10, 28, 7, 30));

        (await e.Cliente.DeleteAsync($"{Ruta}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await e.Cliente.GetFromJsonAsync<JsonElement>(Ruta, Ct)).GetArrayLength().Should().Be(1);
        (await e.Cliente.DeleteAsync($"{Ruta}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Validacion_DiasHoraYCorreos()
    {
        var e = await EmpresaAsync();
        async Task Rechaza(object cuerpo, string codigo = "PROGRAMACION_INVALIDA") =>
            await RechazaAsync(await e.Cliente.PostAsJsonAsync(Ruta, cuerpo, Ct), HttpStatusCode.UnprocessableEntity, codigo);
        var para = new[] { Correo };
        await Rechaza(Pedido([]));
        await Rechaza(Pedido([0]));
        await Rechaza(Pedido([8]));
        await Rechaza(new { periodicidad = "semanal", diasSemana = new[] { 5 }, diaMes = 3, hora = "08:00", destinatarios = para });
        await Rechaza(new { periodicidad = "mensual", diaMes = 29, hora = "08:00", destinatarios = para });
        await Rechaza(new { periodicidad = "mensual", diaMes = 3, diasSemana = new[] { 1 }, hora = "08:00", destinatarios = para });
        await Rechaza(new { periodicidad = "diaria", hora = "08:00", destinatarios = para });
        await Rechaza(Pedido(hora: "8 am"));
        await Rechaza(Pedido(destinatarios: []));
        await Rechaza(Pedido(destinatarios: [.. Enumerable.Range(0, 11).Select(i => $"p{i}@flitsas.com")]));
        await Rechaza(Pedido(cc: [.. Enumerable.Range(0, 11).Select(i => $"c{i}@flitsas.com")]));
        await Rechaza(Pedido(destinatarios: ["no-es-correo"]), "CORREO_INVALIDO");
        await Rechaza(new { periodicidad = "semanal", diasSemana = new[] { 5 }, hora = "08:00", destinatarios = para, asunto = new string('a', 201) });
        await Rechaza(new { periodicidad = "semanal", diasSemana = new[] { 5 }, hora = "08:00", destinatarios = para, cuerpo = new string('a', 20001) });
        (await api.EnDbAsync(db => db.InformesProgramados.CountAsync(x => x.TenantId == e.Id, Ct))).Should().Be(0);
    }

    [Fact]
    public async Task MaximoDiezPorEmpresa_YEditarUnoConElCupoLlenoSiSePuede()
    {
        var e = await EmpresaAsync();
        var primero = await CrearAsync(e.Cliente);
        for (var i = 1; i < 10; i++)
            await CrearAsync(e.Cliente);
        await RechazaAsync(await e.Cliente.PostAsJsonAsync(Ruta, Pedido(), Ct), HttpStatusCode.Conflict, "LIMITE_PROGRAMACIONES");
        // El cupo es de la empresa: otro usuario suyo tampoco.
        await RechazaAsync(await api.Cliente(new UsuarioDePrueba(e.Id, Permisos2)).PostAsJsonAsync(Ruta, Pedido(), Ct), HttpStatusCode.Conflict, "LIMITE_PROGRAMACIONES");
        await CrearAsync(e.Cliente, Pedido(id: primero, hora: "09:00"));
        await CrearAsync((await EmpresaAsync()).Cliente);
    }

    [Fact]
    public async Task MaximoDiezPorEmpresa_TambienConAltasEnParalelo()
    {
        var e = await EmpresaAsync();
        for (var i = 0; i < 9; i++)
            await CrearAsync(e.Cliente);
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => e.Cliente.PostAsJsonAsync(Ruta, Pedido(), Ct), Ct)));
        respuestas.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        (await api.EnDbAsync(db => db.InformesProgramados.CountAsync(x => x.TenantId == e.Id, Ct))).Should().Be(10);
    }

    // ── Permisos ──────────────────────────────────────────────────────────────────────────────

    public static TheoryData<string> Rutas => new() { "GET", "POST", "DELETE", "ENVIAR" };

    private static Task<HttpResponseMessage> LlamarAsync(HttpClient c, string ruta, Guid id, string query = "") => ruta switch
    {
        "GET" => c.GetAsync($"{Ruta}{query}", Ct),
        "POST" => c.PostAsJsonAsync($"{Ruta}{query}", Pedido(), Ct),
        "DELETE" => c.DeleteAsync($"{Ruta}/{id}{query}", Ct),
        _ => c.PostAsync($"{Ruta}/{id}/enviar-ahora{query}", null, Ct),
    };

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task Permisos_HacenFaltaLosDos(string ruta)
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        foreach (var permisos in new[] { new[] { Permisos.ReportesProgramar }, [Permisos.ReportesVer], [] })
        {
            // Con el mismo id del dueño: lo único que falta es el permiso.
            var cliente = api.Cliente(new UsuarioDePrueba(e.Id, permisos) { Id = e.Dueno.Id });
            (await LlamarAsync(cliente, ruta, id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await api.EnDbAsync(db => db.InformesProgramados.CountAsync(x => x.TenantId == e.Id, Ct))).Should().Be(1);
        (await CorreosAsync(e.Id)).Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinModuloDeReportes_403(string ruta)
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(x => x.TenantId == e.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.HasReportesModule, false), Ct));
        (await LlamarAsync(e.Cliente, ruta, id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CorreosAsync(e.Id)).Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task UsuarioConEmpresaAjena_403(string ruta)
    {
        var a = await EmpresaAsync();
        var b = await EmpresaAsync();
        var id = await CrearAsync(b.Cliente);
        await RechazaAsync(await LlamarAsync(a.Cliente, ruta, id, $"?empresa={b.Id}"), HttpStatusCode.Forbidden, "OTRA_EMPRESA");
        (await CorreosAsync(b.Id)).Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SuperAdminSinEmpresa_400(string ruta)
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        await RechazaAsync(await LlamarAsync(Super(), ruta, id), HttpStatusCode.BadRequest, "EMPRESA_REQUERIDA");
        (await CorreosAsync(e.Id)).Should().Be(0);
    }

    [Fact]
    public async Task SuperAdmin_ProgramaParaLaEmpresaElegida_QuedaAuditado_YSuEnvioNoDependeDeIdentidad()
    {
        var a = await EmpresaAsync();
        var b = await EmpresaAsync();
        var quien = new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true);
        var super = api.Cliente(quien);
        var id = await CrearAsync(super, query: $"?empresa={a.Id}");
        (await FilaAsync(id)).TenantId.Should().Be(a.Id);
        var auditoria = await api.EnDbAsync(db => db.AuditoriasConfiguracion.AsNoTracking().SingleAsync(x => x.Entidad == "informe_programado" && x.EntidadId == id.ToString(), Ct));
        (auditoria.TenantId, auditoria.Accion).Should().Be((a.Id, "CREAR"));
        auditoria.Cambios.Should().Contain("por_superadmin");

        // Con otra empresa en ?empresa= ese id no existe.
        await RechazaAsync(await LlamarAsync(super, "DELETE", id, $"?empresa={b.Id}"), HttpStatusCode.NotFound, "NO_ENCONTRADO");
        await RechazaAsync(await LlamarAsync(super, "ENVIAR", id, $"?empresa={b.Id}"), HttpStatusCode.NotFound, "NO_ENCONTRADO");
        // El administrador de la empresa no ve ni opera lo que armó FLIT.
        (await a.Cliente.GetFromJsonAsync<JsonElement>(Ruta, Ct)).GetArrayLength().Should().Be(0);
        (await a.Cliente.DeleteAsync($"{Ruta}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Su dueño no es usuario de la empresa: aunque Identidad diga que no está, sale.
        api.Duenos.Respuestas[quien.Id] = false;
        await VencerAsync(id);
        await CorrerConAsync(a.Id, Anota([]));
        (await FilaAsync(id)).UltimoResultado.Should().Be("Enviado a 1 destinatario");
    }

    [Fact]
    public async Task SuperAdmin_EmpresaQueNoExiste_NoDejaNada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var fantasma = Guid.NewGuid();
        (await Super().PostAsJsonAsync($"{Ruta}?empresa={fantasma}", Pedido(), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await api.EnDbAsync(db => db.InformesProgramados.CountAsync(x => x.TenantId == fantasma, Ct))).Should().Be(0);
    }

    [Fact]
    public async Task SuperAdmin_EditaElDeUnUsuario_YSigueSiendoDeEseUsuario()
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        await CrearAsync(Super(), Pedido(id: id, hora: "10:00"), $"?empresa={e.Id}");
        (await FilaAsync(id)).CreadoPor.Should().Be(e.Dueno.Id);
        api.Duenos.Respuestas[e.Dueno.Id] = false;
        await VencerAsync(id);
        await CorrerConAsync(e.Id, Anota([]));
        (await FilaAsync(id)).UltimoResultado.Should().StartWith("En pausa");
        (await CorreosAsync(e.Id)).Should().Be(0);
    }

    // ── Aislamiento ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Aislamiento_ConElIdDeOtraEmpresaODeOtroUsuario_404YNoTocaNada()
    {
        var a = await EmpresaAsync();
        var b = await EmpresaAsync();
        var id = await CrearAsync(a.Cliente);
        var antes = await FilaAsync(id);
        foreach (var intruso in new[] { b.Cliente, api.Cliente(new UsuarioDePrueba(a.Id, Permisos2)) })
        {
            (await intruso.GetFromJsonAsync<JsonElement>(Ruta, Ct)).GetArrayLength().Should().Be(0);
            await RechazaAsync(await intruso.PostAsJsonAsync(Ruta, Pedido(id: id, destinatarios: ["robo@flitsas.com"]), Ct), HttpStatusCode.NotFound, "NO_ENCONTRADO");
            await RechazaAsync(await LlamarAsync(intruso, "DELETE", id), HttpStatusCode.NotFound, "NO_ENCONTRADO");
            await RechazaAsync(await LlamarAsync(intruso, "ENVIAR", id), HttpStatusCode.NotFound, "NO_ENCONTRADO");
        }

        (await FilaAsync(id)).Should().BeEquivalentTo(antes);
        (await CorreosAsync(a.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Aislamiento_LaEmpresaNoSaleDelCuerpoDelPedido()
    {
        var a = await EmpresaAsync();
        var b = await EmpresaAsync();
        var id = await CrearAsync(a.Cliente, new { tenantId = b.Id, empresa = b.Id, periodicidad = "semanal", diasSemana = new[] { 5 }, hora = "08:00", destinatarios = new[] { Correo } });
        (await FilaAsync(id)).TenantId.Should().Be(a.Id);
    }

    [Fact]
    public async Task Aislamiento_ElInformeSePideConLaEmpresaDeLaProgramacion_YSinNit()
    {
        var a = await EmpresaAsync();
        var b = await EmpresaAsync();
        var pa = await CrearAsync(a.Cliente);
        var pb = await CrearAsync(b.Cliente, Pedido([1, 5]));
        await VencerAsync(pa);
        await VencerAsync(pb);
        var pedidos = new List<Alcance>();
        await using (var scope = api.App.Services.CreateAsyncScope())
        {
            var envio = Envio(scope);
            envio.GenerarInforme = Anota(pedidos);
            // Las dos en la MISMA pasada y con la misma instancia, como en producción.
            await envio.EjecutarAsync(null, CancellationToken.None);
        }

        pedidos.Where(x => x.Tenant == a.Id).Should().Equal(new Alcance(a.Id, null, new DateOnly(2026, 10, 3), Hoy));
        pedidos.Where(x => x.Tenant == b.Id).Should().Equal(new Alcance(b.Id, null, new DateOnly(2026, 9, 10), Hoy));
        pedidos.Should().OnlyContain(x => x.Tenant != null && x.Nit == null);
    }

    [Fact]
    public async Task Aislamiento_DePuntaAPunta_ElPdfRealDeCadaCorreoSoloTraeLoDeSuEmpresa()
    {
        var a = await EmpresaAsync("Alfa Flotas");
        var b = await EmpresaAsync("Beta Carga");
        await ComparendosDePrueba.IngresarAsync(api, a.Id, ComparendosDePrueba.Item("93000001", placa: "AAA111"));
        await ComparendosDePrueba.IngresarAsync(api, b.Id, ComparendosDePrueba.Item("93000002", placa: "BBB222"));
        // DP 2.0 (S3.2): solo B publicó su membrete. El informe que manda el trabajo lleva el de cada una.
        await MembreteEmpresaTests.PublicarBandaAsync(api, b.Id);
        api.Reloj.Hoy(Hoy);
        foreach (var (e, propio, ajeno, placa, placaAjena) in new[] { (a, "alfa-flotas", "beta", "AAA111", "BBB222"), (b, "beta-carga", "alfa", "BBB222", "AAA111") })
        {
            var id = await CrearAsync(e.Cliente);
            await VencerAsync(id);
            await CorrerTrabajoAsync(e.Id);
            (await FilaAsync(id)).UltimoResultado.Should().Be("Enviado a 1 destinatario");
            var adjunto = await api.EnDbAsync(db => (from c in db.Comunicaciones
                                                     join x in db.ComunicacionAdjuntos on c.Id equals x.ComunicacionId
                                                     join f in db.Archivos on x.ArchivoId equals f.Id
                                                     where c.TenantId == e.Id && c.Tipo == TipoComunicacion.InformeProgramado
                                                     select new { x.Nombre, f.Referencia, f.ContentType, f.TenantId, Cuerpo = db.Archivos.Single(h => h.Id == c.CuerpoHtmlArchivoId).Referencia }).SingleAsync(Ct));
            (adjunto.ContentType, adjunto.TenantId).Should().Be(("application/pdf", e.Id));
            adjunto.Nombre.Should().Be($"informe-gerencial-{propio}-2026-10-03-2026-10-09.pdf").And.NotContain(ajeno);
            await using var scope = api.App.Services.CreateAsyncScope();
            var almacen = scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>();
            System.Text.Encoding.UTF8.GetString((await almacen.LeerAsync(adjunto.Cuerpo, Ct))!).Should().Contain("(del 3 de octubre de 2026 al 9 de octubre de 2026)");
            var pdf = await almacen.LeerAsync(adjunto.Referencia, Ct);
            System.Text.Encoding.Latin1.GetString(pdf!).Should().Contain(e == b ? "/DCTDecode" : "/ShadingType").And.NotContain(e == b ? "/ShadingType" : "/DCTDecode");
            if (pdf is null)
                throw new InvalidOperationException("El adjunto no quedó en el almacén.");
            pdf.Take(4).Should().Equal(0x25, 0x50, 0x44, 0x46);
            if (InformeGerencialPdfTests.Pdftotext(pdf) is { } texto)
            {
                texto.Should().Contain("tiene 1 comparendo pendiente").And.NotContain(placaAjena);
                texto.Should().Contain(placa);
            }
        }
    }

    // ── El trabajo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Trabajo_SaleSinNovedades_UnaSolaVez_ConTextosPorDefectoYCopiaOcultaInterna()
    {
        const string interno = "interno.flit@flitsas.com";
        var e = await EmpresaAsync("Sin Novedades");
        var antes = await api.EnDbAsync(async db =>
        {
            var cfg = await db.AlertaConfiguraciones.FirstOrDefaultAsync(Ct);
            var previa = cfg?.CorreosInternosReportes.ToList();
            if (cfg is null)
                db.AlertaConfiguraciones.Add(new AlertaConfiguracion { CorreosInternosReportes = [interno] });
            else
                cfg.CorreosInternosReportes = [interno];
            await db.SaveChangesAsync(Ct);
            return previa;
        });
        try
        {
            var id = await CrearAsync(e.Cliente);
            await VencerAsync(id);
            await CorrerTrabajoAsync(e.Id);
            await CorrerTrabajoAsync(e.Id);

            var c = await api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().SingleAsync(x => x.TenantId == e.Id && x.Tipo == TipoComunicacion.InformeProgramado, Ct));
            c.Asunto.Should().Be("Informe gerencial · Sin Novedades · 9 de octubre de 2026");
            c.PlantillaClave.Should().Be("comparendos.informe_programado");
            var d = JsonDocument.Parse(c.Destinatarios);
            using (d)
            {
                d.RootElement.GetProperty("bcc").EnumerateArray().Select(x => x.GetString()).Should().Equal(interno);
                d.RootElement.GetProperty("para").GetRawText().Should().Contain(Correo).And.NotContain(interno);
            }

            var fila = await FilaAsync(id);
            (fila.UltimoResultado, fila.UltimaEjecucion, fila.ProximaEjecucion).Should().Be(("Enviado a 1 destinatario", api.Reloj.Ahora, Col(2026, 10, 16, 8)));
        }
        finally
        {
            await api.EnDbAsync(db => db.AlertaConfiguraciones.ExecuteUpdateAsync(s => s.SetProperty(x => x.CorreosInternosReportes, antes ?? new List<string>()), Ct));
        }
    }

    [Fact]
    public async Task Trabajo_NoTocaLoQueNoHaVencidoNiLoInactivo()
    {
        var e = await EmpresaAsync();
        var futura = await CrearAsync(e.Cliente);
        var inactiva = await CrearAsync(e.Cliente, Pedido(activa: false));
        await VencerAsync(inactiva);
        var pedidos = new List<Alcance>();
        await CorrerConAsync(e.Id, Anota(pedidos));
        pedidos.Should().BeEmpty();
        (await FilaAsync(futura)).UltimoResultado.Should().BeNull();
        (await FilaAsync(inactiva)).UltimoResultado.Should().BeNull();
    }

    [Fact]
    public async Task Trabajo_SiElPdfFalla_NoSaleElCorreo_YLoDice_YLaSiguienteSiSale()
    {
        var e = await EmpresaAsync();
        var mala = await CrearAsync(e.Cliente);
        var buena = await CrearAsync(e.Cliente, Pedido([1, 5]));
        await VencerAsync(mala);
        await api.EnDbAsync(db => db.InformesProgramados.Where(x => x.Id == buena).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, api.Reloj.Ahora), Ct));
        var llamadas = 0;
        await CorrerConAsync(e.Id, (a, ct) => ++llamadas == 1 ? throw new InvalidOperationException("fallo de prueba") : Anota([])(a, ct));

        var fila = await FilaAsync(mala);
        fila.UltimoResultado.Should().Be("No se pudo generar el informe gerencial.");
        fila.ProximaEjecucion.Should().BeAfter(api.Reloj.Ahora, "no se reintenta en cada corrida");
        (await FilaAsync(buena)).UltimoResultado.Should().Be("Enviado a 1 destinatario");
        (await CorreosAsync(e.Id)).Should().Be(1);
    }

    [Fact]
    public async Task Trabajo_SiFallaElEnvio_LoDiceSinCortar()
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        await VencerAsync(id);
        api.EmpresasQueSeVencen[e.Id] = true;
        try
        {
            await CorrerConAsync(e.Id, Anota([]));
        }
        finally
        {
            api.EmpresasQueSeVencen.TryRemove(e.Id, out _);
        }

        (await FilaAsync(id)).UltimoResultado.Should().Be("No se envió por un problema temporal; se intentará de nuevo en la próxima fecha.");
        (await CorreosAsync(e.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Trabajo_ModuloApagadoDespuesDeProgramar_NoSaleNiSeGenera()
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        await VencerAsync(id);
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(x => x.TenantId == e.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.HasReportesModule, false), Ct));
        var pedidos = new List<Alcance>();
        await CorrerConAsync(e.Id, Anota(pedidos));
        pedidos.Should().BeEmpty();
        (await FilaAsync(id)).UltimoResultado.Should().Be("No se envió: la empresa no tiene activo el módulo de reportes.");
        (await CorreosAsync(e.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Trabajo_SiElDuenoYaNoEsta_LaPausaSinEnviar()
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        await VencerAsync(id);
        api.Duenos.Respuestas[e.Dueno.Id] = false;
        await CorrerConAsync(e.Id, Anota([]));
        var fila = await FilaAsync(id);
        (fila.Activa, fila.ProximaEjecucion, fila.UltimoResultado).Should().Be((false, null, "En pausa: quien lo programó ya no está activo en la empresa."));
        (await CorreosAsync(e.Id)).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Trabajo_SiIdentidadNoResponde_NiEnviaNiPausa(bool revienta)
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        await VencerAsync(id);
        var antes = await FilaAsync(id);
        if (revienta)
            api.Duenos.Revientan[e.Dueno.Id] = true;
        else
            api.Duenos.Respuestas[e.Dueno.Id] = null;
        try
        {
            await CorrerConAsync(e.Id, Anota([]));
            (await FilaAsync(id)).Should().BeEquivalentTo(antes);
            (await CorreosAsync(e.Id)).Should().Be(0);
        }
        finally
        {
            api.Duenos.Respuestas.TryRemove(e.Dueno.Id, out _);
            api.Duenos.Revientan.TryRemove(e.Dueno.Id, out _);
        }
    }

    [Fact]
    public async Task Trabajo_SoloUnaReplicaReclama()
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        var p = await FilaAsync(id);
        var nueva = p.ProximaEjecucion!.Value.AddDays(7);
        await using var r1 = api.App.Services.CreateAsyncScope();
        await using var r2 = api.App.Services.CreateAsyncScope();
        (await Envio(r1).ReclamarAsync(id, p.ProximaEjecucion, nueva, Ct)).Should().BeTrue();
        (await Envio(r2).ReclamarAsync(id, p.ProximaEjecucion, nueva, Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task Trabajo_UnoDeLas2350_ConservaLaFechaEnQueLeTocaba()
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente, Pedido([7], hora: "23:50"));
        api.Reloj.Ahora = Col(2026, 10, 12, 0, 0); // ya es lunes
        await api.EnDbAsync(db => db.InformesProgramados.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, Col(2026, 10, 11, 23, 50)), Ct));
        var pedidos = new List<Alcance>();
        await CorrerConAsync(e.Id, Anota(pedidos));
        pedidos.Should().Equal(new Alcance(e.Id, null, new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 11)));
    }

    [Theory]
    // Lunes 5 a las 07:00: la semana que termina ese lunes. Jueves 1 a las 07:00, mensual: los 30 días que terminan ese día.
    [InlineData("semanal", 5, "2026-09-29")]
    [InlineData("mensual", 1, "2026-09-02")]
    public async Task Trabajo_ProgramadoTempranoCubreElPeriodoCompleto(string periodicidad, int dia, string desde)
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente, periodicidad == "semanal"
            ? Pedido([1], hora: "07:00")
            : new { periodicidad, diaMes = 1, hora = "07:00", destinatarios = new[] { Correo } });
        api.Reloj.Ahora = Col(2026, 10, dia, 7, 10);
        await api.EnDbAsync(db => db.InformesProgramados.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, Col(2026, 10, dia, 7)), Ct));
        var pedidos = new List<Alcance>();
        await CorrerConAsync(e.Id, Anota(pedidos));
        pedidos.Should().Equal(new Alcance(e.Id, null, DateOnly.Parse(desde, System.Globalization.CultureInfo.InvariantCulture), new DateOnly(2026, 10, dia)));
    }

    // ── Enviar ahora ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EnviarAhora_Envia_NoMueveLaProxima_YPideDosMinutosEntreEnvios()
    {
        var e = await EmpresaAsync();
        var id = await CrearAsync(e.Cliente);
        var proxima = (await FilaAsync(id)).ProximaEjecucion;
        var r = await LlamarAsync(e.Cliente, "ENVIAR", id);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        (await JsonAsync(r)).GetProperty("resultado").GetString().Should().Be("Enviado a 1 destinatario");
        (await FilaAsync(id)).ProximaEjecucion.Should().Be(proxima);
        (await CorreosAsync(e.Id)).Should().Be(1);

        api.Reloj.Ahora = api.Reloj.Ahora.AddSeconds(119);
        await RechazaAsync(await LlamarAsync(e.Cliente, "ENVIAR", id), HttpStatusCode.TooManyRequests, "ENVIO_RECIENTE");
        (await CorreosAsync(e.Id)).Should().Be(1);
        api.Reloj.Ahora = api.Reloj.Ahora.AddSeconds(1);
        (await LlamarAsync(e.Cliente, "ENVIAR", id)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await CorreosAsync(e.Id)).Should().Be(2);
    }

    [Fact]
    public async Task EnviarAhora_VeintePorEmpresaPorHora_SinContarLosDelFrente7NiLosViejos()
    {
        var a = await EmpresaAsync();
        var b = await EmpresaAsync();
        var pa = await CrearAsync(a.Cliente);
        var pb = await CrearAsync(b.Cliente);
        var ahora = api.Reloj.Ahora;
        Task Sembrar(string entidad, int cuantos, TimeSpan haceCuanto) => api.EnDbAsync(async db =>
        {
            for (var i = 0; i < cuantos; i++)
                db.AuditoriasConfiguracion.Add(new AuditoriaConfiguracion
                {
                    Id = Guid.NewGuid(), TenantId = a.Id, Entidad = entidad, EntidadId = Guid.NewGuid().ToString(), Accion = "ENVIAR_AHORA",
                    UsuarioId = Guid.NewGuid(), UsuarioNombre = "x", RegistradoEn = ahora - haceCuanto,
                });
            await db.SaveChangesAsync(Ct);
        });

        await Sembrar("informe_programado", 50, TimeSpan.FromHours(2));
        await Sembrar(ProgramacionesDeFlit.Entidad, 50, TimeSpan.FromMinutes(10));
        await Sembrar("informe_programado", 19, TimeSpan.FromMinutes(10));
        (await LlamarAsync(a.Cliente, "ENVIAR", pa)).StatusCode.Should().Be(HttpStatusCode.OK);

        // El vigésimo acaba de salir: otra programación de la misma empresa tampoco pasa.
        var otra = await CrearAsync(a.Cliente);
        await RechazaAsync(await LlamarAsync(a.Cliente, "ENVIAR", otra), HttpStatusCode.TooManyRequests, "LIMITE_ENVIOS_INMEDIATOS");
        (await FilaAsync(otra)).UltimaEjecucion.Should().BeNull("el tope se mira antes de reservar");
        (await LlamarAsync(b.Cliente, "ENVIAR", pb)).StatusCode.Should().Be(HttpStatusCode.OK);
        api.Reloj.Ahora = ahora.AddMinutes(75);
        (await LlamarAsync(a.Cliente, "ENVIAR", otra)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EnviarAhora_ElTopePorHoraAguantaEnviosEnParalelo()
    {
        var e = await EmpresaAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 10; i++)
            ids.Add(await CrearAsync(e.Cliente));
        await api.EnDbAsync(async db =>
        {
            for (var i = 0; i < 19; i++)
                db.AuditoriasConfiguracion.Add(new AuditoriaConfiguracion
                {
                    Id = Guid.NewGuid(), TenantId = e.Id, Entidad = "informe_programado", EntidadId = Guid.NewGuid().ToString(), Accion = "ENVIAR_AHORA",
                    UsuarioId = Guid.NewGuid(), UsuarioNombre = "x", RegistradoEn = api.Reloj.Ahora.AddMinutes(-10),
                });
            await db.SaveChangesAsync(Ct);
        });

        // Queda UN cupo y llegan diez a la vez, cada uno de una programación distinta (el tope de 2 minutos no los frena).
        var respuestas = await Task.WhenAll(ids.Select(id => Task.Run(() => LlamarAsync(e.Cliente, "ENVIAR", id), Ct)));
        respuestas.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        respuestas.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests).Should().Be(9);
        (await CorreosAsync(e.Id)).Should().Be(1);
    }

}

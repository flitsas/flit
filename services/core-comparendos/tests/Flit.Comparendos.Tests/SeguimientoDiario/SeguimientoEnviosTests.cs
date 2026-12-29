using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Modulos.SeguimientoDiario;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Calendario;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.SeguimientoDiario;

/// <summary>HU #15277: el seguimiento por correo. Lo programa solo FLIT, no deja días sin cubrir y la empresa no lo ve por ningún lado.</summary>
public sealed class SeguimientoEnviosTests(ApiConProductos api) : IClassFixture<ApiConProductos>
{
    private const string Base = "/api/v1/comparendos";
    private const string Ruta = $"{Base}/admin/reportes/seguimiento/envios";
    private const string Correo = "samuel.cardenas@flitsas.com";
    private static readonly string[] DeEmpresa = [Permisos.ReportesProgramar, Permisos.ReportesVer, Permisos.BandejaVer, Permisos.MonitoreoGestionar, Permisos.MensajesVer, Permisos.ConfiguracionVer];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private static DateTimeOffset En(int dia, string hora) => PeriodoSeguimiento.En(new DateOnly(2026, 12, dia), TimeOnly.Parse(hora, System.Globalization.CultureInfo.InvariantCulture));

    private static object Pedido(Guid? id = null, string hora = "08:00", string[]? destinatarios = null, bool activa = true, string? cuerpo = null) =>
        new { id, periodicidad = "semanal", diasSemana = new[] { 1, 2, 3, 4, 5 }, hora, destinatarios = destinatarios ?? [Correo], activa, cuerpo };

    private async Task<Guid> EmpresaAsync(DateTimeOffset ahora)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.En(ahora);
        return await ComparendosDePrueba.EmpresaAsync(api, reportes: true);
    }

    private async Task<Guid> ProgramarAsync(Guid empresa, object? pedido = null)
    {
        var r = await Super.PostAsJsonAsync($"{Ruta}?empresa={empresa}", pedido ?? Pedido(), Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<InformeProgramado> FilaAsync(Guid id) => api.EnDbAsync(db => db.InformesProgramados.AsNoTracking().SingleAsync(x => x.Id == id, Ct));

    /// <summary>El trabajo de verdad (el que corre cada 15 minutos), acotado a una empresa.</summary>
    private async Task CorrerAsync(Guid empresa, DateTimeOffset ahora)
    {
        api.Reloj.En(ahora);
        await using var scope = api.App.Services.CreateAsyncScope();
        var ejecutor = scope.ServiceProvider.GetServices<IEjecutorTrabajo>().Single(e => e.Atiende(TipoTrabajo.ConsultasProgramadas));
        await ejecutor.EjecutarAsync(new SolicitudTrabajo(TipoTrabajo.ConsultasProgramadas, Disparo.Programado, empresa), CancellationToken.None);
    }

    /// <summary>Los correos de seguimiento que van a <paramref name="correo"/>, del más viejo al más nuevo, con su texto.</summary>
    private async Task<List<(ComunicacionSaliente Fila, string Texto)>> CorreosAsync(string correo)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>();
        var archivos = scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>();
        var filas = (await db.Comunicaciones.AsNoTracking().Where(c => c.Tipo == TipoComunicacion.SeguimientoDiario).OrderBy(c => c.CreadoEn).ToListAsync(Ct))
            .Where(c => JsonSerializer.Deserialize<JsonElement>(c.Destinatarios).GetProperty("para")[0].GetProperty("email").GetString() == correo).ToList();
        var lista = new List<(ComunicacionSaliente, string)>();
        foreach (var f in filas)
        {
            var archivo = await db.Archivos.AsNoTracking().SingleAsync(x => x.Id == f.CuerpoHtmlArchivoId, Ct);
            lista.Add((f, WebUtility.HtmlDecode(Encoding.UTF8.GetString((await archivos.LeerAsync(archivo.Referencia, Ct))!))));
        }

        return lista;
    }

    private static string Unico() => $"samuel.cardenas+{Guid.NewGuid():N}@flitsas.com";

    private Task NuevoAsync(Guid empresa, string placa, DateTimeOffset creado) => api.EnDbAsync(async db =>
    {
        var id = Guid.NewGuid();
        db.Comparendos.Add(new Comparendo
        {
            Id = id, TenantId = empresa, Numero = id.ToString("N"), NumeroNormalizado = id.ToString("N").ToUpperInvariant(), TipoIngreso = TipoIngreso.SimitNit, Placa = placa, SecretariaTexto = "CALI", ValorTotal = 1000,
            CreadoEn = creado, UltimoEventoEn = creado,
        });
        await db.SaveChangesAsync(Ct);
    });

    [Fact]
    public async Task CadaEnvioEmpiezaDondeTerminoElAnterior_AunqueElTrabajoCorraMasTarde()
    {
        var empresa = await EmpresaAsync(En(27, "10:00")); // domingo
        var para = Unico();
        var id = await ProgramarAsync(empresa, Pedido(destinatarios: [para]));
        (await FilaAsync(id)).ProximaEjecucion.Should().Be(En(28, "08:00"));
        await NuevoAsync(empresa, "LUN001", En(27, "14:30"));
        await NuevoAsync(empresa, "LUN002", En(28, "08:05")); // después de la hora del corte y antes de que corriera el trabajo

        await CorrerAsync(empresa, En(28, "07:59"));
        (await CorreosAsync(para)).Should().BeEmpty("todavía no es la hora");
        await CorrerAsync(empresa, En(28, "08:14"));
        await CorrerAsync(empresa, En(28, "08:29"));
        var lunes = (await CorreosAsync(para)).Should().ContainSingle("sale una sola vez").Subject;
        lunes.Fila.Asunto.Should().Be("Seguimiento de Comparendos · Gestora de prueba · 28 de diciembre de 2026");
        lunes.Texto.Should().Contain("lunes 28 de diciembre (desde el jueves 24 a las 8:00 a. m.):").And.Contain("Entró 1: LUN001 (Cali, $1.000).").And.NotContain("LUN002");
        (await FilaAsync(id)).CubiertoHasta.Should().Be(En(28, "08:00"));

        // «Enviar ahora» a media mañana da lo de la pantalla y no corre el corte del siguiente.
        api.Reloj.En(En(28, "10:00"));
        var ahora = await Super.PostAsync($"{Ruta}/{id}/enviar-ahora?empresa={empresa}", null, Ct);
        (await ahora.Content.ReadAsStringAsync(Ct)).Should().Contain("Enviado a 1 destinatario");
        (await FilaAsync(id)).CubiertoHasta.Should().Be(En(28, "08:00"));
        (await CorreosAsync(para))[^1].Texto.Should().Contain("LUN002");

        // El martes trae lo que entró a las 8:05 del lunes: ni se pierde ni se repite. Y un día normal no aclara el periodo.
        await CorrerAsync(empresa, En(29, "08:01"));
        var martes = (await CorreosAsync(para))[^1].Texto;
        martes.Should().Contain("martes 29 de diciembre:").And.Contain("Entró 1: LUN002").And.NotContain("LUN001");
    }

    [Fact]
    public async Task SaleAunqueNoHayaNovedades_YSiUnDiaFallaElSiguienteCubreLosDos()
    {
        var empresa = await EmpresaAsync(En(28, "09:00"));
        var para = Unico();
        var id = await ProgramarAsync(empresa, Pedido(destinatarios: [para]));
        await CorrerAsync(empresa, En(29, "08:00"));
        (await CorreosAsync(para)).Should().ContainSingle().Which.Texto.Should().Contain("Entraron: ninguno.").And.Contain("Salieron: ninguno.");

        // El miércoles no salió: el corte sigue en el martes.
        await NuevoAsync(empresa, "MIE001", En(29, "14:30"));
        api.Productos.Apagadas[empresa] = true;
        await CorrerAsync(empresa, En(30, "08:00"));
        api.Productos.Apagadas.TryRemove(empresa, out _);
        (await CorreosAsync(para)).Should().ContainSingle("el del miércoles no salió");
        (await FilaAsync(id)).Should().Match<InformeProgramado>(p => p.CubiertoHasta == En(29, "08:00") && p.ProximaEjecucion == En(31, "08:00") && p.UltimoResultado!.StartsWith("No se envió"));
        await CorrerAsync(empresa, En(31, "08:00"));
        (await CorreosAsync(para))[^1].Texto.Should().Contain("jueves 31 de diciembre (desde el martes 29 a las 8:00 a. m.):").And.Contain("MIE001");
    }

    [Fact]
    public async Task LaEmpresaNoLoVe_NiLoToca_PorNingunLado()
    {
        var empresa = await EmpresaAsync(En(28, "09:00"));
        var para = Unico();
        var id = await ProgramarAsync(empresa, Pedido(destinatarios: [para]));
        await CorrerAsync(empresa, En(29, "08:00"));
        var correo = (await CorreosAsync(para)).Single().Fila;
        correo.TenantId.Should().BeNull("es interno de FLIT, como las alertas");
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, DeEmpresa));

        foreach (var r in new[]
        {
            await cliente.GetAsync($"{Ruta}?empresa={empresa}", Ct), await cliente.PostAsJsonAsync($"{Ruta}?empresa={empresa}", Pedido(), Ct),
            await cliente.DeleteAsync($"{Ruta}/{id}?empresa={empresa}", Ct), await cliente.PostAsync($"{Ruta}/{id}/enviar-ahora?empresa={empresa}", null, Ct),
        })
            r.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Por las rutas del informe gerencial no aparece, ni conociendo su id. Tampoco para el SuperAdmin: cada cosa en su sitio.
        const string gerencial = $"{Base}/reportes/informes-programados";
        (await cliente.GetFromJsonAsync<JsonElement>(gerencial, Ct)).GetArrayLength().Should().Be(0);
        (await cliente.DeleteAsync($"{gerencial}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await cliente.PostAsync($"{gerencial}/{id}/enviar-ahora", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await cliente.PostAsJsonAsync(gerencial, Pedido(id), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Super.DeleteAsync($"{gerencial}/{id}?empresa={empresa}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Ni en su Centro de Mensajes ni en su auditoría.
        (await cliente.GetStringAsync($"{Base}/mensajes?tamano=100", Ct)).Should().NotContain("Seguimiento");
        (await cliente.GetAsync($"{Base}/mensajes/{correo.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(a => a.TenantId == empresa && a.EntidadId == id.ToString(), Ct))).Should().Be(0);
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(a => a.TenantId == null && a.EntidadId == id.ToString(), Ct))).Should().BeGreaterThan(0, "FLIT sí sabe quién lo programó");
        // Tampoco el rastro de lo que FLIT hizo desde su pantalla: quién, cuándo y con qué ruta. FLIT lo conserva.
        // Lo que FLIT lee de los datos de la empresa fuera de esas pantallas sí lo sigue viendo la empresa.
        (await Super.GetAsync($"{gerencial}?empresa={empresa}", Ct)).EnsureSuccessStatusCode();
        (await cliente.GetStringAsync($"{Base}/auditoria?tamano=200", Ct)).Should().NotContain("seguimiento").And.Contain("lectura_superadmin").And.Contain("/reportes/informes-programados");
        (await Super.GetStringAsync($"{Base}/admin/auditoria?empresa={empresa}&tamano=200", Ct)).Should().Contain("/admin/reportes/seguimiento/envios");
        (await FilaAsync(id)).Activa.Should().BeTrue();
    }

    [Fact]
    public async Task ConvivenSinMezclarse_YCadaUnoTieneSuTope()
    {
        var empresa = await EmpresaAsync(En(28, "09:00"));
        var para = Unico();
        for (var i = 0; i < 10; i++)
            await ProgramarAsync(empresa, Pedido(destinatarios: [para]));
        var once = await Super.PostAsJsonAsync($"{Ruta}?empresa={empresa}", Pedido(), Ct);
        once.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await once.Content.ReadAsStringAsync(Ct)).Should().Contain("LIMITE_PROGRAMACIONES").And.Contain("10 seguimientos programados");

        // Con el cupo de seguimientos lleno, la empresa todavía programa sus informes, y solo ve los suyos.
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, DeEmpresa));
        (await cliente.PostAsJsonAsync($"{Base}/reportes/informes-programados", Pedido(), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/informes-programados", Ct)).GetArrayLength().Should().Be(1);
        (await Super.GetFromJsonAsync<JsonElement>($"{Ruta}?empresa={empresa}", Ct)).GetArrayLength().Should().Be(10);
    }

    [Fact]
    public async Task NiElSuperAdminCruzaUnInformeConUnSeguimiento()
    {
        var empresa = await EmpresaAsync(En(28, "09:00"));
        const string gerencial = $"{Base}/reportes/informes-programados";
        var seguimiento = await ProgramarAsync(empresa);
        var alta = await Super.PostAsJsonAsync($"{gerencial}?empresa={empresa}", Pedido(), Ct);
        var informe = (await alta.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        foreach (var (ruta, ajeno) in new[] { (gerencial, seguimiento), (Ruta, informe) })
        {
            (await Super.PostAsJsonAsync($"{ruta}?empresa={empresa}", Pedido(ajeno, hora: "09:00"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, $"editar por {ruta}");
            (await Super.PostAsync($"{ruta}/{ajeno}/enviar-ahora?empresa={empresa}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, $"enviar por {ruta}");
            (await Super.DeleteAsync($"{ruta}/{ajeno}?empresa={empresa}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, $"borrar por {ruta}");
            (await FilaAsync(ajeno)).Hora.Should().Be(new TimeOnly(8, 0));
        }
    }

    [Fact]
    public async Task EnviarAhora_TieneUnTopePorHora_ComunATodosLosSeguimientos()
    {
        var empresa = await EmpresaAsync(En(20, "09:00"));
        var id = await ProgramarAsync(empresa);
        await api.EnDbAsync(async db =>
        {
            db.AuditoriasConfiguracion.AddRange(Enumerable.Range(0, 20).Select(_ => new AuditoriaConfiguracion
            {
                Id = Guid.NewGuid(), Entidad = "seguimiento_programado", EntidadId = Guid.NewGuid().ToString(), Accion = "ENVIAR_AHORA", Cambios = "[]", UsuarioId = Guid.NewGuid(), UsuarioNombre = "x", RegistradoEn = En(20, "08:30"),
            }));
            await db.SaveChangesAsync(Ct);
        });
        (await Super.PostAsync($"{Ruta}/{id}/enviar-ahora?empresa={empresa}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        api.Reloj.En(En(20, "09:31"));
        (await Super.PostAsync($"{Ruta}/{id}/enviar-ahora?empresa={empresa}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Super.PostAsync($"{Ruta}/{id}/enviar-ahora?empresa={empresa}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "dos minutos entre envíos");
    }

    [Fact]
    public async Task Validacion_SoloPorDias_YSinCuerpoPropio()
    {
        var empresa = await EmpresaAsync(En(28, "09:00"));
        var mensual = await Super.PostAsJsonAsync($"{Ruta}?empresa={empresa}", new { periodicidad = "mensual", diaMes = 3, hora = "08:00", destinatarios = new[] { Correo } }, Ct);
        mensual.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await mensual.Content.ReadAsStringAsync(Ct)).Should().Contain("PERIODICIDAD_INVALIDA");
        (await FilaAsync(await ProgramarAsync(empresa, Pedido(cuerpo: "<p>otro</p>")))).Should().Match<InformeProgramado>(p => p.Cuerpo == null && p.Tipo == InformeProgramado.Seguimiento);
        (await Super.PostAsJsonAsync(Ruta, Pedido(), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "sin empresa");
        (await Super.PostAsJsonAsync($"{Ruta}?empresa={Guid.NewGuid()}", Pedido(), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void ElCorteDeUnEnvio()
    {
        var calendario = CalendarioHabil.Calculado(2025, 2028);
        PeriodoSeguimiento P(DateTimeOffset? cubierto, DateTimeOffset toca, DateTimeOffset ahora) => PeriodoSeguimiento.DelEnvio(cubierto, toca, ahora, calendario);
        P(En(28, "08:00"), En(29, "08:00"), En(29, "08:14")).Should().Be(new PeriodoSeguimiento(En(28, "08:00"), En(29, "08:00"), true, true));
        P(null, En(28, "08:00"), En(28, "08:00")).Desde.Should().Be(En(24, "08:00"), "sin envío anterior, el día hábil anterior");
        P(En(28, "08:00"), En(29, "08:00"), En(29, "13:00")).Hasta.Should().Be(En(29, "13:00"), "si salió horas después, cuenta hasta ese momento");
        P(En(1, "08:00").AddDays(-10), En(29, "08:00"), En(29, "08:00")).Desde.Should().Be(En(28, "08:00"), "pausado más de 31 días: empieza de nuevo");
        P(En(28, "09:30"), En(29, "09:30"), En(29, "09:30")).EsDeUnDia.Should().BeTrue("un envío diario a otra hora tampoco aclara el periodo");
        P(En(24, "08:00"), En(28, "08:00"), En(28, "08:00")).EsDeUnDia.Should().BeFalse();
    }

    [Fact]
    public void ElCorreoVaCodificado()
    {
        MensajeSeguimiento.Html("Hola, A&B <x>:\n\n- Uno: <script>\n- Dos").Should().StartWith("<p>Hola, A&amp;B &lt;x&gt;:</p><ul").And.Contain("Uno: &lt;script&gt;</li>").And.Contain("Dos</li></ul>").And.NotContain("<script");
    }
}

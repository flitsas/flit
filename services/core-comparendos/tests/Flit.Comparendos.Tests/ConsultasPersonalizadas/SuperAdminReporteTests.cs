using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using Flit.Queries.Domain;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using F = Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas.ComparendoQueryFieldCatalog;

namespace Flit.Comparendos.Tests.ConsultasPersonalizadas;

/// <summary>
/// El SuperAdmin de FLIT programa el reporte POR una empresa (la de <c>?empresa=</c>) y nada más. Todas las pruebas usan DOS
/// empresas con datos distinguibles (placas «AAA…» y valores de A; «BBB…» y valores de B): lo de una nunca aparece en lo de la otra.
/// </summary>
public sealed class SuperAdminReporteTests(ApiConAlmacenQueSeVence api) : IClassFixture<ApiConAlmacenQueSeVence>
{
    private const string Ruta = "/api/v1/comparendos/reportes/consultas";
    private static readonly DateOnly Hoy = new(2026, 10, 9);
    private const string Cuerpo = "{{tabla}}\n\n{{analisis}}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class UsuariosFalsos(bool sigue) : IUsuariosEmpresa
    {
        public Task<IReadOnlyList<UsuarioConPermiso>> ConPermisoAsync(Guid tenant, string permiso, CancellationToken ct) => Task.FromResult<IReadOnlyList<UsuarioConPermiso>>([]);

        public Task<bool?> SigueEnLaEmpresaAsync(Guid tenant, Guid usuario, CancellationToken ct) => Task.FromResult<bool?>(sigue);
    }

    private sealed record Empresa(Guid Id, HttpClient Admin, string Prefijo, decimal Valor, int Filas);

    private static UsuarioDePrueba NuevoSuper() => new(Guid.NewGuid(), [Permisos.ReportesConsultas, Permisos.ReportesProgramar], SuperAdmin: true);

    private HttpClient Super() => api.Cliente(NuevoSuper());

    private async Task<Empresa> EmpresaConDatosAsync(string nombre, string prefijo, decimal valor, int filas)
    {
        api.Reloj.Hoy(Hoy);
        var id = await ComparendosDePrueba.EmpresaAsync(api, reportes: true);
        await api.EnDbAsync(async db =>
        {
            (await db.ConfiguracionesEmpresa.SingleAsync(e => e.TenantId == id, Ct)).EmpresaNombre = nombre;
            for (var i = 0; i < filas; i++)
            {
                var numero = $"{(prefijo == "AAA" ? 11 : 22)}00100000000{i:D5}";
                db.Comparendos.Add(new Comparendo
                {
                    Id = Guid.NewGuid(), TenantId = id, Numero = numero, NumeroNormalizado = numero, TipoIngreso = TipoIngreso.SimitNit, Placa = $"{prefijo}{i:D3}",
                    FechaImposicion = new DateOnly(2026, 9, 28), EsFotomulta = true, ValorTotal = valor + i,
                    FechaLimiteGestion = new DateOnly(2026, 10, 16), FechaFinDescuento50 = new DateOnly(2026, 10, 16), FechaFinDescuento25 = new DateOnly(2026, 11, 6),
                    FechaCaducidad = new DateOnly(2027, 10, 1), FechaPrescripcion = new DateOnly(2029, 10, 1),
                    CreadoEn = new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero), UltimoEventoEn = new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero),
                });
            }

            await db.SaveChangesAsync(Ct);
        });
        return new Empresa(id, api.Cliente(new UsuarioDePrueba(id, [Permisos.ReportesConsultas, Permisos.ReportesProgramar])), prefijo, valor, filas);
    }

    private static object Definicion() => new
    {
        fechas = new { campo = F.FechaUltimoCambio, preset = QueryRangePreset.Ultimos7 },
        condiciones = new[] { new { fieldId = F.Activo, @operator = QueryOperator.EsAlguno, values = new[] { "true" } } },
        columnas = new[] { "placa", "numero", "valorTotal", "esFotomulta" },
    };

    /// <summary>El SuperAdmin guarda la copia de la consulta del sistema EN la empresa.</summary>
    private static async Task<Guid> CopiaAsync(HttpClient cliente, Guid empresa)
    {
        var r = await cliente.PostAsJsonAsync($"{Ruta}/saved?empresa={empresa}", new { id = ConsultasFabrica.ReporteComparendos, nombre = "Reporte por FLIT", definition = Definicion() }, Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static object Pedido(Guid consulta, Guid? id = null) => new
    {
        id, consultaId = consulta, periodicidad = "semanal", diasSemana = new[] { 1 }, hora = "08:00",
        destinatarios = new[] { "samuel.cardenas@flitsas.com" }, cuerpo = Cuerpo, adjuntarExcel = true,
    };

    private static async Task<Guid> ProgramarAsync(HttpClient cliente, Guid empresa, Guid consulta)
    {
        var r = await cliente.PostAsJsonAsync($"{Ruta}/programaciones?empresa={empresa}", Pedido(consulta), Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private async Task<List<string>> PlacasDelExcelAsync(Guid empresa)
    {
        var referencia = await api.EnDbAsync(db => (from c in db.Comunicaciones
                                                    join a in db.ComunicacionAdjuntos on c.Id equals a.ComunicacionId
                                                    join f in db.Archivos on a.ArchivoId equals f.Id
                                                    where c.TenantId == empresa && c.Tipo == TipoComunicacion.ConsultaProgramada
                                                    orderby c.CreadoEn descending
                                                    select f.Referencia).FirstAsync(Ct));
        await using var scope = api.App.Services.CreateAsyncScope();
        var bytes = await scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>().LeerAsync(referencia, Ct);
        using var libro = SpreadsheetDocument.Open(new MemoryStream(bytes!), false);
        var parte = libro.WorkbookPart!;
        var id = parte.Workbook.Descendants<Sheet>().Single(s => s.Name == "Comparendos").Id!.Value!;
        var compartidas = parte.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        string Texto(DocumentFormat.OpenXml.Spreadsheet.Cell c) =>
            c.DataType?.Value == CellValues.SharedString ? compartidas[int.Parse(c.CellValue!.Text, System.Globalization.CultureInfo.InvariantCulture)]
            : c.InlineString?.InnerText ?? c.CellValue?.Text ?? string.Empty;
        var filas = ((WorksheetPart)parte.GetPartById(id)).Worksheet.Descendants<Row>().Select(r => r.Elements<DocumentFormat.OpenXml.Spreadsheet.Cell>().Select(Texto).ToList()).ToList();
        return filas.Skip(1).Select(f => f[0]).ToList(); // la placa es la primera columna
    }

    /// <summary>Corre el trabajo programado a mano, con el doble de Identidad que se le pida (como lo arma ReportesAutomaticos).</summary>
    private async Task CorrerTrabajoAsync(bool identidadDiceQueSigue)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var s = scope.ServiceProvider;
        await new EnvioConsultasProgramadas(s.GetRequiredService<ComparendosDb>(), s.GetRequiredService<ConsultaBandeja>(), s.GetRequiredService<ServicioCorreo>(), s.GetRequiredService<Reloj>(),
            s.GetRequiredService<IProductosHabilitados>(), new UsuariosFalsos(identidadDiceQueSigue), s.GetRequiredService<IMarcaEmpresa>(), NullLogger.Instance).EjecutarAsync(null, CancellationToken.None);
    }

    private Task<int> VencerAsync(params Guid[] ids) =>
        api.EnDbAsync(db => db.ConsultasProgramadas.Where(x => ids.Contains(x.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaEjecucion, api.Reloj.Ahora.AddMinutes(-1)), Ct));

    // ── El SuperAdmin programa para A ─────────────────────────────────────────────────────────

    [Fact]
    public async Task SuperAdmin_ProgramaYEnviaParaA_ElCorreoYElExcelSoloTraenLoDeA_YQuedaAuditado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 3);
        var b = await EmpresaConDatosAsync("Empresa B", "BBB", 999_000m, 2);
        var super = Super();

        var copia = await CopiaAsync(super, a.Id);
        var programada = await (await super.PostAsJsonAsync($"{Ruta}/programaciones?empresa={a.Id}", Pedido(copia), Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        programada.GetProperty("programadoPor").ValueKind.Should().Be(JsonValueKind.Null, "quien mira es quien lo programó");
        var id = programada.GetProperty("id").GetGuid();
        (await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().SingleAsync(x => x.Id == id, Ct))).TenantId.Should().Be(a.Id, "la empresa del envío es la de ?empresa=");

        // La vista previa y el envío traen solo A.
        var previa = await JsonAsync(await super.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa?empresa={a.Id}", Pedido(copia, id), Ct));
        previa.GetProperty("filas").GetInt32().Should().Be(3);
        previa.GetProperty("html").GetString().Should().Contain("AAA000").And.Contain("Empresa A").And.NotContain("BBB").And.NotContain("Empresa B");
        (await JsonAsync(await super.PostAsync($"{Ruta}/programaciones/{id}/enviar-ahora?empresa={a.Id}", null, Ct))).GetProperty("resultado").GetString()
            .Should().Be("Enviado a 1 destinatario");
        (await PlacasDelExcelAsync(a.Id)).Should().BeEquivalentTo(["AAA000", "AAA001", "AAA002"], "el Excel de A no trae filas de B");
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.TenantId == b.Id && c.Tipo == TipoComunicacion.ConsultaProgramada, Ct))).Should().Be(0);

        // Auditoría: quién creó y quién envió, con la marca de SuperAdmin.
        var auditoria = await api.EnDbAsync(db => db.AuditoriasConfiguracion.AsNoTracking().Where(x => x.Entidad == ProgramacionesDeFlit.Entidad && x.EntidadId == id.ToString()).ToListAsync(Ct));
        auditoria.Select(x => x.Accion).Should().BeEquivalentTo([ProgramacionesDeFlit.Crear, ProgramacionesDeFlit.EnviarAhora]);
        auditoria.Should().OnlyContain(x => x.TenantId == a.Id && x.Cambios.Contains(ProgramacionesDeFlit.CampoPorSuperAdmin));

        // Los envíos de FLIT los gestiona solo FLIT: el admin de la empresa A no los ve, ni los manda, ni los edita, ni los borra, ni
        // los previsualiza (404); el SuperAdmin sí los ve, y B no ve nada.
        (await a.Admin.GetFromJsonAsync<JsonElement>($"{Ruta}/programaciones", Ct)).GetArrayLength().Should().Be(0);
        (await a.Admin.DeleteAsync($"{Ruta}/programaciones/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await a.Admin.PostAsJsonAsync($"{Ruta}/programaciones", Pedido(copia, id), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        api.Reloj.En(api.Reloj.Ahora.AddMinutes(3));
        (await a.Admin.PostAsync($"{Ruta}/programaciones/{id}/enviar-ahora", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await a.Admin.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", Pedido(copia, id), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await super.GetFromJsonAsync<JsonElement>($"{Ruta}/programaciones?empresa={a.Id}", Ct)).GetArrayLength().Should().Be(1);
        (await b.Admin.GetFromJsonAsync<JsonElement>($"{Ruta}/programaciones", Ct)).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task SuperAdmin_ElTrabajoProgramadoNoPausaSuEnvio_PeroUnUsuarioQueSalioDeLaEmpresaSi()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 2);
        var super = Super();
        var deFlit = await ProgramarAsync(super, a.Id, await CopiaAsync(super, a.Id));
        var copiaAdmin = (await JsonAsync(await a.Admin.PostAsJsonAsync($"{Ruta}/saved", new { nombre = "La del admin", definition = Definicion() }, Ct))).GetProperty("id").GetGuid();
        var delAdmin = (await JsonAsync(await a.Admin.PostAsJsonAsync($"{Ruta}/programaciones", Pedido(copiaAdmin), Ct))).GetProperty("id").GetGuid();
        await VencerAsync(deFlit, delAdmin);

        // Identidad dice que NADIE sigue en la empresa: el de FLIT no depende de eso; el del usuario sí.
        await CorrerTrabajoAsync(identidadDiceQueSigue: false);

        var estados = await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().Where(x => x.TenantId == a.Id).ToDictionaryAsync(x => x.Id, x => x.UltimoResultado, Ct));
        estados[deFlit].Should().Be("Enviado a 1 destinatario");
        estados[delAdmin].Should().StartWith("En pausa");
        (await PlacasDelExcelAsync(a.Id)).Should().OnlyContain(p => p.StartsWith("AAA", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SuperAdmin_GuardaSinEmpresaComoAntes_PeroEsaConsultaNoSePuedeProgramar()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 1);
        var super = Super();

        // Sin ?empresa= guarda como siempre: una consulta de «todas las empresas» para su análisis.
        var guardada = await super.PostAsJsonAsync($"{Ruta}/saved", new { nombre = "Todas las empresas", definition = Definicion() }, Ct);
        guardada.StatusCode.Should().Be(HttpStatusCode.OK);
        var sinEmpresa = (await JsonAsync(guardada)).GetProperty("id").GetGuid();
        (await api.EnDbAsync(db => db.ConsultasGuardadas.AsNoTracking().SingleAsync(q => q.Id == sinEmpresa, Ct))).TenantId.Should().BeNull();

        // Pero no se programa: ni por el superadmin (elija la empresa que elija) ni por nadie.
        var rechazo = await super.PostAsJsonAsync($"{Ruta}/programaciones?empresa={a.Id}", Pedido(sinEmpresa), Ct);
        rechazo.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await JsonAsync(rechazo)).GetProperty("error").GetString().Should().Be("Elige una empresa para programar el envío.");
        (await a.Admin.PostAsJsonAsync($"{Ruta}/programaciones", Pedido(sinEmpresa), Ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await api.EnDbAsync(db => db.ConsultasProgramadas.CountAsync(x => x.ConsultaId == sinEmpresa, Ct))).Should().Be(0);

        // Con ?empresa= la copia queda en esa empresa y esa sí se programa.
        var enA = await CopiaAsync(super, a.Id);
        (await api.EnDbAsync(db => db.ConsultasGuardadas.AsNoTracking().SingleAsync(q => q.Id == enA, Ct))).TenantId.Should().Be(a.Id);
        await ProgramarAsync(super, a.Id, enA);
    }

    [Fact]
    public async Task SuperAdmin_ListaGuardadas_PorEmpresaSoloLasDeEsaEmpresa_YSinEmpresaSoloLasDeTodas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 1);
        var b = await EmpresaConDatosAsync("Empresa B", "BBB", 999_000m, 1);
        var super = Super();
        async Task GuardarAsync(string nombre, Guid? empresa)
        {
            var r = await super.PostAsJsonAsync($"{Ruta}/saved{(empresa is { } e ? $"?empresa={e}" : string.Empty)}", new { nombre, definition = Definicion() }, Ct);
            r.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await GuardarAsync("Copia de A", a.Id);
        await GuardarAsync("Copia de B", b.Id);
        await GuardarAsync("De todas las empresas", null);
        await a.Admin.PostAsJsonAsync($"{Ruta}/saved", new { nombre = "Del admin de A", definition = Definicion() }, Ct);

        async Task<List<(string Nombre, bool Fabrica)>> ListaAsync(string consulta) =>
            (await super.GetFromJsonAsync<JsonElement>($"{Ruta}/saved{consulta}", Ct)).EnumerateArray()
                .Select(q => (q.GetProperty("nombre").GetString()!, q.GetProperty("deFabrica").GetBoolean())).ToList();

        // Con ?empresa=B: las de fábrica y las guardadas en B; nunca las de A ni las «de todas».
        var enB = await ListaAsync($"?empresa={b.Id}");
        enB.Where(q => !q.Fabrica).Select(q => q.Nombre).Should().Equal("Copia de B");
        enB.Should().Contain(q => q.Fabrica);

        // Sin empresa: las «de todas» como antes, sin mezclar copias de empresas.
        var sinEmpresa = await ListaAsync(string.Empty);
        sinEmpresa.Where(q => !q.Fabrica).Select(q => q.Nombre).Should().Equal("De todas las empresas");
        sinEmpresa.Should().Contain(q => q.Fabrica);
    }

    [Fact]
    public async Task Auditoria_QuedaEnElMismoGuardadoQueLaProgramacion()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 1);
        var su = NuevoSuper();
        var super = api.Cliente(su);
        var copia = await CopiaAsync(super, a.Id);

        // Se llama al repositorio directamente para contar los guardados: uno solo, con la programación y su auditoría.
        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var guardados = 0;
        db.SavedChanges += (_, _) => guardados++;
        var dto = await new RepositorioProgramaciones(db, scope.ServiceProvider.GetRequiredService<Reloj>()).GuardarAsync(a.Id, su.Id,
            new GuardarProgramacionRequest(null, copia, "semanal", null, null, "08:00", ["samuel.cardenas@flitsas.com"], true, null, [1], null, Cuerpo),
            Ct, esSuperAdmin: true, scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Modulos.Comun.Auditoria>());

        guardados.Should().Be(1, "la programación y su auditoría se guardan juntas");
        var fila = await api.EnDbAsync(db2 => db2.AuditoriasConfiguracion.AsNoTracking().SingleAsync(x => x.EntidadId == dto.Id.ToString(), Ct));
        (fila.Accion, fila.TenantId).Should().Be((ProgramacionesDeFlit.Crear, a.Id));
        fila.Cambios.Should().Contain(ProgramacionesDeFlit.CampoPorSuperAdmin);
    }

    [Fact]
    public async Task EditarElEnvioDeUnUsuario_ConservaSuDueno_YNoPasaAserDeFlit()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 1);
        var super = Super();
        var copiaAdmin = (await JsonAsync(await a.Admin.PostAsJsonAsync($"{Ruta}/saved", new { nombre = "La del admin", definition = Definicion() }, Ct))).GetProperty("id").GetGuid();
        var delAdmin = (await JsonAsync(await a.Admin.PostAsJsonAsync($"{Ruta}/programaciones", Pedido(copiaAdmin), Ct))).GetProperty("id").GetGuid();
        var duenoOriginal = (await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().SingleAsync(x => x.Id == delAdmin, Ct))).CreadoPor;

        // FLIT lo edita (cambia la hora) con la misma consulta del envío.
        var edicion = await super.PostAsJsonAsync($"{Ruta}/programaciones?empresa={a.Id}", new { id = delAdmin, consultaId = copiaAdmin, periodicidad = "semanal", diasSemana = new[] { 2 }, hora = "09:30",
            destinatarios = new[] { "samuel.cardenas@flitsas.com" }, cuerpo = Cuerpo }, Ct);
        edicion.StatusCode.Should().Be(HttpStatusCode.OK);

        var despues = await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().SingleAsync(x => x.Id == delAdmin, Ct));
        despues.CreadoPor.Should().Be(duenoOriginal, "editar no cambia el dueño");
        despues.Hora.Should().Be(new TimeOnly(9, 30));
        // Sigue siendo del usuario: lo ve, y el envío NO se trata como «de FLIT» (Identidad sigue decidiendo si su dueño sigue en la empresa).
        (await a.Admin.GetFromJsonAsync<JsonElement>($"{Ruta}/programaciones", Ct)).GetArrayLength().Should().Be(1);
        await using var scope = api.App.Services.CreateAsyncScope();
        (await ProgramacionesDeFlit.OrigenAsync(scope.ServiceProvider.GetRequiredService<ComparendosDb>(), a.Id, [despues], Ct))[delAdmin].PorFlit.Should().BeFalse();
        await VencerAsync(delAdmin);
        await CorrerTrabajoAsync(identidadDiceQueSigue: false);
        (await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().SingleAsync(x => x.Id == delAdmin, Ct))).UltimoResultado.Should().StartWith("En pausa");
    }

    [Fact]
    public async Task EnviarAhora_TieneUnTopePorEmpresaPorHora()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 1);
        var b = await EmpresaConDatosAsync("Empresa B", "BBB", 999_000m, 1);
        var super = Super();
        var copiaA = await CopiaAsync(super, a.Id);
        var envioA = await ProgramarAsync(super, a.Id, copiaA);
        var envioB = await ProgramarAsync(super, b.Id, await CopiaAsync(super, b.Id));
        var ahora = api.Reloj.Ahora;
        Task Sembrar(Guid empresa, int cuantos, TimeSpan haceCuanto) => api.EnDbAsync(async db =>
        {
            for (var i = 0; i < cuantos; i++)
                db.AuditoriasConfiguracion.Add(new AuditoriaConfiguracion
                {
                    Id = Guid.NewGuid(), TenantId = empresa, Entidad = ProgramacionesDeFlit.Entidad, EntidadId = Guid.NewGuid().ToString(), Accion = ProgramacionesDeFlit.EnviarAhora,
                    UsuarioId = Guid.NewGuid(), UsuarioNombre = "x", RegistradoEn = ahora - haceCuanto,
                });
            await db.SaveChangesAsync(Ct);
        });

        // Los de hace más de una hora no cuentan: 50 viejos + 19 recientes ⇒ todavía cabe uno.
        await Sembrar(a.Id, 50, TimeSpan.FromHours(2));
        await Sembrar(a.Id, 19, TimeSpan.FromMinutes(10));
        (await super.PostAsync($"{Ruta}/programaciones/{envioA}/enviar-ahora?empresa={a.Id}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Con 20 recientes (19 + el que acaba de salir) se acabó, aunque sea otra programación o la borre y cree otra.
        api.Reloj.En(ahora.AddMinutes(3));
        var segundoEnvio = await ProgramarAsync(super, a.Id, copiaA);
        var tope = await super.PostAsync($"{Ruta}/programaciones/{segundoEnvio}/enviar-ahora?empresa={a.Id}", null, Ct);
        tope.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        var json = await tope.Content.ReadFromJsonAsync<JsonElement>(Ct);
        (json.GetProperty("code").GetString(), json.GetProperty("error").GetString())
            .Should().Be(("LIMITE_ENVIOS_INMEDIATOS", "Llegaste al límite de envíos inmediatos por hora; los programados siguen saliendo."));

        // Es por empresa: B no se ve afectada. Y pasada la hora, A vuelve a poder.
        (await super.PostAsync($"{Ruta}/programaciones/{envioB}/enviar-ahora?empresa={b.Id}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        api.Reloj.En(ahora.AddMinutes(75));
        (await super.PostAsync($"{Ruta}/programaciones/{segundoEnvio}/enviar-ahora?empresa={a.Id}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task VistaPreviaYTextoSugerido_ExigenTambienPoderConsultar_YLaVistaPreviaTieneTope()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 1);
        var soloProgramar = api.Cliente(new UsuarioDePrueba(a.Id, [Permisos.ReportesProgramar]));
        (await soloProgramar.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { consultaId = ConsultasFabrica.ReporteComparendos }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloProgramar.GetAsync($"{Ruta}/programaciones/texto-sugerido?consultaId={ConsultasFabrica.ReporteComparendos}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Tope por usuario: 30 por minuto, y la 31.ª da 429 con un mensaje claro.
        var cliente = api.Cliente(new UsuarioDePrueba(a.Id, [Permisos.ReportesConsultas, Permisos.ReportesProgramar]));
        for (var i = 0; i < LimiteVistaPrevia.Maximo; i++)
            (await cliente.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { consultaId = ConsultasFabrica.ReporteComparendos }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var exceso = await cliente.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { consultaId = ConsultasFabrica.ReporteComparendos }, Ct);
        exceso.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await JsonAsync(exceso)).GetProperty("code").GetString().Should().Be("DEMASIADAS_VISTAS_PREVIAS");
    }

    [Fact]
    public async Task Correo_LlevaLaCopiaOcultaInternaDeFlit_QueNiElParaNiElCcMuestran()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string interno = "interno.flit@flitsas.com";
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 2);

        // La lista interna es la misma de los cierres semanal y mensual (alerta_configuracion). Se deja como estaba al terminar.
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
            var copia = (await JsonAsync(await a.Admin.PostAsJsonAsync($"{Ruta}/saved", new { nombre = "La del admin", definition = Definicion() }, Ct))).GetProperty("id").GetGuid();
            var pedido = new
            {
                consultaId = copia, periodicidad = "semanal", diasSemana = new[] { 1 }, hora = "08:00", destinatarios = new[] { "samuel.cardenas@flitsas.com" },
                cc = new[] { "jefe@flitsas.com" }, cuerpo = Cuerpo,
            };
            var id = (await JsonAsync(await a.Admin.PostAsJsonAsync($"{Ruta}/programaciones", pedido, Ct))).GetProperty("id").GetGuid();
            var programada = await a.Admin.GetFromJsonAsync<JsonElement>($"{Ruta}/programaciones", Ct);
            programada.GetRawText().Should().NotContain(interno, "la empresa no ve ni edita la copia oculta");

            (await JsonAsync(await a.Admin.PostAsync($"{Ruta}/programaciones/{id}/enviar-ahora", null, Ct))).GetProperty("resultado").GetString().Should().Be("Enviado a 2 destinatarios");

            var correos = await api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(c => c.TenantId == a.Id && c.Tipo == TipoComunicacion.ConsultaProgramada).ToListAsync(Ct));
            correos.Should().HaveCount(2);
            foreach (var c in correos)
            {
                var d = JsonElement.Parse(c.Destinatarios);
                d.GetProperty("bcc").EnumerateArray().Select(x => x.GetString()).Should().Equal(interno);
                d.GetProperty("para").GetRawText().Should().NotContain(interno);
                d.GetProperty("cc").GetRawText().Should().NotContain(interno);
            }
        }
        finally
        {
            await api.EnDbAsync(async db =>
            {
                var cfg = await db.AlertaConfiguraciones.SingleAsync(Ct);
                cfg.CorreosInternosReportes = antes ?? [];
                await db.SaveChangesAsync(Ct);
            });
        }
    }

    // ── Aislamiento entre empresas ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Aislamiento_ConsultaOProgramacionDeOtraEmpresa_DaErrorYNoTocaNada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 3);
        var b = await EmpresaConDatosAsync("Empresa B", "BBB", 999_000m, 2);
        var super = Super();
        var copiaA = await CopiaAsync(super, a.Id);
        var copiaB = await CopiaAsync(super, b.Id);
        var envioA = await ProgramarAsync(super, a.Id, copiaA);

        Task<int> ProgramacionesAsync(Guid empresa) => api.EnDbAsync(db => db.ConsultasProgramadas.CountAsync(x => x.TenantId == empresa, Ct));
        async Task<ConsultaProgramada> EnvioAAsync() => await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().SingleAsync(x => x.Id == envioA, Ct));
        var antes = await EnvioAAsync();
        var correosAntes = await api.EnDbAsync(db => db.Comunicaciones.CountAsync(Ct));

        // Caso 2 — crear con una consulta de OTRA empresa (o la de fábrica): no se guarda nada.
        (await super.PostAsJsonAsync($"{Ruta}/programaciones?empresa={b.Id}", Pedido(copiaA), Ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await super.PostAsJsonAsync($"{Ruta}/programaciones?empresa={b.Id}", Pedido(ConsultasFabrica.ReporteComparendos), Ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await b.Admin.PostAsJsonAsync($"{Ruta}/programaciones", Pedido(copiaA), Ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await ProgramacionesAsync(b.Id)).Should().Be(0);

        // Caso 3 — editar, borrar y enviar un envío de A con ?empresa=B (aunque conozca su id): 404 y nada cambia.
        (await super.DeleteAsync($"{Ruta}/programaciones/{envioA}?empresa={b.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await super.PostAsync($"{Ruta}/programaciones/{envioA}/enviar-ahora?empresa={b.Id}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await super.PostAsJsonAsync($"{Ruta}/programaciones?empresa={b.Id}", Pedido(copiaB, envioA), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // El admin de B tampoco: ni con su empresa (404) ni pidiendo la de A (403, sin datos).
        (await b.Admin.DeleteAsync($"{Ruta}/programaciones/{envioA}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.Admin.PostAsync($"{Ruta}/programaciones/{envioA}/enviar-ahora", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.Admin.PostAsync($"{Ruta}/programaciones/{envioA}/enviar-ahora?empresa={a.Id}", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.Admin.DeleteAsync($"{Ruta}/programaciones/{envioA}?empresa={a.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Sin ?empresa= el SuperAdmin no opera ninguna.
        (await super.PostAsJsonAsync($"{Ruta}/programaciones", Pedido(copiaA), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await super.DeleteAsync($"{Ruta}/programaciones/{envioA}", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await super.PostAsync($"{Ruta}/programaciones/{envioA}/enviar-ahora", null, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Caso 4 — editar el envío de A hacia una consulta de B: no.
        (await super.PostAsJsonAsync($"{Ruta}/programaciones?empresa={a.Id}", Pedido(copiaB, envioA), Ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Caso 5 — vista previa con ?empresa=B de una consulta o un envío de A: 404, sin filas.
        (await super.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa?empresa={b.Id}", Pedido(copiaA), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await super.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa?empresa={b.Id}", Pedido(copiaB, envioA), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await super.GetAsync($"{Ruta}/programaciones/texto-sugerido?empresa={b.Id}&consultaId={copiaA}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.Admin.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", Pedido(copiaA), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Nada de lo anterior tocó el envío de A: misma empresa, misma consulta, mismos datos, ningún correo.
        var despues = await EnvioAAsync();
        (despues.TenantId, despues.ConsultaId, despues.Hora, despues.UltimoCorte, despues.UltimaEjecucion)
            .Should().Be((a.Id, copiaA, antes.Hora, antes.UltimoCorte, antes.UltimaEjecucion));
        despues.DiasSemana.Should().Equal(antes.DiasSemana);
        (await ProgramacionesAsync(a.Id)).Should().Be(1);
        (await ProgramacionesAsync(b.Id)).Should().Be(0);
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(Ct))).Should().Be(correosAntes);
    }

    [Fact]
    public async Task Aislamiento_DosEnviosEnElMismoCiclo_CadaCorreoSoloConLoSuyo_YUnaFallaNoMezclaConLaSiguiente()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConDatosAsync("Empresa A", "AAA", 111_000m, 3);
        var b = await EmpresaConDatosAsync("Empresa B", "BBB", 999_000m, 2);
        var c = await EmpresaConDatosAsync("Empresa C", "CCC", 555_000m, 4);
        var super = Super();
        var envioA = await ProgramarAsync(super, a.Id, await CopiaAsync(super, a.Id));
        var envioB = await ProgramarAsync(super, b.Id, await CopiaAsync(super, b.Id));
        var envioC = await ProgramarAsync(super, c.Id, await CopiaAsync(super, c.Id));
        await VencerAsync(envioA, envioB, envioC);
        // El de C va primero y revienta al registrar el correo (sin destinatarios): no debe contaminar a los siguientes.
        await api.EnDbAsync(db => db.ConsultasProgramadas.Where(x => x.Id == envioC)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Destinatarios, new List<string>()).SetProperty(x => x.ProximaEjecucion, api.Reloj.Ahora.AddMinutes(-30)), Ct));

        await CorrerTrabajoAsync(identidadDiceQueSigue: false);

        var estados = await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.UltimoResultado, Ct));
        estados[envioC].Should().StartWith("No se envió por un problema temporal");
        estados[envioA].Should().Be("Enviado a 1 destinatario");
        estados[envioB].Should().Be("Enviado a 1 destinatario");
        (await PlacasDelExcelAsync(a.Id)).Should().BeEquivalentTo(["AAA000", "AAA001", "AAA002"]);
        (await PlacasDelExcelAsync(b.Id)).Should().BeEquivalentTo(["BBB000", "BBB001"]);
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(x => x.TenantId == c.Id && x.Tipo == TipoComunicacion.ConsultaProgramada, Ct))).Should().Be(0);
    }
}

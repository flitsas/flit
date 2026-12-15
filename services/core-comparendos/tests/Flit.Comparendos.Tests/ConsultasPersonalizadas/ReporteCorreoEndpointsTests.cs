using System.Net;
using System.Net.Http.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using Flit.Queries.Domain;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using F = Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas.ComparendoQueryFieldCatalog;

namespace Flit.Comparendos.Tests.ConsultasPersonalizadas;

/// <summary>Frente 7 — el reporte por correo de punta a punta: consulta del sistema, vista previa, texto sugerido y enviar ahora.</summary>
public sealed class ReporteCorreoEndpointsTests(ApiConAlmacenQueSeVence api) : IClassFixture<ApiConAlmacenQueSeVence>
{
    private const string Ruta = "/api/v1/comparendos/reportes/consultas";
    private static readonly DateOnly Hoy = new(2026, 10, 9);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Comparendo Nuevo(Guid tenant, string numero, string placa, decimal valor, DateTimeOffset creado, Action<Comparendo>? ajustar = null)
    {
        var c = new Comparendo
        {
            Id = Guid.NewGuid(), TenantId = tenant, Numero = numero, NumeroNormalizado = numero, TipoIngreso = TipoIngreso.SimitNit, Placa = placa,
            FechaImposicion = new DateOnly(2026, 9, 28), FechaNotificacion = new DateOnly(2026, 10, 1), EsFotomulta = true, ValorTotal = valor,
            FechaLimiteGestion = new DateOnly(2026, 10, 16), FechaFinDescuento50 = new DateOnly(2026, 10, 16), FechaFinDescuento25 = new DateOnly(2026, 11, 6),
            FechaCaducidad = new DateOnly(2027, 10, 1), FechaPrescripcion = new DateOnly(2029, 10, 1), CreadoEn = creado, UltimoEventoEn = creado,
        };
        ajustar?.Invoke(c);
        return c;
    }

    private static object DefinicionDelReporte() => new
    {
        fechas = new { campo = F.FechaUltimoCambio, preset = QueryRangePreset.Ultimos7 },
        condiciones = new[] { new { fieldId = F.Activo, @operator = QueryOperator.EsAlguno, values = new[] { "true" } } },
        columnas = new[] { "placa", "municipio", "numero", "fechaImposicion", "fechaIngreso", "valorTotal", "etapaSimit", "pagado", "ventanaDescuento", "esFotomulta" },
    };

    [Fact]
    public async Task Reporte_ConsultaDelSistema_VistaPrevia_TextoSugerido_YEnviarAhoraConCorte()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(Hoy);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api, reportes: true);
        await api.EnDbAsync(async db =>
        {
            (await db.ConfiguracionesEmpresa.SingleAsync(e => e.TenantId == empresa, Ct)).EmpresaNombre = "Reporte SAS";
            var nuevo = Nuevo(empresa, "77001000000000000101", "CCC330", 2_500_000m, new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero));
            var cambio = Nuevo(empresa, "77001000000000000102", "BBB210", 1_208_200m, new DateTimeOffset(2026, 9, 1, 15, 0, 0, TimeSpan.Zero), c =>
            {
                c.EtapaSimit = EtapaSimit.Multa;
                c.EtapaSimitCambiadaEn = new DateTimeOffset(2026, 10, 8, 20, 0, 0, TimeSpan.Zero);
            });
            var viejo = Nuevo(empresa, "77001000000000000103", "AAA101", 604_100m, new DateTimeOffset(2026, 8, 1, 15, 0, 0, TimeSpan.Zero));
            db.Comparendos.AddRange(nuevo, cambio, viejo);
            db.Resoluciones.Add(new Resolucion { Id = Guid.NewGuid(), TenantId = empresa, Numero = "R-9001", ComparendoId = cambio.Id, NumeroComparendo = cambio.Numero });
            await db.SaveChangesAsync(Ct);
        });
        var dueno = new UsuarioDePrueba(empresa, [Permisos.ReportesConsultas, Permisos.ReportesProgramar]);
        var cliente = api.Cliente(dueno);

        // La consulta del sistema está y trae las 10 columnas de la épica (la tabla suma el «#»).
        var guardadas = await cliente.GetFromJsonAsync<JsonElement>($"{Ruta}/saved", Ct);
        var fabrica = guardadas.EnumerateArray().Single(q => q.GetProperty("id").GetGuid() == ConsultasFabrica.ReporteComparendos);
        fabrica.GetProperty("nombre").GetString().Should().Be("Reporte de comparendos");
        fabrica.GetProperty("definition").GetProperty("columnas").GetArrayLength().Should().Be(10);

        // /run: etapa y número de resolución viajan en la fila, y se puede filtrar por etapa.
        var corrida = await (await cliente.PostAsJsonAsync($"{Ruta}/run", new
        {
            fechas = new { campo = F.FechaIngreso, preset = QueryRangePreset.Personalizado, from = new DateOnly(2026, 1, 1), to = Hoy },
            condiciones = new[] { new { fieldId = F.EtapaSimit, @operator = QueryOperator.EsAlguno, values = new[] { "Multa" } } },
            columnas = new[] { "numero" },
        }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var multa = corrida.GetProperty("filas").EnumerateArray().Single();
        (multa.GetProperty("etapaSimit").GetString(), multa.GetProperty("numeroResolucion").GetString()).Should().Be(("Multa", "R-9001"));

        // Guardar una copia y programarla: CC, dos días, asunto y cuerpo propios, sin Excel.
        var copia = await (await cliente.PostAsJsonAsync($"{Ruta}/saved", new { id = ConsultasFabrica.ReporteComparendos, nombre = "Reporte semanal", definition = DefinicionDelReporte() }, Ct))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        var consulta = copia.GetProperty("id").GetGuid();

        // Vista previa con filas reales: solo el nuevo y el que cambió; el script del cuerpo no llega al HTML.
        var previa = await (await cliente.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new
        {
            consultaId = consulta, asunto = "Reporte — {{empresa}}", adjuntarExcel = false,
            cuerpo = "<p>Hola</p><script>alert(1)</script><img src=x onerror=alert(2)>{{tabla}}<p>Fin</p>",
        }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        previa.GetProperty("filas").GetInt32().Should().Be(2);
        previa.GetProperty("asunto").GetString().Should().Be("Reporte — Reporte SAS");
        var html = previa.GetProperty("html").GetString()!;
        html.Should().Contain("CCC330").And.Contain("BBB210").And.Contain("Hola").And.Contain("Fin").And.NotContain("AAA101");
        // (El marco del correo lleva su propio banner con <img>: lo que no puede aparecer es lo que escribió el cliente.)
        html.Should().NotContainAny("<script", "onerror", "alert(", "src=\"x\"", "src=x");

        // También sobre la de fábrica (solo lectura), y el texto sugerido con las reglas fijas.
        var previaFabrica = await cliente.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { consultaId = ConsultasFabrica.ReporteComparendos }, Ct);
        previaFabrica.StatusCode.Should().Be(HttpStatusCode.OK);
        var sugerido = await cliente.GetFromJsonAsync<JsonElement>($"{Ruta}/programaciones/texto-sugerido?consultaId={consulta}", Ct);
        sugerido.GetProperty("cuerpo").GetString().Should().Contain("{{tabla}}").And.EndWith("{{analisis}}").And.NotContain("mayor valor",
            "el análisis no va escrito: se arma en cada envío");

        // Programar.
        var guardada = await (await cliente.PostAsJsonAsync($"{Ruta}/programaciones", new
        {
            consultaId = consulta, periodicidad = "semanal", diasSemana = new[] { 4, 1 }, hora = "08:00",
            destinatarios = new[] { "samuel.cardenas@flitsas.com" }, cc = new[] { "samuel.cardenas@flitsas.com", "jefe@flitsas.com" },
            asunto = "Reporte — {{empresa}}", cuerpo = "Hola,\n\n{{tabla}}", adjuntarExcel = false,
        }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        guardada.GetProperty("diasSemana").EnumerateArray().Select(d => d.GetInt32()).Should().Equal(1, 4);
        guardada.GetProperty("cc").EnumerateArray().Select(d => d.GetString()).Should().Equal("jefe@flitsas.com");
        guardada.GetProperty("adjuntarExcel").GetBoolean().Should().BeTrue("el Excel va siempre adjunto: el campo se acepta y se ignora");
        guardada.GetProperty("proximaEjecucion").GetDateTimeOffset().Should()
            .Be(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.FromHours(-5)), "el lunes 12 es el día más cercano de lunes y jueves");
        var id = guardada.GetProperty("id").GetGuid();

        var t0 = api.Reloj.Ahora;
        async Task<JsonElement> EnviarAhoraAsync() =>
            await (await cliente.PostAsync($"{Ruta}/programaciones/{id}/enviar-ahora", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        async Task<int> CorreosAsync() =>
            await api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.ConsultaProgramada, Ct));
        async Task<DateTimeOffset?> CorteAsync() =>
            (await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().SingleAsync(x => x.Id == id, Ct))).UltimoCorte;

        // Enviar ahora: sale a Para y CC, sin Excel. El corte se guarda con 15 minutos de margen (la ingesta sella la fecha antes de confirmar).
        (await EnviarAhoraAsync()).GetProperty("resultado").GetString().Should().Be("Enviado a 2 destinatarios");
        var correos = await api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.ConsultaProgramada).ToListAsync(Ct));
        correos.Should().HaveCount(2);
        correos.Should().OnlyContain(c => c.Asunto == "Reporte — Reporte SAS");
        (await api.EnDbAsync(db => db.ComunicacionAdjuntos.CountAsync(a => correos.Select(c => c.Id).Contains(a.ComunicacionId), Ct))).Should().Be(2, "cada correo lleva su Excel, aunque el pedido diga adjuntarExcel = false");
        var tras = await api.EnDbAsync(db => db.ConsultasProgramadas.AsNoTracking().SingleAsync(x => x.Id == id, Ct));
        tras.UltimoCorte.Should().Be(t0.AddMinutes(-15));
        tras.ProximaEjecucion.Should().Be(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.FromHours(-5)), "enviar ahora no mueve la fecha programada");

        // Un clic seguido: se rechaza con un mensaje claro (un envío cada 2 minutos por programación).
        var apurado = await cliente.PostAsync($"{Ruta}/programaciones/{id}/enviar-ahora", null, Ct);
        apurado.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        var rechazo = await apurado.Content.ReadFromJsonAsync<JsonElement>(Ct);
        rechazo.GetProperty("code").GetString().Should().Be("ENVIO_RECIENTE");
        rechazo.GetProperty("error").GetString().Should().Be("Espera 2 minutos entre envíos de este reporte.");
        (await CorreosAsync()).Should().Be(2);

        // Un comparendo del MISMO día pero anterior al corte ya iba en ese envío: no se repite (el corte es un instante, no un día).
        await api.EnDbAsync(async db =>
        {
            db.Comparendos.Add(Nuevo(empresa, "77001000000000000104", "DDD404", 90_000m, t0.AddMinutes(-20)));
            await db.SaveChangesAsync(Ct);
        });
        api.Reloj.En(t0.AddMinutes(3));
        (await EnviarAhoraAsync()).GetProperty("resultado").GetString().Should().Be("Sin novedades desde el último envío: no se envió el correo.");
        (await CorreosAsync()).Should().Be(2);
        (await CorteAsync()).Should().Be(t0.AddMinutes(-12), "el corte avanza aunque no haya correo");

        // El análisis sale de las filas de ESE momento: ahora no hay nada nuevo desde el corte.
        async Task<string> VistaConAnalisisAsync() =>
            (await (await cliente.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { id, consultaId = consulta, adjuntarExcel = false, cuerpo = "{{tabla}}\n\n{{analisis}}" }, Ct))
                .Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("html").GetString()!;
        (await VistaConAnalisisAsync()).Should().Contain("No hay comparendos nuevos ni con cambio de estado");

        // Una fila que la ingesta selló ANTES pero confirmó DESPUÉS (cae dentro del margen) sí sale: es lo que el margen protege.
        await api.EnDbAsync(async db =>
        {
            db.Comparendos.Add(Nuevo(empresa, "77001000000000000105", "EEE505", 70_000m, t0.AddMinutes(-10)));
            await db.SaveChangesAsync(Ct);
        });
        api.Reloj.En(t0.AddMinutes(6));
        var conUna = await VistaConAnalisisAsync();
        conUna.Should().Contain("Es 1 comparendo por un total de $ 70.000.").And.Contain("El de mayor valor es EEE505").And.Contain("Nuevo")
            .And.NotContain("No hay comparendos nuevos");
        (await EnviarAhoraAsync()).GetProperty("resultado").GetString().Should().Be("Enviado a 2 destinatarios");
        (await CorreosAsync()).Should().Be(4);

        // Un pago de HOY registrado después del corte también es un cambio (su fecha es un día sin hora: cuenta cuándo se registró).
        await api.EnDbAsync(async db =>
        {
            var viejo = await db.Comparendos.SingleAsync(c => c.TenantId == empresa && c.Numero == "77001000000000000103", Ct);
            db.Pagos.Add(new Pago { Id = Guid.NewGuid(), TenantId = empresa, ComparendoId = viejo.Id, TipoPago = TipoPago.BC, ValorPagado = 604_100m, FechaPago = Hoy,
                RegistradoPor = Guid.NewGuid(), RegistradoEn = t0.AddMinutes(8) });
            await db.SaveChangesAsync(Ct);
        });
        api.Reloj.En(t0.AddMinutes(10));
        (await EnviarAhoraAsync()).GetProperty("resultado").GetString().Should().Be("Enviado a 2 destinatarios");

        // El corte solo avanza: con uno guardado más adelante, un envío posterior no lo hace retroceder.
        var adelante = t0.AddHours(1);
        await api.EnDbAsync(db => db.ConsultasProgramadas.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.UltimoCorte, adelante), Ct));
        api.Reloj.En(t0.AddMinutes(20));
        (await EnviarAhoraAsync()).GetProperty("resultado").GetString().Should().Be("Sin novedades desde el último envío: no se envió el correo.");
        (await CorteAsync()).Should().Be(adelante);

        // El SuperAdmin (que solo mira, con ?empresa=) ve lo que saldría en el próximo envío: la vista previa toma el corte de la
        // programación aunque no sea suya. Sin el corte vería las filas de los últimos 7 días; con él, ninguna.
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.ReportesConsultas, Permisos.ReportesProgramar], SuperAdmin: true));
        var vista = await (await super.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa?empresa={empresa}", new { id, consultaId = consulta, adjuntarExcel = false }, Ct))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        vista.GetProperty("filas").GetInt32().Should().Be(0);
        var sinId = await (await super.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa?empresa={empresa}", new { consultaId = consulta, adjuntarExcel = false }, Ct))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        sinId.GetProperty("filas").GetInt32().Should().BeGreaterThan(0, "sin programación no hay corte: vale el rango de la consulta");
    }

    [Fact]
    public async Task Reporte_ElNumeroDeResolucion_EsDeLaEmpresaDelComparendo_YLaConFechaMasRecienteGana()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(Hoy);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api, reportes: true);
        var otra = await ComparendosDePrueba.EmpresaAsync(api, reportes: true);
        var creado = new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero);
        var c = Nuevo(empresa, "77001000000000000201", "RES201", 100_000m, creado);
        await api.EnDbAsync(async db =>
        {
            db.Comparendos.Add(c);
            // Sin fecha va al final; entre las que tienen fecha, la más reciente; la de otra empresa con el mismo comparendo no cuenta.
            db.Resoluciones.AddRange(
                new Resolucion { Id = Guid.NewGuid(), TenantId = empresa, Numero = "R-SIN-FECHA", ComparendoId = c.Id },
                new Resolucion { Id = Guid.NewGuid(), TenantId = empresa, Numero = "R-VIEJA", ComparendoId = c.Id, FechaResolucion = new DateOnly(2026, 9, 1) },
                new Resolucion { Id = Guid.NewGuid(), TenantId = empresa, Numero = "R-NUEVA", ComparendoId = c.Id, FechaResolucion = new DateOnly(2026, 10, 1) },
                new Resolucion { Id = Guid.NewGuid(), TenantId = otra, Numero = "R-AJENA", ComparendoId = c.Id, FechaResolucion = new DateOnly(2026, 10, 5) });
            await db.SaveChangesAsync(Ct);
        });
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesConsultas]));

        var r = await (await cliente.PostAsJsonAsync($"{Ruta}/run", new
        {
            fechas = new { campo = F.FechaIngreso, preset = QueryRangePreset.Personalizado, from = new DateOnly(2026, 1, 1), to = Hoy },
            condiciones = Array.Empty<object>(), columnas = new[] { "numero" },
        }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);

        r.GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("numero").GetString() == c.Numero)
            .GetProperty("numeroResolucion").GetString().Should().Be("R-NUEVA");
    }

    private async Task<List<List<string>>> HojaDelEnvioAsync(Guid empresa, string hoja)
    {
        var referencia = await api.EnDbAsync(db => (from c in db.Comunicaciones
                                                    join a in db.ComunicacionAdjuntos on c.Id equals a.ComunicacionId
                                                    join f in db.Archivos on a.ArchivoId equals f.Id
                                                    where c.TenantId == empresa && c.Tipo == TipoComunicacion.ConsultaProgramada
                                                    select f.Referencia).SingleAsync(Ct));
        await using var scope = api.App.Services.CreateAsyncScope();
        var bytes = await scope.ServiceProvider.GetRequiredService<IAlmacenArchivos>().LeerAsync(referencia, Ct);
        using var libro = SpreadsheetDocument.Open(new MemoryStream(bytes!), false);
        var parte = libro.WorkbookPart!;
        var id = parte.Workbook.Descendants<Sheet>().Single(s => s.Name == hoja).Id!.Value!;
        var compartidas = parte.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        string Texto(DocumentFormat.OpenXml.Spreadsheet.Cell c) =>
            c.DataType?.Value == CellValues.SharedString ? compartidas[int.Parse(c.CellValue!.Text, System.Globalization.CultureInfo.InvariantCulture)]
            : c.InlineString?.InnerText ?? c.CellValue?.Text ?? string.Empty;
        return ((WorksheetPart)parte.GetPartById(id)).Worksheet.Descendants<Row>().Select(r => r.Elements<DocumentFormat.OpenXml.Spreadsheet.Cell>().Select(Texto).ToList()).ToList();
    }

    [Theory]
    [InlineData(25)]
    [InlineData(3)]
    public async Task Reporte_TablaDeMuestraDe10_ExcelSiempreAdjuntoConTodas_YAnalisisConElTotal(int filas)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(Hoy);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api, reportes: true);
        await api.EnDbAsync(async db =>
        {
            for (var i = 0; i < filas; i++)
                db.Comparendos.Add(Nuevo(empresa, $"7700100000000000{i:D4}", $"ZZZ{i:D3}", 100_000m, new DateTimeOffset(2026, 10, 8, 17, 0, 0, TimeSpan.Zero)));
            await db.SaveChangesAsync(Ct);
        });
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesConsultas, Permisos.ReportesProgramar]));
        var copia = await (await cliente.PostAsJsonAsync($"{Ruta}/saved", new { id = ConsultasFabrica.ReporteComparendos, nombre = "Reporte", definition = DefinicionDelReporte() }, Ct))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        var consulta = copia.GetProperty("id").GetGuid();
        const string cuerpo = "{{tabla}}\n\n{{analisis}}";

        // La vista previa: 10 como máximo en la tabla, y el análisis habla del TOTAL de filas del envío.
        var previa = await (await cliente.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { consultaId = consulta, cuerpo, adjuntarExcel = false }, Ct))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        previa.GetProperty("filas").GetInt32().Should().Be(filas);
        var html = previa.GetProperty("html").GetString()!;
        System.Text.RegularExpressions.Regex.Count(html, "ZZZ\\d{3}</td>").Should().Be(Math.Min(filas, 10), "la tabla es una muestra de 10");
        var total = (filas * 100_000m).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', '.');
        html.Should().Contain($"Son {filas} comparendos por un total de $ {total}.");
        if (filas > 10)
            html.Should().Contain($"Y {filas - 10} más, en el Excel adjunto.");
        else
            html.Should().NotContain("más, en el Excel");

        // El envío: aunque el pedido diga adjuntarExcel = false, el Excel va adjunto y con TODAS las filas.
        var p = await (await cliente.PostAsJsonAsync($"{Ruta}/programaciones", new
        {
            consultaId = consulta, periodicidad = "semanal", diasSemana = new[] { 1 }, hora = "08:00",
            destinatarios = new[] { "samuel.cardenas@flitsas.com" }, cuerpo, adjuntarExcel = false,
        }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = p.GetProperty("id").GetGuid();
        (await (await cliente.PostAsync($"{Ruta}/programaciones/{id}/enviar-ahora", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct))
            .GetProperty("resultado").GetString().Should().Be("Enviado a 1 destinatario");
        var hoja = await HojaDelEnvioAsync(empresa, "Comparendos");
        hoja.Should().HaveCount(1 + filas, "encabezado + todas las filas");
    }

    [Fact]
    public async Task Reporte_SinPermisoDeProgramar_NoVeNiEnviaNiPrevisualiza()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(Hoy);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api, reportes: true);
        var soloConsultas = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesConsultas]));

        (await soloConsultas.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { consultaId = ConsultasFabrica.ReporteComparendos }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloConsultas.GetAsync($"{Ruta}/programaciones/texto-sugerido?consultaId={ConsultasFabrica.ReporteComparendos}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloConsultas.PostAsync($"{Ruta}/programaciones/{Guid.NewGuid()}/enviar-ahora", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var admin = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesConsultas, Permisos.ReportesProgramar]));
        (await admin.PostAsync($"{Ruta}/programaciones/{Guid.NewGuid()}/enviar-ahora", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync($"{Ruta}/programaciones/vista-previa", new { consultaId = Guid.NewGuid() }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}

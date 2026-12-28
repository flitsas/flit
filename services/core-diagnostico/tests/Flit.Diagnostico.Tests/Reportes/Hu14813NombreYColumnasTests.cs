using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Reportes;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Diagnosticos;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using Flit.Diagnostico.Tests.Diagnosticos;
using Flit.Diagnostico.Tests.Plataforma;
using Flit.Diagnostico.Tests.Preferencias;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using TableroAyudas = Flit.Diagnostico.Tests.Tablero.Tablero;

namespace Flit.Diagnostico.Tests.Reportes;

/// <summary>
/// HU #14813 (F#14804, ADR-0096) — <c>GET /diagnosticos/{id}/excel</c> con el nombre del lote y las columnas elegidas. AC1 el archivo se
/// llama como el lote (normalizado, <c>filename*</c> UTF-8; vacío → <c>diagnostico-{8}.xlsx</c>); AC2 solo las columnas pedidas, en el
/// orden del catálogo, en Express y en Masivo (sin parámetro, las de la preferencia; un subconjunto no se guarda como evidencia); AC3 sin
/// columnas no genera archivo (400 <c>EXCEL_SIN_COLUMNAS</c>). Sin preferencia el Excel es idéntico al de hoy (bytes de la evidencia).
/// El 404 y el 409 se evalúan antes del 400. Postgres real (base efímera de <see cref="ApiDePrueba"/>); placas TST8## ficticias.
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter "FullyQualifiedName~Hu14813"
/// </code>
/// </example>
public sealed class Hu14813NombreYColumnasTests
{
    private const string PayloadRunt =
        """{"placa":"TST801","vin":"9ZZPRUEBA00000801","servicio":"PARTICULAR","clase":"AUTOMOVIL","organismo":"STRIA PRUEBA","propietarios":[{"tipo_documento":"C","tipo_propiedad":"PROPIA"}],"locatarios":0}""";

    private const string PayloadSimit =
        """{"semaforo":"VERDE","cantidad_comparendos":0,"comparendos":[]}""";

    private static readonly string[] Fuentes = ["RUNT", "SIMIT_VEHICULO"];

    // Contrato de catálogo (diseño §C) — todo encabezado actual de «Vehículos» tiene un código único que cumple el patrón y son 89
    // (HU #14872 quitó «Fuente principal» del avalúo).
    [Fact]
    public void Catalogo_todo_encabezado_tiene_codigo_unico_con_el_patron()
    {
        var encabezados = ColumnasExcel.Encabezados(Hu14812PreferenciaColumnasTests.Fuentes);
        var codigos = encabezados.Select(ColumnasExcel.CodigoDe).ToList();

        codigos.Should().HaveCount(89).And.OnlyHaveUniqueItems().And.NotContainNulls();
        codigos.Should().OnlyContain(c => Regex.IsMatch(c!, "^[a-z0-9_]+(\\.[a-z0-9_]+)?$") && c!.Length <= 64);
        ColumnasExcel.Codigos.Should().Equal(codigos, "el orden del catálogo es el de los encabezados con todas las fuentes");
    }

    // AC1 — el nombre del archivo es el del lote, normalizado: tildes y ñ intactas, `\ / : * ? " < > |`, controles y bidi a espacio,
    // espacios colapsados, sin puntos o espacios finales ni puntos iniciales, nombre reservado de Windows con prefijo, máximo 100
    // caracteres sin partir pares sustitutos; vacío tras normalizar → diagnostico-{8}.xlsx. Va en filename* (UTF-8).
    [Fact]
    public async Task AC1_el_archivo_se_llama_como_el_lote()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ListadoDePrueba.ArrancarAsync(new UsuariosIdentidadDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var cliente = api.Cliente(ExcelDePrueba.Token(api, empresa.Id));
        var cien = new string('a', 100);
        var casos = new (string Nombre, string? Esperado)[]
        {
            ("Flota octubre", "Flota octubre.xlsx"),
            ("Camión ñandú 2026", "Camión ñandú 2026.xlsx"),
            ("Flota/Norte: 2026?", "Flota-Norte 2026.xlsx"),
            ("a\\b*c\"d<e>f|g", "a b c d e f g.xlsx"),
            ("CON", "diagnostico-CON.xlsx"),
            ("lpt1", "diagnostico-lpt1.xlsx"),
            (new string('a', 150), cien + ".xlsx"),
            (new string('a', 99) + "😀b", new string('a', 99) + ".xlsx"),
            ("Lote‮cifrado.  ", "Lote cifrado.xlsx"),
            ("..oculto..", "oculto.xlsx"),
            // U+0007 (BEL) no es un carácter XML válido y ya rompe la hoja «Diagnóstico» (fuera de alcance); TAB, DEL y NEL sí se prueban.
            ("Tab\tcontrol\u007Faquí\u0085fin", "Tab control aquí fin.xlsx"),
            // Seguridad (tanda de correcciones): sin ancho cero, joiner, BOM, separadores de línea y párrafo ni la marca árabe.
            ("Lote\u200Bcero\u200C\u200Dancho\uFEFFx\u2060y\u061Cz\u2028a\u2029b", "Lote cero ancho x y z a b.xlsx"),
            // Reservado de Windows antes del primer punto, y COM y LPT con superíndice 1-3.
            ("CON.algo", "diagnostico-CON.algo.xlsx"),
            ("COM\u00B9", "diagnostico-COM\u00B9.xlsx"),
            ("lpt\u00B3.2026", "diagnostico-lpt\u00B3.2026.xlsx"),
            ("...", null),
            ("?/:*", null),
        };

        foreach (var (nombre, esperado) in casos)
        {
            var lote = await LoteAsync(empresa, "TST801", nombre, ct);
            var respuesta = await cliente.GetAsync(ExcelDePrueba.Ruta(lote.Id), ct);

            respuesta.StatusCode.Should().Be(HttpStatusCode.OK, $"lote «{nombre}»: {await ExcelDePrueba.CuerpoSiNoEsExcel(respuesta, ct)}");
            var disposicion = respuesta.Content.Headers.ContentDisposition!;
            disposicion.DispositionType.Should().Be("attachment");
            disposicion.FileNameStar.Should().Be(esperado ?? $"diagnostico-{lote.Id.ToString()[..8]}.xlsx", $"nombre del lote «{nombre}»");
            disposicion.FileName.Should().NotBeNullOrEmpty("el framework también emite filename ASCII");
        }
    }

    // Ley 1581 (informativo, tanda de correcciones) — el Excel reducido deja un log de auditoría sin valores: el usuario (sub), el lote,
    // cuántas columnas y si incluye columnas con datos personales en claro. El Excel completo no lo deja.
    [Fact]
    public async Task El_Excel_reducido_deja_un_log_de_auditoria_sin_valores()
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new LogsEnMemoria();
        var identidad = new UsuariosIdentidadDePrueba();
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
        {
            b.Services.AddSingleton<IResolutorNombresUsuario>(identidad.Resolutor());
            b.Logging.AddProvider(logs);
            b.Logging.AddFilter<LogsEnMemoria>(null, LogLevel.Trace);
        });
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var usuario = Guid.NewGuid();
        var cliente = api.Cliente(Hu14812PreferenciaColumnasTests.Token(api, empresa.Id, usuario));
        var lote = await LoteAsync(empresa, "TST831", "Lote auditado", ct);
        var enClaro = ColumnasExcel.Encabezados(Fuentes)
            .First(e => e.Contains(" — ", StringComparison.Ordinal) && ColumnasExcel.EnClaro.Contains(e[(e.LastIndexOf(" — ", StringComparison.Ordinal) + 3)..]));
        var codigo = ColumnasExcel.CodigoDe(enClaro)!;

        await BytesAsync(cliente, lote.Id, $"?columnas=placa,{codigo}", ct);
        await BytesAsync(cliente, lote.Id, "?columnas=placa,runt.marca,simit_vehiculo.semaforo", ct);
        await BytesAsync(cliente, lote.Id, string.Empty, ct);

        var auditoria = logs.Mensajes.Where(m => m.Contains("Excel reducido", StringComparison.Ordinal)).ToList();
        auditoria.Should().HaveCount(2, "solo el Excel reducido se audita");
        auditoria.Should().OnlyContain(m => m.Contains(usuario.ToString(), StringComparison.Ordinal) && m.Contains(lote.Id.ToString(), StringComparison.Ordinal));
        auditoria.Should().ContainSingle(m => m.Contains("2 columnas", StringComparison.Ordinal) && m.Contains("en claro: True", StringComparison.Ordinal));
        auditoria.Should().ContainSingle(m => m.Contains("3 columnas", StringComparison.Ordinal) && m.Contains("en claro: False", StringComparison.Ordinal));
        auditoria.Should().OnlyContain(m => !m.Contains("TST831", StringComparison.Ordinal), "sin valores de las celdas");
    }

    // AC2 — con ?columnas= el Excel trae solo esas columnas en «Vehículos» (orden del catálogo, no del pedido), en un lote Express y en
    // uno Masivo; las otras hojas no cambian y el subconjunto no se guarda como evidencia.
    [Fact]
    public async Task AC2_solo_las_columnas_pedidas_en_Express_y_Masivo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ListadoDePrueba.ArrancarAsync(new UsuariosIdentidadDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var cliente = api.Cliente(ExcelDePrueba.Token(api, empresa.Id));
        var express = await LoteAsync(empresa, "TST811", "Express de prueba", ct, express: true);
        var masivo = await LoteAsync(empresa, "TST812", "Masivo de prueba", ct);

        foreach (var (lote, placa) in new[] { (express, "TST811"), (masivo, "TST812") })
        {
            var libro = await LibroAsync(cliente, lote.Id, "?columnas=simit_vehiculo.semaforo,runt.marca,placa", ct);

            libro.Hojas["Vehículos"][0].Should().Equal(["Placa", "RUNT — Marca", "SIMIT vehículo — Semáforo"], "solo las pedidas y en el orden del catálogo");
            libro.Hojas["Vehículos"].Should().HaveCount(2);
            libro.Hojas["Vehículos"][1].Should().Equal(placa, string.Empty, "VERDE");
            libro.Hojas.Keys.Should().Equal(["Vehículos", "Diagnóstico"]);
            libro.Hojas["Diagnóstico"].Select(f => f[0]).Should().Contain(["ID del diagnóstico", "Nombre del lote"], "«Diagnóstico» no se filtra");
            (await EvidenciasAsync(empresa, lote.Id, ct)).Should().Be(0, "un subconjunto se genera al vuelo y no es evidencia");
        }
    }

    // AC2 — sin el parámetro, las columnas exportadas son las de la preferencia del usuario; otro usuario sin preferencia recibe todas.
    [Fact]
    public async Task AC2_sin_parametro_usa_la_preferencia_del_usuario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ListadoDePrueba.ArrancarAsync(new UsuariosIdentidadDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var conPreferencia = api.Cliente(Hu14812PreferenciaColumnasTests.Token(api, empresa.Id));
        var guardar = await conPreferencia.PutAsJsonAsync(Hu14812PreferenciaColumnasTests.Ruta,
            Hu14812PreferenciaColumnasTests.Cuerpo("simit_vehiculo.semaforo", "placa", "avaluo.valor_sugerido"), ct);
        guardar.StatusCode.Should().Be(HttpStatusCode.OK, await guardar.Content.ReadAsStringAsync(ct));
        var lote = await LoteAsync(empresa, "TST821", "Lote con preferencia", ct);

        var propio = await LibroAsync(conPreferencia, lote.Id, string.Empty, ct);
        propio.Hojas["Vehículos"][0].Should().Equal(["Placa", "SIMIT vehículo — Semáforo"], "la preferencia, sin las fuentes fuera del alcance");

        var otro = await LibroAsync(api.Cliente(Hu14812PreferenciaColumnasTests.Token(api, empresa.Id)), lote.Id, string.Empty, ct);
        otro.Hojas["Vehículos"][0].Should().Equal(ColumnasExcel.Encabezados(Fuentes), "otro usuario no hereda la preferencia");
    }

    // Decisión PO P1 — sin preferencia el Excel es IDÉNTICO al de hoy: todos los encabezados actuales y los bytes de la evidencia
    // vigente. Pedir todas las columnas (o una preferencia con todas) cae en el mismo camino: mismos bytes y una sola evidencia.
    [Fact]
    public async Task Sin_preferencia_el_Excel_es_identico_al_de_hoy()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ListadoDePrueba.ArrancarAsync(new UsuariosIdentidadDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var usuario = Hu14812PreferenciaColumnasTests.Token(api, empresa.Id);
        var cliente = api.Cliente(usuario);
        var lote = await LoteAsync(empresa, "TST831", "Lote de hoy", ct);

        var hoy = await ExcelDePrueba.BytesOkAsync(cliente, lote.Id, ct);
        ExcelDePrueba.Leer(hoy).Hojas["Vehículos"][0].Should().Equal(ColumnasExcel.Encabezados(Fuentes), "todas las columnas del reporte actual");
        (await EvidenciasAsync(empresa, lote.Id, ct)).Should().Be(1, "es la evidencia del lote");

        var todas = await BytesAsync(cliente, lote.Id, "?columnas=" + string.Join(',', ColumnasExcel.Codigos), ct);
        todas.Should().Equal(hoy, "todas las columnas = la evidencia guardada, los mismos bytes");
        var delAlcance = await BytesAsync(cliente, lote.Id, "?columnas=" + string.Join(',', ColumnasExcel.Encabezados(Fuentes).Select(ColumnasExcel.CodigoDe)), ct);
        delAlcance.Should().Equal(hoy, "todas las del alcance del lote también son el Excel completo");

        var guardar = await cliente.PutAsJsonAsync(Hu14812PreferenciaColumnasTests.Ruta, Hu14812PreferenciaColumnasTests.Cuerpo([.. ColumnasExcel.Codigos]), ct);
        guardar.StatusCode.Should().Be(HttpStatusCode.OK, await guardar.Content.ReadAsStringAsync(ct));
        (await ExcelDePrueba.BytesOkAsync(cliente, lote.Id, ct)).Should().Equal(hoy, "una preferencia con todas es el Excel de hoy");
        (await EvidenciasAsync(empresa, lote.Id, ct)).Should().Be(1, "ninguna descarga regeneró ni invalidó la evidencia");
    }

    // AC3 — sin columnas no se genera archivo: ?columnas= vacío o sin ningún código del alcance del lote → 400 EXCEL_SIN_COLUMNAS; un
    // código fuera del catálogo → 400 COLUMNA_EXCEL_DESCONOCIDA; ambos con campo «columnas», sin xlsx y sin evidencia.
    [Fact]
    public async Task AC3_sin_columnas_no_genera_archivo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ListadoDePrueba.ArrancarAsync(new UsuariosIdentidadDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var cliente = api.Cliente(ExcelDePrueba.Token(api, empresa.Id));
        var lote = await LoteAsync(empresa, "TST841", "Lote sin columnas", ct);

        await Hu14812PreferenciaColumnasTests.Error400Async(await cliente.GetAsync(ExcelDePrueba.Ruta(lote.Id) + "?columnas=", ct), "EXCEL_SIN_COLUMNAS", ct);
        await Hu14812PreferenciaColumnasTests.Error400Async(await cliente.GetAsync(ExcelDePrueba.Ruta(lote.Id) + "?columnas=,%20,", ct), "EXCEL_SIN_COLUMNAS", ct);
        await Hu14812PreferenciaColumnasTests.Error400Async(
            await cliente.GetAsync(ExcelDePrueba.Ruta(lote.Id) + "?columnas=avaluo.valor_sugerido", ct), "EXCEL_SIN_COLUMNAS", ct);
        await Hu14812PreferenciaColumnasTests.Error400Async(
            await cliente.GetAsync(ExcelDePrueba.Ruta(lote.Id) + "?columnas=placa,runt.inventada", ct), "COLUMNA_EXCEL_DESCONOCIDA", ct);
        await Hu14812PreferenciaColumnasTests.Error400Async(
            await cliente.GetAsync(ExcelDePrueba.Ruta(lote.Id) + "?columnas=" + string.Join(',', Enumerable.Repeat("placa", 201)), ct), "COLUMNA_EXCEL_DESCONOCIDA", ct);

        (await EvidenciasAsync(empresa, lote.Id, ct)).Should().Be(0, "no se generó ningún archivo");
    }

    // Contrato §4 — el 404 (otra compañía) y el 409 (lote CREADO) se evalúan antes que el 400 de columnas.
    [Fact]
    public async Task El_404_y_el_409_van_antes_que_el_400_de_columnas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ListadoDePrueba.ArrancarAsync(new UsuariosIdentidadDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresas = DosEmpresas.En(api);
        var cliente = api.Cliente(ExcelDePrueba.Token(api, empresas.A.Id));
        var deB = await LoteAsync(empresas.B, "TST851", "Lote de B", ct);
        var creado = await TableroAyudas.SembrarAsync(empresas.A, ct, estado: EstadoDiagnostico.Creado, vehiculos: [new("TST852", [])]);

        var ajeno = await cliente.GetAsync(ExcelDePrueba.Ruta(deB.Id) + "?columnas=", ct);
        ajeno.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ajeno.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("NO_ENCONTRADO");

        var sinLanzar = await cliente.GetAsync(ExcelDePrueba.Ruta(creado.Id) + "?columnas=runt.inventada", ct);
        sinLanzar.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await sinLanzar.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("LOTE_SIN_LANZAR");
    }

    private static async Task<Tablero.LoteSembrado> LoteAsync(EmpresaDePrueba empresa, string placa, string nombre, CancellationToken ct, bool express = false)
    {
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.SimitVehiculo], nombre: nombre,
            vehiculos: [new(placa, [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.SimitVehiculo, EstadoCelda.Pendiente, 1)])]);
        await TableroAyudas.PayloadAsync(empresa, lote.Celda(placa, Fuente.Runt), PayloadRunt.Replace("TST801", placa, StringComparison.Ordinal), ct);
        await TableroAyudas.PayloadAsync(empresa, lote.Celda(placa, Fuente.SimitVehiculo), PayloadSimit, ct);
        if (express)
        {
            await using var db = empresa.Db();
            await db.Set<CabeceraDiagnostico>().Where(c => c.Id == lote.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.EsExpress, true), ct);
        }

        return lote;
    }

    private static async Task<byte[]> BytesAsync(HttpClient cliente, Guid lote, string consulta, CancellationToken ct)
    {
        var respuesta = await cliente.GetAsync(ExcelDePrueba.Ruta(lote) + consulta, ct);
        var bytes = await respuesta.Content.ReadAsByteArrayAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, System.Text.Encoding.UTF8.GetString(bytes));
        respuesta.Content.Headers.ContentType!.MediaType.Should().Be(ExcelDePrueba.ContentType);
        return bytes;
    }

    private static async Task<LibroLeido> LibroAsync(HttpClient cliente, Guid lote, string consulta, CancellationToken ct) =>
        ExcelDePrueba.Leer(await BytesAsync(cliente, lote, consulta, ct));

    private static async Task<int> EvidenciasAsync(EmpresaDePrueba empresa, Guid lote, CancellationToken ct)
    {
        await using var db = empresa.Db();
        return await db.Set<Evidencia>().CountAsync(e => e.DiagnosticoId == lote && e.Tipo == TipoEvidencia.Xlsx, ct);
    }
}

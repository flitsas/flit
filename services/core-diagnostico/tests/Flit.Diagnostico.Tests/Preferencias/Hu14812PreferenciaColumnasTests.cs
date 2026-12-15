using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Modulos.Reportes;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using TableroAyudas = Flit.Diagnostico.Tests.Tablero.Tablero;

namespace Flit.Diagnostico.Tests.Preferencias;

/// <summary>
/// HU #14812 (F#14804, ADR-0096) — <c>GET/PUT /preferencias/excel-columnas</c>: la preferencia de columnas del Excel del lote por usuario y
/// empresa. AC1 recuerda la selección; AC2 otro usuario de la misma empresa no la hereda (ve todas); AC3 sin preferencia, todas
/// marcadas. El catálogo es exactamente el de los encabezados actuales de la hoja «Vehículos» (89 códigos estables desde HU #14872, que quitó «Fuente principal» del avalúo). 400
/// <c>EXCEL_SIN_COLUMNAS</c> / <c>COLUMNA_EXCEL_DESCONOCIDA</c> con <c>campo: "columnas"</c>; 403 sin <c>diagnostico.reportes.descargar</c>.
/// Postgres real (base efímera de <see cref="ApiDePrueba"/>).
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter "FullyQualifiedName~Hu14812"
/// </code>
/// </example>
public sealed class Hu14812PreferenciaColumnasTests
{
    internal const string Ruta = Program.Prefijo + "/preferencias/excel-columnas";

    internal static readonly string[] Fuentes =
        ["RUNT", "RUNT_PROPIETARIO", "RUNT_LOCATARIO", "SIMIT_VEHICULO", "SIMIT_PROPIETARIO", "SIMIT_LOCATARIO", "AVALUO", "IMPUESTO_DEPARTAMENTAL"];

    internal static string Token(ApiDePrueba api, Guid empresa, Guid? usuario = null) =>
        api.Token(empresa: empresa, permisos: [Permisos.DiagnosticosVer, Permisos.ReportesDescargar], roles: ["usuario_diagnostico"],
            sujeto: (usuario ?? Guid.NewGuid()).ToString());

    // AC3 — sin preferencia guardada: guardada=false, todas las columnas marcadas (las 89 del catálogo), actualizada_en null. El catálogo
    // trae los grupos FIJAS, las 8 fuentes y SIN_FUENTE, y reconstruye EXACTAMENTE los encabezados actuales de «Vehículos».
    [Fact]
    public async Task AC3_sin_preferencia_todas_las_columnas_marcadas_y_catalogo_igual_a_los_encabezados_de_hoy()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;

        var preferencia = await LeerOkAsync(api.Cliente(Token(api, empresa.Id)), ct);

        preferencia.GetProperty("guardada").GetBoolean().Should().BeFalse();
        preferencia.GetProperty("actualizada_en").ValueKind.Should().Be(JsonValueKind.Null);
        var catalogo = Catalogo(preferencia);
        catalogo.Should().HaveCount(89, "el catálogo es exactamente el de los encabezados actuales (decisión PO P1)");
        Columnas(preferencia).Should().Equal(catalogo.Select(c => c.Codigo), "sin preferencia, todas marcadas en el orden del catálogo");
        catalogo.Select(c => c.Codigo).Should().OnlyHaveUniqueItems();
        catalogo.Should().OnlyContain(c => Regex.IsMatch(c.Codigo, "^[a-z0-9_]+(\\.[a-z0-9_]+)?$") && c.Codigo.Length <= 64);
        preferencia.GetProperty("catalogo").EnumerateArray().Select(g => g.GetProperty("grupo").GetString())
            .Should().Equal(["FIJAS", .. Fuentes, "SIN_FUENTE"]);
        catalogo.Select(c => c.Encabezado).Should().BeEquivalentTo(ColumnasExcel.Encabezados(Fuentes),
            "cada código corresponde a un encabezado de hoy y ninguno sobra ni falta");
        catalogo.First(c => c.Codigo == "placa").Encabezado.Should().Be("Placa");
        catalogo.First(c => c.Codigo == "runt.marca").Encabezado.Should().Be("RUNT — Marca");
        catalogo.First(c => c.Codigo == "simit_vehiculo.estado").Encabezado.Should().Be("SIMIT vehículo — Estado");
        catalogo.First(c => c.Codigo == "impuesto_departamental.total_adeudado").Encabezado.Should().Be("Impuesto departamental — Total adeudado");
        catalogo.First(c => c.Codigo == "otros.analisis_saneamiento").Encabezado.Should().Be("Análisis de saneamiento");
    }

    // AC1 — el usuario guarda un subconjunto: el PUT responde la preferencia guardada (orden del catálogo, no el del pedido) y el GET
    // posterior la ofrece; la base guarda las EXCLUIDAS. Un segundo PUT la reemplaza (una sola fila).
    [Fact]
    public async Task AC1_recuerda_la_seleccion_del_usuario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var usuario = Guid.NewGuid();
        var cliente = api.Cliente(Token(api, empresa.Id, usuario));

        var guardar = await cliente.PutAsJsonAsync(Ruta, Cuerpo("runt.marca", "placa", " identificador ", "placa"), ct);

        guardar.StatusCode.Should().Be(HttpStatusCode.OK, await guardar.Content.ReadAsStringAsync(ct));
        var guardada = await guardar.Content.ReadFromJsonAsync<JsonElement>(ct);
        guardada.GetProperty("guardada").GetBoolean().Should().BeTrue();
        Columnas(guardada).Should().Equal(Elegidas, "sin repetir y en el orden del catálogo");
        guardada.GetProperty("actualizada_en").ValueKind.Should().Be(JsonValueKind.String);

        var leida = await LeerOkAsync(cliente, ct);
        leida.GetProperty("guardada").GetBoolean().Should().BeTrue();
        Columnas(leida).Should().Equal(Elegidas);

        await using (var db = empresa.Db())
        {
            var fila = await db.Set<Flit.Diagnostico.Api.Modulos.Preferencias.PreferenciaUsuario>().AsNoTracking().SingleAsync(ct);
            fila.UsuarioId.Should().Be(usuario);
            fila.Clave.Should().Be("EXCEL_COLUMNAS");
            using var valor = JsonDocument.Parse(fila.Valor);
            valor.RootElement.GetProperty("version").GetInt32().Should().Be(1);
            var excluidas = valor.RootElement.GetProperty("excluidas").EnumerateArray().Select(e => e.GetString()).ToList();
            excluidas.Should().HaveCount(86).And.NotContain(Elegidas).And.Contain("orden");
        }

        var otra = await cliente.PutAsJsonAsync(Ruta, Cuerpo("vin"), ct);
        otra.StatusCode.Should().Be(HttpStatusCode.OK, await otra.Content.ReadAsStringAsync(ct));
        Columnas(await LeerOkAsync(cliente, ct)).Should().Equal(["vin"]);
        await using (var db = empresa.Db())
            (await db.Set<Flit.Diagnostico.Api.Modulos.Preferencias.PreferenciaUsuario>().CountAsync(ct)).Should().Be(1, "el segundo guardado reemplaza");
    }

    // AC2 — otro usuario de la misma empresa no hereda la preferencia (ve todas); el mismo usuario en otra empresa tampoco.
    [Fact]
    public async Task AC2_otro_usuario_no_hereda_la_preferencia()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresas = DosEmpresas.En(api);
        var usuario = Guid.NewGuid();
        var guardar = await api.Cliente(Token(api, empresas.A.Id, usuario)).PutAsJsonAsync(Ruta, Cuerpo("placa"), ct);
        guardar.StatusCode.Should().Be(HttpStatusCode.OK, await guardar.Content.ReadAsStringAsync(ct));

        var otro = await LeerOkAsync(api.Cliente(Token(api, empresas.A.Id)), ct);
        otro.GetProperty("guardada").GetBoolean().Should().BeFalse("la preferencia es del usuario, no de la empresa");
        Columnas(otro).Should().HaveCount(89);

        var mismoEnOtraEmpresa = await LeerOkAsync(api.Cliente(Token(api, empresas.B.Id, usuario)), ct);
        mismoEnOtraEmpresa.GetProperty("guardada").GetBoolean().Should().BeFalse("la preferencia es de la empresa del token");
        Columnas(mismoEnOtraEmpresa).Should().HaveCount(89);
    }

    // Contrato §4 — PUT vacío: 400 EXCEL_SIN_COLUMNAS; código fuera del catálogo o más de 200: 400 COLUMNA_EXCEL_DESCONOCIDA; ambos con
    // campo «columnas» y sin guardar nada.
    [Fact]
    public async Task PUT_vacio_o_con_codigo_desconocido_responde_400_sin_guardar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var cliente = api.Cliente(Token(api, empresa.Id));

        await Error400Async(await cliente.PutAsJsonAsync(Ruta, Cuerpo(), ct), "EXCEL_SIN_COLUMNAS", ct);
        await Error400Async(await cliente.PutAsJsonAsync(Ruta, new { columnas = (string[]?)null }, ct), "EXCEL_SIN_COLUMNAS", ct);
        await Error400Async(await cliente.PutAsJsonAsync(Ruta, Cuerpo("placa", "Placa"), ct), "COLUMNA_EXCEL_DESCONOCIDA", ct);
        await Error400Async(await cliente.PutAsJsonAsync(Ruta, Cuerpo("runt.no_existe"), ct), "COLUMNA_EXCEL_DESCONOCIDA", ct);
        await Error400Async(await cliente.PutAsJsonAsync(Ruta, Cuerpo([.. Enumerable.Repeat("placa", 201)]), ct), "COLUMNA_EXCEL_DESCONOCIDA", ct);

        await using var db = empresa.Db();
        (await db.Set<Flit.Diagnostico.Api.Modulos.Preferencias.PreferenciaUsuario>().CountAsync(ct)).Should().Be(0);
    }

    // Seguridad (tanda de correcciones de la épica #14776) — el PUT admite hasta 16 KB de cuerpo: uno mayor responde 413
    // CUERPO_MUY_GRANDE antes de leer el JSON y no guarda nada (aunque el JSON fuera válido).
    [Fact]
    public async Task PUT_con_cuerpo_mayor_de_16_KB_responde_413_sin_guardar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var cliente = api.Cliente(Token(api, empresa.Id));
        var grande = JsonSerializer.Serialize(new { columnas = Elegidas, relleno = new string('x', 16_384) });
        using var cuerpo = new StringContent(grande, System.Text.Encoding.UTF8, "application/json");

        var respuesta = await cliente.PutAsync(Ruta, cuerpo, ct);

        var texto = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge, texto);
        JsonElement.Parse(texto).GetProperty("code").GetString().Should().Be("CUERPO_MUY_GRANDE");
        await using var db = empresa.Db();
        (await db.Set<Flit.Diagnostico.Api.Modulos.Preferencias.PreferenciaUsuario>().CountAsync(ct)).Should().Be(0);
    }

    // Permiso — sin diagnostico.reportes.descargar, GET y PUT responden 403.
    [Fact]
    public async Task Sin_permiso_de_descarga_responde_403()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var soloVer = api.Cliente(api.Token(empresa: empresa.Id, permisos: [Permisos.DiagnosticosVer], roles: ["usuario_diagnostico"]));

        (await soloVer.GetAsync(Ruta, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloVer.PutAsJsonAsync(Ruta, Cuerpo("placa"), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static readonly string[] Elegidas = ["identificador", "placa", "runt.marca"];

    /// <summary>Cuerpo del PUT.</summary>
    internal static object Cuerpo(params string[] columnas) => new { columnas };

    internal static async Task<JsonElement> LeerOkAsync(HttpClient cliente, CancellationToken ct)
    {
        var respuesta = await cliente.GetAsync(Ruta, ct);
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        return JsonElement.Parse(cuerpo);
    }

    internal static List<string> Columnas(JsonElement preferencia) =>
        [.. preferencia.GetProperty("columnas").EnumerateArray().Select(c => c.GetString()!)];

    /// <summary>Cada columna del catálogo con su encabezado reconstruido: «{título de la fuente} — {título}» en los grupos de fuente.</summary>
    internal static List<(string Codigo, string Encabezado)> Catalogo(JsonElement preferencia) =>
    [
        .. preferencia.GetProperty("catalogo").EnumerateArray().SelectMany(g =>
        {
            var grupo = g.GetProperty("grupo").GetString();
            var titulo = g.GetProperty("titulo").GetString();
            return g.GetProperty("columnas").EnumerateArray().Select(c => (
                c.GetProperty("codigo").GetString()!,
                grupo is "FIJAS" or "SIN_FUENTE" ? c.GetProperty("titulo").GetString()! : $"{titulo} — {c.GetProperty("titulo").GetString()}"));
        }),
    ];

    internal static async Task Error400Async(HttpResponseMessage respuesta, string codigo, CancellationToken ct)
    {
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.BadRequest, cuerpo);
        var json = JsonElement.Parse(cuerpo);
        json.GetProperty("code").GetString().Should().Be(codigo);
        json.GetProperty("campo").GetString().Should().Be("columnas");
    }

    /// <summary>Siembra la preferencia de un usuario directamente en la base (para la prueba de fuga).</summary>
    internal static async Task SembrarAsync(EmpresaDePrueba empresa, Guid usuario, DateTimeOffset actualizada, CancellationToken ct, params string[] excluidas)
    {
        await using var db = empresa.Db();
        db.Add(new Flit.Diagnostico.Api.Modulos.Preferencias.PreferenciaUsuario
        {
            UsuarioId = usuario,
            Clave = "EXCEL_COLUMNAS",
            Valor = JsonSerializer.Serialize(new { version = 1, excluidas }),
            ActualizadaEn = actualizada,
        });
        await db.SaveChangesAsync(ct);
    }

    internal static Guid UsuarioDe(string token) => TableroAyudas.Usuario(token);
}

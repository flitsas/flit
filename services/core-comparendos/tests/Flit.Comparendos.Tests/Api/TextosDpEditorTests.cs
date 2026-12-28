using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Dp;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0 (S2.5): la versión del texto legal de cada empresa: borrador, vista previa, aprobación e historial.</summary>
public sealed class TextosDpEditorTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Raiz = "/api/v1/comparendos/textos-dp";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private async Task<(Guid Empresa, HttpClient Abogado)> EmpresaConAbogadoAsync()
    {
        var empresa = await EmpresaAsync(api, dp: true);
        return (empresa, api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpGenerar, Permisos.DpTextos], Email: "abogado@empresa.test")));
    }

    private static async Task<JsonElement> OkAsync(Task<HttpResponseMessage> peticion)
    {
        var r = await peticion;
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        return await r.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<(int Status, string? Codigo, string? Mensaje)> FallaAsync(Task<HttpResponseMessage> peticion)
    {
        var r = await peticion;
        var texto = await r.Content.ReadAsStringAsync(Ct);
        if (r.IsSuccessStatusCode || texto.Length == 0)
            return ((int)r.StatusCode, null, null);
        var json = JsonDocument.Parse(texto).RootElement.Clone();
        return ((int)r.StatusCode, json.TryGetProperty("code", out var c) ? c.GetString() : null, json.TryGetProperty("error", out var m) ? m.GetString() : null);
    }

    private static Task<HttpResponseMessage> DescartarAsync(HttpClient cliente, string? revision, string alcance = "") => cliente.DeleteAsync($"{Raiz}/borrador?revision={revision}{alcance}", Ct);

    private static Guid Id(JsonElement version) => version.GetProperty("version").GetProperty("id").GetGuid();

    private static string Revision(JsonElement version) => version.GetProperty("version").GetProperty("revision").GetString()!;

    /// <summary>Lo que manda la pantalla: el texto que leyó, con los bloques cambiados y las letras apagadas.</summary>
    private static JsonObject Datos(JsonElement version, IReadOnlyDictionary<string, string>? bloques = null, string apagadas = "", string? revision = null)
    {
        var argumentos = new JsonArray([.. version.GetProperty("argumentos").EnumerateArray().Select(a => (JsonNode)new JsonObject
        {
            ["letra"] = a.GetProperty("letra").GetString(), ["activo"] = !apagadas.Contains(a.GetProperty("letra").GetString()!, StringComparison.Ordinal),
            ["corto"] = a.GetProperty("corto").GetString(), ["titulo"] = a.GetProperty("titulo").GetString(), ["norma"] = a.GetProperty("norma").GetString(),
            ["fundamento"] = JsonNode.Parse(a.GetProperty("fundamento").GetRawText()), ["peticion"] = a.GetProperty("peticion").GetString(), ["pruebas"] = JsonNode.Parse(a.GetProperty("pruebas").GetRawText()),
        })]);
        var textos = new JsonObject();
        foreach (var b in version.GetProperty("bloques").EnumerateArray())
            textos[b.GetProperty("clave").GetString()!] = bloques?.GetValueOrDefault(b.GetProperty("clave").GetString()!) ?? b.GetProperty("texto").GetString();
        return new JsonObject { ["contenido"] = new JsonObject { ["argumentos"] = argumentos, ["bloques"] = textos }, ["nota"] = null, ["revision"] = revision ?? Revision(version) };
    }

    private static Task<JsonElement> BorradorAsync(HttpClient cliente, string alcance = "", Guid? desde = null) => OkAsync(cliente.PostAsJsonAsync($"{Raiz}/borrador{alcance}", new { desdeId = desde }, Ct));

    private static Task<JsonElement> GuardarAsync(HttpClient cliente, JsonObject datos, string alcance = "") => OkAsync(cliente.PutAsJsonAsync($"{Raiz}/borrador{alcance}", datos, Ct));

    private static Task<HttpResponseMessage> AprobarAsync(HttpClient cliente, string revision, string nota = "Revisado.", string alcance = "") => cliente.PostAsJsonAsync($"{Raiz}/borrador/aprobar{alcance}", new { nota, revision }, Ct);

    private static async Task<Guid> AprobarOtraAsync(HttpClient cliente, string despedida, string alcance = "")
    {
        var v = await GuardarAsync(cliente, Datos(await BorradorAsync(cliente, alcance), new Dictionary<string, string> { ["carta.despedida"] = despedida }), alcance);
        await OkAsync(AprobarAsync(cliente, Revision(v), alcance: alcance));
        return Id(v);
    }

    private async Task<T> ConTextosAsync<T>(Func<ITextosDp, Task<T>> f)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        return await f(scope.ServiceProvider.GetRequiredService<ITextosDp>());
    }

    [Fact(DisplayName = "El abogado parte del texto de FLIT, lo cambia y lo aprueba: desde ahí las cartas salen con el suyo y el anterior queda en el historial")]
    public async Task Ciclo_BorradorAprobadoYRetirado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, abogado) = await EmpresaConAbogadoAsync();
        var borrador = await BorradorAsync(abogado);
        borrador.GetProperty("argumentos").EnumerateArray().Should().HaveCount(10).And.OnlyContain(a => a.GetProperty("igualAFlit").GetBoolean() && a.GetProperty("condicion").GetString()!.Length > 20);
        borrador.GetProperty("bloques").EnumerateArray().Should().OnlyContain(b => b.GetProperty("texto").GetString() == b.GetProperty("textoFlit").GetString());
        (await ConTextosAsync(t => t.VigenteAsync(empresa, Ct)))!.EsDeFlit.Should().BeTrue("un borrador no cambia nada");

        var guardado = await GuardarAsync(abogado, Datos(borrador, new Dictionary<string, string> { ["carta.despedida"] = "  Con   respeto,\u200b\r\n" }, "F"));
        guardado.GetProperty("bloques").EnumerateArray().Single(b => b.GetProperty("clave").GetString() == "carta.despedida").GetProperty("texto").GetString().Should().Be("Con respeto,");
        guardado.GetProperty("argumentos").EnumerateArray().Where(a => !a.GetProperty("igualAFlit").GetBoolean()).Select(a => a.GetProperty("letra").GetString()).Should().Equal("F");
        var estado = await OkAsync(AprobarAsync(abogado, Revision(guardado), "Quité la notificación."));

        var vigente = estado.GetProperty("vigente");
        (vigente.GetProperty("id").GetGuid(), vigente.GetProperty("esDeFlit").GetBoolean(), vigente.GetProperty("nota").GetString()).Should().Be((Id(borrador), false, "Quité la notificación."));
        estado.GetProperty("borrador").ValueKind.Should().Be(JsonValueKind.Null);
        estado.GetProperty("flitMejoro").GetBoolean().Should().BeFalse("salió del texto vigente de FLIT");
        var texto = (await ConTextosAsync(t => t.VigenteAsync(empresa, Ct)))!;
        (texto.VersionId, texto.Contenido.Bloques["carta.despedida"], texto.Contenido.Argumentos.Single(a => a.Letra == LetraArgumento.F).Activo).Should().Be((Id(borrador), "Con respeto,", false));

        var segunda = await AprobarOtraAsync(abogado, "Cordialmente,");
        var historial = (await OkAsync(abogado.GetAsync(Raiz, Ct))).GetProperty("historial").EnumerateArray().Select(v => (v.GetProperty("id").GetGuid(), v.GetProperty("numero").GetInt32(), v.GetProperty("estado").GetString())).ToList();
        historial.Should().Equal((segunda, 2, "Aprobada"), (Id(borrador), 1, "Retirada"));
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.TenantId == empresa && a.Entidad == "texto_dp_version").Select(a => a.Accion).ToListAsync(Ct)))
            .Should().BeEquivalentTo("CREAR", "ACTUALIZAR", "APROBAR", "CREAR", "ACTUALIZAR", "APROBAR");
    }

    [Fact(DisplayName = "Nadie pisa ni aprueba lo que no leyó: con una revisión vieja responde 409 y no cambia nada")]
    public async Task Revision_Vieja_409()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, abogado) = await EmpresaConAbogadoAsync();
        var leido = await BorradorAsync(abogado);
        var deOtra = await GuardarAsync(abogado, Datos(leido, new Dictionary<string, string> { ["carta.despedida"] = "De otra persona," }));
        Revision(deOtra).Should().NotBe(Revision(leido), "aunque el reloj no haya avanzado");

        (await FallaAsync(abogado.PutAsJsonAsync($"{Raiz}/borrador", Datos(leido, new Dictionary<string, string> { ["carta.despedida"] = "Mía," }), Ct))).Should().Match<(int, string?, string?)>(x => x.Item1 == 409 && x.Item2 == "TEXTO_CAMBIO");
        (await FallaAsync(AprobarAsync(abogado, Revision(leido)))).Codigo.Should().Be("TEXTO_CAMBIO");
        foreach (var revision in new[] { Revision(leido), null })
            (await FallaAsync(DescartarAsync(abogado, revision))).Should().Match<(int, string?, string?)>(x => x.Item1 == 409 && x.Item2 == "TEXTO_CAMBIO");

        var quedo = await api.EnDbAsync(db => db.TextosDpVersion.SingleAsync(v => v.TenantId == empresa, Ct));
        (quedo.Estado, ContenidoTextoJson.Leer(quedo.Contenido).Bloques["carta.despedida"]).Should().Be((EstadoTextoDp.Borrador, "De otra persona,"));
        Revision(await GuardarAsync(abogado, Datos(deOtra))).Should().Be(Revision(deOtra), "guardar sin cambios no obliga a los demás a actualizar");
    }

    [Fact(DisplayName = "Hay un solo borrador, aunque dos personas lo creen a la vez, y no se reemplaza por otro sin descartarlo")]
    public async Task Borrador_UnoSolo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, abogado) = await EmpresaConAbogadoAsync();
        var ids = (await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => BorradorAsync(abogado)))).Select(Id).Distinct().ToList();
        ids.Should().ContainSingle();
        (await api.EnDbAsync(db => db.TextosDpVersion.CountAsync(v => v.TenantId == empresa, Ct))).Should().Be(1);
        var flit = (await OkAsync(abogado.GetAsync(Raiz, Ct))).GetProperty("flit").GetProperty("id").GetGuid();
        (await FallaAsync(abogado.PostAsJsonAsync($"{Raiz}/borrador", new { desdeId = flit }, Ct))).Should().Match<(int, string?, string?)>(x => x.Item1 == 409 && x.Item2 == "HAY_BORRADOR");

        var revision = Revision(await BorradorAsync(abogado));
        (await DescartarAsync(abogado, revision)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await FallaAsync(DescartarAsync(abogado, revision))).Codigo.Should().Be("SIN_BORRADOR", "otra persona pudo aprobarlo: decir «descartado» sería falso");
        (await FallaAsync(abogado.PutAsJsonAsync($"{Raiz}/borrador", Datos(await OkAsync(abogado.GetAsync($"{Raiz}/versiones/{flit}", Ct))), Ct))).Codigo.Should().Be("SIN_BORRADOR");

        // Se puede volver a una versión anterior: se copia en un borrador nuevo.
        var primera = await AprobarOtraAsync(abogado, "Primera,");
        await AprobarOtraAsync(abogado, "Segunda,");
        var copia = await BorradorAsync(abogado, desde: primera);
        copia.GetProperty("bloques").EnumerateArray().Single(b => b.GetProperty("clave").GetString() == "carta.despedida").GetProperty("texto").GetString().Should().Be("Primera,");
        copia.GetProperty("version").GetProperty("numero").GetInt32().Should().Be(3);
    }

    [Fact(DisplayName = "El texto de otra empresa no existe para esta, ni un borrador ajeno para el SuperAdmin")]
    public async Task Ajeno_404()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, abogado) = await EmpresaConAbogadoAsync();
        var (_, otro) = await EmpresaConAbogadoAsync();
        var aprobada = await AprobarOtraAsync(abogado, "Aprobada,");
        var borrador = Id(await BorradorAsync(abogado));
        var deFlit = Id(await BorradorAsync(Super, "?alcance=flit"));
        try
        {
            string[] rutas = ["", "/vista-previa.pdf", "/vista-previa.pdf?formato=insistencia", "/vista-previa-correo"];
            foreach (var ruta in rutas)
            {
                foreach (var id in new[] { aprobada, borrador, deFlit })
                    (await otro.GetAsync($"{Raiz}/versiones/{id}{ruta}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, $"{ruta} de {id}");
                (await Super.GetAsync($"{Raiz}/versiones/{borrador}{ruta}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, "el abogado todavía no lo aprueba");
                (await Super.GetAsync($"{Raiz}/versiones/{aprobada}{ruta}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
                (await abogado.GetAsync($"{Raiz}/versiones/{borrador}{ruta}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
            }

            foreach (var id in new[] { aprobada, borrador, deFlit })
                (await FallaAsync(otro.PostAsJsonAsync($"{Raiz}/borrador", new { desdeId = id }, Ct))).Status.Should().Be(404);
            (await FallaAsync(DescartarAsync(otro, "1"))).Codigo.Should().Be("SIN_BORRADOR");
            (await api.EnDbAsync(db => db.TextosDpVersion.CountAsync(v => v.TenantId == empresa, Ct))).Should().Be(2, "nadie más toca lo de esta empresa");
            (await FallaAsync(otro.GetAsync($"{Raiz}?empresa={empresa}", Ct))).Should().Match<(int, string?, string?)>(x => x.Item1 == 403 && x.Item2 == "OTRA_EMPRESA");

            var visto = await OkAsync(Super.GetAsync($"{Raiz}?empresa={empresa}", Ct));
            (visto.GetProperty("vigente").GetProperty("id").GetGuid(), visto.GetProperty("borrador").ValueKind, visto.GetProperty("puedeAprobar").GetBoolean()).Should().Be((aprobada, JsonValueKind.Null, false));
        }
        finally
        {
            (await DescartarAsync(Super, Revision(await BorradorAsync(Super, "?alcance=flit")), "&alcance=flit")).EnsureSuccessStatusCode();
        }
    }

    [Fact(DisplayName = "El texto de FLIT solo lo toca el SuperAdmin; el de la empresa, quien tiene el permiso, y nunca el SuperAdmin")]
    public async Task Permisos_QuienEdita()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, abogado) = await EmpresaConAbogadoAsync();
        var lector = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpGenerar]));
        var datos = Datos(await BorradorAsync(abogado));
        IEnumerable<(string Ruta, Func<HttpClient, string, Task<HttpResponseMessage>> Llamar)> escrituras =
        [
            ("crear", (c, q) => c.PostAsJsonAsync($"{Raiz}/borrador{q}", new { }, Ct)), ("guardar", (c, q) => c.PutAsJsonAsync($"{Raiz}/borrador{q}", datos, Ct)),
            ("descartar", (c, q) => c.DeleteAsync($"{Raiz}/borrador{q}", Ct)), ("aprobar", (c, q) => c.PostAsJsonAsync($"{Raiz}/borrador/aprobar{q}", new { nota = "x", revision = "1" }, Ct)),
        ];
        foreach (var (ruta, llamar) in escrituras)
        {
            (await llamar(abogado, "?alcance=flit")).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{ruta}: el de FLIT no es suyo");
            (await llamar(lector, "")).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{ruta}: no tiene el permiso");
            (await llamar(Super, "")).StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{ruta}: el SuperAdmin no opera por una empresa");
        }

        (await abogado.GetAsync($"{Raiz}?alcance=flit", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await lector.PostAsync($"{Raiz}/usar-flit", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await FallaAsync(abogado.GetAsync($"{Raiz}?alcance=otro", Ct))).Codigo.Should().Be("ALCANCE_INVALIDO");
        (await OkAsync(lector.GetAsync(Raiz, Ct))).GetProperty("puedeAprobar").GetBoolean().Should().BeFalse();
        (await OkAsync(abogado.GetAsync(Raiz, Ct))).GetProperty("puedeAprobar").GetBoolean().Should().BeTrue();
    }

    [Fact(DisplayName = "Cuando FLIT aprueba uno nuevo, la empresa con texto propio se entera, sigue con el suyo y puede volver al de FLIT")]
    public async Task FlitMejora_YVolverAlDeFlit()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, abogado) = await EmpresaConAbogadoAsync();
        (await FallaAsync(abogado.PostAsync($"{Raiz}/usar-flit", null, Ct))).Should().Match<(int, string?, string?)>(x => x.Item1 == 409 && x.Item2 == "YA_USA_FLIT");
        var propia = await AprobarOtraAsync(abogado, "La mía,");
        var nueva = await AprobarOtraAsync(Super, "Atentamente,\u00a0 FLIT", "?alcance=flit");
        try
        {
            var estado = await OkAsync(abogado.GetAsync(Raiz, Ct));
            (estado.GetProperty("vigente").GetProperty("id").GetGuid(), estado.GetProperty("flitMejoro").GetBoolean(), estado.GetProperty("flit").GetProperty("id").GetGuid()).Should().Be((propia, true, nueva));
            (await api.EnDbAsync(db => db.TextosDpVersion.CountAsync(v => v.TenantId == null && v.Estado == EstadoTextoDp.Aprobada, Ct))).Should().Be(1);

            // Quien revisa el nuevo de FLIT y aprueba deja de ver el aviso, aunque conserve su redacción.
            await AprobarOtraAsync(abogado, "La mía otra vez,");
            (await OkAsync(abogado.GetAsync(Raiz, Ct))).GetProperty("flitMejoro").GetBoolean().Should().BeFalse();

            var vuelta = await OkAsync(abogado.PostAsync($"{Raiz}/usar-flit", null, Ct));
            (vuelta.GetProperty("vigente").GetProperty("id").GetGuid(), vuelta.GetProperty("vigente").GetProperty("esDeFlit").GetBoolean()).Should().Be((nueva, true));
            (await ConTextosAsync(t => t.VigenteAsync(empresa, Ct)))!.VersionId.Should().Be(nueva);
        }
        finally
        {
            await DejarFlitComoNacioAsync();
        }
    }

    [Fact(DisplayName = "Sin un texto aprobado de FLIT no se deja el propio ni se parte de la nada, y el de FLIT se puede volver a empezar")]
    public async Task SinTextoDeFlit()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, abogado) = await EmpresaConAbogadoAsync();
        var (_, nueva) = await EmpresaConAbogadoAsync();
        await AprobarOtraAsync(abogado, "La mía,");
        await api.EnDbAsync(db => db.TextosDpVersion.Where(v => v.TenantId == null).ExecuteUpdateAsync(u => u.SetProperty(v => v.Estado, EstadoTextoDp.Retirada), Ct));
        try
        {
            (await FallaAsync(abogado.PostAsync($"{Raiz}/usar-flit", null, Ct))).Codigo.Should().Be("SIN_TEXTO_FLIT");
            (await FallaAsync(nueva.PostAsJsonAsync($"{Raiz}/borrador", new { }, Ct))).Should().Match<(int, string?, string?)>(x => x.Item1 == 409 && x.Item2 == "SIN_TEXTO_BASE");
            (await OkAsync(nueva.GetAsync(Raiz, Ct))).GetProperty("vigente").ValueKind.Should().Be(JsonValueKind.Null);
            await OkAsync(AprobarAsync(Super, Revision(await BorradorAsync(Super, "?alcance=flit")), alcance: "?alcance=flit"));
            (await OkAsync(nueva.GetAsync(Raiz, Ct))).GetProperty("vigente").GetProperty("esDeFlit").GetBoolean().Should().BeTrue();
        }
        finally
        {
            await DejarFlitComoNacioAsync();
        }
    }

    [Fact(DisplayName = "No se aprueba un texto incompleto ni sin nota: dice qué falta y sigue en borrador")]
    public async Task Aprobar_LoIncompleto_422()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, abogado) = await EmpresaConAbogadoAsync();
        var v = await GuardarAsync(abogado, Datos(await BorradorAsync(abogado), new Dictionary<string, string>
        {
            ["carta.despedida"] = " ", ["carta.referencia"] = "Hola {{empresa.inventada}}", ["carta.apertura"] = "{{#si representante.nombre}}De {{representante.nombre}}{{/si}}",
        }));

        (await FallaAsync(AprobarAsync(abogado, Revision(v), " "))).Should().Match<(int, string?, string?)>(x => x.Item1 == 422 && x.Item2 == "NOTA_REQUERIDA");
        var falla = await FallaAsync(AprobarAsync(abogado, Revision(v)));
        (falla.Status, falla.Codigo).Should().Be((422, "TEXTO_POR_CORREGIR"));
        falla.Mensaje.Should().Contain("«Despedida» (Carta) está vacío").And.Contain("empresa.inventada");
        var problemas = (await (await AprobarAsync(abogado, Revision(v))).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("problemas").EnumerateArray().Select(p => p.GetString()).ToList();
        problemas.Should().HaveCountGreaterThan(1).And.ContainSingle(p => p!.Contains("«Despedida» (Carta) está vacío")).And.ContainSingle(p => p!.Contains("empresa.inventada"), "la pantalla los muestra en lista");
        var bloques = v.GetProperty("bloques").EnumerateArray().ToDictionary(b => b.GetProperty("clave").GetString()!, b => (b.GetProperty("opcional").GetBoolean(), b.GetProperty("porRenglon").GetBoolean()));
        bloques["insistencia.advertencia"].Item1.Should().BeTrue();
        (bloques["carta.despedida"], bloques["carta.hechos"]).Should().Be(((false, false), (false, true)));
        v = await GuardarAsync(abogado, Datos(v, new Dictionary<string, string> { ["carta.despedida"] = "Atentamente,", ["carta.referencia"] = "Hola {{empresa.nombre}}" }));
        (await FallaAsync(AprobarAsync(abogado, Revision(v)))).Mensaje.Should().Contain("«Presentación» (Carta) queda vacío en algunas cartas");
        (await FallaAsync(abogado.PutAsJsonAsync($"{Raiz}/borrador", new { contenido = new { argumentos = Array.Empty<object>(), bloques = new { } }, nota = (string?)null, revision = Revision(v) }, Ct))).Codigo.Should().Be("TEXTO_INVALIDO");
        (await FallaAsync(abogado.PutAsJsonAsync($"{Raiz}/borrador", new { contenido = (object?)null, nota = (string?)null, revision = Revision(v) }, Ct))).Status.Should().BeOneOf(400, 422);

        (await api.EnDbAsync(db => db.TextosDpVersion.SingleAsync(x => x.TenantId == empresa, Ct))).Estado.Should().Be(EstadoTextoDp.Borrador);
    }

    [Fact(DisplayName = "La vista previa muestra el borrador con datos inventados y la marca de agua, solo con lo encendido")]
    public async Task VistaPrevia_DelBorrador()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, abogado) = await EmpresaConAbogadoAsync();
        var v = await GuardarAsync(abogado, Datos(await BorradorAsync(abogado), new Dictionary<string, string> { ["carta.despedida"] = "Con aprecio de prueba,", ["insistencia.despedida"] = "Insisto de prueba,", ["insistencia.advertencia"] = "" }, "ABCDEFHIJ"));
        async Task<string> PdfAsync(string formato) => string.Join('\n', CartasDpTextoTests.Hojas(await abogado.GetByteArrayAsync($"{Raiz}/versiones/{Id(v)}/vista-previa.pdf?formato={formato}", Ct)));

        var carta = await PdfAsync("carta");
        carta.Should().Contain("PREVIA").And.Contain("Con aprecio de prueba,").And.Contain("Gestora de prueba").And.Contain("Secretaría de Movilidad de ejemplo").And.NotContain("{{");
        (await PdfAsync("insistencia")).Should().Contain("PREVIA").And.Contain("Insisto de prueba,").And.NotContain("De persistir la falta de respuesta");
        var correo = await OkAsync(abogado.GetAsync($"{Raiz}/versiones/{Id(v)}/vista-previa-correo?formato=insistencia", Ct));
        correo.GetProperty("asunto").GetString().Should().StartWith("Insistencia IDP-XXXXXXXXXXXX-XXX");
        correo.GetProperty("html").GetString().Should().Contain("Gestora de prueba");
        (await FallaAsync(abogado.GetAsync($"{Raiz}/versiones/{Id(v)}/vista-previa.pdf?formato=word", Ct))).Codigo.Should().Be("FORMATO_INVALIDO");

        var flit = (await OkAsync(abogado.GetAsync(Raiz, Ct))).GetProperty("flit").GetProperty("id").GetGuid();
        (await Super.GetAsync($"{Raiz}/versiones/{flit}/vista-previa-correo", Ct)).StatusCode.Should().Be(HttpStatusCode.OK, "FLIT ve el suyo sin empresa");
        await GuardarAsync(abogado, Datos(v, apagadas: "ABCDEFGHIJ"));
        (await FallaAsync(abogado.GetAsync($"{Raiz}/versiones/{Id(v)}/vista-previa.pdf", Ct))).Codigo.Should().Be("SIN_ARGUMENTOS");
    }

    private Task<int> DejarFlitComoNacioAsync() => api.EnDbAsync(async db =>
    {
        await db.TextosDpVersion.Where(v => v.BasadaEnId != null).ExecuteUpdateAsync(u => u.SetProperty(v => v.BasadaEnId, (Guid?)null), Ct);
        await db.TextosDpVersion.Where(v => v.TenantId == null && v.NumeroVersion > 1).ExecuteDeleteAsync(Ct);
        return await db.TextosDpVersion.Where(v => v.TenantId == null).ExecuteUpdateAsync(u => u.SetProperty(v => v.Estado, EstadoTextoDp.Aprobada).SetProperty(v => v.RetiradaEn, (DateTimeOffset?)null).SetProperty(v => v.Contenido, TextosDpSemilla.Contenido().AJson()), Ct);
    });
}

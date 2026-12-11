using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (D2) — <c>/configuracion/contactos</c>: listar, crear, actualizar y borrar contactos de liquidación; cobertura por
/// departamento (propio, general o sin configuración); 409 <c>DEPARTAMENTO_YA_CONFIGURADO</c> con la lista de departamentos;
/// 422 sin datos; 403 sin <c>impuestos.configuracion.editar</c>.
/// </summary>
/// <example>
/// <code>
/// using var r = await CrearAsync(api, empresa, new { nombre = "General", aplicaTodos = true, departamentos = Array.Empty&lt;string&gt;(), correo = "g@empresa.test" }, ct);
/// </code>
/// </example>
public sealed class ContactosEndpointsTests
{
    private const string Ruta = "/api/v1/impuestos/configuracion/contactos";
    private static readonly string[] Editor = [Permisos.ConfiguracionVer, Permisos.ConfiguracionEditar];
    private static readonly string[] Ninguno = [];
    private static readonly string[] D05 = ["05"];
    private static readonly string[] D25 = ["25"];
    private static readonly string[] D0525 = ["05", "25"];

    [Fact]
    public async Task D2_cobertura_con_contacto_propio_y_general()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        (await CrearAsync(api, empresa, new { nombre = "General", aplicaTodos = true, departamentos = Ninguno, correo = "general@empresa.test" }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await CrearAsync(api, empresa, new { nombre = "Sede Antioquia", aplicaTodos = false, departamentos = D05, telefono = "6041234567" }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        using var json = await LeerAsync(api, empresa, Ruta + "/cobertura", ct);

        var departamentos = json.RootElement.GetProperty("departamentos").EnumerateArray().ToList();
        departamentos.Should().NotBeEmpty();
        var antioquia = departamentos.Single(d => d.GetProperty("departamento").GetProperty("codigo").GetString() == "05");
        antioquia.GetProperty("fuente").GetString().Should().Be("PROPIO");
        antioquia.GetProperty("contacto").GetProperty("nombre").GetString().Should().Be("Sede Antioquia");
        departamentos.Where(d => d.GetProperty("departamento").GetProperty("codigo").GetString() != "05")
            .Should().OnlyContain(d => d.GetProperty("fuente").GetString() == "GENERAL" && d.GetProperty("contacto").GetProperty("nombre").GetString() == "General");
        json.RootElement.GetProperty("conContacto").GetInt32().Should().Be(departamentos.Count);
        json.RootElement.GetProperty("usanGeneral").GetInt32().Should().Be(departamentos.Count - 1);
        json.RootElement.GetProperty("sinConfiguracion").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task D2_departamento_repetido_responde_409_con_la_lista()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        (await CrearAsync(api, empresa, new { nombre = "Sede Norte", aplicaTodos = false, departamentos = D05, correo = "n@empresa.test" }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        using var r = await CrearAsync(api, empresa, new { nombre = "Sede Centro", aplicaTodos = false, departamentos = D0525, correo = "c@empresa.test" }, ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("code").GetString().Should().Be("DEPARTAMENTO_YA_CONFIGURADO");
        json.RootElement.GetProperty("error").GetString().Should().Be("Uno o más departamentos ya tienen un contacto configurado.");
        json.RootElement.GetProperty("departamentos").EnumerateArray().Select(d => d.GetString()).Should().Equal("05");
    }

    [Fact]
    public async Task D2_solo_con_ver_no_puede_crear()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: [Permisos.ConfiguracionVer]))
            .PostAsJsonAsync(Ruta, new { nombre = "General", aplicaTodos = true, departamentos = Ninguno, correo = "g@empresa.test" }, ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task D2_listar_actualizar_borrar_y_validar_datos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        using var creado = await CrearAsync(api, empresa, new { nombre = "Costa", aplicaTodos = false, departamentos = D05, direccion = "CL 1 2 3", municipioCodigo = "05001" }, ct);
        var id = JsonDocument.Parse(await creado.Content.ReadAsStringAsync(ct)).RootElement.GetProperty("id").GetGuid();
        var cliente = api.Cliente(api.Token(empresa: empresa, permisos: Editor));

        using var sinDatos = await CrearAsync(api, empresa, new { nombre = "Vacío", aplicaTodos = false, departamentos = D25 }, ct);
        using var actualizado = await cliente.PutAsJsonAsync($"{Ruta}/{id}", new { nombre = "Costa Norte", aplicaTodos = false, departamentos = D0525, correo = "costa@empresa.test" }, ct);
        using var lista = await LeerAsync(api, empresa, Ruta, ct);
        using var borrado = await cliente.DeleteAsync($"{Ruta}/{id}", ct);
        using var otraVez = await cliente.DeleteAsync($"{Ruta}/{id}", ct);

        sinDatos.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await sinDatos.Content.ReadAsStringAsync(ct)).Should().Contain("CONTACTO_SIN_DATOS");
        actualizado.StatusCode.Should().Be(HttpStatusCode.OK, await actualizado.Content.ReadAsStringAsync(ct));
        var item = lista.RootElement.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("nombre").GetString().Should().Be("Costa Norte");
        item.GetProperty("correo").GetString().Should().Be("costa@empresa.test");
        item.GetProperty("direccion").ValueKind.Should().Be(JsonValueKind.Null, "el PUT reemplaza el contacto completo");
        item.GetProperty("departamentos").EnumerateArray().Select(d => d.GetString()).Should().Equal("05", "25");
        borrado.StatusCode.Should().Be(HttpStatusCode.NoContent);
        otraVez.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static Task<HttpResponseMessage> CrearAsync(ApiDePrueba api, Guid empresa, object cuerpo, CancellationToken ct) =>
        api.Cliente(api.Token(empresa: empresa, permisos: Editor)).PostAsJsonAsync(Ruta, cuerpo, ct);

    private static async Task<JsonDocument> LeerAsync(ApiDePrueba api, Guid empresa, string ruta, CancellationToken ct)
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Editor)).GetAsync(ruta, ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        return JsonDocument.Parse(texto);
    }
}

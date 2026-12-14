using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Tests.Api;
using Flit.Impuestos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Xunit;

namespace Flit.Diagnostico.Tests.Configuracion;

/// <summary>
/// HU #14959 (D8, D8=a) — BFF de los contactos de liquidación del impuesto en Diagnóstico: <c>/configuracion/contactos-impuesto</c>,
/// <c>/{id}</c> y <c>/cobertura</c>, con la forma que consume <c>frontend-diagnostico/lib/contactosImpuesto.ts</c> (camelCase, lista
/// como arreglo). Lee y escribe en core-impuestos por gRPC (doble <see cref="ImpuestosContactosFalso"/>) con la compañía del token en
/// <c>x-flit-tenant-id</c>: nunca la de <c>?empresa</c>. Ver con <c>diagnostico.configuracion.ver</c>; crear, editar y borrar con
/// <c>diagnostico.configuracion.editar</c> (403 sin llamar al rpc). <c>ALREADY_EXISTS</c> pasa a 409 con <c>departamentos</c>;
/// core-impuestos caído o sin dirección, 503 <c>IMPUESTOS_NO_DISPONIBLE</c>.
/// </summary>
/// <example>
/// <code>
/// dotnet test services/core-diagnostico/tests/Flit.Diagnostico.Tests --no-build --filter FullyQualifiedName~ConfiguracionContactosBffTests
/// </code>
/// </example>
public sealed class ConfiguracionContactosBffTests
{
    private const string Ruta = Program.Prefijo + "/configuracion/contactos-impuesto";
    private static readonly string[] Ver = [Permisos.ConfiguracionVer];
    private static readonly string[] Editar = [Permisos.ConfiguracionVer, Permisos.ConfiguracionEditar];
    private static readonly string[] D05 = ["05"];
    private static readonly string[] D0525 = ["05", "25"];

    // D8 — la lista y la cobertura salen de core-impuestos con la compañía del token y la forma del módulo del FE.
    [Fact]
    public async Task D8_lista_y_cobertura_con_la_forma_del_FE_y_la_compania_del_token()
    {
        var falso = new ImpuestosContactosFalso();
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        var general = ImpuestosContactosFalso.Contacto("General", aplicaTodos: true, correo: "general@empresa.test");
        var sede = ImpuestosContactosFalso.Contacto("Sede Antioquia", departamentos: ["05"]);
        sede.Telefono = "4123456";
        falso.PorEmpresa[empresa.ToString()] = [general, sede];
        using var cliente = api.Cliente(api.Token(empresa: empresa, permisos: Ver));

        var lista = await cliente.GetAsync($"{Ruta}?empresa={Guid.NewGuid()}", ct);
        var cuerpo = await lista.Content.ReadAsStringAsync(ct);
        lista.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        using var json = JsonDocument.Parse(cuerpo);
        json.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        var primero = json.RootElement[0];
        primero.EnumerateObject().Select(p => p.Name).Should().Equal("id", "nombre", "aplicaTodos", "departamentos", "direccion", "correo", "telefono", "departamentoDireccion", "celular");
        (primero.GetProperty("id").GetString(), primero.GetProperty("nombre").GetString(), primero.GetProperty("aplicaTodos").GetBoolean())
            .Should().Be((general.Id, "General", true));
        primero.GetProperty("correo").GetString().Should().Be("general@empresa.test");
        primero.GetProperty("direccion").ValueKind.Should().Be(JsonValueKind.Null, "un dato vacío en el rpc es null para el FE");
        json.RootElement[1].GetProperty("departamentos").EnumerateArray().Select(d => d.GetString()).Should().Equal("05");
        json.RootElement[1].GetProperty("telefono").GetString().Should().Be("4123456");

        var cobertura = await cliente.GetAsync(Ruta + "/cobertura", ct);
        var textoCobertura = await cobertura.Content.ReadAsStringAsync(ct);
        cobertura.StatusCode.Should().Be(HttpStatusCode.OK, textoCobertura);
        using var c = JsonDocument.Parse(textoCobertura);
        (c.RootElement.GetProperty("totalDepartamentos").GetInt32(), c.RootElement.GetProperty("conContacto").GetInt32(), c.RootElement.GetProperty("usanGeneral").GetInt32())
            .Should().Be((2, 2, 1));
        var antioquia = c.RootElement.GetProperty("departamentos")[0];
        antioquia.EnumerateObject().Select(p => p.Name).Should().Equal("codigo", "nombre", "contactoId", "contactoNombre");
        (antioquia.GetProperty("codigo").GetString(), antioquia.GetProperty("nombre").GetString(), antioquia.GetProperty("contactoId").GetString(), antioquia.GetProperty("contactoNombre").GetString())
            .Should().Be(("05", "Antioquia", sede.Id, "Sede Antioquia"));

        falso.Llamadas.Should().HaveCount(2).And.OnlyContain(l => l.Empresa == empresa.ToString(), "la compañía sale del token, no de ?empresa");
    }

    // D8 — sin contactos la cobertura trae contactoId y contactoNombre en null.
    [Fact]
    public async Task D8_cobertura_sin_configuracion_trae_contacto_null()
    {
        var falso = new ImpuestosContactosFalso();
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;

        using var c = JsonDocument.Parse(await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Ver)).GetStringAsync(Ruta + "/cobertura", ct));

        c.RootElement.GetProperty("conContacto").GetInt32().Should().Be(0);
        c.RootElement.GetProperty("departamentos").EnumerateArray()
            .Should().OnlyContain(d => d.GetProperty("contactoId").ValueKind == JsonValueKind.Null && d.GetProperty("contactoNombre").ValueKind == JsonValueKind.Null);
    }

    // D8 «guardar por gRPC» — crear (201), actualizar (200) y borrar (204) pasan la entrada del FE al rpc con la compañía del token.
    [Fact]
    public async Task D8_crear_actualizar_y_borrar_llaman_al_rpc_con_la_entrada_del_FE()
    {
        var falso = new ImpuestosContactosFalso();
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        using var cliente = api.Cliente(api.Token(empresa: empresa, permisos: Editar));

        var creado = await cliente.PostAsJsonAsync(Ruta,
            new { nombre = "Costa", aplicaTodos = false, departamentos = D05, direccion = "CL 1 2 3", correo = "costa@empresa.test", telefono = (string?)null }, ct);
        var textoCreado = await creado.Content.ReadAsStringAsync(ct);
        creado.StatusCode.Should().Be(HttpStatusCode.Created, textoCreado);
        var id = JsonElement.Parse(textoCreado).GetProperty("id").GetString()!;
        var guardar = (GuardarContactoLiquidacionRequest)falso.Llamadas.Single().Pedido;
        (guardar.ContactoId, guardar.Nombre, guardar.AplicaTodos, guardar.Direccion, guardar.Correo, guardar.Telefono)
            .Should().Be((string.Empty, "Costa", false, "CL 1 2 3", "costa@empresa.test", string.Empty));
        guardar.Departamentos.Should().Equal("05");
        guardar.Actor.Should().NotBeEmpty("actualizado_por lleva quién guardó");
        falso.Llamadas.Single().Empresa.Should().Be(empresa.ToString());

        var editado = await cliente.PutAsJsonAsync($"{Ruta}/{id}",
            new { nombre = "Costa", aplicaTodos = true, departamentos = Array.Empty<string>(), direccion = (string?)null, correo = (string?)null, telefono = "6051234567" }, ct);
        var textoEditado = await editado.Content.ReadAsStringAsync(ct);
        editado.StatusCode.Should().Be(HttpStatusCode.OK, textoEditado);
        JsonElement.Parse(textoEditado).GetProperty("aplicaTodos").GetBoolean().Should().BeTrue();
        ((GuardarContactoLiquidacionRequest)falso.Llamadas.Last().Pedido).ContactoId.Should().Be(id);

        (await cliente.DeleteAsync($"{Ruta}/{id}", ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        ((EliminarContactoLiquidacionRequest)falso.Llamadas.Last().Pedido).ContactoId.Should().Be(id);
        falso.PorEmpresa[empresa.ToString()].Should().BeEmpty();
    }

    // D8 «conflicto» — ALREADY_EXISTS DEPARTAMENTO_YA_CONFIGURADO responde 409 con code y la lista de departamentos.
    [Fact]
    public async Task D8_already_exists_responde_409_con_los_departamentos()
    {
        var falso = new ImpuestosContactosFalso
        {
            Falla = ImpuestosContactosFalso.Rechazo(StatusCode.AlreadyExists, "DEPARTAMENTO_YA_CONFIGURADO", ("departamentos", "05,25")),
        };
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;

        var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Editar)).PostAsJsonAsync(Ruta,
            new { nombre = "Sede Centro", aplicaTodos = false, departamentos = D0525, correo = "centro@empresa.test" }, ct);

        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.Conflict, texto);
        using var json = JsonDocument.Parse(texto);
        json.RootElement.GetProperty("code").GetString().Should().Be("DEPARTAMENTO_YA_CONFIGURADO");
        json.RootElement.GetProperty("error").GetString().Should().NotContain("interno", "el mensaje de core-impuestos no se reenvía");
        json.RootElement.GetProperty("departamentos").EnumerateArray().Select(d => d.GetString()).Should().Equal("05", "25");
    }

    // D8 — una regla de validación de core-impuestos (INVALID_ARGUMENT) es 422 con su code y su campo; NOT_FOUND es 404.
    [Fact]
    public async Task D8_reglas_de_core_impuestos_pasan_con_su_code()
    {
        var falso = new ImpuestosContactosFalso
        {
            Falla = ImpuestosContactosFalso.Rechazo(StatusCode.InvalidArgument, "TELEFONO_INVALIDO", ("campo", "telefono")),
        };
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;
        using var cliente = api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Editar));

        var invalido = await cliente.PostAsJsonAsync(Ruta, new { nombre = "X", aplicaTodos = true, departamentos = Array.Empty<string>(), telefono = "12" }, ct);
        invalido.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using (var json = JsonDocument.Parse(await invalido.Content.ReadAsStringAsync(ct)))
            (json.RootElement.GetProperty("code").GetString(), json.RootElement.GetProperty("campo").GetString()).Should().Be(("TELEFONO_INVALIDO", "telefono"));

        falso.Falla = ImpuestosContactosFalso.Rechazo(StatusCode.NotFound, "CONTACTO_NO_ENCONTRADO");
        var ausente = await cliente.DeleteAsync($"{Ruta}/{Guid.NewGuid()}", ct);
        ausente.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ausente.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("CONTACTO_NO_ENCONTRADO");
    }

    // Departamento de la dirección y celular (1.12.0) — ida y vuelta: el FE los manda, el BFF los pasa al rpc y los devuelve; vacíos en
    // el rpc son null para el FE.
    [Fact]
    public async Task D8_departamento_de_la_direccion_y_celular_van_y_vuelven()
    {
        var falso = new ImpuestosContactosFalso();
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        using var cliente = api.Cliente(api.Token(empresa: empresa, permisos: Editar));

        var creado = await cliente.PostAsJsonAsync(Ruta,
            new { nombre = "Costa", aplicaTodos = false, departamentos = D05, direccion = "CL 1 2 3", departamentoDireccion = "05", telefono = "4123456", celular = "3001234567" }, ct);
        var texto = await creado.Content.ReadAsStringAsync(ct);
        creado.StatusCode.Should().Be(HttpStatusCode.Created, texto);
        var guardar = (GuardarContactoLiquidacionRequest)falso.Llamadas.Single().Pedido;
        (guardar.DepartamentoDireccion, guardar.Celular, guardar.Telefono).Should().Be(("05", "3001234567", "4123456"));
        var respuesta = JsonElement.Parse(texto);
        (respuesta.GetProperty("departamentoDireccion").GetString(), respuesta.GetProperty("celular").GetString()).Should().Be(("05", "3001234567"));

        var id = respuesta.GetProperty("id").GetString()!;
        var editado = await cliente.PutAsJsonAsync($"{Ruta}/{id}",
            new { nombre = "Costa", aplicaTodos = true, departamentos = Array.Empty<string>(), correo = "costa@empresa.test", departamentoDireccion = (string?)null, celular = (string?)null }, ct);
        var textoEditado = await editado.Content.ReadAsStringAsync(ct);
        editado.StatusCode.Should().Be(HttpStatusCode.OK, textoEditado);
        var ultimo = (GuardarContactoLiquidacionRequest)falso.Llamadas.Last().Pedido;
        (ultimo.DepartamentoDireccion, ultimo.Celular).Should().Be((string.Empty, string.Empty), "null del FE es vacío en el rpc");
        var json = JsonElement.Parse(textoEditado);
        json.GetProperty("departamentoDireccion").ValueKind.Should().Be(JsonValueKind.Null);
        json.GetProperty("celular").ValueKind.Should().Be(JsonValueKind.Null);

        using var lectura = JsonDocument.Parse(await api.Cliente(api.Token(empresa: empresa, permisos: Ver)).GetStringAsync(Ruta, ct));
        lectura.RootElement[0].GetProperty("departamentoDireccion").ValueKind.Should().Be(JsonValueKind.Null);
    }

    // 1.12.0 — CELULAR_INVALIDO (campo celular), TELEFONO_INVALIDO (campo telefono) y VALOR_INVALIDO de departamentoDireccion pasan
    // como 422 con su campo y el literal del BFF; CONTACTO_SIN_DATOS ya nombra el celular.
    [Theory]
    [InlineData("CELULAR_INVALIDO", "celular", "El celular debe tener máximo 10 dígitos.")]
    [InlineData("TELEFONO_INVALIDO", "telefono", "El teléfono debe tener 7 dígitos.")]
    [InlineData("VALOR_INVALIDO", "departamentoDireccion", "Un dato del contacto no es válido.")]
    [InlineData("CONTACTO_SIN_DATOS", "", "Escribe al menos una dirección, un correo, un teléfono o un celular.")]
    public async Task D8_reglas_del_celular_telefono_y_departamento_responden_422_con_campo_y_literal(string codigo, string campo, string literal)
    {
        var metadata = campo.Length > 0 ? new[] { ("campo", campo) } : [];
        var falso = new ImpuestosContactosFalso { Falla = ImpuestosContactosFalso.Rechazo(StatusCode.InvalidArgument, codigo, metadata) };
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;

        var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Editar)).PostAsJsonAsync(Ruta,
            new { nombre = "X", aplicaTodos = true, departamentos = Array.Empty<string>(), celular = "30012345678", departamentoDireccion = "99" }, ct);

        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, texto);
        using var json = JsonDocument.Parse(texto);
        json.RootElement.GetProperty("code").GetString().Should().Be(codigo);
        json.RootElement.GetProperty("error").GetString().Should().Be(literal);
        if (campo.Length > 0)
            json.RootElement.GetProperty("campo").GetString().Should().Be(campo);
    }

    // D8 «permisos» — sin diagnostico.configuracion.editar crear, editar y borrar son 403 y no se llama al rpc; sin ver, tampoco se lee.
    [Fact]
    public async Task D8_sin_permiso_403_y_no_se_llama_al_rpc()
    {
        var falso = new ImpuestosContactosFalso();
        await using var api = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        var ct = TestContext.Current.CancellationToken;
        var entrada = new { nombre = "General", aplicaTodos = true, departamentos = Array.Empty<string>(), correo = "g@empresa.test" };
        using var soloVer = api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Ver));
        using var sinNada = api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: [Permisos.DiagnosticosVer]));

        (await soloVer.PostAsJsonAsync(Ruta, entrada, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloVer.PutAsJsonAsync($"{Ruta}/{Guid.NewGuid()}", entrada, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await soloVer.DeleteAsync($"{Ruta}/{Guid.NewGuid()}", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinNada.GetAsync(Ruta, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await sinNada.GetAsync(Ruta + "/cobertura", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        falso.Llamadas.Should().BeEmpty("el 403 se decide antes de llamar a core-impuestos");
    }

    // D8 — core-impuestos caído (UNAVAILABLE) o sin dirección configurada: 503 IMPUESTOS_NO_DISPONIBLE, sin datos internos.
    [Fact]
    public async Task D8_core_impuestos_caido_o_sin_direccion_responde_503()
    {
        var falso = new ImpuestosContactosFalso { Falla = new RpcException(new Status(StatusCode.Unavailable, "conexión rehusada 10.0.0.7")) };
        await using var caido = await ApiDePrueba.SinBaseAsync(configurar: falso.Registrar);
        await using var sinDireccion = await ApiDePrueba.SinBaseAsync();
        var ct = TestContext.Current.CancellationToken;

        foreach (var api in new[] { caido, sinDireccion })
        {
            var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Ver)).GetAsync(Ruta, ct);
            var texto = await r.Content.ReadAsStringAsync(ct);
            r.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, texto);
            texto.Should().Contain("IMPUESTOS_NO_DISPONIBLE").And.NotContain("10.0.0.7");
        }
    }
}

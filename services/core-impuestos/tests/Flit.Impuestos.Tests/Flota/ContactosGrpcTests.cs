using Flit.Impuestos.Api.Grpc;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Grpc.V1;
using Flit.Impuestos.Tests.Ejecucion;
using Flit.Platform.Sdk.Grpc;
using FluentAssertions;
using Google.Rpc;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Status = Grpc.Core.Status;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (D4) — <c>ResolverContactoLiquidacion</c>: el contacto del departamento o el general de la compañía de la metadata,
/// también para una compañía que solo tiene Diagnóstico (sin configuración de Impuestos); sin contacto, <c>encontrado=false</c> sin
/// error; nunca el contacto de otra compañía. HU #14959 (D8) — administración por gRPC (<c>Listar</c>, <c>Guardar</c>,
/// <c>Eliminar</c> y <c>Cobertura</c>) con la lógica de D2: el contacto guardado queda en core-impuestos y la cobertura lo devuelve,
/// un departamento repetido es <c>ALREADY_EXISTS</c> con <c>DEPARTAMENTO_YA_CONFIGURADO</c> y la lista, y la compañía de la metadata
/// nunca ve ni borra los contactos de otra.
/// </summary>
/// <example>
/// <code>
/// var r = await servicio.ResolverContactoLiquidacion(new() { DepartamentoCodigo = "25" }, new ContextoFalso(empresa, ct));
/// </code>
/// </example>
public sealed class ContactosGrpcTests
{
    [Fact]
    public async Task D4_compania_solo_con_diagnostico_recibe_su_contacto_general()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var soloDiagnostico = Guid.NewGuid();
        await ContactosDepartamentoTests.SembrarContactoAsync(api, soloDiagnostico, "General", [], aplicaTodos: true, correo: "g@empresa.test", telefono: "6011234",
            celular: "3001112233", departamentoDireccion: "25", ct: ct);

        var r = (await Servicio(api).ResolverContactoLiquidacion(new ResolverContactoLiquidacionRequest { DepartamentoCodigo = "25" }, new ContextoFalso(soloDiagnostico, ct))).Contacto;

        r.Encontrado.Should().BeTrue();
        r.Nombre.Should().Be("General");
        r.Correo.Should().Be("g@empresa.test");
        r.Telefono.Should().Be("6011234");
        r.Celular.Should().Be("3001112233");
        (r.DepartamentoCodigo, r.DepartamentoNombre).Should().Be(("25", "CUNDINAMARCA"), "el nombre va en mayúsculas para OwnerAddressDepartment");
        r.Direccion.Should().BeEmpty();
        Guid.Parse(r.ContactoId).Should().NotBeEmpty();
    }

    [Fact]
    public async Task D4_sin_contactos_responde_encontrado_false_y_nunca_el_de_otra_compania()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var companiaB = Guid.NewGuid();
        await ContactosDepartamentoTests.SembrarContactoAsync(api, companiaB, "General B", [], aplicaTodos: true, correo: "b@empresa.test", ct: ct);

        var r = (await Servicio(api).ResolverContactoLiquidacion(new ResolverContactoLiquidacionRequest { DepartamentoCodigo = "25" }, new ContextoFalso(Guid.NewGuid(), ct))).Contacto;

        r.Encontrado.Should().BeFalse();
        r.Nombre.Should().BeEmpty();
        r.Correo.Should().BeEmpty();
    }

    // D8 «guardar por gRPC»: una compañía que solo tiene Diagnóstico (sin configuración ni aprovisionamiento de Impuestos) guarda
    // «Costa» para Antioquia; queda en core-impuestos, Listar lo trae con sus datos y la cobertura lo devuelve como PROPIO.
    [Fact]
    public async Task D8_guardar_por_grpc_en_compania_solo_con_diagnostico_queda_y_la_cobertura_lo_devuelve()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await EntornoEjecucion.SembrarCatalogosAsync(api, ct);
        var soloDiagnostico = Guid.NewGuid();
        var servicio = Servicio(api);

        var guardado = (await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Costa", Departamentos = { "05" }, Correo = "costa@empresa.test", Actor = "Ana Diagnóstico" },
            new ContextoFalso(soloDiagnostico, ct))).Contacto;

        Guid.Parse(guardado.Id).Should().NotBeEmpty();
        guardado.Nombre.Should().Be("Costa");
        guardado.Departamentos.Should().Equal("05");
        guardado.Correo.Should().Be("costa@empresa.test");
        guardado.Telefono.Should().BeEmpty();
        guardado.ActualizadoPor.Should().Be("Ana Diagnóstico");
        var lista = await servicio.ListarContactosLiquidacion(new ListarContactosLiquidacionRequest(), new ContextoFalso(soloDiagnostico, ct));
        lista.Contactos.Should().ContainSingle().Which.Id.Should().Be(guardado.Id);
        var cobertura = await servicio.CoberturaContactosLiquidacion(new CoberturaContactosLiquidacionRequest(), new ContextoFalso(soloDiagnostico, ct));
        var antioquia = cobertura.Departamentos.Single(d => d.Codigo == "05");
        (antioquia.Fuente, antioquia.ContactoNombre, antioquia.ContactoId, antioquia.Nombre).Should().Be(("PROPIO", "Costa", guardado.Id, "Antioquia"));
        cobertura.Departamentos.Where(d => d.Codigo != "05").Should().OnlyContain(d => d.Fuente == "SIN_CONFIGURACION" && d.ContactoId == string.Empty);
        (cobertura.Habilitados, cobertura.ConContacto, cobertura.UsanGeneral).Should().Be((cobertura.Departamentos.Count, 1, 0));

        var editado = (await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { ContactoId = guardado.Id, Nombre = "Costa", AplicaTodos = true, Telefono = "6051234", Celular = "3105551234", DepartamentoDireccion = "13" },
            new ContextoFalso(soloDiagnostico, ct))).Contacto;
        (editado.Id, editado.AplicaTodos, editado.Correo, editado.Telefono).Should().Be((guardado.Id, true, string.Empty, "6051234"));
        (editado.Celular, editado.DepartamentoDireccion).Should().Be(("3105551234", "13"));
        await servicio.EliminarContactoLiquidacion(new EliminarContactoLiquidacionRequest { ContactoId = guardado.Id }, new ContextoFalso(soloDiagnostico, ct));
        (await servicio.ListarContactosLiquidacion(new ListarContactosLiquidacionRequest(), new ContextoFalso(soloDiagnostico, ct))).Contactos.Should().BeEmpty();
    }

    // D8 «conflicto»: un departamento ya usado responde ALREADY_EXISTS con ErrorInfo DEPARTAMENTO_YA_CONFIGURADO y la lista en la
    // metadata «departamentos»; sin datos de contacto, INVALID_ARGUMENT CONTACTO_SIN_DATOS; borrar uno que no existe, NOT_FOUND.
    [Fact]
    public async Task D8_departamento_repetido_es_already_exists_con_la_lista_y_las_reglas_viajan_con_su_codigo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await EntornoEjecucion.SembrarCatalogosAsync(api, ct);
        var empresa = Guid.NewGuid();
        var servicio = Servicio(api);
        await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Sede Norte", Departamentos = { "05" }, Correo = "norte@empresa.test" }, new ContextoFalso(empresa, ct));

        var repetido = () => servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Sede Centro", Departamentos = { "05", "25" }, Correo = "centro@empresa.test" }, new ContextoFalso(empresa, ct));
        var conflicto = (await repetido.Should().ThrowAsync<RpcException>()).Which;
        conflicto.StatusCode.Should().Be(StatusCode.AlreadyExists);
        var info = conflicto.GetRpcStatus()!.GetDetail<ErrorInfo>();
        (info.Domain, info.Reason, info.Metadata["departamentos"]).Should().Be(("flitsas.com", "DEPARTAMENTO_YA_CONFIGURADO", "05"));

        var sinDatos = () => servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Vacío", Departamentos = { "25" } }, new ContextoFalso(empresa, ct));
        var invalido = (await sinDatos.Should().ThrowAsync<RpcException>()).Which;
        (invalido.StatusCode, invalido.GetRpcStatus()!.GetDetail<ErrorInfo>().Reason).Should().Be((StatusCode.InvalidArgument, "CONTACTO_SIN_DATOS"));

        var borrar = () => servicio.EliminarContactoLiquidacion(new EliminarContactoLiquidacionRequest { ContactoId = Guid.NewGuid().ToString() }, new ContextoFalso(empresa, ct));
        (await borrar.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.NotFound);
    }

    // D8 «aislamiento»: la compañía A no lista, no ve en la cobertura ni puede borrar el contacto de la compañía B.
    [Fact]
    public async Task D8_la_compania_de_la_metadata_nunca_ve_ni_borra_contactos_de_otra()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await EntornoEjecucion.SembrarCatalogosAsync(api, ct);
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var servicio = Servicio(api);
        var deB = (await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "General B", AplicaTodos = true, Correo = "b@empresa.test" }, new ContextoFalso(b, ct))).Contacto;

        (await servicio.ListarContactosLiquidacion(new ListarContactosLiquidacionRequest(), new ContextoFalso(a, ct))).Contactos.Should().BeEmpty();
        (await servicio.CoberturaContactosLiquidacion(new CoberturaContactosLiquidacionRequest(), new ContextoFalso(a, ct)))
            .Departamentos.Should().OnlyContain(d => d.Fuente == "SIN_CONFIGURACION");
        var borrar = () => servicio.EliminarContactoLiquidacion(new EliminarContactoLiquidacionRequest { ContactoId = deB.Id }, new ContextoFalso(a, ct));
        (await borrar.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.NotFound);
        var editar = () => servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { ContactoId = deB.Id, Nombre = "Tomado", AplicaTodos = true, Correo = "a@empresa.test" }, new ContextoFalso(a, ct));
        (await editar.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.NotFound);
        (await servicio.ListarContactosLiquidacion(new ListarContactosLiquidacionRequest(), new ContextoFalso(b, ct))).Contactos
            .Should().ContainSingle().Which.Nombre.Should().Be("General B");
    }

    // D9 «teléfono fijo»: exactamente 7 dígitos tras quitar espacios de los extremos; 6, 8 o con símbolos es TELEFONO_INVALIDO.
    [Fact]
    public async Task D9_el_telefono_fijo_admite_exactamente_7_digitos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await EntornoEjecucion.SembrarCatalogosAsync(api, ct);
        var empresa = Guid.NewGuid();
        var servicio = Servicio(api);

        var guardado = (await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Fijo", Departamentos = { "05" }, Telefono = " 6041234 " }, new ContextoFalso(empresa, ct))).Contacto;
        guardado.Telefono.Should().Be("6041234");

        foreach (var malo in new[] { "604123", "60412345", "604-123", "6041234567" })
        {
            var guardar = () => servicio.GuardarContactoLiquidacion(
                new GuardarContactoLiquidacionRequest { Nombre = "Malo", Departamentos = { "25" }, Telefono = malo }, new ContextoFalso(empresa, ct));
            var ex = (await guardar.Should().ThrowAsync<RpcException>()).Which;
            var info = ex.GetRpcStatus()!.GetDetail<ErrorInfo>();
            (ex.StatusCode, info.Reason, info.Metadata["campo"]).Should().Be((StatusCode.InvalidArgument, "TELEFONO_INVALIDO", "telefono"), $"«{malo}» no es un fijo de 7 dígitos");
            ex.Status.Detail.Should().Be("El teléfono debe tener 7 dígitos.");
        }
    }

    // D9 «celular»: solo dígitos, de 1 a 10; 11 dígitos o con letras es CELULAR_INVALIDO. Un contacto con solo el celular es válido.
    [Fact]
    public async Task D9_el_celular_admite_hasta_10_digitos_y_cuenta_como_dato()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await EntornoEjecucion.SembrarCatalogosAsync(api, ct);
        var empresa = Guid.NewGuid();
        var servicio = Servicio(api);

        var soloCelular = (await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Solo celular", Departamentos = { "05" }, Celular = "3001234567" }, new ContextoFalso(empresa, ct))).Contacto;
        (soloCelular.Celular, soloCelular.Telefono, soloCelular.Correo, soloCelular.Direccion).Should().Be(("3001234567", string.Empty, string.Empty, string.Empty));
        await using (var db = api.Contexto(empresa))
        {
            var fila = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.Set<Flit.Impuestos.Api.Persistence.ContactoLiquidacion>(), ct);
            System.Text.Encoding.UTF8.GetString(fila.CelularCifrado!).Should().NotContain("3001234567", "va cifrado");
        }

        foreach (var malo in new[] { "30012345678", "300ABC4567", "+573001234" })
        {
            var guardar = () => servicio.GuardarContactoLiquidacion(
                new GuardarContactoLiquidacionRequest { Nombre = "Malo", Departamentos = { "25" }, Celular = malo }, new ContextoFalso(empresa, ct));
            var ex = (await guardar.Should().ThrowAsync<RpcException>()).Which;
            var info = ex.GetRpcStatus()!.GetDetail<ErrorInfo>();
            (ex.StatusCode, info.Reason, info.Metadata["campo"]).Should().Be((StatusCode.InvalidArgument, "CELULAR_INVALIDO", "celular"), $"«{malo}» no es un celular válido");
            ex.Status.Detail.Should().Be("El celular debe tener máximo 10 dígitos.");
        }

        var vacio = () => servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Vacío", Departamentos = { "25" } }, new ContextoFalso(empresa, ct));
        (await vacio.Should().ThrowAsync<RpcException>()).Which.Status.Detail.Should().Be("Escribe al menos una dirección, un correo, un teléfono o un celular.");
    }

    // D9 «departamento de la dirección»: uno de los 33 códigos DANE; si no, VALOR_INVALIDO en departamentoDireccion. Con municipio, manda su prefijo.
    [Fact]
    public async Task D9_el_departamento_de_la_direccion_debe_estar_en_el_catalogo_DANE()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await EntornoEjecucion.SembrarCatalogosAsync(api, ct);
        var empresa = Guid.NewGuid();
        var servicio = Servicio(api);

        var conDepartamento = (await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Con departamento", Departamentos = { "05" }, Direccion = "CL 1 2 3", DepartamentoDireccion = "88" },
            new ContextoFalso(empresa, ct))).Contacto;
        conDepartamento.DepartamentoDireccion.Should().Be("88");
        var conMunicipio = (await servicio.GuardarContactoLiquidacion(
            new GuardarContactoLiquidacionRequest { Nombre = "Con municipio", Departamentos = { "25" }, Direccion = "CL 1 2 3", MunicipioCodigo = "05001", DepartamentoDireccion = "11" },
            new ContextoFalso(empresa, ct))).Contacto;
        conMunicipio.DepartamentoDireccion.Should().Be("05", "el prefijo del municipio manda");

        foreach (var malo in new[] { "00", "12", "5", "ABC" })
        {
            var guardar = () => servicio.GuardarContactoLiquidacion(
                new GuardarContactoLiquidacionRequest { Nombre = "Malo", AplicaTodos = true, Correo = "x@empresa.test", DepartamentoDireccion = malo }, new ContextoFalso(empresa, ct));
            var info = (await guardar.Should().ThrowAsync<RpcException>()).Which.GetRpcStatus()!.GetDetail<ErrorInfo>();
            (info.Reason, info.Metadata["campo"]).Should().Be(("VALOR_INVALIDO", "departamentoDireccion"), $"«{malo}» no es un departamento DANE");
        }
    }

    private static ImpuestosGrpcService Servicio(Flit.Impuestos.Tests.Api.ApiDePrueba api) =>
        ActivatorUtilities.CreateInstance<ImpuestosGrpcService>(api.App.Services.CreateScope().ServiceProvider);

    private sealed class ContextoFalso : ServerCallContext
    {
        private readonly CancellationToken _ct;

        public ContextoFalso(Guid empresa, CancellationToken ct)
        {
            _ct = ct;
            UserState["flit.serviceCaller"] = new PlatformServiceCaller("svc-diagnostico", empresa);
        }

        protected override string MethodCore => "/flit.impuestos.v1.ImpuestosService/ResolverContactoLiquidacion";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "ipv4:127.0.0.1:0";
        protected override DateTime DeadlineCore => DateTime.MaxValue;
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => _ct;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore { get; } = new(null, []);

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();

        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}

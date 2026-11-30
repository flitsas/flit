using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// HU #14767 — la administración de NITs de una empresa cliente (alta, baja lógica, reactivación) y sus efectos en la ingesta, los
/// representantes y los reportes. Desde la HU #14758 solo se alcanza por gRPC (<c>ComparendosAdminService</c>), no por REST.
/// </summary>
public sealed class NitsAdminTests(ApiConProductos api) : IClassFixture<ApiConProductos>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly Guid Actor = Guid.Parse("0a0b0c0d-1111-4222-8333-444455556666");

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private Metadata Cab(Guid empresa) => new()
    {
        { "authorization", $"Bearer {api.TokenServicio(ComparendosAdminGrpcService.Scope, sub: "svc-tramites")}" },
        { "x-flit-tenant-id", empresa.ToString() },
        { ComparendosAdminGrpcService.ActorIdMetadata, Actor.ToString() },
        { ComparendosAdminGrpcService.ActorEmailMetadata, "superadmin@flitsas.test" },
    };

    private static string NitNuevo() => $"8{Random.Shared.Next(10000000, 99999999)}";

    private static JsonElement Leer(string json) => JsonDocument.Parse(json).RootElement;

    private async Task<(int Estado, JsonElement Cuerpo)> CrearAsync(Guid empresa, string numero, string? titular = null)
    {
        var r = await api.ClienteGrpcAdmin().CrearNitAsync(new CrearNitRequest { Json = JsonSerializer.Serialize(new { numero, nombreTitular = titular }, Web) }, Cab(empresa), cancellationToken: Ct);
        return (r.Estado, r.Json.Length == 0 ? default : Leer(r.Json));
    }

    private async Task<JsonElement> ListarAsync(Guid empresa) =>
        Leer((await api.ClienteGrpcAdmin().ListarNitsAsync(new ListarNitsRequest(), Cab(empresa), cancellationToken: Ct)).Json);

    private async Task<int> EliminarAsync(Guid empresa, Guid id) =>
        (await api.ClienteGrpcAdmin().EliminarNitAsync(new EliminarNitRequest { NitId = id.ToString() }, Cab(empresa), cancellationToken: Ct)).Estado;

    [Fact]
    public async Task AC1_AdminRegistraNit_QuedaMonitoreadoYSeConsultaEnElSiguienteCiclo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var nit = NitNuevo();

        var (estado, creado) = await CrearAsync(empresa, nit, "Cliente S.A.S.");

        estado.Should().Be(201);
        creado.GetProperty("activo").GetBoolean().Should().BeTrue();
        (await ListarAsync(empresa)).EnumerateArray().Select(n => n.GetProperty("numeroBase").GetString()).Should().Contain(nit);
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(a => a.TenantId == empresa && a.Accion == "CREAR" && a.Entidad == "identificacion_monitoreada", Ct))).Should().Be(1);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        api.Fuente.Llamadas.Keys.Should().Contain($"SimitNit:{nit}");
    }

    [Fact]
    public async Task AC1_AdminNoPuedeRegistrarSiLaEmpresaNoTieneElProducto()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        api.Productos.Apagadas[empresa] = true;
        try
        {
            var (estado, cuerpo) = await CrearAsync(empresa, NitNuevo());
            estado.Should().Be(422);
            cuerpo.GetProperty("code").GetString().Should().Be("PRODUCTO_NO_HABILITADO");
        }
        finally
        {
            api.Productos.Apagadas.TryRemove(empresa, out _);
        }
    }

    [Fact]
    public async Task AC2_NitDuplicado_DaErrorClaroYNoSeDuplica()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var nit = NitNuevo();
        (await CrearAsync(empresa, nit)).Estado.Should().Be(201);

        var (estado, cuerpo) = await CrearAsync(empresa, nit);

        estado.Should().Be(409);
        cuerpo.GetProperty("code").GetString().Should().Be("YA_MONITOREADO");
        (await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.CountAsync(n => n.TenantId == empresa && n.NumeroBase == nit, Ct))).Should().Be(1);
    }

    [Fact]
    public async Task AC3_EliminarNit_DejaDeConsultarseYDeMostrarse_ConservaElHistorial()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var comparendos = await ComparendosDePrueba.IngresarAsync(api, empresa, ComparendosDePrueba.Item("11001000000000000001"));
        comparendos.Should().NotBeEmpty();
        var nit = (await ListarAsync(empresa)).EnumerateArray().Single();
        var id = nit.GetProperty("id").GetGuid();
        var numero = nit.GetProperty("numeroBase").GetString();

        (await EliminarAsync(empresa, id)).Should().Be(204);

        (await ListarAsync(empresa)).GetArrayLength().Should().Be(0, "el NIT eliminado ya no se muestra");
        api.Fuente.Llamadas.Clear();
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        api.Fuente.Llamadas.Keys.Should().NotContain($"SimitNit:{numero}", "el NIT eliminado ya no se consulta");
        (await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == empresa && c.IdentificacionMonitoreadaId == id && c.Activo, Ct))).Should().Be(comparendos.Count, "el historial se conserva");
        var fila = await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.SingleAsync(n => n.Id == id, Ct));
        fila.EliminadoEn.Should().NotBeNull();
        fila.Activo.Should().BeFalse();
        var auditoria = await api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.EntidadId == id.ToString() && a.Accion == "ELIMINAR").ToListAsync(Ct));
        auditoria.Should().ContainSingle().Which.UsuarioNombre.Should().NotBeNull("la auditoría guarda quién y cuándo");
        (await EliminarAsync(empresa, id)).Should().Be(404);
    }

    [Fact]
    public async Task AC3_VolverARegistrarUnNitEliminado_LoReactivaSinDuplicar()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var nit = NitNuevo();
        var id = (await CrearAsync(empresa, nit)).Cuerpo.GetProperty("id").GetGuid();
        (await EliminarAsync(empresa, id)).Should().Be(204);

        var (estado, cuerpo) = await CrearAsync(empresa, nit);

        estado.Should().Be(201);
        cuerpo.GetProperty("id").GetGuid().Should().Be(id);
        (await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.SingleAsync(n => n.Id == id, Ct))).EliminadoEn.Should().BeNull();
    }

    [Fact]
    public async Task AC4_ElClienteGestionaSusNitsPorElRestDeSiempre_SinEndpointDeBaja()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        (await api.RegistrarEmpresaAsync(Super, empresa, "Cliente", null, Ct)).EnsureSuccessStatusCode();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoVer, Permisos.MonitoreoGestionar]));

        var creado = await cliente.PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = NitNuevo() }, Ct);
        creado.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await creado.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await cliente.PatchAsJsonAsync($"/api/v1/comparendos/monitoreo/nits/{id}", new { nombreTitular = "Nuevo" }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await cliente.DeleteAsync($"/api/v1/comparendos/monitoreo/nits/{id}", Ct)).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await cliente.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/monitoreo/nits", Ct)).GetArrayLength().Should().Be(1, "el cliente no puede dar de baja");
    }

    [Fact]
    public async Task AC5_ElRestDeAdministracionDeNitsYaNoExiste()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var ruta = $"/api/v1/comparendos/admin/empresas/{empresa}/monitoreo/nits";

        (await Super.GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Super.PostAsJsonAsync(ruta, new { numero = NitNuevo() }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Super.DeleteAsync($"{ruta}/{Guid.NewGuid()}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<(Guid Empresa, string Nit, Guid Id)> EmpresaConNitAsync(bool reportes = false)
    {
        var empresa = await ComparendosDePrueba.EmpresaAsync(api, reportes: reportes);
        var nit = NitNuevo();
        var id = (await CrearAsync(empresa, nit)).Cuerpo.GetProperty("id").GetGuid();
        return (empresa, nit, id);
    }

    private static object Representante(Guid nitId) => new
    {
        alcance = "Identificacion",
        identificacionMonitoreadaId = nitId,
        tipoDocumento = "CC",
        numeroDocumento = "52123456",
        nombres = "María Gómez",
        cargo = "Representante legal",
    };

    [Fact]
    public async Task HU14767_NoSeAsignaRepresentanteAUnNitEliminado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, _, id) = await EmpresaConNitAsync();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.RepresentantesVer, Permisos.RepresentantesGestionar]));
        (await EliminarAsync(empresa, id)).Should().Be(204);

        var r = await cliente.PostAsJsonAsync("/api/v1/comparendos/representantes", Representante(id), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HU14767_NoSeMarcaConsultaPorApiEnUnNitEliminado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, _, id) = await EmpresaConNitAsync();
        var ruta = $"/api/v1/comparendos/admin/empresas/{empresa}/nits/{id}/consulta-contrato";
        (await Super.PutAsJsonAsync(ruta, new { activo = true }, Ct)).EnsureSuccessStatusCode();
        (await EliminarAsync(empresa, id)).Should().Be(204);

        (await Super.PutAsJsonAsync(ruta, new { activo = false }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HU14767_ElNitEliminadoNoSaleEnElFiltroDeReportesNiEnElCatalogoDeConsultas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit, id) = await EmpresaConNitAsync(reportes: true);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesVer, Permisos.ReportesConsultas]));
        (await cliente.GetStringAsync("/api/v1/comparendos/reportes/nits", Ct)).Should().Contain(nit);
        (await cliente.GetStringAsync("/api/v1/comparendos/reportes/consultas/fields", Ct)).Should().Contain(nit);

        (await EliminarAsync(empresa, id)).Should().Be(204);

        (await cliente.GetStringAsync("/api/v1/comparendos/reportes/nits", Ct)).Should().NotContain(nit);
        (await cliente.GetStringAsync("/api/v1/comparendos/reportes/consultas/fields", Ct)).Should().NotContain(nit);
    }

    [Fact]
    public async Task HU14767_ReactivarUnNitEliminado_ConservaRepresentanteYConsultaPorApi()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit, id) = await EmpresaConNitAsync();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.RepresentantesVer, Permisos.RepresentantesGestionar]));
        (await cliente.PostAsJsonAsync("/api/v1/comparendos/representantes", Representante(id), Ct)).EnsureSuccessStatusCode();
        (await Super.PutAsJsonAsync($"/api/v1/comparendos/admin/empresas/{empresa}/nits/{id}/consulta-contrato", new { activo = true }, Ct)).EnsureSuccessStatusCode();
        (await EliminarAsync(empresa, id)).Should().Be(204);

        (await CrearAsync(empresa, nit)).Estado.Should().Be(201);

        var fila = await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.SingleAsync(n => n.Id == id, Ct));
        (fila.Activo, fila.EliminadoEn, fila.ConsultaContratoApi).Should().Be((true, null, true));
        (await api.EnDbAsync(db => db.RepresentantesLegales.CountAsync(x => x.IdentificacionMonitoreadaId == id && x.Activo, Ct))).Should().Be(1);
    }
}

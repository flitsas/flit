using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>HU #14767 — el Admin FLIT gestiona los NITs monitoreados de una empresa cliente.</summary>
public sealed class NitsAdminTests(ApiConProductos api) : IClassFixture<ApiConProductos>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private HttpClient Cliente(Guid empresa) => api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoVer, Permisos.MonitoreoGestionar]));

    private static string Ruta(Guid empresa, Guid? id = null) => $"/api/v1/comparendos/admin/empresas/{empresa}/monitoreo/nits" + (id is null ? string.Empty : $"/{id}");

    private static string NitNuevo() => $"8{Random.Shared.Next(10000000, 99999999)}";

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    [Fact]
    public async Task AC1_AdminRegistraNit_QuedaMonitoreadoYSeConsultaEnElSiguienteCiclo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var nit = NitNuevo();
        var admin = Super;

        var r = await admin.PostAsJsonAsync(Ruta(empresa), new { numero = nit, nombreTitular = "Cliente S.A.S." }, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Created);
        var creado = await LeerAsync(r);
        creado.GetProperty("activo").GetBoolean().Should().BeTrue();
        var lista = await LeerAsync(await admin.GetAsync(Ruta(empresa), Ct));
        lista.EnumerateArray().Select(n => n.GetProperty("numeroBase").GetString()).Should().Contain(nit);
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
            var r = await Super.PostAsJsonAsync(Ruta(empresa), new { numero = NitNuevo() }, Ct);
            r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await r.Content.ReadAsStringAsync(Ct)).Should().Contain("PRODUCTO_NO_HABILITADO");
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
        var admin = Super;
        (await admin.PostAsJsonAsync(Ruta(empresa), new { numero = nit }, Ct)).EnsureSuccessStatusCode();

        var r = await admin.PostAsJsonAsync(Ruta(empresa), new { numero = nit }, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await LeerAsync(r)).GetProperty("code").GetString().Should().Be("YA_MONITOREADO");
        (await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.CountAsync(n => n.TenantId == empresa && n.NumeroBase == nit, Ct))).Should().Be(1);
    }

    [Fact]
    public async Task AC3_EliminarNit_DejaDeConsultarseYDeMostrarse_ConservaElHistorial()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var comparendos = await ComparendosDePrueba.IngresarAsync(api, empresa, ComparendosDePrueba.Item("11001000000000000001"));
        comparendos.Should().NotBeEmpty();
        var admin = Super;
        var nit = (await LeerAsync(await admin.GetAsync(Ruta(empresa), Ct))).EnumerateArray().Single();
        var id = nit.GetProperty("id").GetGuid();
        var numero = nit.GetProperty("numeroBase").GetString();

        var r = await admin.DeleteAsync(Ruta(empresa, id), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LeerAsync(await admin.GetAsync(Ruta(empresa), Ct))).GetArrayLength().Should().Be(0, "el NIT eliminado ya no se muestra");
        api.Fuente.Llamadas.Clear();
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        api.Fuente.Llamadas.Keys.Should().NotContain($"SimitNit:{numero}", "el NIT eliminado ya no se consulta");
        (await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == empresa && c.IdentificacionMonitoreadaId == id && c.Activo, Ct))).Should().Be(comparendos.Count, "el historial se conserva");
        var fila = await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.SingleAsync(n => n.Id == id, Ct));
        fila.EliminadoEn.Should().NotBeNull();
        fila.Activo.Should().BeFalse();
        var auditoria = await api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.EntidadId == id.ToString() && a.Accion == "ELIMINAR").ToListAsync(Ct));
        auditoria.Should().ContainSingle().Which.UsuarioNombre.Should().NotBeNull("la auditoría guarda quién y cuándo");
        (await admin.DeleteAsync(Ruta(empresa, id), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AC3_VolverARegistrarUnNitEliminado_LoReactivaSinDuplicar()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var nit = NitNuevo();
        var admin = Super;
        var id = (await LeerAsync(await admin.PostAsJsonAsync(Ruta(empresa), new { numero = nit }, Ct))).GetProperty("id").GetGuid();
        (await admin.DeleteAsync(Ruta(empresa, id), Ct)).EnsureSuccessStatusCode();

        var r = await admin.PostAsJsonAsync(Ruta(empresa), new { numero = nit }, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Created);
        (await LeerAsync(r)).GetProperty("id").GetGuid().Should().Be(id);
        (await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.SingleAsync(n => n.Id == id, Ct))).EliminadoEn.Should().BeNull();
    }

    [Fact]
    public async Task AC4_ClienteConPermisoGestiona_ComoHoy_YPuedeEliminar()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        (await api.RegistrarEmpresaAsync(Super, empresa, "Cliente", null, Ct)).EnsureSuccessStatusCode();
        var cliente = Cliente(empresa);
        var nit = NitNuevo();

        var creado = await cliente.PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }, Ct);
        creado.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await LeerAsync(creado)).GetProperty("id").GetGuid();
        (await cliente.PatchAsJsonAsync($"/api/v1/comparendos/monitoreo/nits/{id}", new { nombreTitular = "Nuevo" }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await cliente.DeleteAsync($"/api/v1/comparendos/monitoreo/nits/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LeerAsync(await cliente.GetAsync("/api/v1/comparendos/monitoreo/nits", Ct))).GetArrayLength().Should().Be(0);
        var sinPermiso = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoVer]));
        (await sinPermiso.DeleteAsync($"/api/v1/comparendos/monitoreo/nits/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AC5_UsuarioQueNoEsSuperAdmin_RecibeForbiddenEnLosEndpointsDeAdmin()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var cliente = Cliente(empresa);
        var id = Guid.NewGuid();

        (await cliente.GetAsync(Ruta(empresa), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cliente.PostAsJsonAsync(Ruta(empresa), new { numero = NitNuevo() }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cliente.PatchAsJsonAsync(Ruta(empresa, id), new { activo = false }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cliente.DeleteAsync(Ruta(empresa, id), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task<(Guid Empresa, string Nit, Guid Id)> EmpresaConNitAsync(bool reportes = false)
    {
        var empresa = await ComparendosDePrueba.EmpresaAsync(api, reportes: reportes);
        var nit = NitNuevo();
        var id = (await LeerAsync(await Super.PostAsJsonAsync(Ruta(empresa), new { numero = nit }, Ct))).GetProperty("id").GetGuid();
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
        (await Super.DeleteAsync(Ruta(empresa, id), Ct)).EnsureSuccessStatusCode();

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
        (await Super.DeleteAsync(Ruta(empresa, id), Ct)).EnsureSuccessStatusCode();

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

        (await Super.DeleteAsync(Ruta(empresa, id), Ct)).EnsureSuccessStatusCode();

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
        (await Super.DeleteAsync(Ruta(empresa, id), Ct)).EnsureSuccessStatusCode();

        (await Super.PostAsJsonAsync(Ruta(empresa), new { numero = nit }, Ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        var fila = await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.SingleAsync(n => n.Id == id, Ct));
        (fila.Activo, fila.EliminadoEn, fila.ConsultaContratoApi).Should().Be((true, null, true));
        (await api.EnDbAsync(db => db.RepresentantesLegales.CountAsync(x => x.IdentificacionMonitoreadaId == id && x.Activo, Ct))).Should().Be(1);
    }
}

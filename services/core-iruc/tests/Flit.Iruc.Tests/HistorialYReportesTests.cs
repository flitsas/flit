using System.Security.Claims;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HUs #14857/#14858 (historial con filtros) y #14860/#14861 (reportes con alcance por rol), contra Postgres real: el Super Admin
/// ve todas las compañías; un cliente solo la suya y la API no devuelve datos de otra.
/// </summary>
public sealed class HistorialYReportesTests : BaseConsulta
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HistorialHandler Historial(IrucDb db) => new(new ConsumosRepositorio(db), Cifrador);

    private ReportesHandler Reportes(IrucDb db) => new(new ConsumosRepositorio(db), Reloj);

    private async Task SembrarConsumosAsync()
    {
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 20, precio: 900m, nombre: "Cliente Uno SAS");
        await HabilitarAsync(Semilla.ClienteB, cupo: 20, precio: 1000m, nombre: "Cliente Dos SAS");
        Reloj.Avanzar(TimeSpan.FromHours(1));
        await ConsultarAsync(Semilla.ClienteA, "A-1", "web", "ana");
        Reloj.Avanzar(TimeSpan.FromDays(1));
        await ConsultarAsync(Semilla.ClienteA, "A-2", "api", "ana");
        Proveedor.Respuesta = new RespuestaProveedor(false, null, 500);
        Reloj.Avanzar(TimeSpan.FromDays(1));
        await ConsultarAsync(Semilla.ClienteA, "A-3", "web", "beto");
        Proveedor.Respuesta = new RespuestaProveedor(true, "{}", 200);
        await ConsultarAsync(Semilla.ClienteB, "B-1", "web", "carla");
        await ConsultarAsync(Semilla.ClienteB, "B-2", "web", "carla");
    }

    [Fact]
    public async Task Historial_MuestraUsuarioYOrigen_YNuncaElDatoConsultado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await using var db = NuevoContexto();

        var r = await Historial(db).ListarAsync(Cliente(Semilla.ClienteA), null, null, null, null, null, 1, 20, Ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Should().HaveCount(3);
        r.Valor!.Select(i => i.Usuario).Should().Equal("beto", "ana", "ana");
        r.Valor!.Select(i => i.Origen).Should().Equal("web", "api", "web");
        System.Text.Json.JsonSerializer.Serialize(r.Valor!).Should().NotContain("A-1").And.NotContain("A-2").And.NotContain("A-3");
    }

    [Fact]
    public async Task Historial_SoloMuestraLosDeLaCompania_YPedirOtraEsProhibido()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await using var db = NuevoContexto();

        var propios = await Historial(db).ListarAsync(Cliente(Semilla.ClienteB), null, null, null, null, null, 1, 20, Ct);
        var ajenos = await Historial(db).ListarAsync(Cliente(Semilla.ClienteB), Semilla.ClienteA, null, null, null, null, 1, 20, Ct);
        var todos = await Historial(db).ListarAsync(SuperAdmin(), null, null, null, null, null, 1, 50, Ct);

        propios.Valor!.Should().HaveCount(2).And.OnlyContain(i => i.Usuario == "carla");
        ajenos.Estado.Should().Be(EstadoOperacion.Prohibido);
        ajenos.Valor.Should().BeNull();
        todos.Valor!.Should().HaveCount(5);
    }

    [Fact]
    public async Task Historial_FiltraPorFecha_Servicio_Y_Resultado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await using var db = NuevoContexto();
        var h = Historial(db);
        var a = Cliente(Semilla.ClienteA);

        (await h.ListarAsync(a, null, null, null, null, "Fallida", 1, 20, Ct)).Valor!.Should().ContainSingle().Which.Usuario.Should().Be("beto");
        (await h.ListarAsync(a, null, null, null, null, "exitosa", 1, 20, Ct)).Valor!.Should().HaveCount(2);
        (await h.ListarAsync(a, null, Semilla.T0.AddDays(1), Semilla.T0.AddDays(1).AddHours(2), null, null, 1, 20, Ct)).Valor!.Should().ContainSingle().Which.Usuario.Should().Be("ana");
        (await h.ListarAsync(a, null, null, null, "iruc-consulta", null, 1, 20, Ct)).Valor!.Should().HaveCount(3);
        (await h.ListarAsync(a, null, null, null, "OTRO-SERVICIO", null, 1, 20, Ct)).Valor!.Should().BeEmpty();
        (await h.ListarAsync(a, null, null, null, null, null, 2, 2, Ct)).Valor!.Should().HaveCount(1);
        (await h.ListarAsync(a, null, null, null, null, "nada", 1, 20, Ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await h.ListarAsync(a, null, Semilla.T0.AddDays(5), Semilla.T0, null, null, 1, 20, Ct)).Estado.Should().Be(EstadoOperacion.Invalido);
    }

    [Fact]
    public async Task ReporteSuperAdmin_VeTodasLasCompanias_ConIngresoCostoYMargen()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await using var db = NuevoContexto();

        var r = await Reportes(db).ResumenAsync(SuperAdmin(), null, Semilla.T0, Semilla.T0.AddDays(10), Ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var rep = r.Valor!;
        rep.Global.Should().BeTrue();
        rep.Filas.Select(f => f.Cliente).Should().Equal("Cliente Dos SAS", "Cliente Uno SAS");
        var uno = rep.Filas.Single(f => f.TenantId == Semilla.ClienteA);
        (uno.Consultas, uno.Exitosas, uno.Fallidas, uno.Ingreso, uno.Costo, uno.Margen).Should().Be((3, 2, 1, 1800m, 1000m, 800m));
        var dos = rep.Filas.Single(f => f.TenantId == Semilla.ClienteB);
        (dos.Ingreso, dos.Costo, dos.Margen).Should().Be((2000m, 1000m, 1000m));
        rep.Totales.Should().Be(new TotalesReporte(5, 4, 1, 3800m, 2000m, 1800m));
    }

    [Fact]
    public async Task ReporteSuperAdmin_PuedeFiltrarUnaCompania()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await using var db = NuevoContexto();

        var r = await Reportes(db).ResumenAsync(SuperAdmin(), Semilla.ClienteB, Semilla.T0, Semilla.T0.AddDays(10), Ct);

        r.Valor!.Global.Should().BeFalse();
        r.Valor.Filas.Should().ContainSingle().Which.TenantId.Should().Be(Semilla.ClienteB);
    }

    [Fact]
    public async Task ReporteCliente_SoloVeSuCompania_SinCostoNiMargen()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await using var db = NuevoContexto();

        var admin = new Alcance(false, Semilla.ClienteA, "admin-a") { EsAdminCompania = true };
        var r = await Reportes(db).ResumenAsync(admin, null, Semilla.T0, Semilla.T0.AddDays(10), Ct);
        var tambienPropia = await Reportes(db).ResumenAsync(admin, Semilla.ClienteA, Semilla.T0, Semilla.T0.AddDays(10), Ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var fila = r.Valor!.Filas.Should().ContainSingle().Subject;
        fila.TenantId.Should().Be(Semilla.ClienteA);
        (fila.Consultas, fila.Ingreso).Should().Be((3, 1800m));
        fila.Costo.Should().BeNull();
        fila.Margen.Should().BeNull();
        r.Valor.Totales.Costo.Should().BeNull();
        r.Valor.Totales.Margen.Should().BeNull();
        tambienPropia.Estado.Should().Be(EstadoOperacion.Ok);
    }

    [Fact]
    public async Task ReporteCliente_QuePideDatosDeOtraCompania_LaApiNoDevuelveNada()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await using var db = NuevoContexto();

        var r = await Reportes(db).ResumenAsync(Cliente(Semilla.ClienteA), Semilla.ClienteB, null, null, Ct);
        var sinCompania = await Reportes(db).ResumenAsync(new Alcance(false, null, "usuario-x"), null, null, null, Ct);

        r.Estado.Should().Be(EstadoOperacion.Prohibido);
        r.Valor.Should().BeNull();
        sinCompania.Estado.Should().Be(EstadoOperacion.Prohibido);
    }

    [Fact]
    public async Task Reporte_ValidaElRango_YTraeLaHoraDeGeneracion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await using var db = NuevoContexto();
        var h = Reportes(db);

        (await h.ResumenAsync(SuperAdmin(), null, Semilla.T0.AddDays(2), Semilla.T0, Ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await h.ResumenAsync(SuperAdmin(), null, Semilla.T0.AddDays(-400), Semilla.T0, Ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        var ok = await h.ResumenAsync(SuperAdmin(), null, null, null, Ct);
        ok.Valor!.GeneradoEn.Should().Be(Semilla.T0);
        ok.Valor.Filas.Should().BeEmpty();
    }

    private static ClaimsPrincipal Usuario(string? tenant, string? rol = null, string sub = "u-1", bool servicio = false)
    {
        var claims = new List<Claim> { new("sub", servicio ? "svc-tramites" : sub) };
        if (tenant is not null)
            claims.Add(new Claim("tenant_id", tenant));
        if (rol is not null)
            claims.Add(new Claim("role", rol));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    [Fact]
    public void Alcance_SuperAdminVeTodo_ElClienteSoloSuCompania_YUnTokenDeServicioNoEsUsuario()
    {
        var admin = Alcance.De(Usuario(Semilla.ClienteA.ToString(), "SuperAdmin"));
        admin.EsSuperAdmin.Should().BeTrue();
        admin.Resolver(null).Should().Be((true, (Guid?)null), "el Super Admin sin filtro ve todas, aunque su token traiga compañía");
        admin.Resolver(Semilla.ClienteB).Should().Be((true, (Guid?)Semilla.ClienteB));

        var cliente = Alcance.De(Usuario(Semilla.ClienteA.ToString()));
        cliente.EsSuperAdmin.Should().BeFalse();
        cliente.Resolver(null).Should().Be((true, (Guid?)Semilla.ClienteA));
        cliente.Resolver(Semilla.ClienteB).Permitido.Should().BeFalse();

        PoliticaUsuarioIruc.Cumple(Usuario(Semilla.ClienteA.ToString())).Should().BeTrue();
        PoliticaUsuarioIruc.Cumple(Usuario(null)).Should().BeFalse("sin compañía no es usuario de un cliente");
        PoliticaUsuarioIruc.Cumple(Usuario(Semilla.ClienteA.ToString(), servicio: true)).Should().BeFalse();
        PoliticaUsuarioIruc.Cumple(Usuario(null, "SuperAdmin")).Should().BeTrue();
        PoliticaUsuarioIruc.Cumple(new ClaimsPrincipal(new ClaimsIdentity())).Should().BeFalse();
    }
}

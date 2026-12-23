using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0 (S2.4): el tipo de flota de cada propietario, que decide si la carta dice que los vehículos los tenía un tercero.</summary>
public sealed class TextosDpFlotaTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Ruta = "/api/v1/comparendos/textos-dp/tipo-flota";
    private const string Vigilado = "811000222";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(Guid Empresa, HttpClient Cliente, string Propio)> PrepararAsync()
    {
        var empresa = await EmpresaAsync(api, dp: true);
        await VigilarAsync(empresa, Vigilado, "Otro propietario");
        var propio = await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(c => c.TenantId == empresa).Select(c => c.EmpresaNit!).SingleAsync(Ct));
        return (empresa, api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpGenerar, Permisos.DpTextos])), propio);
    }

    private Task<int> VigilarAsync(Guid empresa, string nit, string? nombre, bool activo = true, TipoFlota? flota = null) => api.EnDbAsync(async db =>
    {
        db.IdentificacionesMonitoreadas.Add(new IdentificacionMonitoreada { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroBase = nit, NombreTitular = nombre, Activo = activo, TipoFlota = flota });
        return await db.SaveChangesAsync(Ct);
    });

    private static async Task<List<(string Nit, bool Propia, string? Flota)>> ListaAsync(HttpResponseMessage r)
    {
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        return [.. (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray()
            .Select(x => (x.GetProperty("nit").GetString()!, x.GetProperty("esLaEmpresa").GetBoolean(), x.GetProperty("tipoFlota").GetString()))];
    }

    [Fact(DisplayName = "La lista trae el NIT de la empresa y los vigilados activos, y nace sin afirmar nada")]
    public async Task Lista_LaEmpresaYSusNit()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, propio) = await PrepararAsync();
        await VigilarAsync(empresa, "811000333", "Ya no se vigila", activo: false);

        (await ListaAsync(await cliente.GetAsync(Ruta, Ct))).Should().Equal((propio, true, null), (Vigilado, false, null));
    }

    [Fact(DisplayName = "Cada propietario guarda el suyo, queda auditado y se puede volver a dejar sin definir")]
    public async Task Guardar_CadaPropietarioElSuyo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, propio) = await PrepararAsync();

        (await ListaAsync(await cliente.PutAsJsonAsync(Ruta, new { nit = Vigilado, tipoFlota = "Arrendada" }, Ct))).Should().Equal((propio, true, null), (Vigilado, false, "Arrendada"));
        (await ListaAsync(await cliente.PutAsJsonAsync(Ruta, new { nit = propio, tipoFlota = "Propia" }, Ct))).Should().Equal((propio, true, "Propia"), (Vigilado, false, "Arrendada"));
        (await ListaAsync(await cliente.PutAsJsonAsync(Ruta, new { nit = Vigilado, tipoFlota = (string?)null }, Ct))).Should().Equal((propio, true, "Propia"), (Vigilado, false, null));

        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.TenantId == empresa).Select(a => a.Cambios).ToListAsync(Ct))).Count(c => c.Contains("tipo_flota", StringComparison.Ordinal)).Should().Be(3);
    }

    [Fact(DisplayName = "Si la empresa también vigila su propio NIT, los dos lados quedan iguales: al borrarlo no asoma el otro")]
    public async Task Guardar_ElNitPropioVigilado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, propio) = await PrepararAsync();
        await cliente.PutAsJsonAsync(Ruta, new { nit = propio, tipoFlota = "Arrendada" }, Ct);
        await VigilarAsync(empresa, propio, null);
        (await ListaAsync(await cliente.GetAsync(Ruta, Ct))).Should().Equal([(propio, true, "Arrendada"), (Vigilado, false, null)], "el vigilado no lo dice y vale el de la empresa");

        (await ListaAsync(await cliente.PutAsJsonAsync(Ruta, new { nit = propio, tipoFlota = "" }, Ct))).Should().Equal((propio, true, null), (Vigilado, false, null));
    }

    [Fact(DisplayName = "Un valor desconocido, un NIT ajeno o un usuario sin permiso no cambian nada")]
    public async Task Guardar_LoQueNoSePuede()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente, propio) = await PrepararAsync();
        var otra = await EmpresaAsync(api, dp: true);
        await VigilarAsync(otra, "811000444", "De otra empresa");
        await VigilarAsync(empresa, "811000333", "Ya no se vigila", activo: false);

        foreach (var valor in new[] { "arrendada", "1", "Mixta" })
            (await cliente.PutAsJsonAsync(Ruta, new { nit = Vigilado, tipoFlota = valor }, Ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        foreach (var nit in new[] { "811000444", "811000333", "", "999" })
            (await cliente.PutAsJsonAsync(Ruta, new { nit, tipoFlota = "Propia" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpGenerar])).PutAsJsonAsync(Ruta, new { nit = Vigilado, tipoFlota = "Propia" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cliente.GetAsync($"{Ruta}?empresa={otra}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await ListaAsync(await cliente.GetAsync(Ruta, Ct))).Should().Equal((propio, true, null), (Vigilado, false, null));
        (await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == otra && n.TipoFlota != null).CountAsync(Ct))).Should().Be(0);
    }
}

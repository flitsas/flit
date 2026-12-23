using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0: en los escritos de plantilla, el nombre del propietario es el del documento que lleva al lado, nunca el de otra empresa.</summary>
public sealed class PropietarioEnPlantillasTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Raiz = "/api/v1/comparendos";
    private const string Ajeno = "811000222";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(Guid Empresa, Guid Id, string Vigilado)> PrepararAsync()
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var empresa = await EmpresaAsync(api, dp: true);
        var id = (await IngresarAsync(api, empresa, propietarioEsElNit: true, Item("PROP-1"))).Values.Single();
        await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(n => n.NombreTitular, "Titular Vigilado S.A.S."), Ct));
        return (empresa, id, await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).Select(n => n.NumeroBase).SingleAsync(Ct)));
    }

    private async Task<(string? Nombre, string? Tipo, string? Documento)> PeticionarioAsync(Guid id, TipoDocumento? tipo, string? documento, string? nombre)
    {
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == id).ExecuteUpdateAsync(u => u
            .SetProperty(c => c.TipoDocumentoInfractor, tipo).SetProperty(c => c.NumeroDocumentoInfractor, documento).SetProperty(c => c.NombreInfractor, nombre), Ct));
        await using var scope = api.App.Services.CreateAsyncScope();
        var c = await scope.ServiceProvider.GetRequiredService<ComparendosDb>().Comparendos.AsNoTracking().SingleAsync(x => x.Id == id, Ct);
        var v = await scope.ServiceProvider.GetRequiredService<ContextoPlantilla>().DeAsync(c, null, Ct);
        return (v["peticionario.nombre"], v["peticionario.tipo_documento"], v["peticionario.numero_documento"]);
    }

    private static string ConDv(string nit) => $"{nit}-{Nit.DigitoVerificacion(nit)}";

    [Fact(DisplayName = "El nombre es el del dueño del documento: ni el del NIT consultado ni el de la empresa, si no es el suyo")]
    public async Task Nombre_EsElDelDocumento()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, id, vigilado) = await PrepararAsync();

        (await PeticionarioAsync(id, TipoDocumento.NIT, vigilado, "TITULAR VIGILA")).Should().Be(("Titular Vigilado S.A.S.", "NIT", ConDv(vigilado)), "la fuente corta los nombres largos");
        (await PeticionarioAsync(id, TipoDocumento.NIT, NitGestora, null)).Should().Be(("Gestora de prueba", "NIT", ConDv(NitGestora)), "ese NIT sí es el de la empresa");
        (await PeticionarioAsync(id, TipoDocumento.NIT, Ajeno, "OTRA EMPRESA S.A.")).Should().Be(("Otra Empresa S.A.", "NIT", ConDv(Ajeno)));
        (await PeticionarioAsync(id, TipoDocumento.NIT, Ajeno, " ")).Nombre.Should().BeNull("no se sabe de quién es ese NIT");

        await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(n => n.Activo, false), Ct));
        (await PeticionarioAsync(id, TipoDocumento.NIT, vigilado, "TITULAR VIGILA")).Nombre.Should().Be("Titular Vigilado S.A.S.", "aunque ya no se vigile, ese NIT es el suyo");
    }

    [Fact(DisplayName = "El tipo y el número del documento salen del mismo sitio")]
    public async Task Tipo_VaConSuNumero()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, id, vigilado) = await PrepararAsync();

        (await PeticionarioAsync(id, TipoDocumento.CC, null, null)).Should().Be(("Titular Vigilado S.A.S.", "NIT", ConDv(vigilado)), "el número es el del NIT consultado, y el tipo también");
        (await PeticionarioAsync(id, TipoDocumento.CC, "52123456", "PERSONA DE PRUEBA")).Should().Be(("Persona de Prueba", "CC", "52123456"));
    }

    [Fact(DisplayName = "Sin el nombre del propietario el escrito no sale, y con él sí")]
    public async Task SinNombre_NoSale()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, id, _) = await PrepararAsync();
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        (await super.PatchAsJsonAsync($"{Raiz}/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { "radicacion@movilidad.test" } }, Ct)).EnsureSuccessStatusCode();
        var da = (await super.GetFromJsonAsync<JsonElement>($"{Raiz}/admin/tipologias", Ct)).EnumerateArray().Single(t => t.GetProperty("codigo").GetString() == "DA").GetProperty("id").GetGuid();
        (await super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/tipologias/{da}", new { habilitada = true }, Ct)).EnsureSuccessStatusCode();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpGenerar, Permisos.DpEnviar, Permisos.RepresentantesGestionar]));
        await RepresentanteDelNitAsync(api, cliente, empresa, Ct);
        Task TitularAsync(string? nombre) => api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(n => n.NombreTitular, nombre), Ct));
        await TitularAsync(null);
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.NombreInfractor, (string?)null), Ct));

        var sin = await cliente.PostAsJsonAsync($"{Raiz}/comparendos/{id}/dp", new { tipologiaId = da }, Ct);
        sin.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await sin.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().Should().Be("SIN_NOMBRE_PROPIETARIO");
        (await api.EnDbAsync(db => db.DerechosPeticion.AnyAsync(d => d.ComparendoId == id, Ct))).Should().BeFalse("no queda nada a medias");

        await TitularAsync("Titular Vigilado S.A.S.");
        var con = await cliente.PostAsJsonAsync($"{Raiz}/comparendos/{id}/dp", new { tipologiaId = da }, Ct);
        con.StatusCode.Should().Be(HttpStatusCode.OK, await con.Content.ReadAsStringAsync(Ct));
    }
}

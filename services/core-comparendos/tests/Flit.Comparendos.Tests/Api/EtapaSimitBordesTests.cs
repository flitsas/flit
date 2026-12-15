using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Frente 7, S2: los bordes que dejó la verificación (aislamiento entre empresas, filtros combinados, resoluciones sueltas). Hoy = 9-oct-2026.</summary>
public sealed class EtapaSimitBordesTests(ApiConResoluciones api) : IClassFixture<ApiConResoluciones>
{
    private static ItemFuente Item(string numero, string? lista = null, DateOnly? notificacion = null, string? resolucion = null) => new()
    {
        Numero = numero, Placa = "BOR123", FechaNotificacion = notificacion ?? new DateOnly(2026, 8, 10), ValorTotal = 1000m, ListaOrigen = lista, NumeroResolucion = resolucion,
        FechaResolucion = resolucion is null ? null : new DateOnly(2026, 8, 7),
    };

    private async Task<(Guid Empresa, string Nit)> EmpresaAsync(bool resoluciones)
    {
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        if (resoluciones)
        {
            var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
            (await super.PutAsJsonAsync($"/api/v1/comparendos/admin/empresas/{empresa}/capacidades", new
            {
                hasRightPetitionModule = false, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = false,
                tipoIntegracionConductor = "Manual", requiereRepresentanteLegal = true, consultarResoluciones = true,
            })).EnsureSuccessStatusCode();
        }

        var nit = $"9{Random.Shared.Next(10000000, 99999999)}";
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar])).PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit })).EnsureSuccessStatusCode();
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        return (empresa, nit);
    }

    private Task<Comparendo> Comparendo(Guid empresa, string normalizado) =>
        api.EnDbAsync(db => db.Comparendos.AsNoTracking().SingleAsync(c => c.TenantId == empresa && c.NumeroNormalizado == normalizado));

    [Fact]
    public async Task Aislamiento_ElMismoNumeroDeResolucionYDeComparendo_EsDeCadaEmpresa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (a, nitA) = await EmpresaAsync(true);
        var (b, nitB) = await EmpresaAsync(true);
        foreach (var nit in new[] { nitA, nitB })
        {
            api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("Z-0001")]);
            api.Resoluciones[nit] = () => new RespuestaResoluciones([new ResolucionFuente("5555", new DateOnly(2026, 8, 7), "Z-0001", null, null, null, null, 10m, null)], null);
        }

        await api.CicloAsync(CanalIngesta.SimitNit, a);
        (await Comparendo(a, "Z0001")).EtapaSimit.Should().Be(EtapaSimit.Multa);
        (await api.EnDbAsync(db => db.Resoluciones.CountAsync(r => r.TenantId == b))).Should().Be(0, "el ciclo de A no escribe nada de B");
        (await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == b))).Should().Be(0, "B todavía no ingresó el comparendo");

        await api.CicloAsync(CanalIngesta.SimitNit, b);
        var deA = await api.EnDbAsync(db => db.Resoluciones.AsNoTracking().SingleAsync(r => r.TenantId == a));
        var deB = await api.EnDbAsync(db => db.Resoluciones.AsNoTracking().SingleAsync(r => r.TenantId == b));
        var idA = (await Comparendo(a, "Z0001")).Id;
        var idB = (await Comparendo(b, "Z0001")).Id;
        (deA.ComparendoId == idA).Should().BeTrue("cada resolución se une al comparendo de su empresa");
        (deB.ComparendoId == idB).Should().BeTrue();
        idA.Should().NotBe(idB);
    }

    [Fact]
    public async Task Resoluciones_SinNumeroDeComparendo_SeGuardanSueltas_SinCambiarNingunaEtapa_YLasVaciasNoEntran()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaAsync(true);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("Z-0010")]);
        api.Resoluciones[nit] = () => new RespuestaResoluciones(
        [
            new ResolucionFuente("6001", null, null, null, null, null, null, 1m, null),
            new ResolucionFuente("  ", null, "Z-0010", null, null, null, null, 1m, null),
            new ResolucionFuente("6002", new DateOnly(2026, 8, 1), "Z-0010", null, null, null, null, 1m, null),
            new ResolucionFuente("6002", new DateOnly(2026, 8, 2), "Z-0010", null, null, null, null, 2m, null),
        ], null);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var filas = await api.EnDbAsync(db => db.Resoluciones.AsNoTracking().Where(r => r.TenantId == empresa).OrderBy(r => r.Numero).ToListAsync());
        filas.Select(r => r.Numero).Should().Equal("6001", "6002");
        filas[0].ComparendoId.Should().BeNull();
        filas[1].ValorTotal.Should().Be(1m, "el repetido del lote se ignora: gana el primero");
        (await Comparendo(empresa, "Z0010")).EtapaSimit.Should().Be(EtapaSimit.Multa, "la 6002 sí lo une");
    }

    [Fact]
    public async Task NumeroDeResolucion_EsLaMasRecienteConLasSinFechaAlFinal_YNuncaDeOtraEmpresa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaAsync(true);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("Z-0040")]);
        api.Resoluciones[nit] = () => new RespuestaResoluciones(
        [
            new ResolucionFuente("0001-SINFECHA", null, "Z-0040", null, null, null, null, null, null),
            new ResolucionFuente("0002-VIEJA", new DateOnly(2026, 1, 5), "Z-0040", null, null, null, null, null, null),
            new ResolucionFuente("0003-NUEVA", new DateOnly(2026, 6, 5), "Z-0040", null, null, null, null, null, null),
        ], null);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var c = await Comparendo(empresa, "Z0040");
        // Una resolución de OTRA empresa apuntando a este comparendo no debe verse.
        var otra = Guid.NewGuid();
        await api.EnDbAsync(async db =>
        {
            db.Resoluciones.Add(new Resolucion { Id = Guid.NewGuid(), TenantId = otra, Numero = "9999-AJENA", ComparendoId = c.Id, FechaResolucion = new DateOnly(2026, 9, 9), CreadoEn = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });

        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer]));
        var ct = TestContext.Current.CancellationToken;
        var fila = (await cliente.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/comparendos", ct)).GetProperty("items").EnumerateArray().Single();
        fila.GetProperty("numeroResolucion").GetString().Should().Be("0003-NUEVA");
        var detalle = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos/{c.Id}", ct);
        detalle.GetProperty("numeroResolucion").GetString().Should().Be("0003-NUEVA");
        detalle.GetProperty("resoluciones").EnumerateArray().Select(r => r.GetProperty("numero").GetString()).Should().Equal("0003-NUEVA", "0002-VIEJA", "0001-SINFECHA");
    }

    [Fact]
    public async Task Resoluciones_DeUnComparendoQueEstaCicloNoTrajo_LoBuscaEnLaBase_YActualizaSuEtapa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaAsync(true);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("Z-0020")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, "Z0020")).EtapaSimit.Should().Be(EtapaSimit.Comparendo);

        // Este ciclo la fuente trae otro comparendo; la resolución es del primero.
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("Z-0021")]);
        api.Resoluciones[nit] = () => new RespuestaResoluciones([new ResolucionFuente("6100", new DateOnly(2026, 8, 7), "Z-0020", null, null, null, null, null, null)], null);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var c = await Comparendo(empresa, "Z0020");
        c.EtapaSimit.Should().Be(EtapaSimit.Multa);
        ((await api.EnDbAsync(db => db.Resoluciones.AsNoTracking().SingleAsync(r => r.TenantId == empresa))).ComparendoId == c.Id).Should().BeTrue();
    }

    [Fact]
    public async Task Bandeja_FiltrosCombinados_SonUnAnd_ElValorInvalidoNoDejaPasarTodo_YElExcelTraePlazoLegalYEtapa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaAsync(false);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa(
        [
            Item("Z-0030", "multas", new DateOnly(2026, 10, 1), "8030"), Item("Z-0031", "comparendos", new DateOnly(2026, 10, 1)),
            Item("Z-0032", "multas", new DateOnly(2025, 1, 2), "8032"), Item("Z-0033", "comparendos", new DateOnly(2025, 1, 2)),
        ]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.BandejaExportar]));
        var ct = TestContext.Current.CancellationToken;
        async Task<List<string>> Numeros(string q) =>
            (await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos?{q}", ct)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("numero").GetString()!).Order().ToList();

        (await Numeros("etapaSimit=Multa&ventanaDescuento=Descuento50")).Should().Equal("Z-0030");
        (await Numeros("etapaSimit=Multa&ventanaDescuento=SinDescuento")).Should().Equal("Z-0032");
        (await Numeros("estadoLegal=Caducado&ventanaDescuento=SinDescuento")).Should().Equal("Z-0032", "Z-0033");
        (await Numeros("estadoLegal=Caducado&etapaSimit=Comparendo&ventanaDescuento=SinDescuento")).Should().Equal("Z-0033");
        (await Numeros("etapaSimit=multa")).Should().Equal("Z-0030", "Z-0032");
        (await Numeros("etapaSimit=Multa,Inventada")).Should().Equal("Z-0030", "Z-0032");
        (await Numeros("etapaSimit=Inventada")).Should().BeEmpty();
        (await Numeros("ventanaDescuento=Inventada")).Should().BeEmpty();

        // Excel: «Caducado el dd/mm/aaaa» solo cuando está caducado, y la etapa con su nombre.
        var caducado = await Comparendo(empresa, "Z0032");
        var r = await cliente.GetAsync("/api/v1/comparendos/comparendos/excel?orden=numero&columnas=numero,plazoLegal,etapaSimit", ct);
        r.EnsureSuccessStatusCode();
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(await r.Content.ReadAsByteArrayAsync(ct)));
        using var hoja = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var filas = System.Xml.Linq.XDocument.Load(hoja).Descendants(ns + "row").Select(x => x.Elements(ns + "c").Select(c => c.Value).Where(v => v.Length > 0).ToList()).ToList();
        filas[0].Should().Equal("Número", "Plazo legal", "Etapa en SIMIT");
        var fecha = caducado.FechaCaducidad!.Value.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        filas.Single(f => f[0] == "Z-0032").Should().Equal("Z-0032", $"Caducado el {fecha}", "Multa");
        filas.Single(f => f[0] == "Z-0030").Should().Equal("Z-0030", "Multa");
    }
}

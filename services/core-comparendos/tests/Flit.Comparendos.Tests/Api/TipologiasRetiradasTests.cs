using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Dp;
using Flit.Comparendos.Domain.Modelo;
using Flit.Queries.Domain;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0 (S2.4): ocho tipologías pasaron a ser argumentos de la carta. Se apagan una sola vez y lo ya enviado conserva su nombre.</summary>
public sealed class TipologiasRetiradasTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Base = "/api/v1/comparendos";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private Task ArrancarAsync() => api.EnDbAsync(db => Semillas.SembrarAsync(db, api.Reloj, Ct));

    private async Task<Dictionary<string, bool>> ActivasAsync() =>
        (await Super.GetFromJsonAsync<JsonElement>($"{Base}/admin/tipologias", Ct)).EnumerateArray().ToDictionary(t => t.GetProperty("codigo").GetString()!, t => t.GetProperty("activo").GetBoolean());

    private Task<List<string>> RetirosAsync() => api.EnDbAsync(db => (from a in db.AuditoriasConfiguracion
                                                                     join t in db.Tipologias on a.EntidadId equals t.Id.ToString()
                                                                     where a.Entidad == "tipologia_dp" && a.Accion == "RETIRAR"
                                                                     select t.Codigo).ToListAsync(Ct));

    private async Task<List<string>> DeLaEmpresaAsync(Guid empresa) =>
        [.. (await api.Cliente(new UsuarioDePrueba(empresa, [])).GetFromJsonAsync<JsonElement>($"{Base}/tipologias?soloHabilitadas=true", Ct)).EnumerateArray().Select(t => t.GetProperty("codigo").GetString()!)];

    /// <summary>Como estaba un ambiente antes de DP 2.0: todas activas y sin rastro del retiro.</summary>
    private Task ComoAntesAsync() => api.EnDbAsync(async db =>
    {
        await db.AuditoriasConfiguracion.Where(a => a.Accion == "RETIRAR").ExecuteDeleteAsync(Ct);
        await db.Tipologias.ExecuteUpdateAsync(u => u.SetProperty(t => t.Activo, true), Ct);
    });

    private Task<Guid> IdAsync(string codigo) => api.EnDbAsync(db => db.Tipologias.Where(t => t.Codigo == codigo).Select(t => t.Id).SingleAsync(Ct));

    private Task HabilitarAsync(Guid empresa, Guid tipologia) => api.EnDbAsync(async db =>
    {
        db.TipologiasEmpresa.Add(new TipologiaEmpresa { TenantId = empresa, TipologiaId = tipologia, Habilitada = true, Automatizable = true, CreadoEn = api.Reloj.Ahora });
        await db.SaveChangesAsync(Ct);
    });

    [Fact(DisplayName = "Un ambiente nuevo nace con las ocho apagadas y las tres que siguen encendidas")]
    public async Task AmbienteNuevo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await api.EnDbAsync(async db =>
        {
            await db.AuditoriasConfiguracion.Where(a => a.Accion == "RETIRAR").ExecuteDeleteAsync(Ct);
            await db.PlantillaVersiones.Where(v => db.Plantillas.Any(p => p.Id == v.PlantillaId && p.TipologiaId != null)).ExecuteDeleteAsync(Ct);
            await db.Plantillas.Where(p => p.TipologiaId != null).ExecuteDeleteAsync(Ct);
            await db.TipologiasEmpresa.ExecuteDeleteAsync(Ct);
            await db.Tipologias.ExecuteDeleteAsync(Ct);
        });

        await ArrancarAsync();

        var activas = await ActivasAsync();
        activas.Where(t => !t.Value).Select(t => t.Key).Should().BeEquivalentTo(TipologiasRetiradas.Codigos);
        activas.Where(t => t.Value).Select(t => t.Key).Should().BeEquivalentTo(["DA", "AN", "AA"]);
        (await RetirosAsync()).Should().BeEquivalentTo(TipologiasRetiradas.Codigos);
    }

    [Fact(DisplayName = "En un ambiente que ya existía se apagan sin tocar lo de cada empresa ni lo que creó un administrador, y dejan de ofrecerse")]
    public async Task AmbienteExistente()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await ComoAntesAsync();
        var empresa = Guid.NewGuid();
        var creada = await Super.PostAsJsonAsync($"{Base}/admin/tipologias", Datos("PROPIA-1", "PRO"), Ct);
        creada.EnsureSuccessStatusCode();
        foreach (var codigo in new[] { "DCI", "DA", "PROPIA-1" })
            await HabilitarAsync(empresa, await IdAsync(codigo));
        (await DeLaEmpresaAsync(empresa)).Should().BeEquivalentTo(["DCI", "DA", "PROPIA-1"]);

        await ArrancarAsync();

        var activas = await ActivasAsync();
        TipologiasRetiradas.Codigos.Should().OnlyContain(c => !activas[c]);
        activas["PROPIA-1"].Should().BeTrue("la creó un administrador");
        (await DeLaEmpresaAsync(empresa)).Should().BeEquivalentTo(["DA", "PROPIA-1"], "la retirada no se ofrece aunque la tuviera");
        (await api.EnDbAsync(db => db.TipologiasEmpresa.Where(h => h.TenantId == empresa).ToListAsync(Ct)))
            .Should().HaveCount(3).And.OnlyContain(h => h.Habilitada && h.Automatizable && h.ActualizadoEn == null, "con la versión anterior todo sigue como estaba");
    }

    [Fact(DisplayName = "Se apagan una sola vez: si un administrador reactiva una, el siguiente arranque la respeta y la empresa la vuelve a ver")]
    public async Task SegundoArranque()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await ComoAntesAsync();
        await ArrancarAsync();
        var (empresa, dci) = (Guid.NewGuid(), await IdAsync("DCI"));
        await HabilitarAsync(empresa, dci);
        (await Super.PutAsJsonAsync($"{Base}/admin/tipologias/{dci}", Datos("DCI", "DCI"), Ct)).EnsureSuccessStatusCode();

        await ArrancarAsync();

        (await ActivasAsync())["DCI"].Should().BeTrue("un administrador la reactivó");
        (await DeLaEmpresaAsync(empresa)).Should().Equal("DCI");
        (await RetirosAsync()).Should().BeEquivalentTo(TipologiasRetiradas.Codigos, "se retira una sola vez");
    }

    private static object Datos(string codigo, string prefijo) => new
    {
        codigo, nombre = $"Tipología {codigo}", descripcionJuridica = "Fundamento de prueba.", prefijoRadicado = prefijo, estadosLegalesPermitidos = new[] { "EnTiempo" }, permiteMasivo = false,
        plazoRespuestaOtDiasHabiles = 15, activo = true,
    };

    [Fact(DisplayName = "Un derecho de petición enviado con una retirada conserva su nombre en el detalle, los filtros, el reporte y el Excel")]
    public async Task LosDeAntes_ConservanSuNombre()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        await ArrancarAsync();
        await api.EnDbAsync(db => db.Tipologias.Where(t => t.Codigo == "DPR").ExecuteUpdateAsync(u => u.SetProperty(t => t.Activo, false), Ct));
        var (dpr, nombre) = await api.EnDbAsync(async db => { var t = await db.Tipologias.SingleAsync(x => x.Codigo == "DPR", Ct); return (t.Id, t.Nombre); });
        var empresa = await EmpresaAsync(api, dp: true, reportes: true);
        var id = (await IngresarAsync(api, empresa, Item("RETIRADA-1"))).Values.Single();
        await api.EnDbAsync(async db =>
        {
            var c = await db.Comparendos.SingleAsync(x => x.Id == id, Ct);
            c.TieneDp = true;
            db.DerechosPeticion.Add(new DerechoPeticion
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, ComparendoId = id, TipologiaId = dpr, PlantillaVersionId = Guid.NewGuid(), Radicado = "DPR-261005-001", OrganismoTransitoId = c.OrganismoTransitoId!.Value,
                DocumentoArchivoId = Guid.NewGuid(), Estado = EstadoDp.Enviado, FechaRadicacion = new DateOnly(2026, 10, 5), EnviadoPor = Guid.NewGuid(), CreadoEn = c.CreadoEn,
            });
            await db.SaveChangesAsync(Ct);
        });
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.ReportesVer, Permisos.ReportesConsultas]));

        (await cliente.GetAsync($"{Base}/comparendos/{id}", Ct)).EnsureSuccessStatusCode();
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{id}", Ct)).GetProperty("dp").GetProperty("tipologia").ToString().Should().Contain(nombre);
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos?tipologia=DPR", Ct)).GetProperty("total").GetInt32().Should().Be(1);

        var campos = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/consultas/fields", Ct);
        campos.ToString().Should().Contain(dpr.ToString()).And.Contain($"\"{nombre}\"");
        var consulta = await cliente.PostAsJsonAsync($"{Base}/reportes/consultas/run", new
        {
            fechas = new { campo = ComparendoQueryFieldCatalog.FechaImposicion, preset = QueryRangePreset.Personalizado, from = new DateOnly(2026, 9, 1), to = new DateOnly(2026, 10, 9) },
            condiciones = new[] { new { fieldId = ComparendoQueryFieldCatalog.DpTipologia, @operator = QueryOperator.EsAlguno, values = new[] { dpr.ToString() } } }, columnas = Array.Empty<string>(),
        }, Ct);
        var fila = (await consulta.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("filas").EnumerateArray().Single().Deserialize<ComparendoQueryRow>(JsonSerializerOptions.Web)!;
        fila.DpTipologia.Should().Be(nombre);
        EnvioConsultasProgramadas.Columnas["dpTipologia"].Celda(fila).ToString().Should().Contain(nombre, "es la columna «Tesis» del Excel");

        var reporte = (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/reportes/gerente/dp?desde=2026-10-01&hasta=2026-10-09", Ct)).GetProperty("tipologias").EnumerateArray().Single();
        (reporte.GetProperty("codigo").GetString(), reporte.GetProperty("nombre").GetString()).Should().Be(("DPR", nombre));
    }
}

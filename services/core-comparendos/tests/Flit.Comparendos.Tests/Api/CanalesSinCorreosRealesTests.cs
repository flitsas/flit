using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Un ambiente donde nadie pidió los correos reales, como DEV y QA.</summary>
public sealed class ApiSinCorreosReales : ApiDePrueba
{
    protected override IDictionary<string, string?> Configuracion() => new Dictionary<string, string?> { ["Comparendos:Organismos:CorreosReales"] = null };
}

/// <summary>
/// Fuera de producción las semillas no ponen el correo real de una secretaría. En DEV y QA el catálogo tiene el correo de quien prueba; las semillas traen
/// los de verdad: la del directorio de cartas (que va antes que el catálogo) y la del catálogo, que llena al organismo que quede sin correo.
/// </summary>
public sealed class CanalesSinCorreosRealesTests(ApiSinCorreosReales api) : IClassFixture<ApiSinCorreosReales>
{
    private const string DeQuienPrueba = "pruebas@flit.test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BaseNueva_SinConfigurarNingunOrganismoTraeCorreo_YConPermisoSi()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await using var nueva = new ApiSinCorreosReales();
        await nueva.InitializeAsync();
        async Task<(int Catalogo, int Directorio)> TrasArrancarAsync(bool correosReales)
        {
            await nueva.EnDbAsync(db => Semillas.SembrarAsync(db, nueva.Reloj, Ct, correosReales: correosReales));
            return (await nueva.EnDbAsync(db => db.OrganismosTransito.CountAsync(o => o.CorreosRadicacion.Count > 0, Ct)),
                (await nueva.EnDbAsync(db => db.OrganismosCanalDp.Select(c => c.Correos).ToListAsync(Ct))).Count(c => c.Contains('@')));
        }

        // El primer arranque crea los organismos; el segundo los encuentra ya sin correo.
        (await nueva.EnDbAsync(db => db.OrganismosTransito.AnyAsync(o => o.CorreosRadicacion.Count > 0, Ct))).Should().BeFalse();
        (await TrasArrancarAsync(correosReales: false)).Should().Be((0, 0));
        var (catalogo, directorio) = await TrasArrancarAsync(correosReales: true);
        catalogo.Should().BePositive("con el permiso se cargan los de la semilla");
        directorio.Should().BePositive("con el permiso se cargan los de la semilla");
    }

    [Fact]
    public async Task SinConfigurar_LasCartasSoloVanAlCorreoDelCatalogo_YConPermisoVanAlDelDirectorio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await api.EnDbAsync(db => db.Database.ExecuteSqlAsync($"UPDATE comparendos.organismo_transito SET correos_radicacion = ARRAY[{DeQuienPrueba}]", Ct));
        // El que puso una persona se respeta en cualquier ambiente.
        var manual = await UnoAsync("11001000");
        await api.EnDbAsync(async db =>
        {
            var fila = await db.OrganismosCanalDp.SingleAsync(x => x.OrganismoTransitoId == manual, Ct);
            (fila.Origen, fila.Canal, fila.Correos) = ("MANUAL", CanalRadicacionDp.Correo, """[{"correo":"a-mano@flit.test","uso":"Peticiones"}]""");
            return await db.SaveChangesAsync(Ct);
        });

        (await DestinatariosAsync()).Should().BeEquivalentTo(DeQuienPrueba, "a-mano@flit.test");

        await SembrarAsync(conCorreos: true);
        (await DestinatariosAsync()).Should().Contain(["alcaldia@obando-valle.gov.co", "a-mano@flit.test"], "con el permiso se usan los del directorio");

        // Si se quita el permiso, los que ya estaban guardados también salen.
        await SembrarAsync(conCorreos: false);
        (await DestinatariosAsync()).Should().BeEquivalentTo(DeQuienPrueba, "a-mano@flit.test");
        (await api.EnDbAsync(db => db.OrganismosCanalDp.CountAsync(x => x.Origen == CanalesDpSemilla.Origen && x.Canal == CanalRadicacionDp.Correo && x.Comprobado, Ct))).Should().Be(0, "nadie ha comprobado los del catálogo");
        (await api.EnDbAsync(db => db.OrganismosCanalDp.CountAsync(x => x.Canal == CanalRadicacionDp.Portal && x.EnlacePortal != null, Ct))).Should().BePositive("por dónde recibe cada uno se conserva");
    }

    [Theory]
    [InlineData("true", null, "no tiene Comparendos:Organismos:CorreosReales=true")]
    [InlineData("true", "si", "no tiene Comparendos:Organismos:CorreosReales=true")]
    [InlineData(null, "true", "le llegaría a una secretaría de tránsito de verdad")]
    [InlineData("true", "true", null)]
    [InlineData(null, null, null)]
    public void AlArrancar_AvisaSiLosCorreosNoCorrespondenAlAmbiente(string? produccion, string? reales, string? aviso)
    {
        var registro = new Registro();
        AvisoCorreosReales.Revisar(registro, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Comparendos:Buzon:Produccion"] = produccion,
            ["Comparendos:Organismos:CorreosReales"] = reales,
        }).Build());

        if (aviso is null)
            registro.Avisos.Should().BeEmpty();
        else
            registro.Avisos.Should().ContainSingle().Which.Should().Contain(aviso);
    }

    private sealed class Registro : ILogger
    {
        public List<string> Avisos { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Avisos.Add(formatter(state, exception));
    }

    private Task<Guid> UnoAsync(string codigo) => api.EnDbAsync(db => db.OrganismosTransito.Where(o => o.Codigo == codigo).Select(o => o.Id).SingleAsync(Ct));

    private Task<int> SembrarAsync(bool conCorreos) => api.EnDbAsync(async db =>
    {
        await CanalesDpSemilla.SembrarAsync(db, api.Reloj.Ahora, conCorreos, Ct);
        return await db.SaveChangesAsync(Ct);
    });

    /// <summary>Todos los correos a los que podría salir una carta de cualquier organismo, en destino o en copia.</summary>
    private Task<List<string>> DestinatariosAsync() => api.EnDbAsync(async db =>
    {
        var canales = await new CanalesDp(db).DeAsync(await db.OrganismosTransito.Select(o => o.Id).ToListAsync(Ct), Ct);
        return canales.Values.SelectMany(c => c.Destino.Concat(c.Copia)).Distinct().ToList();
    });
}

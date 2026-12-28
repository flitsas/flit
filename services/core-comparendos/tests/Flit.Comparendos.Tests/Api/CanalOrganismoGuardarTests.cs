using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0: qué queda al guardar el canal de un organismo.</summary>
public sealed class CanalOrganismoGuardarTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static readonly CorreoOrganismoDto Pqr = new("pqr@movilidad.test", "Peticiones");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Uno del catálogo que nadie ha guardado.</summary>
    private Task<Guid> SinGuardarAsync() => api.EnDbAsync(db => db.OrganismosTransito.Where(o => !db.OrganismosCanalDp.Any(c => c.OrganismoTransitoId == o.Id)).OrderBy(o => o.Codigo).Select(o => o.Id).FirstAsync(Ct));

    private Task<HttpResponseMessage> GuardarAsync(Guid organismo, string canal, CorreoOrganismoDto[] correos, string? instrucciones, bool comprobado) =>
        api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true))
            .PutAsJsonAsync($"/api/v1/comparendos/admin/canales-dp/{organismo}", new DatosCanalOrganismo(canal, correos, null, instrucciones, null, null, null, comprobado), Ct);

    [Fact]
    public async Task LaFechaDeComprobacion_SoloCambiaSiCambiaADondeSeEscribe()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var organismo = await SinGuardarAsync();
        async Task<string?> GuardadoElAsync(int dia, string canal, CorreoOrganismoDto[] correos, string? instrucciones = null, bool comprobado = true)
        {
            api.Reloj.Hoy(new DateOnly(2026, 11, dia));
            var r = await GuardarAsync(organismo, canal, correos, instrucciones, comprobado);
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
            return (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("comprobadoEn").GetString();
        }

        CorreoOrganismoDto[] dos = [Pqr, new("archivo@movilidad.test", "Comparendos")];
        (await GuardadoElAsync(2, "Correo", [Pqr], comprobado: false)).Should().BeNull();
        (await GuardadoElAsync(3, "Correo", [Pqr])).Should().Be("2026-11-03", "se acaba de comprobar");
        (await GuardadoElAsync(4, "Correo", [Pqr], "Radicación en línea")).Should().Be("2026-11-03", "nadie volvió a comprobar los correos");
        (await GuardadoElAsync(5, "Correo", dos, "Radicación en línea")).Should().Be("2026-11-05");
        (await GuardadoElAsync(6, "Presencial", dos, "Radicación en línea")).Should().Be("2026-11-06");
        (await GuardadoElAsync(7, "Presencial", dos, "Radicación en línea", comprobado: false)).Should().BeNull();
        (await GuardadoElAsync(9, "Presencial", dos, "Radicación en línea")).Should().Be("2026-11-09");
    }

    [Fact]
    public async Task DosPersonasGuardanALaVezPorPrimeraVez_LaSegundaRecibe409()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var organismo = await SinGuardarAsync();
        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var segunda = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // La primera ya escribió y no ha confirmado: la segunda no ve su fila y queda esperando al insertar la suya.
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            db.OrganismosCanalDp.Add(new OrganismoCanalDp { OrganismoTransitoId = organismo, Correos = CanalesDp.AJson([Pqr]), CreadoEn = api.Reloj.Ahora });
            await db.SaveChangesAsync(Ct);
            var pedido = GuardarAsync(organismo, "Presencial", [], null, false);
            for (var i = 0; i < 100 && !await EsperandoAsync(); i++)
                await Task.Delay(100, Ct);
            pedido.IsCompleted.Should().BeFalse();
            await tx.CommitAsync(Ct);
            return await pedido;
        });

        (segunda.StatusCode, (await segunda.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()).Should().Be((HttpStatusCode.Conflict, "CANAL_CAMBIO"));
        (await api.EnDbAsync(x => x.OrganismosCanalDp.Where(c => c.OrganismoTransitoId == organismo).Select(c => c.Canal).SingleAsync(Ct))).ToString().Should().Be("Correo", "queda lo de la primera");

        Task<bool> EsperandoAsync() => api.EnDbAsync(async x =>
            (await x.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").ToListAsync(Ct))[0] > 0);
    }
}

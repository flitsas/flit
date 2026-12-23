using FluentAssertions;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (S1) — dos cargas a la vez con la misma placa nueva terminan sin 23505 y la compañía queda con una sola placa;
/// una placa ya registrada se enlaza a la existente.
/// </summary>
public sealed class AltaConcurrentePlacasTests
{
    [Fact]
    public async Task Dos_lotes_simultaneos_con_la_misma_placa_nueva_terminan_sin_error()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "OTR001");
        var loteA = await flota.LoteAsync(TipoLiquidacion.Masiva, ct);
        var loteB = await flota.LoteAsync(TipoLiquidacion.Masiva, ct);
        using var barrera = new Barrier(2);

        async Task CargarAsync(Guid lote)
        {
            await using var db = flota.Contexto();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            barrera.SignalAndWait(ct);
            await ServicioHistorialPlaca.MaterializarAsync(db, flota.Empresa, lote, [(1, "NUE123")], manual: false, DateTimeOffset.UtcNow, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        await Task.WhenAll(Task.Run(() => CargarAsync(loteA), ct), Task.Run(() => CargarAsync(loteB), ct));

        await using var lectura = flota.Contexto();
        var placas = await lectura.Set<PlacaCompania>().Where(p => p.Placa == "NUE123").ToListAsync(ct);
        placas.Should().ContainSingle();
        (await flota.ItemsDeLoteAsync(loteA, ct)).Should().ContainSingle().Which.PlacaCompaniaId.Should().Be(placas[0].Id);
        (await flota.ItemsDeLoteAsync(loteB, ct)).Should().ContainSingle().Which.PlacaCompaniaId.Should().Be(placas[0].Id);
    }

    [Fact]
    public async Task Una_placa_ya_registrada_se_enlaza_a_la_existente()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var lote = await flota.LoteAsync(TipoLiquidacion.Masiva, ct);

        await using (var db = flota.Contexto())
        {
            await ServicioHistorialPlaca.MaterializarAsync(db, flota.Empresa, lote, [(1, "ABC123")], manual: true, DateTimeOffset.UtcNow, ct);
            await db.SaveChangesAsync(ct);
        }

        await using var lectura = flota.Contexto();
        (await lectura.Set<PlacaCompania>().CountAsync(p => p.Placa == "ABC123", ct)).Should().Be(1);
        (await flota.ItemsDeLoteAsync(lote, ct)).Single().PlacaCompaniaId.Should().Be(flota.Items[0].PlacaCompaniaId);
    }
}

using FluentAssertions;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Tests.Api;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>HU #14959 (S3) — el arnés <see cref="EntornoFlota"/> siembra un tenant propio y aísla los datos entre entornos.</summary>
public sealed class EntornoFlotaTests
{
    [Fact]
    public async Task Siembra_compania_lote_items_e_intentos_en_un_tenant_propio()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123", "XYZ987");

        await using var db = flota.Contexto();
        (await db.Set<Liquidacion>().CountAsync(ct)).Should().Be(1);
        (await db.Set<LiquidacionItem>().CountAsync(ct)).Should().Be(2);
        (await db.Set<LiquidacionItemIntento>().CountAsync(ct)).Should().Be(2);
        (await db.Set<PlacaCompania>().Select(p => p.TenantId).Distinct().SingleAsync(ct)).Should().Be(flota.Empresa);
    }

    [Fact]
    public async Task Dos_entornos_en_paralelo_no_ven_los_datos_del_otro()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        var entornos = await Task.WhenAll(EntornoFlota.CrearAsync(api, ct, "ABC123"), EntornoFlota.CrearAsync(api, ct, "ABC123"));

        foreach (var flota in entornos)
        {
            await using var db = flota.Contexto();
            var items = await db.Set<LiquidacionItem>().AsNoTracking().ToListAsync(ct);
            items.Should().ContainSingle().Which.TenantId.Should().Be(flota.Empresa);
        }
    }
}

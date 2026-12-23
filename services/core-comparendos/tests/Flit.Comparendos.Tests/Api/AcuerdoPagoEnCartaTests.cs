using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0 (S2.4): el acuerdo de pago llega a la carta aunque la fuente no mande el código de cartera.</summary>
public sealed class AcuerdoPagoEnCartaTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    [Fact(DisplayName = "La carta sabe cuáles tienen acuerdo de pago, lo diga el código, la cartera o el estado de la fuente")]
    public async Task ElAcuerdo_LlegaALaCarta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("ACUERDO", 4);
        await Api.EnDbAsync(async db =>
        {
            await db.Comparendos.Where(c => c.Id == ids[1]).ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoCarteraCodigo, "14"), Ct);
            await db.Comparendos.Where(c => c.Id == ids[2]).ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoCartera, "Acuerdo de pago"), Ct);
            await db.Comparendos.Where(c => c.Id == ids[3]).ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoFuente, "ACUERDO DE PAGO"), Ct);
        });

        var (_, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();

        Api.Armadas.Single(s => s.Radicado == radicado).Renglones.Where(r => r.AcuerdoPago).Select(r => r.ComparendoId).Should().BeEquivalentTo([ids[1], ids[2], ids[3]]);
    }
}

using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Ejecucion;

/// <summary>
/// El POST al scraper no repite un departamento que ya tiene una placa en vuelo. Al cerrarla, entra la siguiente.
/// Dos departamentos distintos salen en la misma pasada.
/// </summary>
public sealed class CupoDepartamentoDespachoTests
{
    [Fact]
    public async Task No_hay_segundo_post_del_mismo_departamento_hasta_que_el_primero_termina()
    {
        var ct = TestContext.Current.CancellationToken;
        var proveedor = EntornoEjecucion.ProveedorQueAcepta();
        await using var api = await EntornoEjecucion.ConApiAsync(proveedor, new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001", "ANT002"], ct);

        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(1);
        var filas = new List<LiquidacionItem>();
        foreach (var id in items)
            filas.Add(await EntornoEjecucion.ItemAsync(api, empresa, id, ct));
        var enviado = filas.Should().ContainSingle(i => i.Estado == EstadoItem.Enviado).Subject;
        var espera = filas.Should().ContainSingle(i => i.Estado == EstadoItem.Pendiente).Subject;
        espera.DepartamentoCodigo.Should().Be("05");

        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => i.Id == enviado.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Estado, EstadoItem.Exitoso), ct);
        }

        await using (var scope = api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<DespachadorEnvio>().LlenarAsync(ct)).Should().Be(1);

        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(2);
        (await EntornoEjecucion.ItemAsync(api, empresa, espera.Id, ct)).Estado.Should().Be(EstadoItem.Enviado);
    }

    [Fact]
    public async Task Dos_departamentos_distintos_salen_en_la_misma_pasada()
    {
        var ct = TestContext.Current.CancellationToken;
        var proveedor = EntornoEjecucion.ProveedorQueAcepta();
        var runt = new RuntDePrueba
        {
            Responder = placa => new ConsultaRunt.Encontrado(
                placa.StartsWith("CUN", StringComparison.Ordinal) ? RuntDePrueba.Cundinamarca() : RuntDePrueba.Antioquia()),
        };
        await using var api = await EntornoEjecucion.ConApiAsync(proveedor, runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001", "CUN001"], ct);

        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(2);
    }
}

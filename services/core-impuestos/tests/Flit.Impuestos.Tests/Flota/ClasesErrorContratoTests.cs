using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.ApiLiquidacion;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (C5, M4 <c>ClasesErrorContrato</c>) — las clases nuevas se guardan en ítem e intento (CHECK ampliado),
/// <c>sin_obligacion</c> con su motivo es éxito y nunca paz y salvo, y un código fuera de contrato queda en DEPENDE con el evento
/// <c>codigo_scraper_fuera_de_contrato</c> sin datos del propietario.
/// </summary>
/// <example>
/// <code>
/// await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", errorCode: "debt_not_liquidable"), ct);
/// </code>
/// </example>
public sealed class ClasesErrorContratoTests
{
    [Theory]
    [InlineData("debt_not_liquidable", ClaseError.GestionDirecta)]
    [InlineData("parse_error", ClaseError.Operacion)]
    public async Task C5_las_clases_nuevas_se_guardan_en_el_item_y_su_intento(string codigo, ClaseError clase)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await SembrarAsync(api, ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", errorCode: codigo, errorMessage: "mensaje del portal"), ct);

        var fila = await R.ItemAsync(api, empresa, item, ct);
        fila.Estado.Should().Be(EstadoItem.Error);
        fila.ErrorClase.Should().Be(clase);
        fila.CapaFallo.Should().Be(CapaFallo.Impuesto);
        await using var db = api.Contexto(empresa);
        (await db.Set<LiquidacionItemIntento>().AsNoTracking().SingleAsync(t => t.ItemId == item && t.Abierto, ct)).ErrorClase.Should().Be(clase);
    }

    [Fact]
    public async Task C5_sin_obligacion_excluido_es_exito_y_no_paz_y_salvo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await SembrarAsync(api, ct);
        const string resultado = """{"status":"sin_obligacion","statusReason":{"code":"excluido","message":"registrado como excluido"},"plateNumber":"LHQ479","department":{"code":"11","name":"BOGOTA D.C."},"pendingPeriods":[],"totals":null,"lastPayment":null,"clearance":null,"consolidatedFileId":null,"validations":[],"warnings":[],"error":null}""";
        var consulta = $$"""{"id":"c-1","status":"succeeded","attempt":1,"error_code":null,"error_message":null,"file_errors":[],"callback_url":null,"result":{{resultado}},"created_at":"2026-11-25T15:01:00Z","finished_at":"2026-11-25T15:01:35Z"}""";

        await R.AplicarAsync(api, empresa, item, consulta, ct);

        var fila = await R.ItemAsync(api, empresa, item, ct);
        fila.Estado.Should().Be(EstadoItem.Exitoso);
        fila.ResultadoStatus.Should().Be("sin_obligacion").And.NotBe("paz_y_salvo");
        fila.CapaFallo.Should().BeNull();
        await using var db = api.Contexto(empresa);
        (await db.Set<LiquidacionItemIntento>().AsNoTracking().SingleAsync(t => t.ItemId == item && t.Abierto, ct)).StatusMotivo.Should().Be("excluido");
    }

    [Fact]
    public async Task C5_codigo_fuera_de_contrato_es_depende_con_evento_sin_datos()
    {
        var ct = TestContext.Current.CancellationToken;
        using var logs = new RegistroDeLogs();
        await using var api = await R.ConApiAsync(logs: logs);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await SembrarAsync(api, ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", errorCode: "job_not_retryable", errorMessage: "no"), ct);

        (await R.ItemAsync(api, empresa, item, ct)).ErrorClase.Should().Be(ClaseError.Depende);
        logs.Todo.Should().Contain("codigo_scraper_fuera_de_contrato").And.Contain("job_not_retryable")
            .And.NotContain("PROPIETARIO PRUEBA").And.NotContain("LHQ479");
    }

    private static async Task<(Guid Empresa, Guid Item)> SembrarAsync(ApiDePrueba api, CancellationToken ct)
    {
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["LHQ479"], ct, EstadoItem.Enviado);
        await using var db = api.Contexto(empresa);
        await db.Set<LiquidacionItem>().Where(i => i.Id == items[0]).ExecuteUpdateAsync(s => s.SetProperty(i => i.ConsultaApiId, "c-1"), ct);
        return (empresa, items[0]);
    }
}

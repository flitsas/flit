using Flit.Impuestos.Api.Modulos.Libro;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E1, E3) — esquema del libro mayor (M7) y su proyección: obligaciones, pagos y presupuestos con sus índices y sin tabla
/// de calendario; la unicidad por placa y vigencia; el resultado aplicado proyecta el libro (paz y salvo ⇒ PAGADA inferida); un
/// attempt menor no proyecta; el backfill es idempotente.
/// </summary>
/// <example>
/// <code>
/// await using var api = await EntornoResultados.ConApiAsync();
/// var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
/// </code>
/// </example>
public sealed class LibroMayorTests
{
    [Fact]
    public async Task E1_tablas_e_indices_creados_sin_calendario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        var tablas = (await SqlFlota.FilasAsync(api, "SELECT table_name FROM information_schema.tables WHERE table_schema = 'impuestos'", ct))
            .Select(f => (string)f["table_name"]!).ToList();
        var indices = (await SqlFlota.FilasAsync(api, "SELECT indexname FROM pg_indexes WHERE schemaname = 'impuestos'", ct))
            .Select(f => (string)f["indexname"]!).ToList();

        tablas.Should().Contain(["obligaciones_fiscales", "pagos_obligacion", "presupuestos_anuales"]);
        tablas.Should().NotContain(t => t.Contains("calendario", StringComparison.Ordinal));
        indices.Should().Contain(["ux_obligacion", "ix_oblig_tenant_estado", "ix_oblig_tenant_depto", "ix_oblig_tenant_vencimiento", "ix_pagos_obligacion_obligacion"]);
    }

    [Fact]
    public async Task E1_obligacion_duplicada_la_rechaza_la_base()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var placa = flota.Items[0].PlacaCompaniaId!.Value;
        const string Sql = """
            INSERT INTO impuestos.obligaciones_fiscales (id, tenant_id, placa_compania_id, vigencia, estado, primer_intento_id, primera_observacion,
              ultimo_intento_deuda_id, ultima_observacion_deuda, actualizado_en)
            VALUES (gen_random_uuid(), @t, @p, 2026, 'ABIERTA', gen_random_uuid(), now(), gen_random_uuid(), now(), now())
            """;

        await SqlFlota.EjecutarAsync(api, Sql, ct, ("t", flota.Empresa), ("p", placa));
        var segunda = () => SqlFlota.EjecutarAsync(api, Sql, ct, ("t", flota.Empresa), ("p", placa));

        (await segunda.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("23505");
    }

    [Fact]
    public async Task E3_el_pago_verificado_entra_al_libro_como_pagada_inferida()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "LHQ479");
        var deuda = await ItemEnviadoAsync(flota, "c-deuda", ct);
        (await EntornoResultados.AplicarAsync(api, flota.Empresa, deuda, EntornoResultados.Consulta("c-deuda"), ct)).Should().Be(Aplicacion.Aplicado);
        (await ObligacionesAsync(flota, ct)).Single().Estado.Should().Be(EstadosObligacion.Abierta);

        var verificar = await ItemEnviadoAsync(flota, "c-verifica", ct);
        (await EntornoResultados.AplicarAsync(api, flota.Empresa, verificar, EntornoResultados.Consulta("c-verifica", resultStatus: "paz_y_salvo"), ct))
            .Should().Be(Aplicacion.Aplicado);

        var o = (await ObligacionesAsync(flota, ct)).Single();
        o.Vigencia.Should().Be(2025);
        o.Estado.Should().Be(EstadosObligacion.Pagada);
        o.CierreRegla.Should().Be(ReglasCierre.PazYSalvo);
        o.PagoFuente.Should().Be(FuentesPago.Inferido);
        o.ValorPagado.Should().Be(771_700m);
        o.TotalInicial.Should().Be(771_700m, "totalToPay ya incluye otherCharges");
    }

    [Fact]
    public async Task E3_attempt_menor_no_se_proyecta()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var placa = flota.Items[0].PlacaCompaniaId!.Value;
        var intento = Guid.NewGuid();
        var t = DateTimeOffset.UtcNow;
        ObservacionLibro Obs(int attempt, decimal total) => new(flota.Empresa, placa, intento, attempt, t, "succeeded", "con_deuda", null, "05",
            [new VigenciaObservada(2026, null, total, 0m, 0m, 10_000m, total, null, false)], null);

        await using (var db = flota.Contexto())
        {
            (await ProyectorLibro.ProyectarAsync(db, Obs(2, 900_000m), ct)).Should().BeTrue();
            await db.SaveChangesAsync(ct);
        }

        await using (var db = flota.Contexto())
        {
            (await ProyectorLibro.ProyectarAsync(db, Obs(1, 1_000m), ct)).Should().BeFalse();
            await db.SaveChangesAsync(ct);
        }

        (await ObligacionesAsync(flota, ct)).Single().TotalUltimo.Should().Be(900_000m);
    }

    [Fact]
    public async Task E3_backfill_idempotente()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var item = flota.Items[0];
        // El intento 1 está cerrado (inmutable, M2): se reescribe con el bypass del backfill.
        await SqlFlota.EjecutarAsync(api, """
            SELECT set_config('impuestos.reescribir_intentos', 'on', true);
            UPDATE impuestos.liquidacion_item_intentos SET estado = 'EXITOSO', resultado_status = 'con_deuda', error_codigo = NULL, error_clase = NULL,
              terminado_en = now() - interval '30 days', consultado_en = now() - interval '30 days' WHERE item_id = @i;
            """, ct, ("i", item.Id));
        await using (var db = flota.Contexto())
        {
            db.Add(new LiquidacionPeriodo { ItemId = item.Id, TenantId = flota.Empresa, IntentoNumero = 1, Periodo = "2025", TotalAPagar = 800_000m, Descuentos = 5_000m });
            db.Add(new LiquidacionPeriodo { ItemId = item.Id, TenantId = flota.Empresa, IntentoNumero = 2, Periodo = "2026", TotalAPagar = 884_000m, Descuentos = 8_000m });
            await db.SaveChangesAsync(ct);
        }

        await SqlFlota.EjecutarAsync(api, "UPDATE impuestos.placas_compania SET libro_intento_id = NULL WHERE tenant_id = @t", ct, ("t", flota.Empresa));
        await using var scope = api.App.Services.CreateAsyncScope();
        var backfill = scope.ServiceProvider.GetRequiredService<BackfillLibroMayor>();

        await backfill.EjecutarAsync(ct);
        var primera = (await ObligacionesAsync(flota, ct)).Select(o => (o.Vigencia, o.Estado, o.TotalUltimo, o.ValorPagado, o.CierreRegla)).OrderBy(x => x.Vigencia).ToList();
        await SqlFlota.EjecutarAsync(api, "UPDATE impuestos.placas_compania SET libro_intento_id = NULL WHERE tenant_id = @t", ct, ("t", flota.Empresa));
        await backfill.EjecutarAsync(ct);
        var segunda = (await ObligacionesAsync(flota, ct)).Select(o => (o.Vigencia, o.Estado, o.TotalUltimo, o.ValorPagado, o.CierreRegla)).OrderBy(x => x.Vigencia).ToList();

        primera.Should().HaveCount(2);
        primera[0].Estado.Should().Be(EstadosObligacion.Pagada, "2025 desaparece en la ejecución siguiente con deuda");
        primera[1].Estado.Should().Be(EstadosObligacion.Abierta);
        segunda.Should().Equal(primera);
    }

    private static async Task<Guid> ItemEnviadoAsync(EntornoFlota flota, string consulta, CancellationToken ct)
    {
        await using var db = flota.Contexto();
        var lote = await flota.LoteAsync(TipoLiquidacion.Individual, ct);
        var item = new LiquidacionItem
        {
            TenantId = flota.Empresa,
            LiquidacionId = lote,
            Placa = flota.Items[0].Placa,
            PlacaCompaniaId = flota.Items[0].PlacaCompaniaId,
            Estado = EstadoItem.Enviado,
            ConsultaApiId = consulta,
            ActualizadoEn = DateTimeOffset.UtcNow,
            CreadoEn = DateTimeOffset.UtcNow,
        };
        db.Add(item);
        await db.SaveChangesAsync(ct);
        return item.Id;
    }

    private static async Task<List<ObligacionFiscal>> ObligacionesAsync(EntornoFlota flota, CancellationToken ct)
    {
        await using var db = flota.Contexto();
        return await db.Set<ObligacionFiscal>().AsNoTracking().ToListAsync(ct);
    }
}

using System.Diagnostics;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15304 a #15306 — guardar, recotizar y congelar contra PostgreSQL. Uso de ejemplo:
/// <c>await cotizaciones.SaveAsync(nueva, vigenteEsperada, tramite => true, ct)</c>.
/// </summary>
[Trait("Feature", "15284")]
public sealed class CotizacionTramitePostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Empresa = HierarchyScenario.X;
    private static readonly Guid Tramite = HierarchyScenario.DraftProcedureOf(Empresa);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ProcedureInstanceQuote Cotizacion(Guid empresa, Guid tramite, long total = 100)
    {
        var id = Guid.CreateVersion7();
        var nueva = new ProcedureInstanceQuote
        {
            Id = id,
            TenantId = empresa,
            ProcedureInstanceId = tramite,
            TariffYear = 2099, // sin cabecera en el tarifario
            QuotedAt = DateTimeOffset.UtcNow,
            TotalCop = total,
            CreatedAt = DateTimeOffset.UtcNow,
            QuotedBy = HierarchyScenario.UserOf(empresa),
            CreatedBy = HierarchyScenario.UserOf(empresa),
        };
        nueva.Lines.Add(new ProcedureInstanceQuoteLine
        {
            Id = Guid.CreateVersion7(),
            TenantId = empresa,
            QuoteId = id,
            Concept = "flit_service",
            Status = "calculated",
            AmountCop = total,
            Label = "Servicio FLIT",
            SortOrder = 3,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        nueva.Fines.Add(new ProcedureInstanceQuoteFine
        {
            Id = Guid.CreateVersion7(),
            TenantId = empresa,
            QuoteId = id,
            FineNumber = "CENTINELANUMERO",
            AmountCop = null,
            SourceKind = "vehicle",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        return nueva;
    }

    private async Task<CotizacionGuardado> GuardarAsync(
        ProcedureInstanceQuote nueva, Guid? esperada, Func<ProcedureInstance, bool>? conserva = null, Guid? empresa = null)
    {
        await using var ctx = NewRetryingContext();
        return await new ProcedureInstanceQuoteRepository(ctx).SaveAsync(nueva, esperada, conserva ?? (_ => true), Ct);
    }

    private async Task<CotizacionDelTramite?> LeerAsync(Guid empresa, Guid tramite)
    {
        await using var ctx = NewContext();
        return await new ProcedureInstanceQuoteRepository(ctx).GetCurrentAsync(tramite, empresa, Ct);
    }

    private async Task<Guid?> VigenteAsync(Guid empresa, Guid tramite)
    {
        await using var ctx = NewContext();
        return await new ProcedureInstanceQuoteRepository(ctx).FindCurrentIdAsync(tramite, empresa, Ct);
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    [PostgresFact]
    public async Task HU15304_AC1_GuardaYRecotiza_ConUnaSolaVigente_YReintentarNoDuplica()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        (await LeerAsync(Empresa, Tramite))!.Vigente.Should().BeNull();
        (await VigenteAsync(Empresa, Tramite)).Should().BeNull();

        var primera = Cotizacion(Empresa, Tramite);
        (await GuardarAsync(primera, null)).Should().Be(CotizacionGuardado.Guardada);
        (await GuardarAsync(primera, null)).Should().Be(CotizacionGuardado.Guardada, "repetir tras perder la respuesta no la duplica");

        var leida = (await LeerAsync(Empresa, Tramite))!;
        leida.Estado.Should().Be(TramiteEstado.Borrador);
        leida.Vigente!.Id.Should().Be(primera.Id);
        leida.Vigente.Lines.Should().ContainSingle().Which.AmountCop.Should().Be(100);
        leida.Vigente.Fines.Should().ContainSingle().Which.AmountCop.Should().BeNull();
        leida.Organismo.Should().BeNull();
        leida.Clase.Should().BeNull();

        var segunda = Cotizacion(Empresa, Tramite, 200);
        (await GuardarAsync(segunda, primera.Id)).Should().Be(CotizacionGuardado.Guardada);
        (await VigenteAsync(Empresa, Tramite)).Should().Be(segunda.Id);
        (await EscalarAsync<long>($"SELECT count(*) FROM tramites.procedure_instance_quotes WHERE procedure_instance_id = '{Tramite}'")).Should().Be(2);
        (await EscalarAsync<Guid>($"SELECT updated_by FROM tramites.procedure_instance_quotes WHERE id = '{primera.Id}' AND NOT is_current"))
            .Should().Be(HierarchyScenario.UserOf(Empresa));
        (await GuardarAsync(Cotizacion(Empresa, Tramite), primera.Id)).Should().Be(CotizacionGuardado.Conflicto, "esa ya no es la vigente");
        (await GuardarAsync(Cotizacion(Empresa, Tramite), null)).Should().Be(CotizacionGuardado.Conflicto);

        (await EscalarAsync<long>("SELECT count(*) FROM audit.audit_logs WHERE new_data::text LIKE '%CENTINELANUMERO%'")).Should().Be(0);
    }

    [PostgresFact]
    public async Task CR5_CadaEmpresaSoloVeYGuardaLoSuyo()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        await GuardarAsync(Cotizacion(Empresa, Tramite), null);

        foreach (var ajena in new[] { HierarchyScenario.S, HierarchyScenario.P })
        {
            (await LeerAsync(ajena, Tramite)).Should().BeNull();
            (await VigenteAsync(ajena, Tramite)).Should().BeNull();
            (await GuardarAsync(Cotizacion(ajena, Tramite), null)).Should().Be(CotizacionGuardado.TramiteNoEncontrado);
        }

        (await GuardarAsync(Cotizacion(Empresa, Guid.NewGuid()), null)).Should().Be(CotizacionGuardado.TramiteNoEncontrado);
        await EjecutarAsync($"UPDATE tramites.procedure_instances SET deleted_at = now() WHERE id = '{Tramite}'");
        (await LeerAsync(Empresa, Tramite)).Should().BeNull();
    }

    [PostgresFact]
    public async Task CF2_DosALaVez_SoloUnaSeGuarda_YCompruebaLosDatosReleidos()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        await EjecutarAsync(
            $"""
            INSERT INTO tramites.procedure_instance_commercial (tenant_id, procedure_instance_id, valor_venta) VALUES ('{Empresa}', '{Tramite}', 40000000);
            INSERT INTO tramites.procedure_instance_field_values (tenant_id, procedure_instance_id, field_key, value_text) VALUES ('{Empresa}', '{Tramite}', 'x_prueba', 'y');
            """);

        ProcedureInstance? releido = null;
        (await GuardarAsync(Cotizacion(Empresa, Tramite), null, t => { releido = t; return false; })).Should().Be(CotizacionGuardado.Conflicto);
        releido!.ProcedureType.Should().NotBeNull();
        releido.Commercial!.ValorVenta.Should().Be(40_000_000m);
        releido.FieldValues.Should().Contain(f => f.FieldKey == "x_prueba");
        (await VigenteAsync(Empresa, Tramite)).Should().BeNull();

        var resultados = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => GuardarAsync(Cotizacion(Empresa, Tramite), null)));

        resultados.Should().ContainSingle(r => r == CotizacionGuardado.Guardada);
        resultados.Where(r => r != CotizacionGuardado.Guardada).Should().OnlyContain(r => r == CotizacionGuardado.Conflicto);
        (await EscalarAsync<long>($"SELECT count(*) FROM tramites.procedure_instance_quotes WHERE procedure_instance_id = '{Tramite}'")).Should().Be(1);
    }

    [PostgresFact]
    public async Task CF2_ContraElCambioDeEstado_EnLosDosOrdenes()
    {
        await HierarchyScenario.SeedAsync(Fixture);

        // Primero la cotización: el cambio de estado espera y la congela.
        var preparar = Task.CompletedTask;
        var nueva = Cotizacion(Empresa, Tramite);
        (await GuardarAsync(nueva, null, _ =>
        {
            preparar = Task.Run(() => EjecutarAsync($"UPDATE tramites.procedure_instances SET status = 'preparado' WHERE id = '{Tramite}'"), Ct);
            return !preparar.Wait(TimeSpan.FromMilliseconds(500), Ct);
        })).Should().Be(CotizacionGuardado.Guardada, "el trámite está bloqueado mientras se guarda");
        await preparar;
        (await LeerAsync(Empresa, Tramite))!.Vigente!.FrozenAt.Should().NotBeNull();

        // Primero el cambio de estado: la recotización espera y se rechaza.
        await EjecutarAsync($"UPDATE tramites.procedure_instances SET status = 'borrador' WHERE id = '{Tramite}'");
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync(Ct);
        await using (var cmd = new NpgsqlCommand($"UPDATE tramites.procedure_instances SET status = 'preparado' WHERE id = '{Tramite}'", conn, tx))
            await cmd.ExecuteNonQueryAsync(Ct);
        var recotizar = GuardarAsync(Cotizacion(Empresa, Tramite), nueva.Id);
        await Task.Delay(500, Ct);
        recotizar.IsCompleted.Should().BeFalse();
        await tx.CommitAsync(Ct);
        (await recotizar).Should().Be(CotizacionGuardado.FueraDeBorrador);
        (await VigenteAsync(Empresa, Tramite)).Should().Be(nueva.Id);
        (await GuardarAsync(nueva, null)).Should().Be(CotizacionGuardado.Guardada, "ya estaba guardada cuando se perdió la respuesta");
    }

    [PostgresFact]
    public async Task CF2_UnBloqueoQueNoCede_EsConflictoEnCincoSegundos_YConservaLaVigente()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        var vigente = Cotizacion(Empresa, Tramite);
        await GuardarAsync(vigente, null);
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync(Ct);
        await using (var cmd = new NpgsqlCommand($"SELECT 1 FROM tramites.procedure_instances WHERE id = '{Tramite}' FOR UPDATE", conn, tx))
            await cmd.ExecuteNonQueryAsync(Ct);
        var reloj = Stopwatch.StartNew();

        (await GuardarAsync(Cotizacion(Empresa, Tramite), vigente.Id)).Should().Be(CotizacionGuardado.Conflicto);

        reloj.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(4)).And.BeLessThan(TimeSpan.FromSeconds(9), "no se reintenta");
        (await VigenteAsync(Empresa, Tramite)).Should().Be(vigente.Id);
    }

    [PostgresFact]
    public async Task CF2_SiElCommitAnteriorTerminaMientrasElReintentoEspera_NoEsConflicto()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        var nueva = Cotizacion(Empresa, Tramite);
        await using var anterior = NewContext();
        await using var tx = await anterior.Database.BeginTransactionAsync(Ct);
        await anterior.Database.ExecuteSqlAsync($"SELECT 1 FROM tramites.procedure_instances WHERE id = {Tramite} FOR UPDATE", Ct);
        anterior.ProcedureInstanceQuotes.Add(nueva);
        await anterior.SaveChangesAsync(Ct);
        await anterior.Database.ExecuteSqlAsync($"UPDATE tramites.procedure_instances SET status = 'preparado' WHERE id = {Tramite}", Ct);

        var reintento = GuardarAsync(nueva, null);
        const string detenidas =
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%FOR NO KEY UPDATE%'";
        for (var i = 0; i < 750 && await EscalarAsync<long>(detenidas) == 0; i++)
            await Task.Delay(20, Ct);
        (await EscalarAsync<long>(detenidas)).Should().Be(1, "el reintento espera al intento anterior");
        await tx.CommitAsync(Ct);

        (await reintento).Should().Be(CotizacionGuardado.Guardada, "es la misma cotización, aunque el trámite ya cambió de estado");
        (await EscalarAsync<long>($"SELECT count(*) FROM tramites.procedure_instance_quotes WHERE procedure_instance_id = '{Tramite}'")).Should().Be(1);
    }

    [PostgresFact]
    public async Task HU15306_AC1_SeCongelaPorCualquierCamino_YSoloRecotizaAlVolverABorrador()
    {
        await HierarchyScenario.SeedAsync(Fixture);
        var caminos = new Dictionary<Guid, Func<Guid, Guid, Task>>
        {
            [HierarchyScenario.C1] = async (empresa, tramite) =>
            {
                await using var ctx = NewContext();
                var servicio = new TramiteLifecycleService(
                    new ProcedureInstanceRepository(ctx), Substitute.For<IProcedureTypeRepository>(), Substitute.For<ITransitOfficeGrantGate>(),
                    Substitute.For<IOtOperabilityGate>(), NullOtRuleGate.Instance, Substitute.For<ITramiteTransitionRecorder>(),
                    Substitute.For<ITramiteTransitionPublisher>());
                (await servicio.TransitionAsync(
                    new TramiteTransitionCommand(tramite, empresa, TramiteEstado.Anulado, "prueba", HierarchyScenario.UserOf(empresa)), Ct))
                    .ErrorCode.Should().BeNull();
            },
            [HierarchyScenario.C2] = async (empresa, tramite) =>
            {
                await using var ctx = NewContext();
                var repo = new ProcedureInstanceRepository(ctx);
                (await new AdminAnularHandler(repo, new TramiteTransitionRecorder(repo)).HandleAsync(
                    new AdminAnularCommand(tramite, empresa, "prueba", HierarchyScenario.UserOf(empresa)), Ct)).Error.Should().BeNull();
            },
            [HierarchyScenario.S] = (_, tramite) =>
                EjecutarAsync($"UPDATE tramites.procedure_instances SET status = 'asignado' WHERE id = '{tramite}'"),
            [Empresa] = (empresa, tramite) => CambiarComoAdminAsync(empresa, tramite, TramiteEstado.Rechazado),
        };

        foreach (var (empresa, sacarDeBorrador) in caminos)
        {
            var tramite = HierarchyScenario.DraftProcedureOf(empresa);
            var vigente = Cotizacion(empresa, tramite);
            await GuardarAsync(vigente, null);
            var version = (await LeerAsync(empresa, tramite))!.Vigente!.RowVersion;

            await sacarDeBorrador(empresa, tramite);

            var leida = (await LeerAsync(empresa, tramite))!;
            leida.Vigente!.Id.Should().Be(vigente.Id);
            leida.Vigente.FrozenAt.Should().NotBeNull();
            leida.Vigente.RowVersion.Should().BeGreaterThan(version);
            leida.Vigente.TotalCop.Should().Be(100);
            (await EscalarAsync<long>(
                $"""
                SELECT count(*) FROM audit.audit_logs WHERE table_name = 'procedure_instance_quotes' AND record_id = '{vigente.Id}'
                   AND old_data->>'frozen_at' IS NULL AND new_data->>'frozen_at' IS NOT NULL AND action = 'U'
                """)).Should().Be(1);
            (await GuardarAsync(Cotizacion(empresa, tramite), vigente.Id)).Should().Be(CotizacionGuardado.FueraDeBorrador);
        }

        await CambiarComoAdminAsync(Empresa, Tramite, TramiteEstado.Borrador);
        var descongelada = (await LeerAsync(Empresa, Tramite))!.Vigente!;
        descongelada.FrozenAt.Should().BeNull();
        (await GuardarAsync(Cotizacion(Empresa, Tramite), descongelada.Id)).Should().Be(CotizacionGuardado.Guardada);
    }

    private async Task CambiarComoAdminAsync(Guid empresa, Guid tramite, string estado)
    {
        await using var ctx = NewContext();
        var repo = new ProcedureInstanceRepository(ctx);
        (await new AdminCambiarEstadoHandler(repo, new TramiteTransitionRecorder(repo)).HandleAsync(
            new AdminCambiarEstadoCommand(tramite, empresa, estado, "prueba", HierarchyScenario.UserOf(empresa)), Ct)).Error.Should().BeNull();
    }
}

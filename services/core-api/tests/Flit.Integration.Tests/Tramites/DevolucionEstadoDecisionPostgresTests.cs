using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.ReturnRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15123 (Épica #15118) contra PostgreSQL real: la decisión de la devolución se guarda completa o no se guarda.
/// Aprobar desde <c>asignado</c> fallaba con <c>DbUpdateConcurrencyException</c>: la transición confirmaba, el trigger
/// subía <c>row_version</c> y el segundo guardado (placa, reserva, evento y solicitud) se perdía. Se usa el contexto con
/// reintento (como en producto) y el repositorio, la bitácora y la outbox reales.
/// </summary>
public sealed class DevolucionEstadoDecisionPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Tenant = HierarchyScenario.C1;
    private static readonly Guid Instancia = new("15123a00-0001-4000-8000-000000000001");
    private static readonly Guid Oficina = new("15123b00-0001-4000-8000-000000000002");
    private const string Placa = "DEV123";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task AprobarDesdeAsignado_GuardaEstadoPlacaReservaHistorialEventosYSolicitud()
    {
        await SembrarAsync(TramiteEstado.Asignado);

        await using (var ctx = NewRetryingContext())
        {
            var (resultado, error, detalle) = await DecidirAsync(ctx, ReturnRequestDecision.Aprobar);

            error.Should().BeNull(detalle);
            resultado!.NewTramiteStatus.Should().Be(TramiteEstado.Preasignacion);
        }

        (await TramiteAsync()).Should().Be($"{TramiteEstado.Preasignacion}|sin-placa|sin-fecha");
        (await ReservaAsync()).Should().Be("disponible|libre");
        (await SolicitudAsync()).Should().Be(ProcedureReturnRequestStatus.Aprobada);
        (await ContarAsync($"tramites.procedure_instance_status_history WHERE to_status = '{TramiteEstado.Preasignacion}'"))
            .Should().Be(1);
        (await ContarAsync($"tramites.procedure_instance_events WHERE tipo IN ('cambio_estado', '{DecideReturnRequestHandler.EventoTipo_Aprobada}')"))
            .Should().Be(2);
        (await ContarAsync("tramites.procedure_state_change_outbox")).Should().Be(1);
    }

    [PostgresFact]
    public async Task AprobarDesdeAprobado_PasaAEntregado_YConservaLaPlaca()
    {
        await SembrarAsync(TramiteEstado.Aprobado);

        await using (var ctx = NewRetryingContext())
        {
            var (resultado, error, detalle) = await DecidirAsync(ctx, ReturnRequestDecision.Aprobar);

            error.Should().BeNull(detalle);
            resultado!.NewTramiteStatus.Should().Be(TramiteEstado.Entregado);
        }

        (await TramiteAsync()).Should().Be($"{TramiteEstado.Entregado}|{Placa}|con-fecha");
        (await ReservaAsync()).Should().Be("preasignada|del-tramite");
        (await SolicitudAsync()).Should().Be(ProcedureReturnRequestStatus.Aprobada);
    }

    [PostgresFact]
    public async Task Rechazar_SoloMarcaLaSolicitud()
    {
        await SembrarAsync(TramiteEstado.Asignado);

        await using (var ctx = NewRetryingContext())
        {
            var (_, error, detalle) = await DecidirAsync(ctx, ReturnRequestDecision.Rechazar);
            error.Should().BeNull(detalle);
        }

        (await TramiteAsync()).Should().Be($"{TramiteEstado.Asignado}|{Placa}|con-fecha");
        (await ReservaAsync()).Should().Be("preasignada|del-tramite");
        (await SolicitudAsync()).Should().Be(ProcedureReturnRequestStatus.Rechazada);
    }

    /// <summary>Si la base rechaza la escritura de la solicitud, no queda NADA de la decisión.</summary>
    [PostgresTheory]
    [InlineData(TramiteEstado.Asignado, ReturnRequestDecision.Aprobar)]
    [InlineData(TramiteEstado.Aprobado, ReturnRequestDecision.Aprobar)]
    [InlineData(TramiteEstado.Asignado, ReturnRequestDecision.Rechazar)]
    public async Task FalloAlGuardarLaSolicitud_NoDejaNadaAMedias(string estado, string decision)
    {
        await SembrarAsync(estado);
        await EjecutarAsync(
            """
            CREATE OR REPLACE FUNCTION public.it15123_fallar() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'fallo forzado 15123'; END $$;
            CREATE TRIGGER tr_it15123_fallar BEFORE UPDATE ON tramites.procedure_return_requests
                FOR EACH ROW EXECUTE FUNCTION public.it15123_fallar();
            """);
        try
        {
            await using var ctx = NewRetryingContext();
            var act = () => DecidirAsync(ctx, decision);

            await act.Should().ThrowAsync<DbUpdateException>();
        }
        finally
        {
            await EjecutarAsync("DROP TRIGGER tr_it15123_fallar ON tramites.procedure_return_requests; DROP FUNCTION public.it15123_fallar();");
        }

        (await TramiteAsync()).Should().Be($"{estado}|{Placa}|con-fecha");
        (await ReservaAsync()).Should().Be("preasignada|del-tramite");
        (await SolicitudAsync()).Should().Be(ProcedureReturnRequestStatus.Pendiente);
        (await ContarAsync("tramites.procedure_instance_events")).Should().Be(0);
        (await ContarAsync("tramites.procedure_state_change_outbox")).Should().Be(0);
    }

    [PostgresTheory]
    [InlineData(TramiteEstado.Asignado, RuntCheckOutcome.AlreadyRegistered)]
    [InlineData(TramiteEstado.Aprobado, RuntCheckOutcome.Error)]
    public async Task Aprobar_ConRuntConfirmadoOConsultaFallida_NoGuardaNada(string estado, RuntCheckOutcome runt)
    {
        await SembrarAsync(estado);

        await using (var ctx = NewRetryingContext())
        {
            var (resultado, error, _) = await DecidirAsync(ctx, ReturnRequestDecision.Aprobar, runt);

            resultado.Should().BeNull();
            error.Should().Be(runt == RuntCheckOutcome.Error
                ? DecideReturnRequestHandler.ConsultaRuntFallida
                : DecideReturnRequestHandler.RuntYaConfirmado);
        }

        (await TramiteAsync()).Should().Be($"{estado}|{Placa}|con-fecha");
        (await ReservaAsync()).Should().Be("preasignada|del-tramite");
        (await SolicitudAsync()).Should().Be(ProcedureReturnRequestStatus.Pendiente);
        (await ContarAsync("tramites.procedure_instance_events")).Should().Be(0);
    }

    /// <summary>Doble envío: la otra petición guarda mientras esta consulta al RUNT. Responde «ya existe», no 500.</summary>
    [PostgresFact]
    public async Task Pedir_CuandoOtroGuardaPrimero_RespondeSolicitudExistente()
    {
        await SembrarAsync(TramiteEstado.Aprobado);
        await EjecutarAsync("DELETE FROM tramites.procedure_return_requests");

        await using var ctx = NewRetryingContext();
        var checker = Substitute.For<IRuntReturnRequestChecker>();
        checker.CheckAsync(Arg.Any<ProcedureInstance>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await EjecutarAsync(
                $"""
                INSERT INTO tramites.procedure_return_requests
                    (id, tenant_id, procedure_instance_id, origin_state, status, requester_observations, requested_by_name, requested_at)
                VALUES ('{Guid.NewGuid()}', '{Tenant}', '{Instancia}', 'aprobado', 'pendiente', 'la primera', 'Funcionario OT', now());
                """);
            return new RuntCheckResult(RuntCheckOutcome.NotRegistered);
        });
        var handler = new SubmitReturnRequestHandler(
            new ProcedureInstanceRepository(ctx),
            new ProcedureReturnRequestRepository(ctx),
            checker,
            Substitute.For<IReturnRequestNotifier>(),
            NullLogger<SubmitReturnRequestHandler>.Instance);

        var (resultado, error, _) = await handler.HandleAsync(
            new SubmitReturnRequestCommand(Instancia, Tenant, "la segunda", null, "Funcionario OT"), Ct);

        resultado.Should().BeNull();
        error.Should().Be(SubmitReturnRequestHandler.SolicitudYaExiste);
        (await ContarAsync("tramites.procedure_return_requests")).Should().Be(1);
        (await ContarAsync("tramites.procedure_instance_events")).Should().Be(0);
    }

    private static Task<(DecideReturnRequestResult? Result, string? Error, string? ErrorDetail)> DecidirAsync(
        FlitDbContext ctx, string decision, RuntCheckOutcome runt = RuntCheckOutcome.NotRegistered)
    {
        var checker = Substitute.For<IRuntReturnRequestChecker>();
        checker.CheckAsync(Arg.Any<ProcedureInstance>(), Arg.Any<CancellationToken>()).Returns(runt);
        var repo = new ProcedureInstanceRepository(ctx);
        var recorder = new TramiteTransitionRecorder(repo);
        var lifecycle = new TramiteLifecycleService(
            repo,
            Substitute.For<IProcedureTypeRepository>(),
            Substitute.For<ITransitOfficeGrantGate>(),
            Substitute.For<IOtOperabilityGate>(),
            NullOtRuleGate.Instance,
            recorder,
            new ProcedureStateChangeOutboxPublisher(ctx));
        var handler = new DecideReturnRequestHandler(
            repo, new ProcedureReturnRequestRepository(ctx), recorder, lifecycle, checker);

        return handler.HandleAsync(
            new DecideReturnRequestCommand(
                Instancia, Tenant, decision, "revisado por operaciones", HierarchyScenario.UserOf(Tenant), "Super Admin"),
            Ct);
    }

    private async Task SembrarAsync(string estado)
    {
        await HierarchyScenario.SeedAsync(Fixture);

        // Un tipo que pide placa: la arista asignado → preasignacion solo existe para esos.
        Guid tipoId;
        await using (var ctx = NewContext())
        {
            tipoId = await ctx.Database
                .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM tramites.procedure_types WHERE gate_profile->>'requiresPlateRequest' = 'true' ORDER BY code LIMIT 1")
                .SingleAsync(Ct);

            ctx.ProcedureInstances.Add(new ProcedureInstance
            {
                Id = Instancia,
                TenantId = Tenant,
                ProcedureTypeId = tipoId,
                ReferenceNumber = "IT15123",
                Status = TramiteEstado.Borrador,
                Plate = Placa,
                PlateAssignedAt = DateTimeOffset.UtcNow,
                CreatedByUserId = HierarchyScenario.UserOf(Tenant),
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        // Estado por SQL con su historial (llegar hasta él no es lo que se prueba), reserva de placa y solicitud.
        var rango = Guid.NewGuid();
        await EjecutarAsync(
            $"""
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code)
            VALUES ('{Oficina}', 'IT15123', 'Organismo sintético 15123', '11', '11001') ON CONFLICT DO NOTHING;
            INSERT INTO tramites.procedure_instance_status_history (tenant_id, procedure_instance_id, to_status)
            VALUES ('{Tenant}', '{Instancia}', '{estado}');
            UPDATE tramites.procedure_instances SET status = '{estado}' WHERE id = '{Instancia}';
            DELETE FROM tramites.procedure_instance_status_history WHERE procedure_instance_id = '{Instancia}' AND to_status <> '{estado}';
            INSERT INTO admin.plate_ranges (id, tenant_id, transit_office_id, prefix, range_from, range_to, editable_until, created_at)
            VALUES ('{rango}', '{Tenant}', '{Oficina}', 'DEV', 123, 123, now(), now());
            INSERT INTO admin.plate_range_details
                (id, plate_range_id, tenant_id, transit_office_id, plate, state, procedure_instance_id, reserved_at, created_at)
            VALUES ('{Guid.NewGuid()}', '{rango}', '{Tenant}', '{Oficina}', '{Placa}', 'preasignada', '{Instancia}', now(), now());
            INSERT INTO tramites.procedure_return_requests
                (id, tenant_id, procedure_instance_id, origin_state, status, requester_observations, requested_by_name, requested_at)
            VALUES ('{Guid.NewGuid()}', '{Tenant}', '{Instancia}', '{estado}', 'pendiente', 'dato errado', 'Funcionario OT', now());
            """);
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToString(await cmd.ExecuteScalarAsync(Ct)) ?? string.Empty;
    }

    private Task<string> TramiteAsync() => ScalarAsync(
        "SELECT status || '|' || coalesce(plate, 'sin-placa') || '|' || CASE WHEN plate_assigned_at IS NULL THEN 'sin-fecha' ELSE 'con-fecha' END "
        + $"FROM tramites.procedure_instances WHERE id = '{Instancia}'");

    private Task<string> ReservaAsync() => ScalarAsync(
        $"SELECT state || '|' || CASE WHEN procedure_instance_id IS NULL THEN 'libre' ELSE 'del-tramite' END FROM admin.plate_range_details WHERE plate = '{Placa}'");

    private Task<string> SolicitudAsync() => ScalarAsync(
        $"SELECT status FROM tramites.procedure_return_requests WHERE procedure_instance_id = '{Instancia}'");

    private async Task<int> ContarAsync(string fromWhere) =>
        int.Parse(await ScalarAsync($"SELECT count(*) FROM {fromWhere}"), System.Globalization.CultureInfo.InvariantCulture);
}

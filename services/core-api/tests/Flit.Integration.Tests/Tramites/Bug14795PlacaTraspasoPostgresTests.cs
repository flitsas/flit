using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// Bug #14795 contra PostgreSQL real: <c>PlateRangeRepository.ReserveOutOfRangePlateAsync</c> traspasa a la compañía
/// que reserva una placa ad-hoc libre que dejó OTRA compañía del mismo OT (la lectura/escritura cross-tenant va con
/// <c>SET LOCAL row_security = off</c>). Se afirma: (1) el traspaso deja fila y rango en la compañía B; (2) la
/// transacción NO queda con RLS desactivada; (3) un rango REAL (con ventana de edición) no se traspasa; (4) un fallo
/// de BD en el traspaso devuelve un fallo controlado y la transacción sigue usable.
/// <para>
/// Nota: la app conecta como OWNER de las tablas (la RLS es decorativa, ver los DDL) y las políticas de
/// <c>plate_ranges</c>/<c>plate_range_details</c> son permisivas, así que aquí la RLS no se puede "probar" con un rol
/// restringido: con <c>row_security=off</c> un rol no-owner recibiría error en vez de bypass. Lo que sí se prueba es el
/// contrato real: datos resultantes y estado de la sesión tras la operación. La carrera concurrente no se prueba de forma
/// determinista (no hay punto de enganche entre la lectura y el SaveChanges); el fallo de BD se emula con una FK inválida.
/// </para>
/// </summary>
public sealed class Bug14795PlacaTraspasoPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid CompaniaA = new("14795a00-0001-4000-8000-00000000000a");
    private static readonly Guid CompaniaB = new("14795b00-0001-4000-8000-00000000000b");
    private static readonly Guid Oficina = new("14795c00-0001-4000-8000-00000000000c");
    private static readonly Guid Gestor = new("14795d00-0001-4000-8000-00000000000d");
    private static readonly Guid TramiteB = new("14795e00-0001-4000-8000-00000000000e");
    private const string Placa = "ABC100";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── datos ────────────────────────────────────────────────────────────────

    private async Task SembrarAsync(bool rangoAdHoc)
    {
        await using (var ctx = NewContext())
        {
            ctx.Tenants.Add(TenantSeed.New(CompaniaA, "IT-14795A", isGroupParent: false, parentId: null));
            ctx.Tenants.Add(TenantSeed.New(CompaniaB, "IT-14795B", isGroupParent: false, parentId: null));
            await ctx.SaveChangesAsync(Ct);
            ctx.Users.Add(new User
            {
                Id = Gestor,
                Email = "it-14795@flit.test",
                DisplayName = "Gestor sintético 14795",
                Status = "active",
                HomeTenantId = CompaniaB,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await using var conn = await Fixture.OpenConnectionAsync();
        await EjecutarAsync(conn,
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code)
            VALUES (@oficina, 'IT14795', 'Organismo sintético 14795', '11', '11001');
            INSERT INTO tramites.procedure_instances
                (id, tenant_id, procedure_type_id, reference_number, status, vin, created_by_user_id, created_at)
            VALUES (@tramite, @b, (SELECT id FROM tramites.procedure_types ORDER BY code LIMIT 1),
                    'IT-14795-B', 'preasignacion', 'SINTVIN14795', @gestor, now());
            """,
            ("oficina", Oficina), ("tramite", TramiteB), ("b", CompaniaB), ("gestor", Gestor));

        // Rango de 1 placa de la compañía A con su única placa 'disponible' sin trámite (lo que deja anular/revocar).
        // Ad-hoc = editable_until igual a created_at (como lo crea ReserveOutOfRangePlateAsync); real = +60 min.
        var rangoId = Guid.NewGuid();
        await EjecutarAsync(conn,
            """
            INSERT INTO admin.plate_ranges (id, tenant_id, transit_office_id, prefix, range_from, range_to, editable_until, created_at)
            VALUES (@rango, @a, @oficina, 'ABC', 100, 100,
                    CASE WHEN @adhoc THEN now() ELSE now() + interval '60 minutes' END, now());
            INSERT INTO admin.plate_range_details (id, plate_range_id, tenant_id, transit_office_id, plate, state, created_at)
            VALUES (@detalle, @rango, @a, @oficina, @placa, 'disponible', now());
            """,
            ("rango", rangoId), ("detalle", Guid.NewGuid()), ("a", CompaniaA), ("oficina", Oficina),
            ("placa", Placa), ("adhoc", rangoAdHoc));
    }

    private static async Task EjecutarAsync(NpgsqlConnection conn, string sql, params (string Name, object Value)[] pars)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in pars)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToString(await cmd.ExecuteScalarAsync(Ct)) ?? string.Empty;
    }

    private static async Task<string> RowSecurityAsync(Flit.Infrastructure.Persistence.FlitDbContext ctx)
    {
        var conn = ctx.Database.GetDbConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SHOW row_security";
        cmd.Transaction = ctx.Database.CurrentTransaction!.GetDbTransaction();
        return Convert.ToString(await cmd.ExecuteScalarAsync(Ct)) ?? string.Empty;
    }

    // ── pruebas ──────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task PlacaAdHocLibreDeOtraCompania_SeTraspasaAlQueReserva_FilaYRango()
    {
        await SembrarAsync(rangoAdHoc: true);

        await using (var ctx = NewContext())
        {
            var result = await new PlateRangeRepository(ctx)
                .ReserveOutOfRangePlateAsync(CompaniaB, Oficina, Placa, TramiteB, Ct);
            result.Success.Should().BeTrue(result.Error);
        }

        (await ScalarAsync($"SELECT tenant_id || '|' || state || '|' || procedure_instance_id FROM admin.plate_range_details WHERE plate = '{Placa}'"))
            .Should().Be($"{CompaniaB}|preasignada|{TramiteB}");
        (await ScalarAsync("SELECT tenant_id FROM admin.plate_ranges")).Should().Be(CompaniaB.ToString());
    }

    [PostgresFact]
    public async Task TrasElTraspaso_LaTransaccionNoQuedaConRlsDesactivada()
    {
        await SembrarAsync(rangoAdHoc: true);

        // Transacción ambiente (como AssignPlateAsync, Flujo B): el repo se une a ella y NO la cierra, así que
        // se puede inspeccionar la sesión justo después de la operación.
        await using var ctx = NewContext();
        await using var tx = await ctx.Database.BeginTransactionAsync(Ct);
        (await RowSecurityAsync(ctx)).Should().Be("on");

        var result = await new PlateRangeRepository(ctx)
            .ReserveOutOfRangePlateAsync(CompaniaB, Oficina, Placa, TramiteB, Ct);

        result.Success.Should().BeTrue(result.Error);
        (await RowSecurityAsync(ctx)).Should().Be("on", "SET LOCAL row_security = off debe revertirse en el finally");
        await tx.RollbackAsync(Ct);
    }

    [PostgresFact]
    public async Task RangoRealDeOtraCompania_NoSeTraspasa()
    {
        await SembrarAsync(rangoAdHoc: false);

        await using var ctx = NewContext();
        await using var tx = await ctx.Database.BeginTransactionAsync(Ct);
        var result = await new PlateRangeRepository(ctx)
            .ReserveOutOfRangePlateAsync(CompaniaB, Oficina, Placa, TramiteB, Ct);

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("registrada por otra compañía");
        (await RowSecurityAsync(ctx)).Should().Be("on");
        await tx.RollbackAsync(Ct);

        (await ScalarAsync($"SELECT tenant_id || '|' || state FROM admin.plate_range_details WHERE plate = '{Placa}'"))
            .Should().Be($"{CompaniaA}|disponible");
    }

    [PostgresFact]
    public async Task FalloDeBdEnElTraspaso_DevuelveFalloControlado_YLaTransaccionSigueUsable()
    {
        await SembrarAsync(rangoAdHoc: true);
        var companiaInexistente = Guid.NewGuid(); // el UPDATE viola fk hacia identity.tenants (23503)

        // Sin transacción ambiente (ExecuteInTenantScopeAsync abre y cierra la suya): no debe lanzar.
        await using (var ctx = NewContext())
        {
            var result = await new PlateRangeRepository(ctx)
                .ReserveOutOfRangePlateAsync(companiaInexistente, Oficina, Placa, TramiteB, Ct);
            result.Success.Should().BeFalse();
            result.Error.Should().Contain("ya está asignada");
            ctx.ChangeTracker.HasChanges().Should().BeFalse("las entidades del traspaso fallido se sueltan");
        }

        // Con transacción ambiente: sigue usable (savepoint automático de EF) y con RLS activa.
        await using (var ctx = NewContext())
        {
            await using var tx = await ctx.Database.BeginTransactionAsync(Ct);
            var result = await new PlateRangeRepository(ctx)
                .ReserveOutOfRangePlateAsync(companiaInexistente, Oficina, Placa, TramiteB, Ct);
            result.Success.Should().BeFalse();
            (await RowSecurityAsync(ctx)).Should().Be("on");
            await tx.RollbackAsync(Ct);
        }

        (await ScalarAsync($"SELECT tenant_id || '|' || state FROM admin.plate_range_details WHERE plate = '{Placa}'"))
            .Should().Be($"{CompaniaA}|disponible");
    }
}

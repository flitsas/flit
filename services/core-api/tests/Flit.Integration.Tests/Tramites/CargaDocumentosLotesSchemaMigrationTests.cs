using Flit.Infrastructure.Migrations;
using Flit.Infrastructure.Persistence;
using Flit.Integration.Tests.Postgres;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #14996 (Feature #14995, épica #14676) — DDL 217 contra PostgreSQL real con TODAS las migraciones: tablas con
/// tenant_id NOT NULL y RLS, restricciones del lote (idempotencia por tenant y canal, un activo por principal, canal
/// del catálogo), índices y un Down que retira las cinco tablas sin tocar procedure_instance_attachments.
/// </summary>
public sealed class CargaDocumentosLotesSchemaMigrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string MigrationId = "20261211140000_Epica14676_CargaDocumentosLotes";
    private static readonly Guid CompanyA = new("b2010000-0000-7000-8000-000000014a01");
    private static readonly Guid CompanyB = new("b2020000-0000-7000-8000-000000014a02");
    private static readonly Guid UserA = new("0199c200-0000-7000-8000-000000014a01");
    private static readonly Guid UserB = new("0199c200-0000-7000-8000-000000014a02");
    private static readonly Guid UserC = new("0199c200-0000-7000-8000-000000014a03");
    private static readonly string[] Tablas =
        ["carga_documentos_settings", "carga_documentos_batches", "carga_documentos_batch_tramites", "carga_documentos_files", "carga_documentos_audit"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task ExecAsync(NpgsqlConnection cn, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (name, value) in args)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T?> ScalarAsync<T>(NpgsqlConnection cn, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (name, value) in args)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        var result = await cmd.ExecuteScalarAsync(Ct);
        return result is null or DBNull ? default : (T)result;
    }

    private static async Task<string?> ViolationAsync(Func<Task> act)
    {
        try
        {
            await act();
            return null;
        }
        catch (PostgresException ex)
        {
            return ex.ConstraintName ?? ex.SqlState;
        }
    }

    private async Task<NpgsqlConnection> SeedAsync()
    {
        await using (var ctx = NewContext())
        {
            ctx.Tenants.Add(TenantSeed.New(CompanyA, "IT-CIA-14996A", false, null));
            ctx.Tenants.Add(TenantSeed.New(CompanyB, "IT-CIA-14996B", false, null));
            await ctx.SaveChangesAsync(Ct);
        }

        var cn = await Fixture.OpenConnectionAsync();
        await ExecAsync(cn,
            """
            INSERT INTO identity.users (id, email, display_name, status, created_at) VALUES
              (@a, 'lote-a@it.test', 'Usuario A', 'active', now()),
              (@b, 'lote-b@it.test', 'Usuario B', 'active', now()),
              (@c, 'lote-c@it.test', 'Usuario C', 'active', now());
            """,
            ("a", UserA), ("b", UserB), ("c", UserC));
        return cn;
    }

    private static Task InsertBatchAsync(
        NpgsqlConnection cn, Guid tenant, Guid user, string status = "subiendo", string channel = "tramites",
        string? idem = null, Guid? principalKey = null) =>
        ExecAsync(cn,
            """
            INSERT INTO tramites.carga_documentos_batches
              (tenant_id, requested_by_user_id, channel, principal_key, origin, status, total_tramites, dek_wrapped,
               idempotency_key, created_by)
            VALUES (@t, @u, @ch, @pk, 'zip', @st, 5, @dek, @idem, @u)
            """,
            ("t", tenant), ("u", user), ("ch", channel), ("pk", principalKey ?? user), ("st", status),
            ("dek", status is "cancelado" or "expirado" or "completado" ? null : new byte[] { 1 }), ("idem", idem));

    [PostgresFact]
    public async Task AC1_TablasConTenantNotNullYRlsConPolitica_YMigracionDescubrible()
    {
        await using var cn = await SeedAsync();

        (await ScalarAsync<long>(cn,
            "SELECT count(*) FROM public.\"__EFMigrationsHistory\" WHERE migration_id = @m", ("m", MigrationId))).Should().Be(1);
        (await ScalarAsync<long>(cn,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'tramites' AND table_name = ANY(@n)",
            ("n", Tablas))).Should().Be(5);

        foreach (var t in Tablas.Where(t => t != "carga_documentos_settings"))
        {
            (await ScalarAsync<string>(cn,
                "SELECT is_nullable FROM information_schema.columns WHERE table_schema='tramites' AND table_name=@t AND column_name='tenant_id'",
                ("t", t))).Should().Be("NO", t);
            (await ScalarAsync<bool>(cn,
                "SELECT relrowsecurity FROM pg_class WHERE oid = ('tramites.' || @t)::regclass", ("t", t))).Should().BeTrue(t);
            (await ScalarAsync<long>(cn,
                "SELECT count(*) FROM pg_policies WHERE schemaname='tramites' AND tablename=@t AND policyname='tenant_isolation'",
                ("t", t))).Should().Be(1, t);
        }
    }

    [PostgresFact]
    public async Task AC2_ElDdlSeReaplicaSinErrorYSiembraUnaSolaFilaDeParametros()
    {
        await using var cn = await SeedAsync();
        var up = new Epica14676_CargaDocumentosLotes().UpOperations.OfType<SqlOperation>().Single().Sql;
        await ExecAsync(cn, up);
        await ExecAsync(cn, up);

        (await ScalarAsync<string>(cn,
            """
            SELECT concat_ws(',', max_tramites_per_batch, retention_hours, inactivity_expiry_days)
              FROM tramites.carga_documentos_settings
            """)).Should().Be("100,24,7");
        (await ScalarAsync<long>(cn, "SELECT count(*) FROM tramites.carga_documentos_settings")).Should().Be(1);
    }

    [PostgresFact]
    public async Task AC2_IdempotenciaUnicaPorTenantYCanal()
    {
        await using var cn = await SeedAsync();
        await InsertBatchAsync(cn, CompanyA, UserA, "completado", idem: "K1");

        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyA, UserB, "completado", idem: "K1")))
            .Should().Be("uq_cd_batches_idempotency", "misma clave, mismo tenant y canal");
        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyB, UserB, "completado", idem: "K1")))
            .Should().BeNull("otro tenant crea un lote distinto");
        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyA, UserC, "completado", channel: "integracion", idem: "K1")))
            .Should().BeNull("otro canal crea un lote distinto");
        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyA, UserA, "completado", idem: null)))
            .Should().BeNull("sin clave no hay restricción");
    }

    [PostgresFact]
    public async Task AC2_UnLoteActivoPorPrincipal_CanalDelCatalogoYEstadoValido()
    {
        await using var cn = await SeedAsync();
        await InsertBatchAsync(cn, CompanyA, UserA, "subiendo");

        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyA, UserA, "en_cola")))
            .Should().Be("uq_cd_batches_active_per_principal");
        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyA, UserA, "cancelado")))
            .Should().BeNull("un lote terminal no cuenta como activo");
        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyA, UserB, "subiendo", channel: "correo")))
            .Should().Be("ck_cd_batches_channel", "solo los canales del catálogo de #14296");
        (await ViolationAsync(() => InsertBatchAsync(cn, CompanyA, UserB, "recibido")))
            .Should().Be("ck_cd_batches_status");
        (await ViolationAsync(() => ExecAsync(cn,
                "INSERT INTO tramites.carga_documentos_batches (tenant_id, principal_key, origin, total_tramites, created_by) VALUES (NULL, @p, 'zip', 1, @p)",
                ("p", UserC))))
            .Should().Be("23502", "tenant_id es NOT NULL");
    }

    [PostgresFact]
    public async Task AC3_LosIndicesDeFkYDeUsuarioEstadoYExpiracionExisten()
    {
        await using var cn = await SeedAsync();
        foreach (var ix in new[]
                 {
                     "ix_cd_batches_tenant_user_status", "ix_cd_batches_purge", "ix_cd_batches_user", "ix_cd_bt_instance",
                     "ix_cd_files_batch", "ix_cd_files_target", "ix_cd_files_parent", "ix_cd_audit_batch",
                 })
        {
            (await ScalarAsync<long>(cn, "SELECT count(*) FROM pg_indexes WHERE schemaname='tramites' AND indexname=@i", ("i", ix)))
                .Should().Be(1, ix);
        }

        // Toda FK de las tablas nuevas tiene un índice con su columna como primera.
        (await ScalarAsync<long>(cn,
            """
            SELECT count(*) FROM pg_constraint c
             WHERE c.contype = 'f' AND c.conrelid::regclass::text LIKE 'tramites.carga\_documentos\_%'
               AND NOT EXISTS (SELECT 1 FROM pg_index i WHERE i.indrelid = c.conrelid AND i.indkey[0] = c.conkey[1])
            """)).Should().Be(0, "toda FK tiene índice");
    }

    [PostgresFact]
    public async Task AC5_ElDownRetiraLasCincoTablasSinTocarLosAdjuntos_YElUpSeReaplica()
    {
        await using var cn = await SeedAsync();
        var m = new Epica14676_CargaDocumentosLotes();
        var adjuntosAntes = await ScalarAsync<long>(cn,
            "SELECT count(*) FROM information_schema.columns WHERE table_schema='tramites' AND table_name='procedure_instance_attachments'");
        adjuntosAntes.Should().BeGreaterThan(0);

        await ExecAsync(cn, m.DownOperations.OfType<SqlOperation>().Single().Sql);
        (await ScalarAsync<long>(cn,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'tramites' AND table_name LIKE 'carga\\_documentos\\_%'"))
            .Should().Be(0);
        (await ScalarAsync<long>(cn,
            "SELECT count(*) FROM information_schema.columns WHERE table_schema='tramites' AND table_name='procedure_instance_attachments'"))
            .Should().Be(adjuntosAntes);

        await ExecAsync(cn, m.UpOperations.OfType<SqlOperation>().Single().Sql);
        (await ScalarAsync<long>(cn,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'tramites' AND table_name LIKE 'carga\\_documentos\\_%'"))
            .Should().Be(5);

        // La base es compartida con el resto de la suite: se reaplican también los DDL posteriores (219 y 220, HU #15066) para que
        // las tablas recreadas queden con la forma que mapea el código (columna kind, assign_source y el evento archivo_abierto).
        await ExecAsync(cn, new Epica14676_CargaDocumentosAuditArchivoAbierto().UpOperations.OfType<SqlOperation>().Single().Sql);
        await ExecAsync(cn, new Epica14676_CargaLicenciasOt().UpOperations.OfType<SqlOperation>().Single().Sql);
    }
}

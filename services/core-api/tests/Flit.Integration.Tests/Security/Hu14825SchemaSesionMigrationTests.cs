using Flit.Infrastructure.Persistence;
using Flit.Integration.Tests.Postgres;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Security;

/// <summary>HU #14825 (Épica #14492) — <c>users.session_valid_after</c> y <c>security.session_activity</c>, contra PostgreSQL real.</summary>
public sealed class Hu14825SchemaSesionMigrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string MigrationId = "20261202120000_HU14825_SchemaSesion";
    private const string ClaseMigracion = "Flit.Infrastructure.Migrations.HU14825_SchemaSesion";

    [PostgresFact]
    public async Task Migrada_RegistraHistorial_ColumnaNulaYTablaConIndices()
    {
        await using var conn = await Fixture.OpenConnectionAsync();

        (await Escalar(conn, $"""SELECT count(*) FROM "__EFMigrationsHistory" WHERE migration_id = '{MigrationId}'""")).Should().Be(1L);
        (await Escalar(conn, "SELECT is_nullable FROM information_schema.columns WHERE table_schema='identity' AND table_name='users' AND column_name='session_valid_after'"))
            .Should().Be("YES");
        (await Escalar(conn, "SELECT count(*) FROM identity.users WHERE session_valid_after IS NOT NULL")).Should().Be(0L);
        (await Escalar(conn, "SELECT count(*) FROM pg_indexes WHERE schemaname='security' AND tablename='session_activity' AND indexname IN ('ix_session_activity_user_id','ix_session_activity_last_activity_at','uq_session_activity_sid')"))
            .Should().Be(3L);
    }

    [PostgresFact]
    public async Task ReaplicarElUp_NoFalla()
    {
        await using var conn = await Fixture.OpenConnectionAsync();

        var reaplicar = async () => await Ejecutar(conn, Migracion().UpOperations);

        await reaplicar.Should().NotThrowAsync();
    }

    [PostgresFact]
    public async Task DownYUp_Revierten_YRestauran()
    {
        var m = Migracion();
        await using var conn = await Fixture.OpenConnectionAsync();
        try
        {
            await Ejecutar(conn, m.DownOperations);
            (await Escalar(conn, "SELECT to_regclass('security.session_activity') IS NULL")).Should().Be(true);
            (await Escalar(conn, "SELECT count(*) FROM information_schema.columns WHERE table_schema='identity' AND table_name='users' AND column_name='session_valid_after'"))
                .Should().Be(0L);
        }
        finally
        {
            await Ejecutar(conn, m.UpOperations);
        }

        (await Escalar(conn, "SELECT to_regclass('security.session_activity') IS NOT NULL")).Should().Be(true);
    }

    private static Migration Migracion()
    {
        var tipo = typeof(FlitDbContext).Assembly.GetType(ClaseMigracion);
        tipo.Should().NotBeNull();
        return (Migration)Activator.CreateInstance(tipo!)!;
    }

    private static async Task Ejecutar(NpgsqlConnection conn, IReadOnlyList<MigrationOperation> ops)
    {
        foreach (var sql in ops.OfType<SqlOperation>().Select(o => o.Sql))
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
    }

    private static async Task<object?> Escalar(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}

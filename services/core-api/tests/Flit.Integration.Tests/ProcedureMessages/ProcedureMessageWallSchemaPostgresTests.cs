using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Integration.Tests.Postgres;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.ProcedureMessages;

/// <summary>
/// HU #15072 (A1, Épica #14775, F#15070) — DDL 220 contra PostgreSQL real: el hilo del muro es obligatorio y sin
/// default (SP-1, fail-closed), solo admite los tres canales y el lado del autor coherente con el canal, el lado
/// GESTOR existe en mensajes y despachos, el backfill deja lo existente en <c>organismo-plataforma</c> y la
/// migración es idempotente y reversible.
/// <para>Ejemplo: <c>InsertarMensajeAsync("gestor-organismo", "SUPER_ADMIN")</c> viola
/// <c>ck_pi_messages_thread_author</c> (23514); un INSERT sin <c>thread</c> viola el NOT NULL (23502).</para>
/// </summary>
public sealed class ProcedureMessageWallSchemaPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string NotNullViolation = "23502";
    private const string CheckViolation = "23514";
    private const string Ddl220 = "220-Epica14775-muro-hilos-gestor.sql";
    private const string MigrationSuffix = "_Epica14775_MuroHilosGestor";
    private const string MigrationSuffix221 = "_Epica14775_MuroHiloInmutable";

    private static readonly Guid Compania = new("5a5a5a5a-0001-4000-8000-000000015072");
    private static readonly Guid Autor = new("5a5a5a5a-0003-4000-8000-000000015072");
    private static readonly Guid Oficina = new("5a5a5a5a-0004-4000-8000-000000015072");
    private static readonly Guid Tramite = new("5a5a5a5a-0005-4000-8000-000000015072");
    private const string NombreOficina = "Organismo sintético 15072";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── SP-1 (a): sin hilo no hay fila ───────────────────────────────────────

    [PostgresFact]
    public async Task SP1_InsertSinHiloFallaPorNotNull()
    {
        await SembrarBaseAsync();
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO tramites.procedure_instance_messages
                (tenant_id, procedure_instance_id, transit_office_id, author_side, author_user_id, author_display_name, body)
            VALUES (@tenant, @tramite, @oficina, 'OT', @autor, 'Autor sintético', 'Mensaje sin hilo')
            """, conn);
        Parametros(cmd);

        var insertar = async () => await cmd.ExecuteNonQueryAsync(Ct);

        (await insertar.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(NotNullViolation);
    }

    [PostgresFact]
    public async Task SP1_LaColumnaHiloEsNotNullSinDefault()
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            SELECT is_nullable, column_default, character_maximum_length
              FROM information_schema.columns
             WHERE table_schema = 'tramites' AND table_name = 'procedure_instance_messages' AND column_name = 'thread'
            """, conn);
        await using var reader = await cmd.ExecuteReaderAsync(Ct);

        (await reader.ReadAsync(Ct)).Should().BeTrue("la columna thread debe existir");
        reader.GetString(0).Should().Be("NO");
        reader.IsDBNull(1).Should().BeTrue("sin DEFAULT: un INSERT olvidado no puede caer en un hilo (SP-1)");
        reader.GetInt32(2).Should().Be(24);
    }

    // ── SP-1 (b): canal y lado coherentes ────────────────────────────────────

    [PostgresTheory]
    [InlineData("organismo-plataforma", "SUPER_ADMIN")]
    [InlineData("organismo-plataforma", "OT")]
    [InlineData("gestor-organismo", "GESTOR")]
    [InlineData("gestor-organismo", "OT")]
    [InlineData("gestor-plataforma", "GESTOR")]
    [InlineData("gestor-plataforma", "SUPER_ADMIN")]
    public async Task SP1_AceptaLosSeisParesHiloLadoDelDiseno(string hilo, string lado)
    {
        await SembrarBaseAsync();

        var id = await InsertarMensajeAsync(hilo, lado);

        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT thread, author_side FROM tramites.procedure_instance_messages WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).Should().BeTrue();
        reader.GetString(0).Should().Be(hilo);
        reader.GetString(1).Should().Be(lado);
    }

    [PostgresTheory]
    [InlineData("gestor-organismo", "SUPER_ADMIN")]
    [InlineData("gestor-plataforma", "OT")]
    [InlineData("organismo-plataforma", "GESTOR")]
    public async Task SP1_RechazaUnLadoIncoherenteConElHilo(string hilo, string lado)
    {
        await SembrarBaseAsync();

        var insertar = async () => await InsertarMensajeAsync(hilo, lado);

        (await insertar.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(CheckViolation);
    }

    [PostgresTheory]
    [InlineData("OT_SA")]
    [InlineData("Organismo-Plataforma")]
    [InlineData(" organismo-plataforma")]
    [InlineData("")]
    public async Task SP1_RechazaUnHiloFueraDeLosTresCanales(string hilo)
    {
        await SembrarBaseAsync();

        var insertar = async () => await InsertarMensajeAsync(hilo, "OT");

        (await insertar.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(CheckViolation);
    }

    [PostgresFact]
    public async Task SP1_ElDespachoAdmiteElLadoGestor()
    {
        await SembrarBaseAsync();
        var mensaje = await InsertarMensajeAsync("gestor-organismo", "OT");

        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO tramites.procedure_message_email_dispatches
                (tenant_id, message_id, procedure_instance_id, recipient_side, status)
            VALUES (@tenant, @mensaje, @tramite, 'GESTOR', 'pendiente')
            """, conn);
        Parametros(cmd);
        cmd.Parameters.AddWithValue("mensaje", mensaje);

        var insertar = async () => await cmd.ExecuteNonQueryAsync(Ct);

        await insertar.Should().NotThrowAsync();
    }

    // ── SP-1 (c) y AC1: backfill e idempotencia ──────────────────────────────

    [PostgresFact]
    public async Task AC1_ElBackfillDejaLosMensajesExistentesEnOrganismoPlataforma()
    {
        await SembrarBaseAsync();
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync(Ct);

        // Estado «antes de la HU»: la columna aún admite NULL y hay un mensaje OT y uno SA sin hilo.
        await ExecAsync(conn, tx, "ALTER TABLE tramites.procedure_instance_messages ALTER COLUMN thread DROP NOT NULL;");
        var ot = await InsertarLegadoAsync(conn, tx, "OT");
        var sa = await InsertarLegadoAsync(conn, tx, "SUPER_ADMIN");

        await ExecAsync(conn, tx, EmbeddedDdl.LoadUp(Ddl220));

        (await ScalarAsync<long>(conn, tx,
            "SELECT count(*) FROM tramites.procedure_instance_messages WHERE thread IS NULL")).Should().Be(0);
        (await ScalarAsync<string>(conn, tx, $"SELECT thread FROM tramites.procedure_instance_messages WHERE id = '{ot}'"))
            .Should().Be("organismo-plataforma");
        (await ScalarAsync<string>(conn, tx, $"SELECT thread FROM tramites.procedure_instance_messages WHERE id = '{sa}'"))
            .Should().Be("organismo-plataforma");
        (await ScalarAsync<string>(conn, tx,
                $"SELECT author_entity_name FROM tramites.procedure_instance_messages WHERE id = '{ot}'"))
            .Should().Be(NombreOficina);
        (await ScalarAsync<object>(conn, tx,
                $"SELECT author_entity_name FROM tramites.procedure_instance_messages WHERE id = '{sa}'"))
            .Should().Be(DBNull.Value, "la plataforma no guarda entidad; la UI pone el literal");
        (await ScalarAsync<string>(conn, tx,
                """
                SELECT is_nullable FROM information_schema.columns
                 WHERE table_schema = 'tramites' AND table_name = 'procedure_instance_messages' AND column_name = 'thread'
                """))
            .Should().Be("NO", "el DDL vuelve a dejar la columna NOT NULL tras el backfill");

        await tx.RollbackAsync(Ct);
    }

    [PostgresFact]
    public async Task AC1_ReaplicarElUpNoFallaNiCambiaLasFilas()
    {
        await SembrarBaseAsync();
        var id = await InsertarMensajeAsync("organismo-plataforma", "OT");
        await using var conn = await Fixture.OpenConnectionAsync();
        var antes = await ScalarAsync<long>(conn, null,
            $"SELECT row_version FROM tramites.procedure_instance_messages WHERE id = '{id}'");

        var up = UpDeLaMigracion();
        for (var i = 0; i < 2; i++)
        {
            var reaplicar = async () => await ExecAsync(conn, null, up);
            await reaplicar.Should().NotThrowAsync();
        }

        (await ScalarAsync<long>(conn, null,
                $"SELECT row_version FROM tramites.procedure_instance_messages WHERE id = '{id}'"))
            .Should().Be(antes, "el backfill es idempotente: no toca filas que ya tienen hilo");
        (await ScalarAsync<string>(conn, null,
                $"SELECT thread FROM tramites.procedure_instance_messages WHERE id = '{id}'"))
            .Should().Be("organismo-plataforma");
    }

    // ── SP-20: PII y el índice de lectura por hilo ───────────────────────────

    [PostgresFact]
    public async Task SP20_ComentariosPiiEnDestinatariosYEntidadDelAutor()
    {
        await using var conn = await Fixture.OpenConnectionAsync();

        (await ComentarioAsync(conn, "procedure_message_email_dispatches", "recipients")).Should().StartWith("@pii:high ");
        (await ComentarioAsync(conn, "procedure_instance_messages", "author_entity_name")).Should().StartWith("@pii:low ");
        (await ComentarioAsync(conn, "procedure_instance_messages", "thread")).Should().NotBeNullOrWhiteSpace()
            .And.NotContain("@pii");
    }

    [PostgresFact]
    public async Task AC1_IndiceDeLecturaPorTramiteHiloYFecha()
    {
        await using var conn = await Fixture.OpenConnectionAsync();

        var definicion = await ScalarAsync<string>(conn, null,
            """
            SELECT indexdef FROM pg_indexes
             WHERE schemaname = 'tramites' AND indexname = 'ix_pi_messages_instance_thread_created'
            """);

        definicion.Should().Contain("(procedure_instance_id, thread, created_at, id)")
            .And.Contain("WHERE (deleted_at IS NULL)");
    }

    // ── Reversibilidad ───────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Down_QuitaLosHilosDelGestorYRestauraLosChecksDe219()
    {
        await SembrarBaseAsync();
        var organismo = await InsertarMensajeAsync("organismo-plataforma", "OT");
        await InsertarMensajeAsync("gestor-organismo", "GESTOR");
        var (up, down) = (UpDeLaMigracion(), DownDeLaMigracion());

        await using var conn = await Fixture.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync(Ct);
        // EF baja la cadena en orden: primero el 221 (trigger BEFORE UPDATE OF thread, que depende de la columna).
        await ExecAsync(conn, tx, DownDe(MigrationSuffix221));
        await ExecAsync(conn, tx, down);

        (await ScalarAsync<long>(conn, tx, "SELECT count(*) FROM tramites.procedure_instance_messages")).Should().Be(1);
        (await ScalarAsync<long>(conn, tx,
                $"SELECT count(*) FROM tramites.procedure_instance_messages WHERE id = '{organismo}'"))
            .Should().Be(1, "lo de Organismo↔Plataforma sobrevive al Down");
        (await ScalarAsync<long>(conn, tx,
                """
                SELECT count(*) FROM information_schema.columns
                 WHERE table_schema = 'tramites' AND table_name = 'procedure_instance_messages'
                   AND column_name IN ('thread', 'author_entity_name')
                """))
            .Should().Be(0);
        await ExecAsync(conn, tx, "SAVEPOINT gestor;");
        var gestor = async () => await ExecAsync(conn, tx,
            $"""
            INSERT INTO tramites.procedure_instance_messages
                (tenant_id, procedure_instance_id, transit_office_id, author_side, author_user_id, author_display_name, body)
            VALUES ('{Compania}', '{Tramite}', '{Oficina}', 'GESTOR', '{Autor}', 'Autor sintético', 'Tras el Down')
            """);
        (await gestor.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(CheckViolation);
        await ExecAsync(conn, tx, "ROLLBACK TO SAVEPOINT gestor;");

        // Y el Up vuelve a aplicar sobre el estado del Down.
        var reaplicar = async () => await ExecAsync(conn, tx, up);
        await reaplicar.Should().NotThrowAsync();
        (await ScalarAsync<string>(conn, tx,
                $"SELECT thread FROM tramites.procedure_instance_messages WHERE id = '{organismo}'"))
            .Should().Be("organismo-plataforma");

        await tx.RollbackAsync(Ct);
    }

    // ── datos y utilidades ───────────────────────────────────────────────────

    private Migration Migracion(string suffix = MigrationSuffix)
    {
        using var ctx = NewContext();
        var assembly = ctx.GetService<IMigrationsAssembly>();
        var entrada = assembly.Migrations.SingleOrDefault(m => m.Key.EndsWith(suffix, StringComparison.Ordinal));
        entrada.Value.Should().NotBeNull(
            "EF debe descubrir la migración (atributos [DbContext] + [Migration], #12428)");
        return assembly.CreateMigration(entrada.Value, ctx.Database.ProviderName!);
    }

    private string UpDeLaMigracion() =>
        string.Join('\n', Migracion().UpOperations.OfType<SqlOperation>().Select(o => o.Sql));

    private string DownDeLaMigracion() =>
        string.Join('\n', Migracion().DownOperations.OfType<SqlOperation>().Select(o => o.Sql));

    private string DownDe(string suffix) =>
        string.Join('\n', Migracion(suffix).DownOperations.OfType<SqlOperation>().Select(o => o.Sql));

    private async Task SembrarBaseAsync()
    {
        await using (var ctx = NewContext())
        {
            ctx.Tenants.Add(TenantSeed.New(Compania, "IT-15072", isGroupParent: false, parentId: null));
            await ctx.SaveChangesAsync(Ct);
            ctx.Users.Add(new User
            {
                Id = Autor,
                Email = "it-15072@flit.test",
                DisplayName = "Autor sintético 15072",
                Status = "active",
                HomeTenantId = Compania,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code)
            VALUES (@oficina, 'IT15072', @nombre, '11', '11001');

            INSERT INTO tramites.procedure_instances
                (id, tenant_id, procedure_type_id, reference_number, status, vin, created_by_user_id, created_at)
            VALUES (@tramite, @tenant, (SELECT id FROM tramites.procedure_types ORDER BY code LIMIT 1),
                    'IT-15072-MURO', 'borrador', 'SINTVIN15072', @autor, now());
            """, conn);
        Parametros(cmd);
        cmd.Parameters.AddWithValue("nombre", NombreOficina);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<Guid> InsertarMensajeAsync(string hilo, string lado)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO tramites.procedure_instance_messages
                (tenant_id, procedure_instance_id, transit_office_id, thread, author_side, author_user_id,
                 author_display_name, body)
            VALUES (@tenant, @tramite, @oficina, @hilo, @lado, @autor, 'Autor sintético', 'Mensaje sintético')
            RETURNING id
            """, conn);
        Parametros(cmd);
        cmd.Parameters.AddWithValue("hilo", hilo);
        cmd.Parameters.AddWithValue("lado", lado);
        return (Guid)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<Guid> InsertarLegadoAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string lado)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO tramites.procedure_instance_messages
                (tenant_id, procedure_instance_id, transit_office_id, author_side, author_user_id, author_display_name, body)
            VALUES (@tenant, @tramite, @oficina, @lado, @autor, 'Autor sintético', 'Mensaje anterior a la HU')
            RETURNING id
            """, conn, tx);
        Parametros(cmd);
        cmd.Parameters.AddWithValue("lado", lado);
        return (Guid)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static void Parametros(NpgsqlCommand cmd)
    {
        cmd.Parameters.AddWithValue("tenant", Compania);
        cmd.Parameters.AddWithValue("tramite", Tramite);
        cmd.Parameters.AddWithValue("oficina", Oficina);
        cmd.Parameters.AddWithValue("autor", Autor);
    }

    private static async Task ExecAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        return (T)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<string?> ComentarioAsync(NpgsqlConnection conn, string tabla, string columna)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT col_description(c.oid, a.attnum)
              FROM pg_class c
              JOIN pg_namespace n ON n.oid = c.relnamespace
              JOIN pg_attribute a ON a.attrelid = c.oid
             WHERE n.nspname = 'tramites' AND c.relname = @tabla AND a.attname = @columna
            """, conn);
        cmd.Parameters.AddWithValue("tabla", tabla);
        cmd.Parameters.AddWithValue("columna", columna);
        var valor = await cmd.ExecuteScalarAsync(Ct);
        return valor as string;
    }
}

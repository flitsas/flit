using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.ProcedureMessages;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Domain.ProcedureMessages;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 — HU #15072 (A1) y #15073/#15074 (A2/A3) contra PostgreSQL real (5433), con el repositorio, el resolvedor de
/// destinatarios y el contexto con reintento del producto:
/// <list type="bullet">
///   <item>H-A: el POST del muro (OT y SA) persistía <c>transit_office_id = 00000000-…</c> y fallaba con 23503 (FK a
///   <c>catalogs.transit_offices</c>). Ahora el mensaje guarda el organismo actual del trámite.</item>
///   <item>DDL 221: <c>tr_pi_messages_thread_immutable</c> rechaza mover un mensaje de hilo (23514) y una copia con el mismo
///   id en otro hilo falla por PK; editar el cuerpo sigue funcionando.</item>
///   <item>El resolvedor lee <c>admin.tenant_profiles.contact_email</c> dentro de la transacción del repositorio
///   (<c>SET LOCAL row_security = off</c>) y lo guarda en el despacho al lado GESTOR.</item>
/// </list>
/// <para>Ejemplo: <c>repo.PublishAsync(tramite, "organismo-plataforma", "Hola", ProcedureMessageCaller.ForOt(...))</c> ⇒ fila con
/// <c>transit_office_id = Oficina</c> y despacho <c>pendiente</c>.</para>
/// </summary>
public sealed class ProcedureMessageWallPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string CheckViolation = "23514";
    private const string UniqueViolation = "23505";

    private static readonly Guid Empresa = new("6b6b6b6b-0001-4000-8000-000000015072");
    private static readonly Guid TenantOt = new("6b6b6b6b-0002-4000-8000-000000015072");
    private static readonly Guid Gestor = new("6b6b6b6b-0003-4000-8000-000000015072");
    private static readonly Guid UsuarioOt = new("6b6b6b6b-0004-4000-8000-000000015072");
    private static readonly Guid SuperAdmin = new("6b6b6b6b-0005-4000-8000-000000015072");
    private static readonly Guid Oficina = new("6b6b6b6b-0006-4000-8000-000000015072");
    private static readonly Guid Tramite = new("6b6b6b6b-0007-4000-8000-000000015072");
    private const string CorreoEmpresa = "contacto@empresa-15072.test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── H-A: el POST del muro de OT y SA persiste en Postgres ───────────────────────────────────────────────

    [PostgresFact]
    public async Task HA_PublicarComoOtYComoSuperAdmin_PersisteElOrganismoActualSinViolarLaFk()
    {
        await SembrarAsync();
        await using var db = NewRetryingContext();
        var repo = Repo(db);

        var ot = await repo.PublishAsync(Tramite, ProcedureMessageThread.OrganismoPlataforma, "Desde el organismo",
            ProcedureMessageCaller.ForOt(UsuarioOt, "Analista", TenantOt), Ct);
        var sa = await repo.PublishAsync(Tramite, ProcedureMessageThread.OrganismoPlataforma, "Desde la plataforma",
            ProcedureMessageCaller.ForSuperAdmin(SuperAdmin, "Plataforma"), Ct);

        ot.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        sa.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        await using var conn = await Fixture.OpenConnectionAsync();
        (await ScalarAsync<long>(conn,
                $"SELECT count(*) FROM tramites.procedure_instance_messages WHERE procedure_instance_id = '{Tramite}' AND transit_office_id = '{Oficina}' AND thread = 'organismo-plataforma'"))
            .Should().Be(2);
        (await ScalarAsync<string>(conn, $"SELECT author_entity_name FROM tramites.procedure_instance_messages WHERE id = '{ot.Value!.Id}'"))
            .Should().Be("Organismo sintético 15072");
        (await ScalarAsync<long>(conn, $"SELECT count(*) FROM tramites.procedure_message_email_dispatches WHERE procedure_instance_id = '{Tramite}'"))
            .Should().Be(2, "un mensaje = un despacho (G6)");
    }

    [PostgresFact]
    public async Task A2_ElGestorPublicaYEditaEnGestorOrganismo_YElTriggerNoBloqueaLaEdicion()
    {
        await SembrarAsync();
        await using var db = NewRetryingContext();
        var repo = Repo(db);
        var gestor = ProcedureMessageCaller.ForGestor(Gestor, "Gestora", Empresa);

        var publicado = await repo.PublishAsync(Tramite, ProcedureMessageThread.GestorOrganismo, "v1", gestor, Ct);
        var editado = await repo.EditAsync(Tramite, ProcedureMessageThread.GestorOrganismo, publicado.Value!.Id, "v2", gestor, Ct);

        publicado.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        publicado.Value.AuthorEntityName.Should().Be("Cliente de integración IT-15072-MURO");
        editado.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        editado.Value!.Revisions.Should().ContainSingle().Which.PreviousBody.Should().Be("v1");
        await using var conn = await Fixture.OpenConnectionAsync();
        (await ScalarAsync<string>(conn, $"SELECT recipient_side FROM tramites.procedure_message_email_dispatches WHERE message_id = '{publicado.Value.Id}'"))
            .Should().Be(ProcedureMessageAuthorSide.Ot);
    }

    // ── SP-19: tope de 20 ediciones por mensaje ──────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task SP19_VeinteEdicionesPasan_YLaVigesimoprimeraDevuelveLimiteRevisionesExcedido_SinCrearRevision()
    {
        await SembrarAsync();
        var gestor = ProcedureMessageCaller.ForGestor(Gestor, "Gestora", Empresa);
        Guid id;
        await using (var db = NewRetryingContext())
            id = (await Repo(db).PublishAsync(Tramite, ProcedureMessageThread.GestorPlataforma, "v0", gestor, Ct)).Value!.Id;

        // Un contexto por petición, como en el host (el contexto con seguimiento quedaría con el row_version viejo).
        for (var n = 1; n <= 20; n++)
        {
            await using var db = NewRetryingContext();
            var ok = await Repo(db).EditAsync(Tramite, ProcedureMessageThread.GestorPlataforma, id, $"v{n}", gestor, Ct);
            ok.Status.Should().Be(ProcedureMessageOperationStatus.Ok, $"edición {n}");
        }

        ProcedureMessageOperationResult<ProcedureMessageItem> rechazada;
        await using (var db = NewRetryingContext())
            rechazada = await Repo(db).EditAsync(Tramite, ProcedureMessageThread.GestorPlataforma, id, "v21", gestor, Ct);

        rechazada.Status.Should().Be(ProcedureMessageOperationStatus.ValidationError);
        rechazada.ErrorCode.Should().Be("limite_revisiones_excedido");
        rechazada.ErrorMessage.Should().Be("Este mensaje alcanzó el límite de ediciones; publica uno nuevo.");
        await using var conn = await Fixture.OpenConnectionAsync();
        (await ScalarAsync<long>(conn, $"SELECT count(*) FROM tramites.procedure_instance_message_revisions WHERE message_id = '{id}'"))
            .Should().Be(20);
        (await ScalarAsync<string>(conn, $"SELECT body FROM tramites.procedure_instance_messages WHERE id = '{id}'"))
            .Should().Be("v20");
    }

    // ── D-1: contact_email leído dentro de la transacción del repositorio ───────────────────────────────────

    [PostgresFact]
    public async Task D1_ElOrganismoPublicaEnGestorOrganismo_YElDespachoAlGestorLlevaElContactEmailLeidoEnLaTransaccion()
    {
        await SembrarAsync();
        await using (var conn = await Fixture.OpenConnectionAsync())
        {
            await ExecAsync(conn,
                $"INSERT INTO admin.tenant_profiles (tenant_id, trade_name, contact_email) VALUES ('{Empresa}', 'Empresa 15072', '{CorreoEmpresa}')");
        }

        await using var db = NewRetryingContext();
        var result = await Repo(db).PublishAsync(Tramite, ProcedureMessageThread.GestorOrganismo, "Respuesta del organismo",
            ProcedureMessageCaller.ForOt(UsuarioOt, "Analista", TenantOt), Ct);

        result.Status.Should().Be(ProcedureMessageOperationStatus.Ok);
        result.Value!.DispatchStatus.Should().Be("pendiente");
        await using var check = await Fixture.OpenConnectionAsync();
        var recipients = await ScalarAsync<string>(check,
            $"SELECT recipients::text FROM tramites.procedure_message_email_dispatches WHERE message_id = '{result.Value.Id}'");
        recipients.Should().Contain(CorreoEmpresa);
        (await ScalarAsync<string>(check, $"SELECT recipient_side FROM tramites.procedure_message_email_dispatches WHERE message_id = '{result.Value.Id}'"))
            .Should().Be(ProcedureMessageAuthorSide.Gestor);
    }

    // ── A1 AC5 / DDL 221: un mensaje no cambia de hilo ──────────────────────────────────────────────────────

    [PostgresTheory]
    [InlineData("organismo-plataforma", "OT", "gestor-organismo")]
    [InlineData("gestor-organismo", "GESTOR", "gestor-plataforma")]
    [InlineData("organismo-plataforma", "SUPER_ADMIN", "gestor-plataforma")]
    public async Task A1_Trigger221_RechazaMoverUnMensajeDeHilo_YConservaElOriginal(string hilo, string lado, string otroHilo)
    {
        await SembrarAsync();
        var id = await InsertarMensajeAsync(hilo, lado);
        await using var conn = await Fixture.OpenConnectionAsync();

        var mover = async () => await ExecAsync(conn, $"UPDATE tramites.procedure_instance_messages SET thread = '{otroHilo}' WHERE id = '{id}'");

        (await mover.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(CheckViolation);
        (await ScalarAsync<string>(conn, $"SELECT thread FROM tramites.procedure_instance_messages WHERE id = '{id}'")).Should().Be(hilo);
    }

    [PostgresFact]
    public async Task A1_CopiarUnMensajeAOtroHiloConElMismoId_FallaYElOriginalConservaSuHilo()
    {
        await SembrarAsync();
        var id = await InsertarMensajeAsync("gestor-organismo", "GESTOR");
        await using var conn = await Fixture.OpenConnectionAsync();

        var copiar = async () => await ExecAsync(conn,
            $"""
            INSERT INTO tramites.procedure_instance_messages
                (id, tenant_id, procedure_instance_id, transit_office_id, thread, author_side, author_user_id, author_display_name, body)
            SELECT id, tenant_id, procedure_instance_id, transit_office_id, 'gestor-plataforma', author_side, author_user_id, author_display_name, body
              FROM tramites.procedure_instance_messages WHERE id = '{id}'
            """);

        (await copiar.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(UniqueViolation);
        (await ScalarAsync<long>(conn, $"SELECT count(*) FROM tramites.procedure_instance_messages WHERE id = '{id}'")).Should().Be(1);
        (await ScalarAsync<string>(conn, $"SELECT thread FROM tramites.procedure_instance_messages WHERE id = '{id}'")).Should().Be("gestor-organismo");
    }

    [PostgresFact]
    public async Task A1_Trigger221_ExisteYAplicaSoloAlCambioDeHilo()
    {
        await using var conn = await Fixture.OpenConnectionAsync();

        var definicion = await ScalarAsync<string>(conn,
            """
            SELECT pg_get_triggerdef(t.oid)
              FROM pg_trigger t
              JOIN pg_class c ON c.oid = t.tgrelid
              JOIN pg_namespace n ON n.oid = c.relnamespace
             WHERE n.nspname = 'tramites' AND c.relname = 'procedure_instance_messages'
               AND t.tgname = 'tr_pi_messages_thread_immutable'
            """);

        definicion.Should().Contain("BEFORE UPDATE OF thread").And.Contain("FOR EACH ROW");
    }

    // ── datos y utilidades ───────────────────────────────────────────────────────────────────────────────────

    private static ProcedureMessageRepository Repo(FlitDbContext db)
    {
        var scope = Substitute.For<IOtUserClientScopeResolver>();
        scope.GetRestrictionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((OtClientRestriction?)null);
        return new ProcedureMessageRepository(
            db,
            TimeProvider.System,
            new ProcedureMessageRecipientResolver(db, new ProcedureInstanceRepository(db), new TenantProfileContactEmailReader(db), TimeProvider.System),
            scope);
    }

    private async Task SembrarAsync()
    {
        await using (var ctx = NewContext())
        {
            ctx.Tenants.AddRange(
                TenantSeed.New(Empresa, "IT-15072-MURO", isGroupParent: false, parentId: null),
                TenantSeed.New(TenantOt, "IT-15072-OT", isGroupParent: false, parentId: null));
            await ctx.SaveChangesAsync(Ct);
            ctx.Users.AddRange(
                Usuario(Gestor, "gestor-15072@flit.test", Empresa),
                Usuario(UsuarioOt, "ot-15072@flit.test", TenantOt),
                Usuario(SuperAdmin, "sa-15072@flit.test", null));
            await ctx.SaveChangesAsync(Ct);
        }

        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code)
            VALUES (@oficina, 'IT15072M', 'Organismo sintético 15072', '11', '11001');

            INSERT INTO admin.transit_office_profiles (tenant_id, transit_office_id) VALUES (@tenantOt, @oficina);

            INSERT INTO tramites.procedure_instances
                (id, tenant_id, procedure_type_id, reference_number, status, vin, transit_office_id, created_by_user_id, created_at)
            VALUES (@tramite, @empresa, (SELECT id FROM tramites.procedure_types ORDER BY code LIMIT 1),
                    'IT-15072-MURO-PG', 'entregado', 'SINTVIN15072M', @oficina, @gestor, now());
            """, conn);
        cmd.Parameters.AddWithValue("oficina", Oficina);
        cmd.Parameters.AddWithValue("tenantOt", TenantOt);
        cmd.Parameters.AddWithValue("tramite", Tramite);
        cmd.Parameters.AddWithValue("empresa", Empresa);
        cmd.Parameters.AddWithValue("gestor", Gestor);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static User Usuario(Guid id, string email, Guid? home) => new()
    {
        Id = id,
        Email = email,
        DisplayName = $"Usuario sintético {email[..2]}",
        Status = "active",
        HomeTenantId = home,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private async Task<Guid> InsertarMensajeAsync(string hilo, string lado)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO tramites.procedure_instance_messages
                (tenant_id, procedure_instance_id, transit_office_id, thread, author_side, author_user_id, author_display_name, body)
            VALUES (@empresa, @tramite, @oficina, @hilo, @lado, @gestor, 'Autor sintético', 'Mensaje sintético')
            RETURNING id
            """, conn);
        cmd.Parameters.AddWithValue("empresa", Empresa);
        cmd.Parameters.AddWithValue("tramite", Tramite);
        cmd.Parameters.AddWithValue("oficina", Oficina);
        cmd.Parameters.AddWithValue("gestor", Gestor);
        cmd.Parameters.AddWithValue("hilo", hilo);
        cmd.Parameters.AddWithValue("lado", lado);
        return (Guid)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync(Ct))!;
    }
}

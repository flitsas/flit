using System.Text;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ExternalAttachments;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using FluentAssertions;
using Npgsql;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15249 (ADR-0105, DDL 226) contra PostgreSQL real: el reemplazo del Super Admin mueve el adjunto al almacén
/// reservado en un solo guardado, el registro no se puede modificar ni borrar y la migración de datos pasa las versiones
/// creadas con «Actualizar documento» sin tocar las de revocatoria.
/// </summary>
public sealed class AttachmentVersionsPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string Ddl = "226-HU15249-attachment-versions.sql";
    private const string Versiones = "tramites.procedure_instance_attachment_versions";
    private const string Adjuntos = "tramites.procedure_instance_attachments";

    private static readonly Guid Compania = new("5a5a5a5a-0001-4000-8000-000000015249");
    private static readonly Guid Tramite = new("5a5a5a5a-0002-4000-8000-000000015249");
    private static readonly Guid Admin = new("5a5a5a5a-0003-4000-8000-000000015249");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task Reemplazo_MueveElAnteriorAlAlmacen_YDejaVigenteSoloElNuevo()
    {
        await SembrarAsync();
        var anterior = await AdjuntoAsync("soat", historico: false);
        await EjecutarAsync($"UPDATE {Adjuntos} SET ocr_status = 'rejected', ocr_reason = 'vin_mismatch'");
        var impronta = await ImprontaAsync(anterior);
        var versionTramiteAntes = await EscalarAsync<long>($"SELECT count(*) FROM {Adjuntos}");

        var (result, error) = await ReemplazarAsync("soat");

        error.Should().BeNull();
        result!.PreviousAttachmentIds.Should().Equal(anterior);
        versionTramiteAntes.Should().Be(1);
        (await IdsAsync(Adjuntos)).Should().Equal(result.AttachmentId);
        (await IdsAsync(Versiones)).Should().Equal(anterior);
        (await EscalarAsync<string>(
            $"""
             SELECT concat_ws('|', motivo, replaced_by, sha256, storage_path, replacement_attachment_id)
               FROM {Versiones}
             """))
            .Should().Be($"Era de otro vehículo|{Admin}|sha-{anterior:N}|ruta/{anterior:N}|{result.AttachmentId}");
        (await EscalarAsync<string>($"SELECT concat_ws('|', ocr_status, ocr_reason) FROM {Versiones}"))
            .Should().Be("rejected|vin_mismatch");
        (await EscalarAsync<long>(
            "SELECT count(*) FROM tramites.procedure_instance_events WHERE tipo = 'documento_cargado_admin'")).Should().Be(1);
        // La auditoría de la impronta firmada se conserva, sin adjunto y con soft-delete (como las demás rutas).
        (await EscalarAsync<bool>(
            $"SELECT attachment_id IS NULL AND deleted_at IS NOT NULL FROM tramites.vehicle_signature_imprints WHERE id = '{impronta}'"))
            .Should().BeTrue();
    }

    [PostgresFact]
    public async Task Reemplazo_ElSoporteDeUnaRevocatoria_SeQuedaEnElTramite()
    {
        await SembrarAsync();
        var soporte = await AdjuntoAsync("soat", historico: false);
        await RevocatoriaAsync(soporte);

        var (result, error) = await ReemplazarAsync("soat");

        error.Should().BeNull();
        (await IdsAsync(Adjuntos)).Should().BeEquivalentTo([soporte, result!.AttachmentId]);
        (await IdsAsync(Versiones)).Should().BeEmpty();
        (await EscalarAsync<bool>($"SELECT is_historico FROM {Adjuntos} WHERE id = '{soporte}'")).Should().BeTrue();
    }

    [PostgresTheory]
    [InlineData("UPDATE tramites.procedure_instance_attachment_versions SET motivo = 'otro'")]
    [InlineData("UPDATE tramites.procedure_instance_attachment_versions SET storage_path = 'x'")]
    [InlineData("DELETE FROM tramites.procedure_instance_attachment_versions")]
    public async Task Registro_NoSePuedeModificarNiBorrar(string sql)
    {
        await SembrarAsync();
        await AdjuntoAsync("soat", historico: false);
        await ReemplazarAsync("soat");

        var intento = async () => await EjecutarAsync(sql);

        (await intento.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
        (await EscalarAsync<string>($"SELECT motivo FROM {Versiones}")).Should().Be("Era de otro vehículo");
    }

    [PostgresFact]
    public async Task Registro_MotivoEnBlanco_SeRechaza_YElTramiteNoSePuedeBorrarEnCascada()
    {
        await SembrarAsync();
        await AdjuntoAsync("soat", historico: false);
        await ReemplazarAsync("soat");

        var enBlanco = async () => await EjecutarAsync(
            $"""
             INSERT INTO {Versiones}
                 (id, tenant_id, procedure_instance_id, tipo, filename, mimetype, size_bytes, sha256, storage_path, source,
                  uploaded_at, motivo)
             VALUES (uuidv7(), '{Compania}', '{Tramite}', 'soat', 'x.pdf', 'application/pdf', 1, 'aa', 'p', 'user',
                     now(), '   ')
             """);
        var borrarTramite = async () => await EjecutarAsync(
            $"DELETE FROM tramites.procedure_instances WHERE id = '{Tramite}'");

        (await enBlanco.Should().ThrowAsync<PostgresException>()).Which.ConstraintName
            .Should().Be("ck_procedure_instance_attachment_versions_motivo");
        await borrarTramite.Should().ThrowAsync<PostgresException>();
        (await IdsAsync(Versiones)).Should().HaveCount(1);
    }

    [PostgresFact]
    public async Task Migracion_PasaLasVersionesDeActualizarDocumento_NoLasDeRevocatoria_YEsReaplicable()
    {
        await SembrarAsync();
        var reemplazado = await AdjuntoAsync("soat", historico: true);
        var nuevo = await AdjuntoAsync("soat", historico: false);
        var deRevocatoria = await AdjuntoAsync("fur", historico: true);
        var soporte = await AdjuntoAsync("rtm", historico: true);
        await RevocatoriaAsync(soporte);
        // Histórico sin vigente de su tipo (hoy es el efectivo) y uno del sistema con vigente: ninguno se mueve.
        var sinVigente = await AdjuntoAsync("factura", historico: true);
        var delSistema = await AdjuntoAsync("mandato", historico: true);
        var mandato = await AdjuntoAsync("mandato", historico: false);
        await EjecutarAsync($"UPDATE {Adjuntos} SET source = 'system' WHERE id = '{delSistema}'");
        await EjecutarAsync($"UPDATE {Adjuntos} SET ocr_status = 'verified' WHERE id = '{reemplazado}'");
        var impronta = await ImprontaAsync(reemplazado);
        await EventoAsync(nuevo, "  SOAT del comprador equivocado  ", reemplazado, soporte, sinVigente, delSistema);

        await EjecutarAsync(EmbeddedDdl.LoadUp(Ddl));
        await EjecutarAsync(EmbeddedDdl.LoadUp(Ddl));

        (await IdsAsync(Versiones)).Should().Equal(reemplazado);
        (await IdsAsync(Adjuntos)).Should().BeEquivalentTo(
            [nuevo, deRevocatoria, soporte, sinVigente, delSistema, mandato]);
        (await EscalarAsync<string>($"SELECT ocr_status FROM {Versiones}")).Should().Be("verified");
        (await EscalarAsync<bool>(
            $"SELECT attachment_id IS NULL AND deleted_at IS NOT NULL FROM tramites.vehicle_signature_imprints WHERE id = '{impronta}'"))
            .Should().BeTrue();
        (await EscalarAsync<string>(
            $"""
             SELECT concat_ws('|', v.motivo, v.replaced_by, v.replacement_attachment_id, v.replaced_at = e.created_at)
               FROM {Versiones} v CROSS JOIN tramites.procedure_instance_events e
             """))
            .Should().Be($"SOAT del comprador equivocado|{Admin}|{nuevo}|t");
    }

    [PostgresFact]
    public async Task Concurrencia_SiElAnteriorYaSeFue_Responde409_SinAplicarNada()
    {
        await SembrarAsync();
        var anterior = await AdjuntoAsync("soat", historico: false);
        // Otro administrador lo retira entre la lectura y el guardado.
        var alSubir = () => EjecutarAsync($"DELETE FROM {Adjuntos} WHERE id = '{anterior}'");

        var (result, error) = await ReemplazarAsync("soat", alSubir);

        result.Should().BeNull();
        error.Should().Be(AdminCargarDocumentoHandler.CambioSimultaneo);
        (await IdsAsync(Adjuntos)).Should().BeEmpty();
        (await IdsAsync(Versiones)).Should().BeEmpty();
    }

    // HU #15250 — el trigger «gana quien carga primero» (DDL 131) rechaza el alta si el de FLITO sigue vigente: el
    // reemplazo depende de que el retiro (o el paso a histórico) llegue a la base antes que el INSERT.
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reemplazo_DeUnDocumentoDeFlito_QuedaUnSoloVigente(bool soporteDeRevocatoria)
    {
        await SembrarAsync();
        var deFlito = await AdjuntoAsync("liquidacion_impuesto", historico: false);
        await EjecutarAsync($"UPDATE {Adjuntos} SET provider = 'flito' WHERE id = '{deFlito}'");
        if (soporteDeRevocatoria)
            await RevocatoriaAsync(deFlito);

        var (result, error) = await ReemplazarAsync("liquidacion_impuesto");

        error.Should().BeNull();
        (await EscalarAsync<Guid>($"SELECT id FROM {Adjuntos} WHERE NOT is_historico")).Should().Be(result!.AttachmentId);
        (await IdsAsync(Versiones)).Should().Equal(soporteDeRevocatoria ? [] : [deFlito]);
    }

    [PostgresFact]
    public async Task Retiro_DelSuperAdmin_EnElAsistente_PasaAlAlmacen_SinReemplazo()
    {
        await SembrarAsync();
        var adjunto = await AdjuntoAsync("soat", historico: false);
        var storage = Substitute.For<IAttachmentStorage>();

        await using (var ctx = NewContext())
        {
            var handler = new DeleteAttachmentHandler(
                new ProcedureInstanceRepository(ctx), storage, new VehicleSignatureImprintRepository(ctx));
            (await handler.HandleAsync(
                Tramite, Compania, adjunto, Admin, new RetiroSuperAdmin("Era de otro vehículo"), Ct)).Should().BeNull();
        }

        (await IdsAsync(Adjuntos)).Should().BeEmpty();
        (await EscalarAsync<bool>(
            $"SELECT id = '{adjunto}' AND replacement_attachment_id IS NULL AND motivo = 'Era de otro vehículo' FROM {Versiones}"))
            .Should().BeTrue();
        storage.DidNotReceive().Delete(Arg.Any<string>());
    }

    // HU #15251 — tras el cambio del Super Admin, ni FLITO ni el gestor lo pisan ni le ponen otro al lado, y la versión
    // reservada no vuelve a los adjuntos.
    [PostgresFact]
    public async Task TrasElCambioDelSuperAdmin_ElReenvioDeFlito_YLaCargaDelGestor_SeRechazan()
    {
        await SembrarAsync();
        var deFlito = await AdjuntoAsync("liquidacion_impuesto", historico: false);
        await EjecutarAsync($"UPDATE {Adjuntos} SET provider = 'flito' WHERE id = '{deFlito}'");
        await EjecutarAsync(
            $"""
             INSERT INTO tramites.procedure_instance_status_history (tenant_id, procedure_instance_id, to_status, changed_at)
             VALUES ('{Compania}', '{Tramite}', 'entregado', now())
             """);
        var (cambio, _) = await ReemplazarAsync("liquidacion_impuesto");
        var storage = Substitute.For<IAttachmentStorage>();
        var matriz = Substitute.For<IResolvedChecklistMatrixProvider>();
        matriz.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ResolvedChecklistDoc>());

        await using var ctx = NewContext();
        var envio = await new SubmitExternalAttachmentHandler(new ExternalAttachmentRepository(ctx), storage, matriz)
            .HandleAsync(
                Tramite, "liquidacion_impuesto",
                new ExternalAttachmentFile("flito.pdf", "application/pdf", Encoding.UTF8.GetBytes("%PDF-1.7 otro")), Ct);

        envio.Status.Should().Be(SubmitExternalAttachmentStatus.Rejected);
        envio.Error.Should().Be("attachment_exists");
        await storage.DidNotReceive().SaveAsync(default, default!, default!, default!, default);

        await using var ctxGestor = NewContext();
        var errorGestor = await new DeleteAttachmentHandler(new ProcedureInstanceRepository(ctxGestor), storage)
            .HandleAsync(Tramite, Compania, cambio!.AttachmentId, Admin, Ct);
        errorGestor.Should().BeOneOf("adjunto_protegido", "not_draft");

        (await IdsAsync(Adjuntos)).Should().Equal(cambio.AttachmentId);
        (await IdsAsync(Versiones)).Should().Equal(deFlito);
        (await EscalarAsync<bool>($"SELECT is_super_admin_upload FROM {Adjuntos}")).Should().BeTrue();
    }

    [PostgresFact]
    public async Task Migracion227_MarcaSoloLoCargadoConActualizarDocumento_YEsReaplicable()
    {
        await SembrarAsync();
        var cargadoPorAdmin = await AdjuntoAsync("soat", historico: false);
        var delGestor = await AdjuntoAsync("factura", historico: false);
        await EventoAsync(cargadoPorAdmin, "Corrección", Guid.CreateVersion7());

        await EjecutarAsync(EmbeddedDdl.LoadUp("227-HU15251-attachment-super-admin.sql"));
        await EjecutarAsync(EmbeddedDdl.LoadUp("227-HU15251-attachment-super-admin.sql"));

        (await EscalarAsync<Guid>($"SELECT id FROM {Adjuntos} WHERE is_super_admin_upload")).Should().Be(cargadoPorAdmin);
        (await IdsAsync(Adjuntos)).Should().BeEquivalentTo([cargadoPorAdmin, delGestor]);
    }

    // ── Soporte ──────────────────────────────────────────────────────────────────────────────────

    private async Task<(AdminCargarDocumentoResult? Result, string? Error)> ReemplazarAsync(string tipo, Func<Task>? alSubir = null)
    {
        await using var ctx = NewContext();
        var repo = new ProcedureInstanceRepository(ctx);
        var matriz = Substitute.For<IResolvedChecklistMatrixProvider>();
        matriz.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ResolvedChecklistDoc> { new(tipo, tipo, false, 0) });
        var storage = Substitute.For<IAttachmentStorage>();
        storage.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                if (alSubir is not null)
                    await alSubir();
                return new StoredFile("ruta/nueva", "sha-nuevo", 3);
            });
        var handler = new AdminCargarDocumentoHandler(
            repo, storage, new AdminDocumentoTiposHandler(new GetChecklistHandler(repo, matriz), repo, new DocumentTypeCatalog(ctx)),
            imprintAudit: new VehicleSignatureImprintRepository(ctx));

        return await handler.HandleAsync(
            Tramite,
            Compania,
            new AdminCargarDocumentoInput(
                tipo, "Era de otro vehículo", "nuevo.pdf", "application/pdf", 3,
                new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.7"))),
            Admin,
            Ct);
    }

    private async Task<Guid> AdjuntoAsync(string tipo, bool historico)
    {
        var id = Guid.CreateVersion7();
        await EjecutarAsync(
            $"""
             INSERT INTO {Adjuntos}
                 (id, tenant_id, procedure_instance_id, tipo, filename, mimetype, size_bytes, sha256, storage_path,
                  uploaded_at, is_historico)
             VALUES ('{id}', '{Compania}', '{Tramite}', '{tipo}', '{tipo}.pdf', 'application/pdf', 10,
                     'sha-{id:N}', 'ruta/{id:N}', now(), {historico})
             """);
        return id;
    }

    private async Task<Guid> ImprontaAsync(Guid adjunto)
    {
        var id = Guid.CreateVersion7();
        await EjecutarAsync(
            $"""
             INSERT INTO tramites.vehicle_signature_imprints
                 (id, tenant_id, procedure_instance_id, attachment_id, private_key, public_key, document_hash, signature, signed_at)
             VALUES ('{id}', '{Compania}', '{Tramite}', '{adjunto}', 'k', 'k', '{id:N}', 's', now())
             """);
        return id;
    }

    private Task RevocatoriaAsync(Guid soporte) => EjecutarAsync(
        $"""
         INSERT INTO tramites.procedure_revocation_requests
             (tenant_id, procedure_instance_id, attempt_number, support_document_id, requested_by)
         VALUES ('{Compania}', '{Tramite}', 1, '{soporte}', '{Admin}')
         """);

    private Task EventoAsync(Guid nuevo, string observacion, params Guid[] anteriores) => EjecutarAsync(
        $$"""
          INSERT INTO tramites.procedure_instance_events
              (tenant_id, procedure_instance_id, tipo, payload, created_by)
          VALUES ('{{Compania}}', '{{Tramite}}', 'documento_cargado_admin',
                  jsonb_build_object(
                      'attachmentId', '{{nuevo}}',
                      'observacion', '{{observacion}}',
                      'previousAttachmentIds', to_jsonb(ARRAY[{{string.Join(",", anteriores.Select(a => $"'{a}'"))}}])),
                  '{{Admin}}')
          """);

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

    private async Task<List<Guid>> IdsAsync(string tabla)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand($"SELECT id FROM {tabla} ORDER BY id", conn);
        await using var reader = await cmd.ExecuteReaderAsync(Ct);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(Ct))
            ids.Add(reader.GetGuid(0));
        return ids;
    }

    private async Task SembrarAsync()
    {
        await using (var ctx = NewContext())
        {
            ctx.Tenants.Add(TenantSeed.New(Compania, "IT-15249", isGroupParent: false, parentId: null));
            await ctx.SaveChangesAsync(Ct);
            ctx.Users.Add(new User
            {
                Id = Admin,
                Email = "it-15249@flit.test",
                DisplayName = "Administrador sintético 15249",
                Status = "active",
                HomeTenantId = Compania,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await EjecutarAsync(
            $"""
             INSERT INTO tramites.procedure_instances
                 (id, tenant_id, procedure_type_id, reference_number, status, vin, created_by_user_id, created_at)
             VALUES ('{Tramite}', '{Compania}', (SELECT id FROM tramites.procedure_types ORDER BY code LIMIT 1),
                     'IT-15249', 'borrador', 'SINTVIN15249', '{Admin}', now())
             """);
    }
}

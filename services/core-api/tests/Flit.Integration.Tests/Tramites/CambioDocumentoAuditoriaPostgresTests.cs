using System.Text;
using Flit.Admin.Domain.Auditing;
using Flit.Infrastructure.Auditing;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using FluentAssertions;
using Npgsql;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15253 (DDL 228) contra PostgreSQL real: la línea de Auditoría va en la misma transacción que el documento, no se
/// puede editar ni borrar ni la ve la compañía; y después de un reemplazo ningún consolidado que se entregue contiene el
/// documento anterior.
/// </summary>
public sealed class CambioDocumentoAuditoriaPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string Adjuntos = "tramites.procedure_instance_attachments";
    private const string Versiones = "tramites.procedure_instance_attachment_versions";
    private const string Auditoria = "admin.tenant_config_audit_logs";
    private const string Ddl = "228-HU15253-auditoria-documento-inalterable.sql";
    private const string Viejo = "DOCUMENTO-ANTERIOR";
    private const string Nuevo = "DOCUMENTO-NUEVO";

    private static readonly Guid Compania = new("5a5a5a5a-0001-4000-8000-000000015253");
    private static readonly Guid Tramite = new("5a5a5a5a-0002-4000-8000-000000015253");
    private static readonly Guid Admin = new("5a5a5a5a-0003-4000-8000-000000015253");

    private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Auditoría ────────────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task AC1_LaLineaTieneTramiteDocumentoSuperAdminMotivoFechaEIp_YSaleEnElModuloTramites()
    {
        await SembrarAsync();
        var anterior = await AdjuntoAsync("soat", Viejo);

        var cambio = await CambiarAsync();

        var radicado = await EscalarAsync<string>(
            $"SELECT reference_number FROM tramites.procedure_instances WHERE id = '{Tramite}'");
        await using var ctx = NewContext();
        var pagina = await new AdminAuditLogRepository(ctx)
            .ListPagedAsync(new AdminAuditLogFilter { Module = "tramites", Page = 1, PageSize = 20 }, Ct);
        var linea = pagina.Items.Should().ContainSingle().Subject;
        linea.Should().BeEquivalentTo(new
        {
            TenantId = (Guid?)Compania,
            EntityName = "tramite_documento",
            FieldName = "soat",
            Operation = "update",
            Result = "success",
            ChangedBy = (Guid?)Admin,
            ChangedByName = "Super Admin sintético 15253",
            TargetEntityId = (Guid?)Tramite,
            TargetName = radicado,
            ClientIp = "203.0.113.7",
        });
        linea.ChangedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        linea.NewValue.Should().Contain("Era de otro vehículo").And.Contain(radicado).And.Contain(cambio.ToString());
        linea.OldValue.Should().Contain("soat.pdf").And.Contain(anterior.ToString());
    }

    [PostgresFact]
    public async Task AC1_ElRetiroDelSuperAdmin_TambienQuedaEnAuditoria()
    {
        await SembrarAsync();
        var adjunto = await AdjuntoAsync("soat", Viejo);
        await using (var ctx = NewContext())
        {
            (await new DeleteAttachmentHandler(
                    new ProcedureInstanceRepository(ctx), Storage(), registro: new RegistroCambioDocumento(ctx))
                .HandleAsync(Tramite, Compania, adjunto, Admin, new RetiroSuperAdmin("No correspondía", "198.51.100.4"), Ct))
                .Should().BeNull();
        }

        (await EscalarAsync<string>(
            $"SELECT concat_ws('|', operation, field_name, client_ip, changed_by, new_value ->> 'motivo') FROM {Auditoria}"))
            .Should().Be($"delete|soat|198.51.100.4|{Admin}|No correspondía");
    }

    [PostgresFact]
    public async Task AC2_SiLaAuditoriaNoSePuedeEscribir_NoCambiaNada()
    {
        await SembrarAsync();
        var anterior = await AdjuntoAsync("soat", Viejo);
        var consolidado = await AdjuntoAsync("consolidado", Viejo);
        var impronta = await ImprontaAsync(anterior);
        await EjecutarAsync(
            $"""
             CREATE OR REPLACE FUNCTION public.it15253_falla() RETURNS trigger AS $$
             BEGIN RAISE EXCEPTION 'auditoría caída'; END; $$ LANGUAGE plpgsql;
             CREATE TRIGGER it15253_falla BEFORE INSERT ON {Auditoria} FOR EACH ROW EXECUTE FUNCTION public.it15253_falla();
             """);
        try
        {
            var intento = () => CambiarAsync();

            await intento.Should().ThrowAsync<Exception>();
        }
        finally
        {
            await EjecutarAsync($"DROP TRIGGER it15253_falla ON {Auditoria}; DROP FUNCTION public.it15253_falla();");
        }

        (await IdsAsync(Adjuntos)).Should().BeEquivalentTo([anterior, consolidado]);
        (await IdsAsync(Versiones)).Should().BeEmpty();
        (await EscalarAsync<long>("SELECT count(*) FROM tramites.procedure_instance_events")).Should().Be(0);
        (await EscalarAsync<bool>(
            $"SELECT attachment_id = '{anterior}' AND deleted_at IS NULL FROM tramites.vehicle_signature_imprints WHERE id = '{impronta}'"))
            .Should().BeTrue("el soft-delete de la impronta va en la misma transacción");
    }

    [PostgresTheory]
    [InlineData("UPDATE admin.tenant_config_audit_logs SET new_value = '{}'::jsonb")]
    [InlineData("UPDATE admin.tenant_config_audit_logs SET entity_name = 'otra'")]
    [InlineData("DELETE FROM admin.tenant_config_audit_logs")]
    public async Task AC3_LaLineaNoSeEditaNiSeBorra(string sql)
    {
        await SembrarAsync();
        await AdjuntoAsync("soat", Viejo);
        await CambiarAsync();
        await EjecutarAsync(EmbeddedDdl.LoadUp(Ddl)); // reaplicable

        var intento = async () => await EjecutarAsync(sql);

        (await intento.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
        (await EscalarAsync<string>($"SELECT new_value ->> 'motivo' FROM {Auditoria} WHERE entity_name = 'tramite_documento'"))
            .Should().Be("Era de otro vehículo");
    }

    [PostgresFact]
    public async Task AC3_LaAuditoriaDeLaCompania_NoLaMuestra_YLasDemasLineasSiguenIgual()
    {
        await SembrarAsync();
        await AdjuntoAsync("soat", Viejo);
        await CambiarAsync();
        await using (var ctx = NewContext())
        {
            ctx.TenantConfigAuditLogs.Add(new TenantConfigAuditLog
            {
                Id = Guid.CreateVersion7(),
                TenantId = Compania,
                EntityName = "tenant_profile",
                FieldName = "nombre",
                ChangedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync(Ct);
        }

        await using var lectura = NewContext();
        var repo = new TenantAuditLogRepository(lectura);
        var todo = await repo.ListPagedAsync(Compania, 1, 50, cancellationToken: Ct);

        todo.Items.Select(i => i.EntityName).Should().Equal("tenant_profile");
        todo.TotalCount.Should().Be(1);
        await EjecutarAsync($"DELETE FROM {Auditoria} WHERE entity_name = 'tenant_profile'");
    }

    // ── El consolidado entregado no contiene el documento anterior ───────────────────────────────

    [PostgresTheory]
    [InlineData("borrador", "system")]
    [InlineData("borrador", "user")]
    [InlineData("aprobado", "system")]
    [InlineData("aprobado", "user")]
    public async Task TrasElReemplazo_ElConsolidadoQueSeEntrega_SeReconstruyeSinElAnterior(string estado, string origen)
    {
        await SembrarAsync(estado);
        await AdjuntoAsync("fur", "FUR");
        await AdjuntoAsync("soat", Viejo);
        var viejos = new[]
        {
            await AdjuntoAsync("consolidado", Viejo, origen),
            await AdjuntoAsync("consolidado_maestro", Viejo, origen == "user" ? "user" : "system"),
        };
        await MarcarVigentesAsync();
        // Control: antes del cambio se sirve el guardado, con el documento que se va a reemplazar.
        (await EntregarAsync(ConsolidadoEntregaTipo.Wizard)).Should().Contain(Viejo);

        await CambiarAsync();

        await NadaEntregaLosViejosAsync(viejos);
        foreach (var tipo in new[] { ConsolidadoEntregaTipo.Wizard, ConsolidadoEntregaTipo.Maestro })
        {
            var entregado = await EntregarAsync(tipo);
            entregado.Should().Contain(Nuevo, $"el {tipo} se reconstruye").And.NotContain(Viejo);
        }

        (await IdsAsync(Versiones)).Should().Contain(viejos, "quedan para el Super Admin");
        _blobs.Values.Count(b => Encoding.UTF8.GetString(b) == Viejo).Should().Be(3, "no se borra ningún binario");
    }

    [PostgresFact]
    public async Task TrasElReemplazo_ElMaestroRadicado_NoSeEntrega_NiSeRegenera()
    {
        await SembrarAsync("aprobado");
        await AdjuntoAsync("fur", "FUR");
        await AdjuntoAsync("soat", Viejo);
        var maestro = await AdjuntoAsync("consolidado_maestro", Viejo);
        var radicado = Substitute.For<IMaestroRadicadoLookup>();
        radicado.AttachmentRadicadoAsync(Compania, Tramite, Arg.Any<CancellationToken>()).Returns(maestro);
        radicado.AttachmentsProtegidosAsync(Compania, Tramite, Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid> { maestro });
        (await EntregarAsync(ConsolidadoEntregaTipo.Maestro, radicado)).Should().Be(Viejo);

        await CambiarAsync();

        (await EntregarAsync(ConsolidadoEntregaTipo.Maestro, radicado))
            .Should().Be(EntregarConsolidadoHandler.ConsolidadoNoGenerado);
        (await EntregarAsync(ConsolidadoEntregaTipo.Maestro, radicado, noRegenerar: true))
            .Should().Be(EntregarConsolidadoHandler.ConsolidadoNoGenerado);
        (await IdsAsync(Versiones)).Should().Contain(maestro);
    }

    [PostgresFact]
    public async Task TrasElReemplazo_ElMaestroPedidoSinRegenerar_EnEstadoFinal_NoSirveElAnterior()
    {
        await SembrarAsync("aprobado");
        await AdjuntoAsync("fur", "FUR");
        await AdjuntoAsync("soat", Viejo);
        await AdjuntoAsync("consolidado_maestro", Viejo);
        await MarcarVigentesAsync();

        await CambiarAsync();

        // Bug #14912: quien no es Super Admin lo pide en lectura estricta.
        (await EntregarAsync(ConsolidadoEntregaTipo.Maestro, noRegenerar: true))
            .Should().Be(EntregarConsolidadoHandler.ConsolidadoNoGenerado);
    }

    /// <summary>Las vías que sirven el PDF guardado sin mirar la vigencia: descarga del OT y adjunto por id.</summary>
    private async Task NadaEntregaLosViejosAsync(Guid[] viejos)
    {
        await using var ctx = NewContext();
        var repo = new ProcedureInstanceRepository(ctx);
        (await new DescargarConsolidadoHandler(repo, Storage()).HandleAsync(Tramite, Compania, Ct))
            .Error.Should().Be("consolidado_no_generado");
        var (lista, _) = await new ListAttachmentsHandler(repo).HandleAsync(Tramite, Compania, Ct);
        lista!.Attachments.Select(a => a.Id).Should().NotContain(viejos);
        foreach (var id in viejos)
        {
            (await new DownloadAttachmentHandler(repo, Storage()).HandleAsync(Tramite, Compania, id, Ct))
                .Result.Should().BeNull();
            (await new GetAttachmentPreviewUrlHandler(repo, Storage()).HandleAsync(Tramite, Compania, id, Ct))
                .Result.Should().BeNull();
        }
    }

    // ── Soporte ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Contenido del PDF entregado, o el código de error.</summary>
    private async Task<string> EntregarAsync(
        ConsolidadoEntregaTipo tipo, IMaestroRadicadoLookup? radicado = null, bool noRegenerar = false)
    {
        await using var ctx = NewContext();
        var repo = new ProcedureInstanceRepository(ctx);
        var storage = Storage();
        var merger = Merger();
        var entrega = new EntregarConsolidadoHandler(
            repo,
            new GenerarConsolidadoHandler(repo, merger, storage),
            new GenerarConsolidadoMaestroHandler(repo, merger, storage, maestroRadicado: radicado),
            maestroRadicado: radicado);

        var (result, error) = await entrega.HandleAsync(
            new EntregarConsolidadoRequest(Tramite, Compania, tipo, NoRegenerar: noRegenerar), Ct);
        if (error is not null)
            return error;

        var ruta = await EscalarAsync<string>($"SELECT storage_path FROM {Adjuntos} WHERE id = '{result!.Document.AttachmentId}'");
        return Encoding.UTF8.GetString(_blobs[ruta]);
    }

    private static IExpedienteConsolidadoMerger Merger()
    {
        var merger = Substitute.For<IExpedienteConsolidadoMerger>();
        merger.NormalizeToPdf(Arg.Any<byte[]>(), Arg.Any<string>()).Returns(c => c.ArgAt<byte[]>(0));
        merger.Compose(Arg.Any<MergeRequest>())
            .Returns(c => c.Arg<MergeRequest>().Parts.SelectMany(p => p.Pdf).ToArray());
        return merger;
    }

    private IAttachmentStorage Storage()
    {
        var storage = Substitute.For<IAttachmentStorage>();
        storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => _blobs.TryGetValue(c.ArgAt<string>(0), out var b) ? new MemoryStream(b) : null);
        storage.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(c =>
            {
                using var copia = new MemoryStream();
                c.ArgAt<Stream>(3).CopyTo(copia);
                var ruta = $"ruta/{Guid.NewGuid():N}";
                _blobs[ruta] = copia.ToArray();
                return new StoredFile(ruta, "sha", copia.Length);
            });
        return storage;
    }

    /// <summary>El Super Admin reemplaza el SOAT; devuelve el id del adjunto nuevo.</summary>
    private async Task<Guid> CambiarAsync()
    {
        await using var ctx = NewContext();
        var repo = new ProcedureInstanceRepository(ctx);
        var matriz = Substitute.For<IResolvedChecklistMatrixProvider>();
        matriz.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ResolvedChecklistDoc> { new("soat", "SOAT", false, 0) });
        var bytes = Encoding.UTF8.GetBytes("%PDF-" + Nuevo);
        var storage = Storage();
        var handler = new AdminCargarDocumentoHandler(
            repo, storage, new AdminDocumentoTiposHandler(new GetChecklistHandler(repo, matriz), repo, new DocumentTypeCatalog(ctx)),
            new RegistroCambioDocumento(ctx), imprintAudit: new VehicleSignatureImprintRepository(ctx));

        var (result, error) = await handler.HandleAsync(
            Tramite,
            Compania,
            new AdminCargarDocumentoInput(
                "soat", "Era de otro vehículo", "nuevo.pdf", "application/pdf", bytes.Length, new MemoryStream(bytes),
                ClientIp: "203.0.113.7"),
            Admin,
            Ct);
        error.Should().BeNull();
        return result!.AttachmentId;
    }

    private Task MarcarVigentesAsync() => EjecutarAsync(
        $"""
         UPDATE tramites.procedure_instances
            SET consolidado_wizard_vigente = true, consolidado_maestro_vigente = true
          WHERE id = '{Tramite}'
         """);

    private async Task<Guid> AdjuntoAsync(string tipo, string contenido, string source = "system")
    {
        var id = Guid.CreateVersion7();
        _blobs[$"ruta/{id:N}"] = Encoding.UTF8.GetBytes(contenido);
        await EjecutarAsync(
            $"""
             INSERT INTO {Adjuntos}
                 (id, tenant_id, procedure_instance_id, tipo, filename, mimetype, size_bytes, sha256, storage_path,
                  uploaded_at, source)
             VALUES ('{id}', '{Compania}', '{Tramite}', '{tipo}', '{tipo}.pdf', 'application/pdf', 10,
                     'sha-{id:N}', 'ruta/{id:N}', now(), '{source}')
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

    private async Task SembrarAsync(string estado = "borrador")
    {
        await using (var ctx = NewContext())
        {
            ctx.Tenants.Add(TenantSeed.New(Compania, "IT-15253", isGroupParent: false, parentId: null));
            await ctx.SaveChangesAsync(Ct);
            ctx.Users.Add(new User
            {
                Id = Admin,
                Email = "it-15253@flit.test",
                DisplayName = "Super Admin sintético 15253",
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
                     'IT-15253', '{estado}', 'SINTVIN15253', '{Admin}', now())
             """);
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
}

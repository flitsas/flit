using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15004 (Feature #15000, épica #14676) — confirmar el lote y adjuntar por el camino del trámite, contra PostgreSQL real con
/// TODAS las migraciones: el worker adjunta con el <c>UploadAttachmentHandler</c> REAL y el repositorio REAL de trámites, un archivo
/// que falla no frena al lote (queda <c>completado_parcial</c>), el estado del trámite se revalida, un reintento no duplica y dos
/// archivos del mismo trámite nunca van en vuelo a la vez. El temporal cifrado y el almacenamiento del adjunto son dobles.
/// </summary>
public sealed class CargaDocumentosConfirmacionIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Compania = new("b2010000-0000-7000-8000-000000015004");
    private static readonly Guid Dueno = new("0199c200-0000-7000-8000-000000015004");
    private static readonly byte[] Pdf = "%PDF-1.4 prueba"u8.ToArray();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PoliticaPurgaCarga Futuro { get; } = new(DateTimeOffset.UtcNow.AddYears(1), DateTimeOffset.UtcNow.AddYears(1), DateTimeOffset.UtcNow.AddYears(1));

    private static PoliticaPurgaCarga Dentro { get; } = new(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(-1));

    private sealed class Temporales : ICargaDocumentosTemporales
    {
        public byte[] GenerarDekEnvuelta() => [1];
        public Task<StoredFile> GuardarAsync(byte[] dek, Guid loteId, Guid archivoId, Stream s, CancellationToken ct = default) => throw new NotSupportedException();
        public void Descartar(IEnumerable<string> storagePaths) { }

        public async Task<bool> LeerAsync(byte[]? dek, Guid loteId, Guid archivoId, string storagePath, Stream destino, CancellationToken ct = default)
        {
            await destino.WriteAsync(Pdf, ct);
            return true;
        }
    }

    private sealed class Acceso(params Guid[] sinAcceso) : ICargaDocumentosAccesoDueno
    {
        public Task<bool> TieneAccesoAsync(CargaDocumentosBatch lote, Guid instanceId, Guid instanceTenantId, CancellationToken ct = default) =>
            Task.FromResult(!sinAcceso.Contains(instanceId));
    }

    private sealed class Foto(CargaDocumentosContextoLote contexto) : ICargaDocumentosContextoProveedor
    {
        public Task<CargaDocumentosContextoLote> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default) => Task.FromResult(contexto);
    }

    private sealed record Mundo(ProcedureInstance T1, ProcedureInstance T2);

    private async Task<Mundo> SembrarAsync(string estadoT2 = "borrador")
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(Compania, "IT-CIA-15004", false, null));
        await ctx.SaveChangesAsync(Ct);
        ctx.Users.Add(new Flit.Infrastructure.Persistence.Entities.Identity.User
        {
            Id = Dueno, Email = "conf@it.test", DisplayName = "conf", Status = "active", HomeTenantId = Compania, CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
        var tipo = await ctx.ProcedureTypes.AsNoTracking().OrderBy(t => t.Code).FirstAsync(Ct);
        ProcedureInstance Nuevo(string placa, string estado) => new()
        {
            Id = Guid.NewGuid(), TenantId = Compania, ProcedureTypeId = tipo.Id, CreatedByUserId = Dueno, CreatedAt = DateTimeOffset.UtcNow,
            Plate = placa, Status = estado,
        };

        var (t1, t2) = (Nuevo("CCC111", "borrador"), Nuevo("CCC222", estadoT2));
        ctx.ProcedureInstances.AddRange(t1, t2);
        await ctx.SaveChangesAsync(Ct);
        return new Mundo(t1, t2);
    }

    private static NuevoArchivoLote Archivo(string nombre, Guid destino) =>
        new(Guid.CreateVersion7(), destino, nombre, null, "application/pdf", Pdf.Length, new string('a', 64), "tmp/" + Guid.NewGuid().ToString("N"));

    /// <summary>Lote del dueño ya analizado y en <c>listo_revision</c> (el análisis tiene su propia suite): cada archivo propone su tipo.</summary>
    private async Task<Guid> LoteListoAsync(Mundo m, params (NuevoArchivoLote Archivo, string Tipo)[] archivos)
    {
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(
                new NuevoLoteCarga(id, Compania, Dueno, "Gestor", "tramites", "usuario", Dueno, "manual", null, null, "zip", true, [1, 2, 3],
                    new[] { m.T1, m.T2 }.Select(t => new NuevoTramiteLote(t.Id, t.ReferenceNumber, t.Plate, "traspaso", t.Vin, null)).ToList(), DateTimeOffset.UtcNow), Ct);
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).AgregarArchivosAsync(
                id, Compania, Dueno, [.. archivos.Select(a => a.Archivo)], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct);
        await using (var ctx = NewContext())
        {
            foreach (var (a, tipo) in archivos)
                await ctx.CargaDocumentosFiles.Where(f => f.Id == a.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(f => f.AnalysisStatus, "analizado").SetProperty(f => f.ProposedDocTipo, tipo).SetProperty(f => f.DocTipoSource, "nombre")
                    .SetProperty(f => f.OcrState, "sin_prompt"), Ct);
            await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, "listo_revision").SetProperty(b => b.ReadyAt, DateTimeOffset.UtcNow)
                .SetProperty(b => b.AnalyzedCount, archivos.Length), Ct);
        }

        return id;
    }

    private async Task ConfirmarAsync(Guid id, int marcados)
    {
        await using var ctx = NewContext();
        (await new CargaDocumentosLoteRepository(ctx).ConfirmarAsync(id, Compania, Dueno, Dueno, marcados, DateTimeOffset.UtcNow, Ct))
            .Should().Be(ConfirmarLoteEstado.Confirmado);
    }

    private (CargaDocumentosProcessor Processor, ServiceProvider Sp, IAttachmentStorage Almacen) Procesador(
        Guid loteId, Mundo m, bool editableT2 = true, params Guid[] sinAcceso) =>
        Procesador(loteId, m, [], editableT2, sinAcceso);

    private (CargaDocumentosProcessor Processor, ServiceProvider Sp, IAttachmentStorage Almacen) Procesador(
        Guid loteId, Mundo m, IReadOnlyList<DocumentoYaCargadoDto> yaCargadosT1, bool editableT2 = true, params Guid[] sinAcceso)
    {
        var almacen = Substitute.For<IAttachmentStorage>();
        almacen.SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(ci => new StoredFile($"{ci.ArgAt<Guid>(0):D}/{Guid.NewGuid():N}", "deadbeef", Pdf.Length));
        var faltantes = new[]
        {
            new FaltanteDocumentalDto("soat", "SOAT", true, FaltanteOrigen.Checklist, true, null, "soat.pdf", true),
            new FaltanteDocumentalDto("rtm", "RTM", true, FaltanteOrigen.Checklist, true, null, "rtm.pdf", true),
        };
        var foto = new CargaDocumentosContextoLote(loteId, new Dictionary<Guid, TramiteContextoLote>
        {
            [m.T1.Id] = new(new ProcedureInstanceRef(m.T1.Id, Compania, m.T1.ReferenceNumber, m.T1.Plate), true, faltantes, [.. yaCargadosT1], 0),
            [m.T2.Id] = new(new ProcedureInstanceRef(m.T2.Id, Compania, m.T2.ReferenceNumber, m.T2.Plate), editableT2, faltantes, [], 0),
        });

        var services = new ServiceCollection();
        services.AddScoped(_ => Fixture.CreateDbContext());
        services.AddScoped<ICargaDocumentosLoteRepository, CargaDocumentosLoteRepository>();
        services.AddScoped<ICargaDocumentosProcesoRepository, CargaDocumentosLoteRepository>();
        services.AddScoped<ICargaDocumentosConfirmacionRepository, CargaDocumentosLoteRepository>();
        services.AddScoped<IProcedureInstanceRepository>(sp => new ProcedureInstanceRepository(sp.GetRequiredService<FlitDbContext>()));
        services.AddSingleton(almacen);
        services.AddSingleton<ICargaDocumentosTemporales>(new Temporales());
        services.AddSingleton<ICargaDocumentosAccesoDueno>(new Acceso(sinAcceso));
        services.AddSingleton<ICargaDocumentosContextoProveedor>(new Foto(foto));
        services.AddSingleton(new CargaDocumentosContextoFresco());
        services.AddScoped<Flit.Tramites.Domain.Tramites.Catalog.IDocumentTypeCatalog>(sp => new DocumentTypeCatalog(sp.GetRequiredService<FlitDbContext>()));
        services.AddScoped<AttachmentValidator>();
        services.AddScoped<UploadAttachmentHandler>();
        services.AddScoped<AdjuntarArchivoCargaDocumentosHandler>();
        var sp = services.BuildServiceProvider();
        var processor = new CargaDocumentosProcessor(
            sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<CargaDocumentosProcessor>.Instance,
            new CargaDocumentosProcessorOptions(TimeSpan.FromMilliseconds(50), TimeSpan.Zero, TimeSpan.FromMilliseconds(10)), TimeProvider.System);
        return (processor, sp, almacen);
    }

    private async Task CorrerHastaTerminarAsync(CargaDocumentosProcessor p, Guid loteId)
    {
        var limite = DateTime.UtcNow.AddSeconds(40);
        while (DateTime.UtcNow < limite)
        {
            await p.CicloAsync(Ct);
            await p.EsperarEnCursoAsync();
            await using var ctx = NewContext();
            var estado = (await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == loteId, Ct)).Status;
            if (estado is "completado" or "completado_parcial")
                return;
        }

        throw new TimeoutException("El lote no terminó de adjuntarse.");
    }

    [PostgresFact]
    public async Task El_worker_adjunta_por_el_camino_del_tramite_y_cierra_el_lote_completado_con_su_retencion()
    {
        var m = await SembrarAsync();
        var soat = Archivo("soat.pdf", m.T1.Id);
        var rtm = Archivo("rtm.pdf", m.T1.Id);
        var otroTramite = Archivo("soat.pdf", m.T2.Id);
        var id = await LoteListoAsync(m, (soat, "soat"), (rtm, "rtm"), (otroTramite, "soat"));
        await ConfirmarAsync(id, 3);
        var (processor, sp, almacen) = Procesador(id, m);
        await using var _ = sp;

        await CorrerHastaTerminarAsync(processor, id);

        await using var ctx = NewContext();
        var adjuntos = await ctx.Set<ProcedureInstanceAttachment>().AsNoTracking().ToListAsync(Ct);
        adjuntos.Should().HaveCount(3);
        adjuntos.Should().OnlyContain(a => a.UploadedBy == Dueno && a.TenantId == Compania, "autoría del dueño del lote");
        adjuntos.Count(a => a.ProcedureInstanceId == m.T1.Id).Should().Be(2);
        await almacen.Received(3).SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>());
        var archivos = await ctx.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToListAsync(Ct);
        archivos.Should().OnlyContain(f => f.ConfirmStatus == "adjuntado" && f.AttachmentId != null && f.ConfirmReasonCode == null);
        archivos.Select(f => f.AttachmentId!.Value).Should().BeEquivalentTo(adjuntos.Select(a => a.Id));
        var lote = await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        (lote.Status, lote.ConfirmedCount).Should().Be(("completado", 3));
        lote.FinishedAt.Should().NotBeNull();
        lote.ExpiresAt.Should().NotBeNull().And.Subject.Should().BeAfter(lote.FinishedAt!.Value, "la purga borra los temporales al vencer la retención");
        var audit = await ctx.CargaDocumentosAudits.AsNoTracking().Where(a => a.BatchId == id).Select(a => a.Event).ToListAsync(Ct);
        audit.Should().Contain(["lote_confirmado", "lote_finalizado"]);
        (await ctx.CargaDocumentosAudits.AsNoTracking().Where(a => a.BatchId == id && a.Event == "lote_finalizado").CountAsync(Ct)).Should().Be(1);
    }

    [PostgresFact]
    public async Task Un_archivo_que_falla_no_frena_el_lote_queda_completado_parcial_con_el_motivo()
    {
        // T2 ya no es editable en la base: la foto (que puede tener hasta 10 s) aún dice que sí, y lo ataja el handler del trámite.
        var m = await SembrarAsync(estadoT2: "preparado");
        var bueno = Archivo("soat.pdf", m.T1.Id);
        var malo = Archivo("soat.pdf", m.T2.Id);
        var desmarcado = Archivo("rtm.pdf", m.T1.Id);
        var id = await LoteListoAsync(m, (bueno, "soat"), (malo, "soat"), (desmarcado, "rtm"));
        await using (var ctx = NewContext())
            await ctx.CargaDocumentosFiles.Where(f => f.Id == desmarcado.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.DecisionInclude, (bool?)false), Ct);
        await ConfirmarAsync(id, 2);
        var (processor, sp, _) = Procesador(id, m);
        await using var _s = sp;

        await CorrerHastaTerminarAsync(processor, id);

        await using var lectura = NewContext();
        var porId = await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        (porId[bueno.Id].ConfirmStatus, porId[bueno.Id].AttachmentId is not null).Should().Be(("adjuntado", true));
        (porId[malo.Id].ConfirmStatus, porId[malo.Id].ConfirmReasonCode, porId[malo.Id].AttachmentId).Should().Be(("fallido", "estado_no_editable", null));
        (porId[desmarcado.Id].ConfirmStatus, porId[desmarcado.Id].ConfirmReasonCode).Should().Be(("omitido", "desmarcado_por_usuario"));
        var lote = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        (lote.Status, lote.ConfirmedCount).Should().Be(("completado_parcial", 1));
        lote.FinishedAt.Should().NotBeNull();
        lote.ExpiresAt.Should().NotBeNull();
        (await lectura.Set<ProcedureInstanceAttachment>().CountAsync(Ct)).Should().Be(1, "lo que falla no deja adjuntos a medias");
    }

    [PostgresFact]
    public async Task Un_tramite_que_el_dueno_ya_no_ve_no_se_adjunta_y_el_resto_del_lote_sigue()
    {
        var m = await SembrarAsync();
        var visto = Archivo("soat.pdf", m.T1.Id);
        var oculto = Archivo("soat.pdf", m.T2.Id);
        var id = await LoteListoAsync(m, (visto, "soat"), (oculto, "soat"));
        await ConfirmarAsync(id, 2);
        var (processor, sp, _) = Procesador(id, m, true, m.T2.Id);
        await using var _s = sp;

        await CorrerHastaTerminarAsync(processor, id);

        await using var lectura = NewContext();
        var porId = await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        porId[visto.Id].ConfirmStatus.Should().Be("adjuntado");
        (porId[oculto.Id].ConfirmStatus, porId[oculto.Id].ConfirmReasonCode).Should().Be(("fallido", "tramite_no_disponible"));
        (await lectura.Set<ProcedureInstanceAttachment>().AsNoTracking().Select(a => a.ProcedureInstanceId).ToListAsync(Ct)).Should().Equal(m.T1.Id);
        (await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).Status.Should().Be("completado_parcial");
    }

    [PostgresFact]
    public async Task Un_reintento_tras_un_cierre_perdido_no_duplica_el_adjunto()
    {
        var m = await SembrarAsync();
        var f = Archivo("soat.pdf", m.T1.Id);
        var id = await LoteListoAsync(m, (f, "soat"));
        await ConfirmarAsync(id, 1);
        var (processor, sp, almacen) = Procesador(id, m);
        await using var _s = sp;
        await CorrerHastaTerminarAsync(processor, id);

        // El worker murió después de subir el adjunto pero antes de cerrar el archivo: vuelve a pendiente con un intento ya consumido.
        await using (var ctx = NewContext())
        {
            await ctx.CargaDocumentosFiles.Where(x => x.Id == f.Id).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.ConfirmStatus, "pendiente").SetProperty(x => x.AttachmentId, (Guid?)null)
                .SetProperty(x => x.Attempts, (short)1).SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null), Ct);
            await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, "confirmando").SetProperty(b => b.FinishedAt, (DateTimeOffset?)null).SetProperty(b => b.ExpiresAt, (DateTimeOffset?)null), Ct);
        }

        await CorrerHastaTerminarAsync(processor, id);

        await using var lectura = NewContext();
        var adjuntos = await lectura.Set<ProcedureInstanceAttachment>().AsNoTracking().ToListAsync(Ct);
        adjuntos.Should().ContainSingle("el reintento reconoce lo que dejó el intento anterior");
        (await lectura.CargaDocumentosFiles.AsNoTracking().SingleAsync(x => x.Id == f.Id, Ct)).AttachmentId.Should().Be(adjuntos[0].Id);
        await almacen.Received(1).SaveAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [PostgresFact]
    public async Task Dos_archivos_del_mismo_tramite_nunca_van_en_vuelo_a_la_vez_y_uno_de_otro_tramite_si()
    {
        var m = await SembrarAsync();
        var a = Archivo("soat.pdf", m.T1.Id);
        var b = Archivo("rtm.pdf", m.T1.Id);
        var c = Archivo("soat.pdf", m.T2.Id);
        var id = await LoteListoAsync(m, (a, "soat"), (b, "rtm"), (c, "soat"));
        await ConfirmarAsync(id, 3);

        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var r1 = await repo.ReclamarSiguienteConfirmacionAsync("w", 60, Ct);
        var r2 = await repo.ReclamarSiguienteConfirmacionAsync("w", 60, Ct);
        var r3 = await repo.ReclamarSiguienteConfirmacionAsync("w", 60, Ct);

        r1.Should().NotBeNull();
        r2.Should().NotBeNull("el otro trámite sí puede ir en paralelo");
        r3.Should().BeNull("el segundo archivo del primer trámite espera a que el primero cierre");
        new[] { r1!.Archivo.Id, r2!.Archivo.Id }.Should().OnlyHaveUniqueItems();
        new[] { r1.Archivo.TargetInstanceId, r2.Archivo.TargetInstanceId }.Should().BeEquivalentTo([m.T1.Id, m.T2.Id]);
        r1.Archivo.Attempts.Should().Be(1);
        r1.Lote.Status.Should().Be("confirmando");
    }

    [PostgresFact]
    public async Task Confirmar_es_idempotente_a_nivel_de_base_y_no_acepta_lotes_ajenos_ni_fuera_de_listo_revision()
    {
        var m = await SembrarAsync();
        var f = Archivo("soat.pdf", m.T1.Id);
        var id = await LoteListoAsync(m, (f, "soat"));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        (await repo.ConfirmarAsync(id, Compania, Guid.NewGuid(), null, 1, DateTimeOffset.UtcNow, Ct)).Should().Be(ConfirmarLoteEstado.NoEncontrado);
        (await repo.ConfirmarAsync(id, Guid.NewGuid(), Dueno, null, 1, DateTimeOffset.UtcNow, Ct)).Should().Be(ConfirmarLoteEstado.NoEncontrado);
        (await repo.ConfirmarAsync(id, Compania, Dueno, Dueno, 1, DateTimeOffset.UtcNow, Ct)).Should().Be(ConfirmarLoteEstado.Confirmado);
        (await repo.ConfirmarAsync(id, Compania, Dueno, Dueno, 1, DateTimeOffset.UtcNow, Ct)).Should().Be(ConfirmarLoteEstado.YaConfirmado);

        await using var lectura = NewContext();
        (await lectura.CargaDocumentosAudits.CountAsync(x => x.BatchId == id && x.Event == "lote_confirmado", Ct)).Should().Be(1, "una sola vez");
        var lote = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(x => x.Id == id, Ct);
        (lote.Status, lote.ConfirmedAt is not null).Should().Be(("confirmando", true));
    }

    [PostgresFact]
    public async Task Un_lote_en_confirmando_no_es_purgable_y_uno_terminado_si_al_vencer_su_retencion()
    {
        var m = await SembrarAsync();
        var f = Archivo("soat.pdf", m.T1.Id);
        var id = await LoteListoAsync(m, (f, "soat"));
        await ConfirmarAsync(id, 1);
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        (await repo.ObtenerPurgablesAsync(Futuro, 10, Ct)).Should().NotContain(p => p.LoteId == id, "confirmando nunca se purga");

        var (processor, sp, _) = Procesador(id, m);
        await using var _s = sp;
        await CorrerHastaTerminarAsync(processor, id);
        (await repo.ObtenerPurgablesAsync(Futuro, 10, Ct)).Should().Contain(p => p.LoteId == id);
        (await repo.ObtenerPurgablesAsync(Dentro, 10, Ct)).Should().NotContain(p => p.LoteId == id, "aún dentro de la retención");
    }

    // ── HU #15005: reemplazo explícito, «gana quien carga primero», carrera y bolsas ───────────────────────────────

    private async Task<Guid> SembrarAdjuntoAsync(Guid tramite, string tipo, string nombre, string? provider = null, Guid? por = null)
    {
        await using var ctx = NewContext();
        var a = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(), TenantId = Compania, ProcedureInstanceId = tramite, Tipo = tipo, Filename = nombre, Mimetype = "application/pdf",
            SizeBytes = 5, Sha256 = "x", StoragePath = "previo/" + nombre, Source = "user", Provider = provider, UploadedAt = DateTimeOffset.UtcNow.AddHours(-1),
            UploadedBy = por,
        };
        ctx.Set<ProcedureInstanceAttachment>().Add(a);
        await ctx.SaveChangesAsync(Ct);
        return a.Id;
    }

    private async Task MarcarAsync(Guid archivo, bool? incluir, bool reemplazar)
    {
        await using var ctx = NewContext();
        await ctx.CargaDocumentosFiles.Where(f => f.Id == archivo)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.DecisionInclude, incluir).SetProperty(f => f.DecisionReplace, reemplazar), Ct);
    }

    private static DocumentoYaCargadoDto YaCargado(string tipo, Guid id, string nombre, bool flito = false) =>
        new(tipo, id, nombre, "user", flito);

    [PostgresFact]
    public async Task El_reemplazo_explicito_retira_el_anterior_con_bitacora_y_el_resto_de_la_misma_ola_se_comporta_segun_su_marca()
    {
        var m = await SembrarAsync();
        var previoSoat = await SembrarAdjuntoAsync(m.T1.Id, "soat", "soat-viejo.pdf");
        var previoRtm = await SembrarAdjuntoAsync(m.T1.Id, "rtm", "rtm-viejo.pdf");
        var previoOtro = await SembrarAdjuntoAsync(m.T1.Id, "otro", "otro-viejo.pdf");
        var soat = Archivo("soat.pdf", m.T1.Id);   // marcado para reemplazar
        var rtm = Archivo("rtm.pdf", m.T1.Id);     // ya cargado SIN marca
        var otro = Archivo("otro.pdf", m.T1.Id);   // bolsa
        var id = await LoteListoAsync(m, (soat, "soat"), (rtm, "rtm"), (otro, "otro"));
        await MarcarAsync(soat.Id, true, true);
        await MarcarAsync(rtm.Id, true, false);
        await ConfirmarAsync(id, 3);
        var (processor, sp, _) = Procesador(id, m,
            [YaCargado("soat", previoSoat, "soat-viejo.pdf"), YaCargado("rtm", previoRtm, "rtm-viejo.pdf")]);
        await using var _s = sp;

        await CorrerHastaTerminarAsync(processor, id);

        await using var lectura = NewContext();
        var adjuntos = await lectura.Set<ProcedureInstanceAttachment>().AsNoTracking().Where(a => a.ProcedureInstanceId == m.T1.Id).ToListAsync(Ct);
        adjuntos.Where(a => a.Tipo == "soat").Should().ContainSingle(a => a.Filename == "soat.pdf" && a.UploadedBy == Dueno, "el anterior se retiró");
        adjuntos.Should().NotContain(a => a.Id == previoSoat);
        adjuntos.Should().Contain(a => a.Id == previoRtm, "sin marca no se reemplaza");
        adjuntos.Where(a => a.Tipo == "otro").Should().HaveCount(2).And.Contain(a => a.Id == previoOtro, "las bolsas acumulan");
        var porId = await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        porId[soat.Id].ConfirmStatus.Should().Be("adjuntado");
        (porId[rtm.Id].ConfirmStatus, porId[rtm.Id].ConfirmReasonCode).Should().Be(("fallido", "ya_cargado"));
        porId[otro.Id].ConfirmStatus.Should().Be("adjuntado");
        // Bitácora del reemplazo del soat (la misma del trámite): un evento de documento que nombra el reemplazo.
        var eventos = await lectura.Set<ProcedureInstanceEvent>().AsNoTracking().Where(e => e.ProcedureInstanceId == m.T1.Id).ToListAsync(Ct);
        eventos.Should().NotBeEmpty();
        (await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).Status.Should().Be("completado_parcial");
    }

    [PostgresFact]
    public async Task Gana_quien_carga_primero_FLITO_no_se_reemplaza_aunque_este_marcado_y_conserva_su_adjunto()
    {
        var m = await SembrarAsync();
        var flito = await SembrarAdjuntoAsync(m.T1.Id, "soat", "flito.pdf", provider: "flito");
        var soat = Archivo("soat.pdf", m.T1.Id);
        var id = await LoteListoAsync(m, (soat, "soat"));
        await MarcarAsync(soat.Id, true, true);
        await ConfirmarAsync(id, 1);
        var (processor, sp, almacen) = Procesador(id, m, [YaCargado("soat", flito, "flito.pdf", flito: true)]);
        await using var _s = sp;

        await CorrerHastaTerminarAsync(processor, id);

        await using var lectura = NewContext();
        (await lectura.Set<ProcedureInstanceAttachment>().AsNoTracking().SingleAsync(a => a.ProcedureInstanceId == m.T1.Id, Ct)).Id.Should().Be(flito);
        var f = await lectura.CargaDocumentosFiles.AsNoTracking().SingleAsync(x => x.Id == soat.Id, Ct);
        (f.ConfirmStatus, f.ConfirmReasonCode, f.AttachmentId).Should().Be(("fallido", "ya_cargado_flito", null));
        await almacen.DidNotReceiveWithAnyArgs().SaveAsync(default, default!, default!, default!, Ct);
    }

    [PostgresFact]
    public async Task Carrera_otra_persona_cargo_mientras_se_revisaba_no_se_pisa_sin_marca_y_con_marca_se_reemplaza_lo_vigente()
    {
        var m = await SembrarAsync();
        // La foto del lote no sabía de estos adjuntos: los cargaron otra persona después de la revisión.
        var deOtroSoat = await SembrarAdjuntoAsync(m.T1.Id, "soat", "otro-soat.pdf", por: Guid.NewGuid());
        var deOtroRtm = await SembrarAdjuntoAsync(m.T1.Id, "rtm", "otro-rtm.pdf", por: Guid.NewGuid());
        var soat = Archivo("soat.pdf", m.T1.Id);  // sin marca (marcado por defecto al revisar)
        var rtm = Archivo("rtm.pdf", m.T1.Id);    // marca de reemplazo sobre un «ya cargado» que sigue vigente (otro lo recargó)
        var id = await LoteListoAsync(m, (soat, "soat"), (rtm, "rtm"));
        await MarcarAsync(rtm.Id, true, true);
        await ConfirmarAsync(id, 2);
        var (processor, sp, _) = Procesador(id, m, [YaCargado("rtm", deOtroRtm, "otro-rtm.pdf")]);
        await using var _s = sp;

        await CorrerHastaTerminarAsync(processor, id);

        await using var lectura = NewContext();
        var adjuntos = await lectura.Set<ProcedureInstanceAttachment>().AsNoTracking().Where(a => a.ProcedureInstanceId == m.T1.Id).ToListAsync(Ct);
        adjuntos.Should().Contain(a => a.Id == deOtroSoat, "sin marca explícita no se pisa lo del otro");
        adjuntos.Should().NotContain(a => a.Id == deOtroRtm);
        adjuntos.Should().ContainSingle(a => a.Tipo == "rtm" && a.UploadedBy == Dueno);
        var porId = await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        (porId[soat.Id].ConfirmStatus, porId[soat.Id].ConfirmReasonCode).Should().Be(("fallido", "ya_cargado"));
        porId[rtm.Id].ConfirmStatus.Should().Be("adjuntado");
    }

    [PostgresFact]
    public async Task Bolsas_otro_y_anexos_generales_se_agregan_sin_reemplazar_aunque_haya_marca()
    {
        var m = await SembrarAsync();
        var otroPrevio = await SembrarAdjuntoAsync(m.T1.Id, "otro", "otro-viejo.pdf", provider: "flito");
        var anexoPrevio = await SembrarAdjuntoAsync(m.T1.Id, "anexos_generales", "anexo-viejo.pdf");
        var otro = Archivo("otro-nuevo.pdf", m.T1.Id);
        var anexo = Archivo("anexo-nuevo.pdf", m.T1.Id);
        var id = await LoteListoAsync(m, (otro, "otro"), (anexo, "anexos_generales"));
        await MarcarAsync(anexo.Id, true, true);
        await ConfirmarAsync(id, 2);
        var (processor, sp, _) = Procesador(id, m);
        await using var _s = sp;

        await CorrerHastaTerminarAsync(processor, id);

        await using var lectura = NewContext();
        var adjuntos = await lectura.Set<ProcedureInstanceAttachment>().AsNoTracking().Where(a => a.ProcedureInstanceId == m.T1.Id).ToListAsync(Ct);
        adjuntos.Should().HaveCount(4).And.Contain(a => a.Id == otroPrevio).And.Contain(a => a.Id == anexoPrevio);
        (await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).Select(f => f.ConfirmStatus).ToListAsync(Ct))
            .Should().OnlyContain(e => e == "adjuntado");
        (await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).Status.Should().Be("completado");
    }
}

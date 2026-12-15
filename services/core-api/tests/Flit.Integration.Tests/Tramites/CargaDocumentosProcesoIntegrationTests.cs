using System.Security.Cryptography;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15001 (Feature #15000, épica #14676) — el worker de análisis del lote contra PostgreSQL real con TODAS las migraciones
/// (base efímera): inicio del lote, reclamo con <c>SKIP LOCKED</c> y lease, persistencia del análisis con contadores en UNA
/// transacción y sin duplicarlos, reintento, reanudación sin reprocesar terminados, cierre a <c>listo_revision</c> con auditoría y
/// aislamiento por compañía. El temporal cifrado es un doble (nada va a un bucket); el resto es el código real.
/// </summary>
public sealed class CargaDocumentosProcesoIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid CompanyA = new("b2010000-0000-7000-8000-000000015001");
    private static readonly Guid CompanyB = new("b2020000-0000-7000-8000-000000015002");
    private static readonly Guid UserA = new("0199c200-0000-7000-8000-000000015001");
    private static readonly Guid UserB = new("0199c200-0000-7000-8000-000000015002");
    private static readonly byte[] Pdf = "%PDF-1.4 prueba"u8.ToArray();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Mundo(ProcedureInstance A1, ProcedureInstance A2, ProcedureInstance B1);

    private async Task<Mundo> SembrarAsync()
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(CompanyA, "IT-CIA-15001A", false, null));
        ctx.Tenants.Add(TenantSeed.New(CompanyB, "IT-CIA-15001B", false, null));
        await ctx.SaveChangesAsync(Ct);
        foreach (var (id, mail) in new[] { (UserA, "proc-a@it.test"), (UserB, "proc-b@it.test") })
        {
            ctx.Users.Add(new Flit.Infrastructure.Persistence.Entities.Identity.User
            {
                Id = id, Email = mail, DisplayName = mail, Status = "active", HomeTenantId = CompanyA, CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await ctx.SaveChangesAsync(Ct);
        var tipo = await ctx.ProcedureTypes.AsNoTracking().OrderBy(t => t.Code).FirstAsync(Ct);
        ProcedureInstance Nuevo(Guid tenant, string placa) => new()
        {
            Id = Guid.NewGuid(), TenantId = tenant, ProcedureTypeId = tipo.Id, CreatedByUserId = UserA, CreatedAt = DateTimeOffset.UtcNow, Plate = placa,
        };

        var (a1, a2, b1) = (Nuevo(CompanyA, "AAA111"), Nuevo(CompanyA, "AAA222"), Nuevo(CompanyB, "BBB111"));
        ctx.ProcedureInstances.AddRange(a1, a2, b1);
        await ctx.SaveChangesAsync(Ct);
        await using var lectura = NewContext();
        var porId = await lectura.ProcedureInstances.AsNoTracking().Where(p => new[] { a1.Id, a2.Id, b1.Id }.Contains(p.Id)).ToDictionaryAsync(p => p.Id, Ct);
        return new Mundo(porId[a1.Id], porId[a2.Id], porId[b1.Id]);
    }

    private static NuevoArchivoLote Archivo(string nombre, Guid? destino, string? carpeta = null) =>
        new(Guid.CreateVersion7(), destino, nombre, carpeta, "application/pdf", Pdf.Length, new string('a', 64), "tmp/" + Guid.NewGuid().ToString("N"));

    /// <summary>Crea el lote de UserA en CompanyA, le agrega los archivos y lo inicia (subiendo → en_cola).</summary>
    private async Task<Guid> LoteEnColaAsync(IEnumerable<ProcedureInstance> tramites, params NuevoArchivoLote[] archivos)
    {
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
        {
            var nuevo = new NuevoLoteCarga(
                id, CompanyA, UserA, "Gestor", "tramites", "usuario", UserA, "manual", null, null, "zip", true, [1, 2, 3],
                tramites.Select(t => new NuevoTramiteLote(t.Id, t.ReferenceNumber, t.Plate, "traspaso", t.Vin, null)).ToList(), DateTimeOffset.UtcNow);
            (await new CargaDocumentosLoteRepository(ctx).CrearAsync(nuevo, Ct)).Estado.Should().Be(CrearLoteCargaEstado.Creado);
        }

        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).AgregarArchivosAsync(id, CompanyA, UserA, archivos, 600, long.MaxValue, DateTimeOffset.UtcNow, Ct))
                .Estado.Should().Be(AgregarArchivosEstado.Agregado);
        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).IniciarAsync(id, CompanyA, UserA, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.Iniciado);
        return id;
    }

    // ── Inicio del lote ─────────────────────────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Iniciar_pasa_subiendo_a_en_cola_es_idempotente_y_exige_archivos_y_dueno()
    {
        var m = await SembrarAsync();
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(
                new NuevoLoteCarga(id, CompanyA, UserA, "Gestor", "tramites", "usuario", UserA, "manual", null, null, "zip", true, [1],
                    [new NuevoTramiteLote(m.A1.Id, m.A1.ReferenceNumber, m.A1.Plate, "t", null, null)], DateTimeOffset.UtcNow), Ct);

        await using var ctx2 = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx2);
        (await repo.IniciarAsync(id, CompanyA, UserA, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.SinArchivos);

        await repo.AgregarArchivosAsync(id, CompanyA, UserA, [Archivo("soat.pdf", m.A1.Id)], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct);
        (await repo.IniciarAsync(id, CompanyA, UserB, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.LoteNoEncontrado, "otro usuario");
        (await repo.IniciarAsync(id, CompanyB, UserA, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.LoteNoEncontrado, "otra compañía");
        (await repo.IniciarAsync(id, CompanyA, UserA, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.Iniciado);
        (await repo.IniciarAsync(id, CompanyA, UserA, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.Iniciado, "doble clic");

        await using var lectura = NewContext();
        (await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(Ct)).Status.Should().Be("en_cola");
        // Y ya no admite archivos.
        (await repo.AgregarArchivosAsync(id, CompanyA, UserA, [Archivo("x.pdf", null)], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct))
            .Estado.Should().Be(AgregarArchivosEstado.LoteNoAdmiteArchivos);
    }

    [PostgresFact]
    public async Task Un_lote_terminado_o_cancelado_no_se_vuelve_a_poner_en_cola()
    {
        var m = await SembrarAsync();
        var id = await LoteEnColaAsync([m.A1], Archivo("soat.pdf", m.A1.Id));
        await using (var ctx = NewContext())
            await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "cancelado").SetProperty(b => b.DekWrapped, (byte[]?)null), Ct);

        await using var ctx2 = NewContext();
        (await new CargaDocumentosLoteRepository(ctx2).IniciarAsync(id, CompanyA, UserA, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.NoAdmite);
    }

    // ── Reclamo y persistencia ──────────────────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Reclamar_toma_un_archivo_distinto_cada_vez_pasa_el_lote_a_analizando_y_no_toma_lotes_cancelados()
    {
        var m = await SembrarAsync();
        var f1 = Archivo("soat.pdf", m.A1.Id);
        var f2 = Archivo("rtm.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f1, f2);

        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var r1 = await repo.ReclamarSiguienteArchivoAsync("w1", 60, Ct);
        var r2 = await repo.ReclamarSiguienteArchivoAsync("w1", 60, Ct);
        var r3 = await repo.ReclamarSiguienteArchivoAsync("w1", 60, Ct);

        r1!.Archivo.Id.Should().NotBe(r2!.Archivo.Id);
        new[] { r1.Archivo.Id, r2.Archivo.Id }.Should().BeEquivalentTo([f1.Id, f2.Id]);
        r3.Should().BeNull("los dos están en análisis con lease vigente");
        r1.Lote.TenantId.Should().Be(CompanyA);
        r1.Lote.DekWrapped.Should().Equal(1, 2, 3);
        r1.Archivo.AnalysisStatus.Should().Be("analizando");
        r1.Archivo.Attempts.Should().Be(0);
        await using var lectura = NewContext();
        var lote = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        (lote.Status, lote.StartedAt is not null, lote.LastClaimedAt is not null).Should().Be(("analizando", true, true));

        await using var ctx2 = NewContext();
        await ctx2.CargaDocumentosFiles.Where(f => f.BatchId == id).ExecuteUpdateAsync(s => s.SetProperty(f => f.AnalysisStatus, "pendiente").SetProperty(f => f.LeaseUntil, (DateTimeOffset?)null), Ct);
        await ctx2.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "cancelado").SetProperty(b => b.DekWrapped, (byte[]?)null), Ct);
        await using var ctx3 = NewContext();
        (await new CargaDocumentosLoteRepository(ctx3).ReclamarSiguienteArchivoAsync("w1", 60, Ct)).Should().BeNull("un lote cancelado no se procesa");
    }

    [PostgresFact]
    public async Task Reclamos_simultaneos_no_toman_el_mismo_archivo()
    {
        var m = await SembrarAsync();
        var archivos = Enumerable.Range(0, 6).Select(i => Archivo($"soat_{i}.pdf", m.A1.Id)).ToArray();
        await LoteEnColaAsync([m.A1], archivos);

        var reclamados = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            await using var ctx = NewContext();
            return await new CargaDocumentosLoteRepository(ctx).ReclamarSiguienteArchivoAsync("w", 60, Ct);
        }));

        reclamados.Where(r => r is not null).Select(r => r!.Archivo.Id).Should().OnlyHaveUniqueItems();
        reclamados.Count(r => r is not null).Should().BeGreaterThan(0);
    }

    [PostgresFact]
    public async Task Guardar_analisis_persiste_suma_el_contador_una_sola_vez_y_solo_si_sigue_analizando()
    {
        var m = await SembrarAsync();
        var f = Archivo("soat.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f);
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        (await repo.GuardarAnalisisAsync(CompanyA, id, f.Id, new ResultadoAnalisisArchivo(m.A1.Id, "soat", "nombre", null, "ok"), DateTimeOffset.UtcNow, Ct))
            .Should().BeFalse("todavía está pendiente: nadie lo reclamó");

        var reclamado = await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct);
        var r = new ResultadoAnalisisArchivo(m.A1.Id, "soat", "nombre", "ya_cargado", "no_disponible", OcrOk: null, OcrDataJson: "{\"placa\":\"AAA111\"}", OcrMessage: "m");
        (await repo.GuardarAnalisisAsync(CompanyA, id, reclamado!.Archivo.Id, r, DateTimeOffset.UtcNow, Ct)).Should().BeTrue();
        (await repo.GuardarAnalisisAsync(CompanyA, id, reclamado.Archivo.Id, r, DateTimeOffset.UtcNow, Ct)).Should().BeFalse("segunda ejecución");
        (await repo.GuardarAnalisisAsync(CompanyB, id, reclamado.Archivo.Id, r, DateTimeOffset.UtcNow, Ct)).Should().BeFalse("otra compañía");

        await using var lectura = NewContext();
        var archivo = await lectura.CargaDocumentosFiles.AsNoTracking().SingleAsync(Ct);
        (archivo.AnalysisStatus, archivo.TargetInstanceId, archivo.ProposedDocTipo, archivo.DocTipoSource, archivo.ErrorCode, archivo.OcrState, archivo.LeaseUntil)
            .Should().Be(("analizado", m.A1.Id, "soat", "nombre", "ya_cargado", "no_disponible", null));
        archivo.OcrData.Should().Contain("AAA111");
        (await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(Ct)).AnalyzedCount.Should().Be(1);
    }

    [PostgresFact]
    public async Task Error_suma_error_count_y_un_lote_cancelado_a_mitad_no_recibe_el_resultado()
    {
        var m = await SembrarAsync();
        var f1 = Archivo("a.pdf", m.A1.Id);
        var f2 = Archivo("b.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f1, f2);
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var r1 = (await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct))!;
        var r2 = (await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct))!;

        (await repo.MarcarErrorAsync(CompanyA, id, r1.Archivo.Id, "archivo_corrupto", 0, DateTimeOffset.UtcNow, Ct)).Should().BeTrue();
        await using (var c2 = NewContext())
            await c2.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "cancelado").SetProperty(b => b.DekWrapped, (byte[]?)null), Ct);
        (await repo.GuardarAnalisisAsync(CompanyA, id, r2.Archivo.Id, new ResultadoAnalisisArchivo(null, null, null, "sin_tipo", "sin_prompt"), DateTimeOffset.UtcNow, Ct))
            .Should().BeFalse();

        await using var lectura = NewContext();
        var lote = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(Ct);
        (lote.ErrorCount, lote.AnalyzedCount).Should().Be((1, 0));
        (await lectura.CargaDocumentosFiles.AsNoTracking().SingleAsync(f => f.Id == r1.Archivo.Id, Ct)).ErrorCode.Should().Be("archivo_corrupto");
    }

    [PostgresFact]
    public async Task Reprogramar_devuelve_a_pendiente_y_no_se_reclama_antes_del_reintento()
    {
        var m = await SembrarAsync();
        var f = Archivo("a.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f);
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var r = (await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct))!;

        (await repo.ReprogramarAsync(CompanyA, id, r.Archivo.Id, 1, DateTimeOffset.UtcNow.AddMinutes(5), Ct)).Should().BeTrue();
        (await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct)).Should().BeNull("aún no es la hora del reintento");

        await using (var c2 = NewContext())
            await c2.CargaDocumentosFiles.Where(x => x.Id == f.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseUntil, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);
        var otra = await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct);
        otra!.Archivo.Attempts.Should().Be(1, "conserva el intento contado por el fallo");
    }

    [PostgresFact]
    public async Task Un_lease_vencido_se_reclama_de_nuevo_y_cuenta_el_intento()
    {
        var m = await SembrarAsync();
        var f = Archivo("a.pdf", m.A1.Id);
        await LoteEnColaAsync([m.A1], f);
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct);
        await using (var c2 = NewContext())
            await c2.CargaDocumentosFiles.Where(x => x.Id == f.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseUntil, DateTimeOffset.UtcNow.AddSeconds(-5)), Ct);

        var de_nuevo = await repo.ReclamarSiguienteArchivoAsync("w2", 60, Ct);

        de_nuevo!.Archivo.Id.Should().Be(f.Id);
        de_nuevo.Archivo.Attempts.Should().Be(1);
    }

    // ── Cierre del lote ─────────────────────────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Cerrar_pasa_a_listo_revision_solo_sin_pendientes_con_retencion_y_auditoria_sin_datos_personales()
    {
        var m = await SembrarAsync();
        var f1 = Archivo("a.pdf", m.A1.Id);
        var f2 = Archivo("b.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f1, f2);
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var ahora = DateTimeOffset.UtcNow;
        var r1 = (await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct))!;
        await repo.GuardarAnalisisAsync(CompanyA, id, r1.Archivo.Id, new ResultadoAnalisisArchivo(m.A1.Id, "soat", "nombre", null, "ok"), ahora, Ct);

        (await repo.CerrarLotesAnalizadosAsync(10, 24, ahora, Ct)).Should().BeEmpty("queda un archivo pendiente");

        var r2 = (await repo.ReclamarSiguienteArchivoAsync("w", 60, Ct))!;
        await repo.MarcarErrorAsync(CompanyA, id, r2.Archivo.Id, "archivo_corrupto", 0, ahora, Ct);
        var cerrados = await repo.CerrarLotesAnalizadosAsync(10, 24, ahora, Ct);

        cerrados.Should().ContainSingle().Which.Should().Be(new LoteAnalisisCerrado(id, CompanyA, UserA, 2, 1, 1));
        (await repo.CerrarLotesAnalizadosAsync(10, 24, ahora, Ct)).Should().BeEmpty("ya está cerrado: no se cierra dos veces");
        await using var lectura = NewContext();
        var lote = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(Ct);
        lote.Status.Should().Be("listo_revision");
        lote.ReadyAt.Should().BeCloseTo(ahora, TimeSpan.FromSeconds(5));
        lote.ExpiresAt.Should().BeNull("un lote en revisión vence por inactividad, no por retención (HU #14999)");
        lote.LastActivityAt.Should().BeCloseTo(ahora, TimeSpan.FromSeconds(5));
        var audit = await lectura.CargaDocumentosAudits.AsNoTracking().Where(a => a.Event == "analisis_listo").ToListAsync(Ct);
        // jsonb normaliza el espaciado: se compara el contenido, no el texto.
        using var detalle = System.Text.Json.JsonDocument.Parse(audit.Should().ContainSingle().Subject.Detail!);
        (detalle.RootElement.GetProperty("archivos").GetInt32(), detalle.RootElement.GetProperty("analizados").GetInt32(), detalle.RootElement.GetProperty("conError").GetInt32())
            .Should().Be((2, 1, 1));
        detalle.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["archivos", "analizados", "conError"], "solo contadores");
    }

    // ── Referencias del conjunto del lote ───────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Las_referencias_son_solo_las_del_conjunto_congelado_del_lote_con_su_tenant_real()
    {
        var m = await SembrarAsync();
        var f = Archivo("a.pdf", m.A1.Id);
        // Lote OT-like de CompanyA que incluye un trámite de CompanyB; A2 NO está en el conjunto.
        var id = await LoteEnColaAsync([m.A1, m.B1], f);
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        var refs = await repo.ObtenerReferenciasDelLoteAsync(id, CompanyA, Ct);

        refs.Select(r => (r.Id, r.TenantId)).Should().BeEquivalentTo([(m.A1.Id, CompanyA), (m.B1.Id, CompanyB)]);
        (await repo.ObtenerReferenciasDelLoteAsync(id, CompanyB, Ct)).Should().BeEmpty("el lote es de otra compañía");
    }

    // ── El worker completo ──────────────────────────────────────────────────────────────────────────────────────────

    private sealed class TemporalesBytes : ICargaDocumentosTemporales
    {
        public HashSet<Guid> Danados { get; } = [];
        public List<Guid> Leidos { get; } = [];
        public byte[] GenerarDekEnvuelta() => [1];
        public Task<StoredFile> GuardarAsync(byte[] dek, Guid loteId, Guid archivoId, Stream s, CancellationToken ct = default) => throw new NotSupportedException();

        public void Descartar(IEnumerable<string> storagePaths) { }

        public async Task<bool> LeerAsync(byte[]? dek, Guid loteId, Guid archivoId, string storagePath, Stream destino, CancellationToken ct = default)
        {
            lock (Leidos)
                Leidos.Add(archivoId);
            if (Danados.Contains(archivoId))
                throw new AuthenticationTagMismatchException();
            await destino.WriteAsync(Pdf, ct);
            return true;
        }
    }

    private (CargaDocumentosProcessor Processor, ServiceProvider Sp, TemporalesBytes Temporales) Procesador(
        Guid loteId, ProcedureInstance a1, Action<TemporalesBytes>? configurar = null)
    {
        var temporales = new TemporalesBytes();
        configurar?.Invoke(temporales);
        var cache = new CargaDocumentosContextoCache();
        // Foto del lote ya armada (su construcción real está cubierta en las pruebas de aplicación): un trámite con faltante SOAT
        // y la liquidación de impuesto ya cargada.
        cache.ObtenerAsync(loteId, () => Task.FromResult(new CargaDocumentosContextoLote(loteId, new Dictionary<Guid, TramiteContextoLote>
        {
            [a1.Id] = new(new ProcedureInstanceRef(a1.Id, CompanyA, a1.ReferenceNumber, a1.Plate), true,
                [new FaltanteDocumentalDto("soat", "SOAT", true, FaltanteOrigen.Checklist, true, null, "soat.pdf", true)],
                [new DocumentoYaCargadoDto("liquidacion_impuesto", Guid.NewGuid(), "x.pdf", "user", false)], 0),
        }))).GetAwaiter().GetResult();

        var services = new ServiceCollection();
        services.AddScoped(_ => Fixture.CreateDbContext());
        services.AddScoped<ICargaDocumentosLoteRepository, CargaDocumentosLoteRepository>();
        services.AddScoped<ICargaDocumentosProcesoRepository, CargaDocumentosLoteRepository>();
        services.AddSingleton<ICargaDocumentosTemporales>(temporales);
        services.AddScoped<ICargaDocumentosOcrPaso, SinOcrCargaDocumentosPaso>();
        services.AddSingleton(cache);
        services.AddScoped(_ => new CargaDocumentosContextoLoteCargador(null!, null!, null!));
        services.AddScoped<AnalizarArchivoCargaDocumentosHandler>();
        var sp = services.BuildServiceProvider();
        var processor = new CargaDocumentosProcessor(
            sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<CargaDocumentosProcessor>.Instance,
            new CargaDocumentosProcessorOptions(TimeSpan.FromMilliseconds(50), TimeSpan.Zero, TimeSpan.FromMilliseconds(10)), TimeProvider.System);
        return (processor, sp, temporales);
    }

    private async Task CorrerHastaListoAsync(CargaDocumentosProcessor p, Guid loteId)
    {
        var limite = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < limite)
        {
            await p.CicloAsync(Ct);
            await p.EsperarEnCursoAsync();
            await using var ctx = NewContext();
            if ((await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == loteId, Ct)).Status == "listo_revision")
                return;
        }

        throw new TimeoutException("El lote no llegó a listo_revision.");
    }

    [PostgresFact]
    public async Task El_worker_clasifica_cada_archivo_un_corrupto_no_frena_el_lote_y_deja_la_revision_lista()
    {
        var m = await SembrarAsync();
        var soat = Archivo("soat.pdf", m.A1.Id);
        var scan = Archivo("scan01.pdf", m.A1.Id);
        var liq = Archivo("liquidacion_impuesto.pdf", m.A1.Id);
        var rtm = Archivo("rtm.pdf", m.A1.Id);
        var malo = Archivo("soat_2.pdf", m.A1.Id);
        var carpeta = Archivo("soat.pdf", null, "FLT-999_ZZZ");
        var id = await LoteEnColaAsync([m.A1], soat, scan, liq, rtm, malo, carpeta);
        var (processor, sp, _) = Procesador(id, m.A1, t => t.Danados.Add(malo.Id));
        await using var _ = sp;

        await CorrerHastaListoAsync(processor, id);

        await using var ctx = NewContext();
        var porNombre = await ctx.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        string? Motivo(NuevoArchivoLote f) => porNombre[f.Id].ErrorCode;
        (porNombre[soat.Id].ProposedDocTipo, porNombre[soat.Id].DocTipoSource, Motivo(soat)).Should().Be(("soat", "nombre", null));
        (porNombre[scan.Id].ProposedDocTipo, Motivo(scan)).Should().Be(((string?)null, "sin_tipo"));
        Motivo(liq).Should().Be("ya_cargado");
        Motivo(rtm).Should().Be("tramite_no_necesita");
        (porNombre[malo.Id].AnalysisStatus, Motivo(malo)).Should().Be(("error", "archivo_corrupto"));
        (porNombre[carpeta.Id].TargetInstanceId, Motivo(carpeta)).Should().Be(((Guid?)null, "carpeta_no_seleccionada"));
        porNombre.Values.Count(f => f.AnalysisStatus == "analizado").Should().Be(5);
        porNombre[soat.Id].OcrState.Should().Be("no_disponible", "el OCR está encendido y su paso real llega con la HU 3.2");
        porNombre[scan.Id].OcrState.Should().Be("no_disponible");
        porNombre.Values.Should().OnlyContain(f => f.ConfirmStatus == "pendiente" && f.AttachmentId == null, "nada se adjunta en el análisis");

        var lote = await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        (lote.Status, lote.AnalyzedCount, lote.ErrorCount, lote.FilesCount).Should().Be(("listo_revision", 5, 1, 6));
        (await ctx.CargaDocumentosAudits.CountAsync(a => a.BatchId == id && a.Event == "analisis_listo", Ct)).Should().Be(1);
        (await ctx.Set<Flit.Tramites.Domain.Entities.ProcedureInstanceAttachment>().CountAsync(Ct)).Should().Be(0);
    }

    [PostgresFact]
    public async Task Al_reiniciarse_retoma_sin_reprocesar_los_terminados_ni_duplicar_contadores()
    {
        var m = await SembrarAsync();
        var hecho = Archivo("soat.pdf", m.A1.Id);
        var enVuelo = Archivo("rtm.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], hecho, enVuelo);

        // Estado de un worker que murió: un archivo ya terminado y otro «analizando» con el lease vencido.
        await using (var ctx = NewContext())
        {
            await ctx.CargaDocumentosFiles.Where(f => f.Id == hecho.Id).ExecuteUpdateAsync(s => s
                .SetProperty(f => f.AnalysisStatus, "analizado").SetProperty(f => f.ProposedDocTipo, "ya-estaba-hecho"), Ct);
            await ctx.CargaDocumentosFiles.Where(f => f.Id == enVuelo.Id).ExecuteUpdateAsync(s => s
                .SetProperty(f => f.AnalysisStatus, "analizando").SetProperty(f => f.LeaseUntil, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
            await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, "analizando").SetProperty(b => b.AnalyzedCount, 1), Ct);
        }

        var (processor, sp, temporales) = Procesador(id, m.A1);
        await using var _ = sp;
        await CorrerHastaListoAsync(processor, id);

        temporales.Leidos.Should().Equal(enVuelo.Id);
        await using var lectura = NewContext();
        var archivos = await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        archivos[hecho.Id].ProposedDocTipo.Should().Be("ya-estaba-hecho", "lo terminado no se reprocesa");
        (archivos[enVuelo.Id].AnalysisStatus, archivos[enVuelo.Id].Attempts, archivos[enVuelo.Id].ErrorCode).Should().Be(("analizado", (short)1, "tramite_no_necesita"));
        (await lectura.CargaDocumentosFiles.CountAsync(f => f.BatchId == id, Ct)).Should().Be(2, "sin duplicar ítems");
        (await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).AnalyzedCount.Should().Be(2);
    }
}

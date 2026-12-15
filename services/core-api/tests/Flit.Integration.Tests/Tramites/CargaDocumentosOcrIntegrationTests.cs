using System.Text.Json.Nodes;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Ocr;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15002 (Feature #15000, épica #14676) — el OCR reusado dentro del worker contra PostgreSQL real: el veredicto queda en
/// <c>ocr_data</c> (jsonb) y se lee de vuelta; un proveedor que falla no frena el lote ni lo deja en error técnico; con el OCR
/// apagado al crear el lote no se llama al proveedor. El temporal cifrado y el proveedor son dobles; el resto es el código real.
/// </summary>
public sealed class CargaDocumentosOcrIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Company = new("b2010000-0000-7000-8000-000000015020");
    private static readonly Guid User = new("0199c200-0000-7000-8000-000000015020");
    private static readonly byte[] Pdf = "%PDF-1.4 prueba"u8.ToArray();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Temporales : ICargaDocumentosTemporales
    {
        public byte[] GenerarDekEnvuelta() => [1];

        public Task<StoredFile> GuardarAsync(byte[] dek, Guid loteId, Guid archivoId, Stream s, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public void Descartar(IEnumerable<string> storagePaths) { }

        public async Task<bool> LeerAsync(byte[]? dek, Guid loteId, Guid archivoId, string storagePath, Stream destino, CancellationToken ct = default)
        {
            await destino.WriteAsync(Pdf, ct);
            return true;
        }
    }

    private static NuevoArchivoLote Archivo(string nombre) =>
        new(Guid.CreateVersion7(), null, nombre, null, "application/pdf", Pdf.Length, new string('a', 64), "tmp/" + Guid.NewGuid().ToString("N"));

    private async Task<(ProcedureInstance Tramite, Guid LoteId, NuevoArchivoLote Bueno, NuevoArchivoLote Malo)> SembrarAsync(bool ocr)
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(Company, "IT-CIA-15020", false, null));
        await ctx.SaveChangesAsync(Ct);
        ctx.Users.Add(new Flit.Infrastructure.Persistence.Entities.Identity.User
        {
            Id = User, Email = "ocr-lote@it.test", DisplayName = "ocr", Status = "active", HomeTenantId = Company, CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
        var tipo = await ctx.ProcedureTypes.AsNoTracking().OrderBy(t => t.Code).FirstAsync(Ct);
        var tramite = new ProcedureInstance
        {
            Id = Guid.NewGuid(), TenantId = Company, ProcedureTypeId = tipo.Id, CreatedByUserId = User, CreatedAt = DateTimeOffset.UtcNow, Plate = "AAA111",
        };
        ctx.ProcedureInstances.Add(tramite);
        await ctx.SaveChangesAsync(Ct);
        await using var lectura = NewContext();
        tramite = await lectura.ProcedureInstances.AsNoTracking().SingleAsync(p => p.Id == tramite.Id, Ct);

        var (bueno, malo) = (Archivo("soat.pdf") with { }, Archivo("rtm.pdf"));
        bueno = bueno with { TargetInstanceId = tramite.Id };
        malo = malo with { TargetInstanceId = tramite.Id };
        var id = Guid.CreateVersion7();
        await using (var c = NewContext())
        {
            var nuevo = new NuevoLoteCarga(
                id, Company, User, "Gestor", "tramites", "usuario", User, "manual", null, null, "zip", ocr, [1, 2, 3],
                [new NuevoTramiteLote(tramite.Id, tramite.ReferenceNumber, tramite.Plate, "traspaso", tramite.Vin, null)], DateTimeOffset.UtcNow);
            (await new CargaDocumentosLoteRepository(c).CrearAsync(nuevo, Ct)).Estado.Should().Be(CrearLoteCargaEstado.Creado);
        }

        await using (var c = NewContext())
            await new CargaDocumentosLoteRepository(c).AgregarArchivosAsync(id, Company, User, [bueno, malo], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct);
        await using (var c = NewContext())
            (await new CargaDocumentosLoteRepository(c).IniciarAsync(id, Company, User, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.Iniciado);
        return (tramite, id, bueno, malo);
    }

    private (CargaDocumentosProcessor Processor, ServiceProvider Sp) Procesador(
        Guid loteId, ProcedureInstance t, IDocumentOcrAnalyzer analizador)
    {
        var cache = new CargaDocumentosContextoCache();
        cache.ObtenerAsync(loteId, () => Task.FromResult(new CargaDocumentosContextoLote(loteId, new Dictionary<Guid, TramiteContextoLote>
        {
            [t.Id] = new(new ProcedureInstanceRef(t.Id, Company, t.ReferenceNumber, t.Plate), true,
                [new FaltanteDocumentalDto("soat", "SOAT", true, FaltanteOrigen.Checklist, true, null, "soat.pdf", true),
                 new FaltanteDocumentalDto("rtm", "RTM", true, FaltanteOrigen.Checklist, true, null, "rtm.pdf", true)], [], 0, "9BWZZZ377VT004251"),
        }))).GetAwaiter().GetResult();

        var services = new ServiceCollection();
        services.AddScoped(_ => Fixture.CreateDbContext());
        services.AddScoped<ICargaDocumentosLoteRepository, CargaDocumentosLoteRepository>();
        services.AddScoped<ICargaDocumentosProcesoRepository, CargaDocumentosLoteRepository>();
        services.AddSingleton<ICargaDocumentosTemporales>(new Temporales());
        services.AddSingleton(analizador);
        services.AddSingleton(Substitute.For<IDocumentBatchClassifier>());
        services.AddScoped<AnalyzeDocumentHandler>();
        services.AddScoped<ICargaDocumentosOcrPaso, OcrCargaDocumentosPaso>();
        services.AddSingleton(cache);
        services.AddScoped(_ => new CargaDocumentosContextoLoteCargador(null!, null!, null!));
        services.AddScoped<AnalizarArchivoCargaDocumentosHandler>();
        var sp = services.BuildServiceProvider();
        return (new CargaDocumentosProcessor(
            sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<CargaDocumentosProcessor>.Instance,
            new CargaDocumentosProcessorOptions(TimeSpan.FromMilliseconds(50), TimeSpan.Zero, TimeSpan.FromMilliseconds(10)), TimeProvider.System), sp);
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
    public async Task El_veredicto_se_guarda_en_ocr_data_y_un_proveedor_que_falla_no_frena_el_lote()
    {
        var (tramite, id, bueno, malo) = await SembrarAsync(ocr: true);
        var analizador = Substitute.For<IDocumentOcrAnalyzer>();
        analizador.AnalyzeAsync("soat", Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new DocumentOcrAnalysis(true, new JsonObject { ["es_valido"] = true, ["vehiculo_placa"] = "ZZZ999", ["vehiculo_vin"] = "9BWZZZ377VT004251" }));
        analizador.AnalyzeAsync("rtm", Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<DocumentOcrAnalysis>>(_ => throw new HttpRequestException("429 sin cupo"));
        var (processor, sp) = Procesador(id, tramite, analizador);
        await using var _ = sp;

        await CorrerHastaListoAsync(processor, id);

        await using var ctx = NewContext();
        var porId = await ctx.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        var soat = porId[bueno.Id];
        (soat.AnalysisStatus, soat.OcrState, soat.OcrOk).Should().Be(("analizado", "ok", false));
        var v = VeredictoOcrArchivo.Leer(soat);
        (v.Status, v.Reason, v.Codigo, v.Desmarcar).Should().Be(("rejected", "no_confirmado", "placa_no_coincide", true));

        var rtm = porId[malo.Id];
        (rtm.AnalysisStatus, rtm.OcrState, rtm.ErrorCode, rtm.Attempts).Should().Be(("analizado", "no_disponible", null, (short)0));
        var fallo = VeredictoOcrArchivo.Leer(rtm);
        (fallo.Status, fallo.Reason).Should().Be(("skipped", "analisis_fallido"));
        (await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).ErrorCount.Should().Be(0, "el lote no se marca fallido");
    }

    [PostgresFact]
    public async Task Con_el_OCR_apagado_al_crear_el_lote_no_se_llama_al_proveedor()
    {
        var (tramite, id, bueno, _) = await SembrarAsync(ocr: false);
        var analizador = Substitute.For<IDocumentOcrAnalyzer>();
        var (processor, sp) = Procesador(id, tramite, analizador);
        await using var _ = sp;

        await CorrerHastaListoAsync(processor, id);

        await analizador.DidNotReceiveWithAnyArgs().AnalyzeAsync(default!, default, default!, default);
        await using var ctx = NewContext();
        var f = await ctx.CargaDocumentosFiles.AsNoTracking().SingleAsync(x => x.Id == bueno.Id, Ct);
        f.OcrState.Should().Be("omitido_interruptor");
        VeredictoOcrArchivo.Leer(f).Codigo.Should().Be("ocr_apagado");
    }
}

using System.Security.Cryptography;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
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
/// HU #15003 (Feature #15000, épica #14676) — la revisión del lote contra PostgreSQL real con TODAS las migraciones (base efímera):
/// lectura de archivos sin ubicación ni OCR crudo, decisiones todo-o-nada solo del dueño y en <c>listo_revision</c>, refresco de
/// <c>last_activity_at</c>, que un lote ajeno no se toque y que un lote cancelado/purgado no se sirva.
/// </summary>
public sealed class CargaDocumentosRevisionIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid CompanyA = new("b2010000-0000-7000-8000-000000015031");
    private static readonly Guid CompanyB = new("b2020000-0000-7000-8000-000000015032");
    private static readonly Guid UserA = new("0199c200-0000-7000-8000-000000015031");
    private static readonly Guid UserB = new("0199c200-0000-7000-8000-000000015032");
    private static readonly byte[] Pdf = "%PDF-1.4 prueba"u8.ToArray();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Mundo(ProcedureInstance A1, ProcedureInstance A2, ProcedureInstance B1);

    private async Task<Mundo> SembrarAsync()
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(CompanyA, "IT-CIA-15003A", false, null));
        ctx.Tenants.Add(TenantSeed.New(CompanyB, "IT-CIA-15003B", false, null));
        await ctx.SaveChangesAsync(Ct);
        foreach (var (id, mail) in new[] { (UserA, "rev-a@it.test"), (UserB, "rev-b@it.test") })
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

    /// <summary>Pone el lote en <c>listo_revision</c> con todos sus archivos analizados (lo que deja el worker de la HU #15001).</summary>
    private async Task ListoRevisionAsync(Guid id, DateTimeOffset actividad)
    {
        await using var ctx = NewContext();
        await ctx.CargaDocumentosFiles.Where(f => f.BatchId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.AnalysisStatus, "analizado").SetProperty(f => f.OcrData, "{\"placa\":\"AAA111\"}"), Ct);
        await ctx.CargaDocumentosBatches.Where(b => b.Id == id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(b => b.Status, "listo_revision").SetProperty(b => b.AnalyzedCount, b => b.FilesCount).SetProperty(b => b.LastActivityAt, actividad), Ct);
    }

    private sealed class ContextoFalso(Guid loteId, params TramiteContextoLote[] tramites) : ICargaDocumentosContextoProveedor
    {
        public Task<CargaDocumentosContextoLote> CargarAsync(Guid id, Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult(new CargaDocumentosContextoLote(loteId, tramites.ToDictionary(t => t.Ref.Id)));
    }

    private static FaltanteDocumentalDto Faltante(string tipo) =>
        new(tipo, tipo.ToUpperInvariant(), true, FaltanteOrigen.Checklist, true, null, $"{tipo}.pdf", true);

    [PostgresFact]
    public async Task ObtenerArchivos_solo_del_lote_y_la_compania_y_sin_ubicacion_ni_ocr_crudo()
    {
        var m = await SembrarAsync();
        var f1 = Archivo("b-soat.pdf", m.A1.Id);
        var f2 = Archivo("a-rtm.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f1, f2);
        await ListoRevisionAsync(id, DateTimeOffset.UtcNow);

        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var archivos = await repo.ObtenerArchivosAsync(id, CompanyA, Ct);

        archivos.Select(a => a.OriginalName).Should().Equal("a-rtm.pdf", "b-soat.pdf");
        archivos.Should().OnlyContain(a => a.StoragePath == null && a.OcrData == null && a.AnalysisStatus == "analizado");
        (await repo.ObtenerArchivosAsync(id, CompanyB, Ct)).Should().BeEmpty("otra compañía no ve los archivos del lote");
        await using var lectura = NewContext();
        (await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).AllAsync(f => f.StoragePath != null && f.OcrData != null, Ct))
            .Should().BeTrue("la proyección no borra nada: solo no lo trae");
    }

    [PostgresFact]
    public async Task GuardarDecisiones_actualiza_los_archivos_del_lote_y_refresca_la_actividad()
    {
        var m = await SembrarAsync();
        var f1 = Archivo("soat.pdf", m.A1.Id);
        var f2 = Archivo("rtm.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f1, f2);
        var vieja = DateTimeOffset.UtcNow.AddDays(-6);
        await ListoRevisionAsync(id, vieja);
        var ahora = DateTimeOffset.UtcNow;

        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).GuardarDecisionesAsync(
                id, CompanyA, UserA,
                [new DecisionArchivoAplicar(f1.Id, true, "soat", m.A2.Id, true), new DecisionArchivoAplicar(f2.Id, false, null, null, false)],
                ahora, Ct)).Should().Be(GuardarDecisionesEstado.Guardado);

        await using var lectura = NewContext();
        var files = await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToDictionaryAsync(f => f.Id, Ct);
        files[f1.Id].Should().Match<CargaDocumentosFile>(f => f.DecisionInclude == true && f.DecisionDocTipo == "soat" && f.DecisionInstanceId == m.A2.Id && f.DecisionReplace);
        files[f2.Id].Should().Match<CargaDocumentosFile>(f => f.DecisionInclude == false && f.DecisionDocTipo == null && !f.DecisionReplace);
        var lote = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        lote.LastActivityAt.Should().BeCloseTo(ahora, TimeSpan.FromSeconds(1));
        lote.LastActivityAt.Should().BeAfter(vieja, "cada decisión cuenta como actividad: el lote no se purga a los 7 días");
        lote.Status.Should().Be("listo_revision");
    }

    [PostgresFact]
    public async Task GuardarDecisiones_no_toca_archivos_de_otro_lote_ni_lotes_ajenos_ni_en_otro_estado()
    {
        var m = await SembrarAsync();
        var propio = Archivo("soat.pdf", m.A1.Id);
        var idPropio = await LoteEnColaAsync([m.A1], propio);
        await ListoRevisionAsync(idPropio, DateTimeOffset.UtcNow);

        // Lote de otra persona (UserB) en OTRA compañía con su archivo.
        var ajenoArchivo = Archivo("ajeno.pdf", m.B1.Id);
        var idAjeno = Guid.CreateVersion7();
        await using (var ctx = NewContext())
        {
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(
                new NuevoLoteCarga(idAjeno, CompanyB, UserB, "Gestor", "tramites", "usuario", UserB, "manual", null, null, "zip", true, [1],
                    [new NuevoTramiteLote(m.B1.Id, m.B1.ReferenceNumber, m.B1.Plate, "t", null, null)], DateTimeOffset.UtcNow), Ct);
        }

        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).AgregarArchivosAsync(idAjeno, CompanyB, UserB, [ajenoArchivo], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct);
        await ListoRevisionAsync(idAjeno, DateTimeOffset.UtcNow);

        await using var repoCtx = NewContext();
        var repo = new CargaDocumentosLoteRepository(repoCtx);
        var d = new DecisionArchivoAplicar(ajenoArchivo.Id, true, "soat", null, false);

        (await repo.GuardarDecisionesAsync(idPropio, CompanyA, UserA, [d], DateTimeOffset.UtcNow, Ct)).Should().Be(GuardarDecisionesEstado.Guardado,
            "el archivo de otro lote no es de este lote: la decisión no encuentra fila y no cambia nada");
        (await repo.GuardarDecisionesAsync(idAjeno, CompanyB, UserA, [d], DateTimeOffset.UtcNow, Ct)).Should().Be(GuardarDecisionesEstado.LoteNoEncontrado, "otro usuario");
        (await repo.GuardarDecisionesAsync(idAjeno, CompanyA, UserB, [d], DateTimeOffset.UtcNow, Ct)).Should().Be(GuardarDecisionesEstado.LoteNoEncontrado, "otra compañía");

        await using (var ctx = NewContext())
            await ctx.CargaDocumentosBatches.Where(b => b.Id == idPropio).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "confirmando"), Ct);
        (await repo.GuardarDecisionesAsync(idPropio, CompanyA, UserA, [d], DateTimeOffset.UtcNow, Ct)).Should().Be(GuardarDecisionesEstado.LoteNoListo);
        await using (var ctx = NewContext())
            await ctx.CargaDocumentosBatches.Where(b => b.Id == idPropio).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "expirado").SetProperty(b => b.DekWrapped, (byte[]?)null), Ct);
        (await repo.GuardarDecisionesAsync(idPropio, CompanyA, UserA, [d], DateTimeOffset.UtcNow, Ct)).Should().Be(GuardarDecisionesEstado.LoteExpirado);

        await using var lectura = NewContext();
        (await lectura.CargaDocumentosFiles.AsNoTracking().SingleAsync(f => f.Id == ajenoArchivo.Id, Ct)).DecisionInclude.Should().BeNull();
    }

    [PostgresFact]
    public async Task Un_archivo_con_veredicto_rechazado_sale_desmarcado_y_la_respuesta_no_trae_campos_extraidos()
    {
        var m = await SembrarAsync();
        var f1 = Archivo("soat.pdf", m.A1.Id);
        var id = await LoteEnColaAsync([m.A1], f1);
        await ListoRevisionAsync(id, DateTimeOffset.UtcNow);
        const string dato = "CAMPO-EXTRAIDO-SECRETO-777";
        var ocrData = "{\"propietario_nombre\":\"" + dato + "\",\"placa\":\"ZZZ999\",\"_veredicto\":{\"status\":\"rejected\","
            + "\"reason\":\"vin_mismatch\",\"codigo\":\"vin_no_coincide\",\"mensaje\":\"El VIN del documento es X, no Y.\",\"desmarcar\":true}}";
        await using (var ctx = NewContext())
            await ctx.CargaDocumentosFiles.Where(f => f.BatchId == id).ExecuteUpdateAsync(
                s => s.SetProperty(f => f.ProposedDocTipo, "soat").SetProperty(f => f.DocTipoSource, "nombre")
                    .SetProperty(f => f.OcrState, "ok").SetProperty(f => f.OcrOk, false).SetProperty(f => f.OcrData, ocrData), Ct);
        var principal = CargaDocumentosPrincipal.DeUsuario(UserA, CargaDocumentosPerfil.Gestor, CompanyA);
        var contexto = new ContextoFalso(id,
            new TramiteContextoLote(new ProcedureInstanceRef(m.A1.Id, CompanyA, m.A1.ReferenceNumber, m.A1.Plate), true, [Faltante("soat")], [], 0));

        await using var rctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(rctx);
        var r = await new ConsultarRevisionLoteCargaDocumentosHandler(repo, repo, contexto).HandleAsync(principal, id, Ct);

        r.Ok.Should().BeTrue(r.Error?.Mensaje);
        var item = r.Valor!.Tramites.Single().Archivos.Single();
        item.Marcado.Should().BeFalse();
        item.Marcable.Should().BeTrue();
        item.MotivoCodigo.Should().Be("ocr_no_coincide");
        item.OcrStatus.Should().Be("rejected");
        item.OcrReason.Should().Be("vin_mismatch");
        item.Ocr.Mensaje.Should().Be("El VIN del documento es X, no Y.");
        var json = System.Text.Json.JsonSerializer.Serialize(r.Valor);
        json.Should().NotContain(dato).And.NotContain("ZZZ999").And.NotContain("propietario");

        var leidos = await repo.ObtenerArchivosAsync(id, CompanyA, Ct);
        leidos.Single().OcrData.Should().NotContain(dato, "solo se lee ocr_data -> '_veredicto'");
    }

    [PostgresFact]
    public async Task Revision_de_punta_a_punta_decide_cambia_de_tramite_y_un_lote_cancelado_ya_no_se_sirve()
    {
        var m = await SembrarAsync();
        var f1 = Archivo("scan.pdf", null);
        var id = await LoteEnColaAsync([m.A1, m.A2], f1);
        await ListoRevisionAsync(id, DateTimeOffset.UtcNow);
        var principal = CargaDocumentosPrincipal.DeUsuario(UserA, CargaDocumentosPerfil.Gestor, CompanyA);
        var contexto = new ContextoFalso(id,
            new TramiteContextoLote(new ProcedureInstanceRef(m.A1.Id, CompanyA, m.A1.ReferenceNumber, m.A1.Plate), true, [Faltante("soat")], [], 0),
            new TramiteContextoLote(new ProcedureInstanceRef(m.A2.Id, CompanyA, m.A2.ReferenceNumber, m.A2.Plate), true, [Faltante("rtm")], [], 0));

        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var consulta = new ConsultarRevisionLoteCargaDocumentosHandler(repo, repo, contexto);
        var guarda = new GuardarDecisionesRevisionCargaDocumentosHandler(repo, repo, contexto);

        var antes = await consulta.HandleAsync(principal, id, Ct);
        antes.Ok.Should().BeTrue(antes.Error?.Mensaje);
        antes.Valor!.SinAsignar.Should().ContainSingle().Which.Marcado.Should().BeFalse();

        var malo = await guarda.HandleAsync(principal, id, [new DecisionRevisionEntrada(f1.Id, null, "soat", m.A2.Id, null)], Ct);
        malo.Error!.Codigo.Should().Be("decision_tipo_invalido", "soat no es opción de A2 (solo rtm y las bolsas)");

        var bueno = await guarda.HandleAsync(principal, id, [new DecisionRevisionEntrada(f1.Id, null, "rtm", m.A2.Id, null)], Ct);
        bueno.Ok.Should().BeTrue(bueno.Error?.Mensaje);
        bueno.Valor!.Actualizados.Single().Should().Match<ItemRevisionDto>(i => i.InstanceId == m.A2.Id && i.DocTipo == "rtm" && i.Marcado && i.OrigenTipo == "manual");

        var despues = await consulta.HandleAsync(principal, id, Ct);
        despues.Valor!.SinAsignar.Should().BeEmpty();
        despues.Valor.Tramites.Single(t => t.InstanceId == m.A2.Id).Archivos.Should().ContainSingle().Which.Marcado.Should().BeTrue();

        // Otro usuario: 404 en consulta y en decisión.
        var otro = CargaDocumentosPrincipal.DeUsuario(UserB, CargaDocumentosPerfil.Gestor, CompanyA);
        (await consulta.HandleAsync(otro, id, Ct)).Error!.Codigo.Should().Be("lote_no_encontrado");
        (await guarda.HandleAsync(otro, id, [new DecisionRevisionEntrada(f1.Id, true, null, null, null)], Ct)).Error!.Codigo.Should().Be("lote_no_encontrado");

        // Cancelar: el lote se purga y la revisión deja de servirse.
        await using var ctxCancel = NewContext();
        var cancelar = new CancelarLoteCargaDocumentosHandler(new CargaDocumentosLoteRepository(ctxCancel), new TemporalesNulos());
        (await cancelar.HandleAsync(principal, id, Ct)).Ok.Should().BeTrue();
        await using var ctxDespues = NewContext();
        var repo2 = new CargaDocumentosLoteRepository(ctxDespues);
        var trasCancelar = await new ConsultarRevisionLoteCargaDocumentosHandler(repo2, repo2, contexto).HandleAsync(principal, id, Ct);
        trasCancelar.Error!.Codigo.Should().Be("lote_no_listo");
        await using var lectura = NewContext();
        var lote = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        (lote.Status, lote.PurgedAt is not null, lote.FinishedAt is not null, lote.ExpiresAt is not null).Should().Be(("cancelado", true, true, true));
    }

    private sealed class TemporalesNulos : ICargaDocumentosTemporales
    {
        public byte[] GenerarDekEnvuelta() => throw new NotSupportedException();

        public Task<StoredFile> GuardarAsync(byte[] dekEnvuelta, Guid loteId, Guid archivoId, Stream contenidoEnClaro, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<bool> LeerAsync(byte[]? dekEnvuelta, Guid loteId, Guid archivoId, string storagePath, Stream destinoEnClaro, CancellationToken ct = default) =>
            Task.FromResult(false);

        public void Descartar(IEnumerable<string> storagePaths)
        {
        }
    }
}

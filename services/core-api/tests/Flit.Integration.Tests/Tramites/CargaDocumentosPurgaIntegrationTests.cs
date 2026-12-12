using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #14999 (Feature #14995, épica #14676) — expiración y purga de temporales contra PostgreSQL real con TODAS las migraciones
/// (base efímera): lotes vencidos por inactividad, por <c>expires_at</c> y por retención; borrado criptográfico (DEK, ubicación y OCR a
/// <c>NULL</c> con los CHECK del DDL 217 vigentes); cancelación; idempotencia, aislamiento por compañía y dueño, y que el lote
/// <c>confirmando</c> nunca se toca. Nada va a un bucket: los temporales son filas con rutas ficticias.
/// </summary>
public sealed class CargaDocumentosPurgaIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid CompanyA = new("b2030000-0000-7000-8000-000000014c01");
    private static readonly Guid CompanyB = new("b2040000-0000-7000-8000-000000014c02");
    private static readonly Guid UserA = new("0199c300-0000-7000-8000-000000014c01");
    private static readonly Guid UserB = new("0199c300-0000-7000-8000-000000014c02");
    private static readonly Guid UserC = new("0199c300-0000-7000-8000-000000014c03");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(ProcedureInstance A1, ProcedureInstance A2, ProcedureInstance B1)> SembrarAsync()
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(CompanyA, "IT-CIA-14999A", false, null));
        ctx.Tenants.Add(TenantSeed.New(CompanyB, "IT-CIA-14999B", false, null));
        await ctx.SaveChangesAsync(Ct);
        foreach (var (id, mail, home) in new[] { (UserA, "purga-a@it.test", CompanyA), (UserB, "purga-b@it.test", CompanyB), (UserC, "purga-c@it.test", CompanyA) })
        {
            ctx.Users.Add(new Flit.Infrastructure.Persistence.Entities.Identity.User
            {
                Id = id, Email = mail, DisplayName = mail, Status = "active", HomeTenantId = home, CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await ctx.SaveChangesAsync(Ct);
        var tipo = await ctx.ProcedureTypes.AsNoTracking().OrderBy(t => t.Code).FirstAsync(Ct);
        ProcedureInstance Nuevo(Guid tenant, string placa) => new()
        {
            Id = Guid.NewGuid(), TenantId = tenant, ProcedureTypeId = tipo.Id, CreatedByUserId = UserA, CreatedAt = DateTimeOffset.UtcNow, Plate = placa,
        };

        var a1 = Nuevo(CompanyA, "ABC123");
        var a2 = Nuevo(CompanyA, "DEF456");
        var b1 = Nuevo(CompanyB, "GHI789");
        ctx.ProcedureInstances.AddRange(a1, a2, b1);
        await ctx.SaveChangesAsync(Ct);
        await using var lectura = NewContext();
        var porId = await lectura.ProcedureInstances.AsNoTracking().Where(p => new[] { a1.Id, a2.Id, b1.Id }.Contains(p.Id)).ToDictionaryAsync(p => p.Id, Ct);
        return (porId[a1.Id], porId[a2.Id], porId[b1.Id]);
    }

    /// <summary>Crea un lote con el repositorio real y lo lleva al estado/fechas pedidos con SQL directo.</summary>
    private async Task<Guid> LoteAsync(
        Guid tenant, Guid usuario, ProcedureInstance tramite, string estado, TimeSpan inactividad, int archivos = 2,
        TimeSpan? vence = null, TimeSpan? termino = null)
    {
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
        {
            var r = await new CargaDocumentosLoteRepository(ctx).CrearAsync(
                new NuevoLoteCarga(
                    id, tenant, usuario, "Gestor", "tramites", "usuario", usuario, "manual", null, null, "zip", true, [1, 2, 3],
                    [new NuevoTramiteLote(tramite.Id, tramite.ReferenceNumber, tramite.Plate, "traspaso", null, null)], DateTimeOffset.UtcNow),
                Ct);
            r.Estado.Should().Be(CrearLoteCargaEstado.Creado);
            if (archivos > 0)
            {
                var ag = await new CargaDocumentosLoteRepository(ctx).AgregarArchivosAsync(
                    id, tenant, usuario,
                    Enumerable.Range(0, archivos).Select(i => new NuevoArchivoLote(
                        Guid.CreateVersion7(), tramite.Id, $"doc{i}.pdf", "FT1_X", "application/pdf", 100, new string('a', 64), $"storage/{id:N}/{i}")).ToList(),
                    100, 1_000_000, DateTimeOffset.UtcNow, Ct);
                ag.Estado.Should().Be(AgregarArchivosEstado.Agregado);
            }
        }

        var ahora = DateTimeOffset.UtcNow;
        var actividad = ahora - inactividad;
        DateTimeOffset? expira = vence is { } v ? ahora + v : null;
        DateTimeOffset? fin = termino is { } t ? ahora - t : null;
        await using var sql = NewContext();
        // Ajuste de fixture: estado terminal o reloj movido (la DEK sigue viva salvo terminal, donde el CHECK la permite).
        await sql.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE tramites.carga_documentos_batches
               SET status = {estado}, last_activity_at = {actividad}, expires_at = {expira}, finished_at = {fin}
             WHERE id = {id}
            """, Ct);
        var ocr = "{\"vin\":\"X\"}";
        await sql.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE tramites.carga_documentos_files
               SET ocr_data = CAST({ocr} AS jsonb), ocr_message = 'dato personal'
             WHERE batch_id = {id}
            """, Ct);
        return id;
    }

    private static PoliticaPurgaCarga Politica(DateTimeOffset? ahora = null, int dias = 7, int horas = 24)
    {
        var t = ahora ?? DateTimeOffset.UtcNow;
        return new PoliticaPurgaCarga(t, t - TimeSpan.FromDays(dias), t - TimeSpan.FromHours(horas));
    }

    private async Task<CargaDocumentosBatch> LeerLoteAsync(Guid id)
    {
        await using var ctx = NewContext();
        return await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
    }

    [PostgresFact]
    public async Task Lote_sin_actividad_por_7_dias_se_purga_con_borrado_criptografico_y_conserva_nombre_y_resultado()
    {
        var (a1, _, _) = await SembrarAsync();
        var id = await LoteAsync(CompanyA, UserA, a1, "listo_revision", TimeSpan.FromDays(8));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        var vencidos = await repo.ObtenerPurgablesAsync(Politica(), 100, Ct);
        vencidos.Should().ContainSingle().Which.Should().Be(new LotePurgableCarga(id, CompanyA));
        var r = await repo.PurgarAsync(id, CompanyA, Politica(), Ct);

        r.Purgado.Should().BeTrue();
        r.EstadoFinal.Should().Be("expirado");
        r.RutasAlmacen.Should().HaveCount(2).And.OnlyContain(p => p.StartsWith($"storage/{id:N}/", StringComparison.Ordinal));
        var lote = await LeerLoteAsync(id);
        lote.Status.Should().Be("expirado");
        lote.DekWrapped.Should().BeNull();
        lote.PurgedAt.Should().NotBeNull();
        lote.ExpiresAt.Should().NotBeNull();
        lote.FinishedAt.Should().NotBeNull();
        await using var lectura = NewContext();
        var archivos = await lectura.CargaDocumentosFiles.AsNoTracking().Where(f => f.BatchId == id).ToListAsync(Ct);
        archivos.Should().HaveCount(2);
        archivos.Should().OnlyContain(f => f.StoragePath == null && f.OcrData == null && f.OcrMessage == null);
        archivos.Should().OnlyContain(f => f.OriginalName.StartsWith("doc") && f.TargetInstanceId == a1.Id, "nombre y trámite se conservan");
        archivos.Should().OnlyContain(f => f.ConfirmStatus == "descartado", "lo que nunca se confirmó no queda como pendiente");
        var audit = await lectura.CargaDocumentosAudits.AsNoTracking().Where(a => a.BatchId == id && a.Event == "lote_purgado").ToListAsync(Ct);
        audit.Should().ContainSingle().Which.Detail.Should().Contain("inactividad").And.NotContain("doc0");
    }

    [PostgresFact]
    public async Task Idempotencia_la_segunda_limpieza_no_falla_ni_toca_nada()
    {
        var (a1, _, _) = await SembrarAsync();
        var id = await LoteAsync(CompanyA, UserA, a1, "subiendo", TimeSpan.FromDays(9));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        (await repo.PurgarAsync(id, CompanyA, Politica(), Ct)).Purgado.Should().BeTrue();
        var tras = await LeerLoteAsync(id);

        var segunda = await repo.PurgarAsync(id, CompanyA, Politica(), Ct);

        segunda.Purgado.Should().BeFalse();
        segunda.RutasAlmacen.Should().BeEmpty();
        (await repo.ObtenerPurgablesAsync(Politica(), 100, Ct)).Should().BeEmpty();
        (await LeerLoteAsync(id)).PurgedAt.Should().Be(tras.PurgedAt);
        await using var lectura = NewContext();
        (await lectura.CargaDocumentosAudits.CountAsync(a => a.BatchId == id && a.Event == "lote_purgado", Ct)).Should().Be(1);
    }

    [PostgresFact]
    public async Task Lote_con_actividad_reciente_no_se_purga_aunque_haya_sido_listado_como_vencido()
    {
        var (a1, _, _) = await SembrarAsync();
        var id = await LoteAsync(CompanyA, UserA, a1, "listo_revision", TimeSpan.FromDays(6));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        (await repo.ObtenerPurgablesAsync(Politica(), 100, Ct)).Should().BeEmpty();
        // Reevaluación bajo lock: aunque alguien lo pida directo, sin vencer no se purga.
        (await repo.PurgarAsync(id, CompanyA, Politica(), Ct)).Purgado.Should().BeFalse();
        (await LeerLoteAsync(id)).DekWrapped.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task Lote_terminado_se_purga_por_expires_at_o_por_retencion_y_conserva_su_estado()
    {
        var (a1, a2, b1) = await SembrarAsync();
        var porExpira = await LoteAsync(CompanyA, UserA, a1, "completado", TimeSpan.FromHours(30), vence: TimeSpan.FromMinutes(-5), termino: TimeSpan.FromHours(25));
        var porRetencion = await LoteAsync(CompanyA, UserC, a2, "completado_parcial", TimeSpan.FromHours(30), termino: TimeSpan.FromHours(25));
        var dentro = await LoteAsync(CompanyB, UserB, b1, "completado", TimeSpan.FromHours(30), termino: TimeSpan.FromHours(2));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        var vencidos = await repo.ObtenerPurgablesAsync(Politica(), 100, Ct);
        vencidos.Select(v => v.LoteId).Should().BeEquivalentTo([porExpira, porRetencion]);
        foreach (var v in vencidos)
            (await repo.PurgarAsync(v.LoteId, v.TenantId, Politica(), Ct)).Purgado.Should().BeTrue();

        (await LeerLoteAsync(porExpira)).Status.Should().Be("completado");
        (await LeerLoteAsync(porRetencion)).Status.Should().Be("completado_parcial");
        (await LeerLoteAsync(porRetencion)).DekWrapped.Should().BeNull();
        (await LeerLoteAsync(dentro)).DekWrapped.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task Lote_confirmando_nunca_se_lista_ni_se_purga()
    {
        var (a1, _, _) = await SembrarAsync();
        var id = await LoteAsync(CompanyA, UserA, a1, "confirmando", TimeSpan.FromDays(40), vence: TimeSpan.FromDays(-30));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        (await repo.ObtenerPurgablesAsync(Politica(), 100, Ct)).Should().BeEmpty();
        (await repo.PurgarAsync(id, CompanyA, Politica(), Ct)).Purgado.Should().BeFalse();
        (await LeerLoteAsync(id)).DekWrapped.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task Aislamiento_la_purga_con_otra_compania_no_toca_el_lote_y_no_mezcla_objetos()
    {
        var (a1, _, b1) = await SembrarAsync();
        var delA = await LoteAsync(CompanyA, UserA, a1, "subiendo", TimeSpan.FromDays(8));
        var delB = await LoteAsync(CompanyB, UserB, b1, "subiendo", TimeSpan.FromDays(8));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        // Pedir el lote de A con el tenant de B no hace nada.
        (await repo.PurgarAsync(delA, CompanyB, Politica(), Ct)).Purgado.Should().BeFalse();
        (await LeerLoteAsync(delA)).DekWrapped.Should().NotBeNull();

        var r = await repo.PurgarAsync(delA, CompanyA, Politica(), Ct);

        r.RutasAlmacen.Should().OnlyContain(p => p.StartsWith($"storage/{delA:N}/", StringComparison.Ordinal), "solo objetos del lote");
        (await LeerLoteAsync(delB)).DekWrapped.Should().NotBeNull("el lote de la otra compañía sigue intacto");
        await using var lectura = NewContext();
        (await lectura.CargaDocumentosFiles.CountAsync(f => f.BatchId == delB && f.StoragePath != null, Ct)).Should().Be(2);
    }

    [PostgresFact]
    public async Task Cancelar_borra_temporales_deja_cancelado_y_libera_el_cupo_de_lote_activo()
    {
        var (a1, a2, _) = await SembrarAsync();
        var id = await LoteAsync(CompanyA, UserA, a1, "listo_revision", TimeSpan.FromHours(1));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        var r = await repo.CancelarAsync(id, CompanyA, UserA, UserA, DateTimeOffset.UtcNow, Ct);

        r.Estado.Should().Be(CancelarLoteCargaEstado.Cancelado);
        r.Purga!.RutasAlmacen.Should().HaveCount(2);
        var lote = await LeerLoteAsync(id);
        lote.Status.Should().Be("cancelado");
        lote.DekWrapped.Should().BeNull();
        lote.PurgedAt.Should().NotBeNull();
        await using var lectura = NewContext();
        (await lectura.CargaDocumentosFiles.CountAsync(f => f.BatchId == id && (f.StoragePath != null || f.OcrData != null), Ct)).Should().Be(0);
        (await lectura.CargaDocumentosAudits.CountAsync(a => a.BatchId == id && a.Event == "lote_cancelado" && a.ActorUserId == UserA, Ct)).Should().Be(1);

        // Repetir no falla ni agrega auditoría; el cupo del principal queda libre para un lote nuevo.
        (await repo.CancelarAsync(id, CompanyA, UserA, UserA, DateTimeOffset.UtcNow, Ct)).Estado.Should().Be(CancelarLoteCargaEstado.YaCancelado);
        await using var ctx2 = NewContext();
        (await new CargaDocumentosLoteRepository(ctx2).CrearAsync(
            new NuevoLoteCarga(
                Guid.CreateVersion7(), CompanyA, UserA, "Gestor", "tramites", "usuario", UserA, "manual", null, null, "zip", true, [1],
                [new NuevoTramiteLote(a2.Id, a2.ReferenceNumber, a2.Plate, "traspaso", null, null)], DateTimeOffset.UtcNow), Ct))
            .Estado.Should().Be(CrearLoteCargaEstado.Creado);
        await using var lectura2 = NewContext();
        (await lectura2.CargaDocumentosAudits.CountAsync(a => a.BatchId == id && a.Event == "lote_cancelado", Ct)).Should().Be(1);
    }

    [PostgresFact]
    public async Task Cancelar_un_lote_ajeno_o_que_ya_se_confirma_no_toca_nada()
    {
        var (a1, a2, _) = await SembrarAsync();
        var propio = await LoteAsync(CompanyA, UserA, a1, "subiendo", TimeSpan.FromHours(1));
        var confirmando = await LoteAsync(CompanyA, UserC, a2, "confirmando", TimeSpan.FromHours(1));
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);

        (await repo.CancelarAsync(propio, CompanyA, UserB, UserB, DateTimeOffset.UtcNow, Ct)).Estado.Should().Be(CancelarLoteCargaEstado.NoEncontrado);
        (await repo.CancelarAsync(propio, CompanyB, UserA, UserA, DateTimeOffset.UtcNow, Ct)).Estado.Should().Be(CancelarLoteCargaEstado.NoEncontrado);
        (await repo.CancelarAsync(confirmando, CompanyA, UserC, UserC, DateTimeOffset.UtcNow, Ct)).Estado.Should().Be(CancelarLoteCargaEstado.NoCancelable);

        (await LeerLoteAsync(propio)).Status.Should().Be("subiendo");
        (await LeerLoteAsync(confirmando)).DekWrapped.Should().NotBeNull();
    }
}

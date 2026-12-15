using Flit.Infrastructure.Migrations;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15066 (Épica #14676) — DDL 220 contra PostgreSQL real con TODAS las migraciones (base efímera): el lote guarda su tipo
/// (<c>kind</c>), el análisis guarda con qué se asignó cada archivo (<c>assign_source</c>), los CHECK rechazan valores fuera del
/// catálogo y el lote de licencias comparte el índice de «una carga activa por persona» con el de documentos.
/// </summary>
public sealed class CargaLicenciasOtIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Company = new("b2010000-0000-7000-8000-000000015066");
    private static readonly Guid User = new("0199c200-0000-7000-8000-000000015066");
    private static readonly byte[] Pdf = "%PDF-1.4 prueba"u8.ToArray();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<ProcedureInstance> SembrarAsync()
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(Company, "IT-CIA-15066", false, null));
        await ctx.SaveChangesAsync(Ct);
        ctx.Users.Add(new Flit.Infrastructure.Persistence.Entities.Identity.User
        {
            Id = User, Email = "lt-ot@it.test", DisplayName = "lt-ot", Status = "active", HomeTenantId = Company, CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
        var tipo = await ctx.ProcedureTypes.AsNoTracking().OrderBy(t => t.Code).FirstAsync(Ct);
        var t = new ProcedureInstance
        {
            Id = Guid.NewGuid(), TenantId = Company, ProcedureTypeId = tipo.Id, CreatedByUserId = User, CreatedAt = DateTimeOffset.UtcNow, Plate = "ABC123",
        };
        ctx.ProcedureInstances.Add(t);
        await ctx.SaveChangesAsync(Ct);
        return t;
    }

    private static NuevoLoteCarga Nuevo(Guid id, ProcedureInstance t, string tipo) =>
        new(id, Company, User, "ot_admin", "tramites", "usuario", User, "manual", null, null, "por_tramite", true, [1, 2, 3],
            [new NuevoTramiteLote(t.Id, t.ReferenceNumber, t.Plate, "traspaso", null, null)], DateTimeOffset.UtcNow, tipo);

    [PostgresFact]
    public async Task El_lote_de_licencias_guarda_su_tipo_y_el_de_documentos_queda_por_defecto()
    {
        var t = await SembrarAsync();
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).CrearAsync(Nuevo(id, t, CargaDocumentosTipoLote.LicenciasOt), Ct)).Estado
                .Should().Be(CrearLoteCargaEstado.Creado);

        await using var lectura = NewContext();
        var lote = await new CargaDocumentosLoteRepository(lectura).ObtenerDelPrincipalAsync(id, Company, User, Ct);
        lote!.Kind.Should().Be(CargaDocumentosTipoLote.LicenciasOt);

        // Un segundo lote (de cualquier tipo) de la misma persona choca con el índice de lote activo.
        await using var ctx2 = NewContext();
        var segundo = await new CargaDocumentosLoteRepository(ctx2).CrearAsync(Nuevo(Guid.CreateVersion7(), t, CargaDocumentosTipoLote.Documentos), Ct);
        segundo.Estado.Should().Be(CrearLoteCargaEstado.LoteActivo);
        segundo.LoteActivoId.Should().Be(id);
    }

    [PostgresFact]
    public async Task El_analisis_guarda_la_fuente_de_asignacion_y_la_revision_la_devuelve()
    {
        var t = await SembrarAsync();
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(Nuevo(id, t, CargaDocumentosTipoLote.LicenciasOt), Ct);
        var archivo = new NuevoArchivoLote(
            Guid.CreateVersion7(), null, "LT_ABC123.pdf", null, "application/pdf", Pdf.Length, new string('a', 64), "tmp/" + Guid.NewGuid().ToString("N"));
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).AgregarArchivosAsync(id, Company, User, [archivo], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct);
        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).IniciarAsync(id, Company, User, DateTimeOffset.UtcNow, Ct)).Should().Be(IniciarLoteCargaEstado.Iniciado);

        await using (var ctx = NewContext())
        {
            var repo = new CargaDocumentosLoteRepository(ctx);
            var reclamado = await repo.ReclamarSiguienteArchivoAsync("w1", 60, Ct);
            reclamado.Should().NotBeNull();
            (await repo.GuardarAnalisisAsync(
                Company, id, reclamado!.Archivo.Id,
                new ResultadoAnalisisArchivo(t.Id, "licencia_transito", null, null, "ok", true, "{\"_veredicto\":{\"lt\":{\"parece\":true}}}", null, CargaDocumentosAsignacion.NombrePlaca),
                DateTimeOffset.UtcNow, Ct)).Should().BeTrue();
        }

        await using var lectura = NewContext();
        var archivos = await new CargaDocumentosLoteRepository(lectura).ObtenerArchivosAsync(id, Company, Ct);
        var f = archivos.Single();
        f.AssignSource.Should().Be(CargaDocumentosAsignacion.NombrePlaca);
        f.TargetInstanceId.Should().Be(t.Id);
        f.OcrData.Should().Contain("\"lt\"");
    }

    [PostgresFact]
    public async Task Los_CHECK_rechazan_un_tipo_de_lote_y_una_fuente_fuera_del_catalogo()
    {
        var t = await SembrarAsync();
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(Nuevo(id, t, CargaDocumentosTipoLote.LicenciasOt), Ct);

        await using var ctx2 = NewContext();
        var malTipo = async () => await ctx2.Database.ExecuteSqlRawAsync(
            "UPDATE tramites.carga_documentos_batches SET kind = 'otro' WHERE id = {0}", [id], Ct);
        (await malTipo.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("ck_cd_batches_kind");

        await using var ctx3 = NewContext();
        var malFuente = async () => await ctx3.Database.ExecuteSqlRawAsync(
            "INSERT INTO tramites.carga_documentos_files (id, tenant_id, batch_id, original_name, mimetype, size_bytes, sha256, storage_path, assign_source) " +
            "VALUES (gen_random_uuid(), {0}, {1}, 'x.pdf', 'application/pdf', 1, 'h', 'p', 'magia')", [Company, id], Ct);
        (await malFuente.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("ck_cd_files_assign_source");
    }

    [PostgresFact]
    public async Task El_Down_de_la_220_retira_las_columnas_y_el_Up_se_reaplica_sin_perder_las_existentes()
    {
        var m = new Epica14676_CargaLicenciasOt();
        await using var ctx = NewContext();
        var sqlDown = m.DownOperations.OfType<SqlOperation>().Single().Sql;
        var sqlUp = m.UpOperations.OfType<SqlOperation>().Single().Sql;

        async Task<long> ColumnasAsync() => await ctx.Database
            .SqlQueryRaw<long>(
                "SELECT count(*)::bigint AS \"Value\" FROM information_schema.columns WHERE table_schema='tramites' " +
                "AND ((table_name='carga_documentos_batches' AND column_name='kind') OR (table_name='carga_documentos_files' AND column_name='assign_source'))")
            .SingleAsync(Ct);

        (await ColumnasAsync()).Should().Be(2);
        await ctx.Database.ExecuteSqlRawAsync(sqlDown, Ct);
        (await ColumnasAsync()).Should().Be(0);
        await ctx.Database.ExecuteSqlRawAsync(sqlUp, Ct);
        await ctx.Database.ExecuteSqlRawAsync(sqlUp, Ct); // idempotente
        (await ColumnasAsync()).Should().Be(2);
    }

    private async Task<(Guid Lote, Guid Archivo)> LoteConfirmandoConOcrAsync(ProcedureInstance t, string tipo)
    {
        var id = Guid.CreateVersion7();
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(Nuevo(id, t, tipo), Ct);
        var archivo = new NuevoArchivoLote(
            Guid.CreateVersion7(), t.Id, "LT.pdf", null, "application/pdf", Pdf.Length, new string('a', 64), "tmp/" + Guid.NewGuid().ToString("N"));
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).AgregarArchivosAsync(id, Company, User, [archivo], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct);
        await using var sql = NewContext();
        var ocrJson = "{\"propietario\":\"Ana Perez\",\"documento\":\"123\",\"_veredicto\":{\"lt\":{\"parece\":true}}}";
        await sql.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE tramites.carga_documentos_files SET ocr_data = {ocrJson}::jsonb, confirm_status='pendiente' WHERE id = {archivo.Id}", Ct);
        await sql.Database.ExecuteSqlRawAsync("UPDATE tramites.carga_documentos_batches SET status='confirmando' WHERE id = {0}", [id], Ct);
        return (id, archivo.Id);
    }

    private async Task<string?> OcrDataAsync(Guid archivo)
    {
        await using var ctx = NewContext();
        return await ctx.Database.SqlQueryRaw<string>(
            "SELECT ocr_data::text AS \"Value\" FROM tramites.carga_documentos_files WHERE id = {0}", archivo).SingleOrDefaultAsync(Ct);
    }

    [PostgresFact]
    public async Task Al_quedar_terminal_el_archivo_de_licencias_conserva_solo_el_veredicto_y_un_fallo_reintentable_conserva_el_ocr()
    {
        var t = await SembrarAsync();
        var (lote, archivo) = await LoteConfirmandoConOcrAsync(t, CargaDocumentosTipoLote.LicenciasOt);

        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).GuardarConfirmacionAsync(
                Company, lote, archivo, new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Fallido, CargaDocumentosMotivos.ErrorTecnico),
                DateTimeOffset.UtcNow, Ct)).Should().BeTrue();
        (await OcrDataAsync(archivo)).Should().Contain("propietario", "un fallo reintentable necesita el OCR para el reintento");

        await using (var ctx = NewContext())
            await ctx.Database.ExecuteSqlRawAsync("UPDATE tramites.carga_documentos_files SET confirm_status='pendiente' WHERE id = {0}", [archivo], Ct);
        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).GuardarConfirmacionAsync(
                Company, lote, archivo, new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Adjuntado, null, null),
                DateTimeOffset.UtcNow, Ct)).Should().BeTrue();

        var ocr = await OcrDataAsync(archivo);
        ocr.Should().NotContain("propietario").And.NotContain("documento");
        ocr.Should().Contain("_veredicto").And.Contain("parece");
    }

    [PostgresFact]
    public async Task El_lote_de_documentos_no_se_toca_al_cerrar_un_archivo()
    {
        var t = await SembrarAsync();
        var (lote, archivo) = await LoteConfirmandoConOcrAsync(t, CargaDocumentosTipoLote.Documentos);

        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).GuardarConfirmacionAsync(
                Company, lote, archivo, new ResultadoConfirmacionArchivo(CargaDocumentosConfirmEstado.Omitido, CargaDocumentosMotivos.DesmarcadoPorUsuario),
                DateTimeOffset.UtcNow, Ct)).Should().BeTrue();

        (await OcrDataAsync(archivo)).Should().Contain("propietario");
    }
}

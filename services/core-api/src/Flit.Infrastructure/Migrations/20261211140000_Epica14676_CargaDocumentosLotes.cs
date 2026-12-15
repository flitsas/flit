using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14676 · HU #14996 (Feature #14995, ADR-0100) — schema del lote de carga masiva de documentos: parámetros,
/// lote, trámites del lote, archivos y auditoría append-only, con tenant_id, RLS y un lote activo por principal.
/// DDL: <c>217-Epica14676-carga-documentos-lotes.sql</c>. Atributos inline (sin Designer). No toca tablas existentes.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261211140000_Epica14676_CargaDocumentosLotes")]
public partial class Epica14676_CargaDocumentosLotes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("217-Epica14676-carga-documentos-lotes.sql"));

    /// <inheritdoc />
    /// <remarks>
    /// Elimina solo las cinco tablas nuevas (hijas primero); índices, políticas RLS y triggers caen con ellas. No
    /// toca <c>procedure_instance_attachments</c>. Las filas que el trigger de los parámetros dejó en
    /// <c>audit.audit_logs</c> se conservan. Revertir en QA/PDN pierde los lotes (temporales por diseño).
    /// </remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TABLE IF EXISTS tramites.carga_documentos_audit;
            DROP TABLE IF EXISTS tramites.carga_documentos_files;
            DROP TABLE IF EXISTS tramites.carga_documentos_batch_tramites;
            DROP TABLE IF EXISTS tramites.carga_documentos_batches;
            DROP TABLE IF EXISTS tramites.carga_documentos_settings;
            """);
}

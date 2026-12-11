using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14676 (HU #15009) — <c>admin.carga_documentos_ocr_settings</c>: fila única con el interruptor de OCR y el límite de zip de la
/// carga masiva de documentos, y marcador <c>enforced = 'excluded'</c> del permiso <c>carga_documentos_ocr.manage</c>.
/// DDL: <c>216-Epica14676-carga-documentos-ocr-interruptor.sql</c> y <c>216-Epica14676-carga-documentos-ocr-enforced.sql</c>.
/// Lleva los atributos inline (sin Designer): sin ellos la migración no se descubre y no corre al arrancar.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261211130000_Epica14676_CargaDocumentosOcrInterruptor")]
public partial class Epica14676_CargaDocumentosOcrInterruptor : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("216-Epica14676-carga-documentos-ocr-interruptor.sql"));
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("216-Epica14676-carga-documentos-ocr-enforced.sql"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            UPDATE security.permissions SET enforced = 'false' WHERE slug = 'carga_documentos_ocr.manage';
            DROP TRIGGER IF EXISTS tr_carga_documentos_ocr_settings_audit ON admin.carga_documentos_ocr_settings;
            DROP TRIGGER IF EXISTS tr_carga_documentos_ocr_settings_row_version ON admin.carga_documentos_ocr_settings;
            DROP TABLE IF EXISTS admin.carga_documentos_ocr_settings;
            """);
}

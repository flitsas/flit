using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14676 (ruta «ver archivo» de la revisión) — admite el evento <c>archivo_abierto</c> en la auditoría append-only
/// <c>tramites.carga_documentos_audit</c>. DDL: <c>219-Epica14676-carga-documentos-audit-archivo-abierto.sql</c>.
/// Lleva los atributos inline (sin Designer): sin ellos la migración no se descubre y no corre al arrancar.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261214100000_Epica14676_CargaDocumentosAuditArchivoAbierto")]
public partial class Epica14676_CargaDocumentosAuditArchivoAbierto : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("219-Epica14676-carga-documentos-audit-archivo-abierto.sql"));

    /// <inheritdoc />
    /// <remarks>
    /// NO borra filas: la auditoría es append-only y evidencia de la Ley 1581. Restaura el CHECK original con <c>NOT VALID</c>:
    /// las filas <c>archivo_abierto</c> ya guardadas se conservan sin validarse (el CHECK solo exige la lista a las filas nuevas o
    /// modificadas), así la reversión no falla ni destruye evidencia.
    /// </remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE tramites.carga_documentos_audit DROP CONSTRAINT IF EXISTS ck_cd_audit_event;
            ALTER TABLE tramites.carga_documentos_audit ADD CONSTRAINT ck_cd_audit_event CHECK (event IN
                ('lote_creado', 'analisis_listo', 'lote_confirmado', 'lote_finalizado', 'lote_cancelado',
                 'lote_purgado', 'interruptor_ocr_apagado', 'idempotencia_repetida')) NOT VALID;
            """);
}

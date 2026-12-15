using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — tipo de lote (<c>kind</c>) y origen de la asignación del archivo (<c>assign_source</c>)
/// para la carga masiva de Licencias de Tránsito del OT. DDL: <c>220-Epica14676-carga-licencias-ot.sql</c>. Lleva los atributos
/// inline (sin Designer): sin ellos la migración no se descubre y no corre al arrancar.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261214110000_Epica14676_CargaLicenciasOt")]
public partial class Epica14676_CargaLicenciasOt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("220-Epica14676-carga-licencias-ot.sql"));

    /// <inheritdoc />
    /// <remarks>
    /// Solo quita las dos columnas nuevas y sus CHECK. Un lote <c>licencias_ot</c> en curso al revertir quedaría como lote de documentos
    /// sin sentido: es temporal por diseño (retención de horas). No toca adjuntos ya creados en los trámites.
    /// </remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE tramites.carga_documentos_files DROP CONSTRAINT IF EXISTS ck_cd_files_assign_source;
            ALTER TABLE tramites.carga_documentos_files DROP COLUMN IF EXISTS assign_source;
            ALTER TABLE tramites.carga_documentos_batches DROP CONSTRAINT IF EXISTS ck_cd_batches_kind;
            ALTER TABLE tramites.carga_documentos_batches DROP COLUMN IF EXISTS kind;
            """);
}

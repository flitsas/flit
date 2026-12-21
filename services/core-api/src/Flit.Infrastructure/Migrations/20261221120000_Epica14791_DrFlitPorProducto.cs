using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14791 · HU #14923 y #14924 — interruptor de DR. FLIT por producto (<c>admin.dr_flit_settings_productos</c>)
/// y <c>dr_flit.support_cases.product_code</c>. DDL: <c>223-Epica14791-dr-flit-por-producto.sql</c>. Sin Designer.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261221120000_Epica14791_DrFlitPorProducto")]
public partial class Epica14791_DrFlitPorProducto : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("223-Epica14791-dr-flit-por-producto.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            ALTER TABLE dr_flit.support_cases DROP CONSTRAINT IF EXISTS ck_support_cases_product_code;
            ALTER TABLE dr_flit.support_cases DROP COLUMN IF EXISTS product_code;
            DROP TRIGGER IF EXISTS tr_dr_flit_settings_productos_audit ON admin.dr_flit_settings_productos;
            DROP TRIGGER IF EXISTS tr_dr_flit_settings_productos_row_version ON admin.dr_flit_settings_productos;
            DROP TABLE IF EXISTS admin.dr_flit_settings_productos;
            """);
}

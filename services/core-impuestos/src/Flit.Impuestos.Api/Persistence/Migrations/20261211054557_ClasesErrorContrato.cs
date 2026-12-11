using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClasesErrorContrato : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_items_error_clase",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_item_intentos_error_clase",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_items_error_clase",
                schema: "impuestos",
                table: "liquidacion_items",
                sql: "error_clase IS NULL OR error_clase IN ('CORREGIR_DATOS', 'DEPENDE', 'REINTENTABLE', 'GESTION_DIRECTA', 'OPERACION')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_item_intentos_error_clase",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                sql: "error_clase IS NULL OR error_clase IN ('CORREGIR_DATOS', 'DEPENDE', 'REINTENTABLE', 'GESTION_DIRECTA', 'OPERACION')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Las clases nuevas vuelven a DEPENDE para que el CHECK viejo admita las filas (intentos cerrados con el bypass de M2).
            migrationBuilder.Sql("""
                SELECT set_config('impuestos.reescribir_intentos', 'on', true);
                UPDATE impuestos.liquidacion_item_intentos SET error_clase = 'DEPENDE' WHERE error_clase IN ('GESTION_DIRECTA', 'OPERACION');
                UPDATE impuestos.liquidacion_items SET error_clase = 'DEPENDE' WHERE error_clase IN ('GESTION_DIRECTA', 'OPERACION');
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_items_error_clase",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_item_intentos_error_clase",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_items_error_clase",
                schema: "impuestos",
                table: "liquidacion_items",
                sql: "error_clase IS NULL OR error_clase IN ('CORREGIR_DATOS', 'DEPENDE', 'REINTENTABLE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_item_intentos_error_clase",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                sql: "error_clase IS NULL OR error_clase IN ('CORREGIR_DATOS', 'DEPENDE', 'REINTENTABLE')");
        }
    }
}

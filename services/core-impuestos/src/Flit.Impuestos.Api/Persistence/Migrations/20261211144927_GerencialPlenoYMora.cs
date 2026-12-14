using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <summary>
    /// HU #14959, plan de revisión del reporte gerencial (G-1, C1): <c>impuesto_pleno</c> = <c>tax</c> de la última observación que lo
    /// trae, para la cascada y los KPI. Backfill desde el último periodo guardado con <c>tax</c> de la placa y vigencia (ítem más reciente,
    /// intento mayor) y, si no hay, desde <c>impuesto_inicial</c>. La mora realizada y en curso no necesita columna: <c>sancion_ultima</c>
    /// e <c>intereses_ultimos</c> se conservan al cerrar. Down quita la columna sin tocar los demás datos del libro.
    /// </summary>
    public partial class GerencialPlenoYMora : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "impuesto_pleno",
                schema: "impuestos",
                table: "obligaciones_fiscales",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE impuestos.obligaciones_fiscales f
                   SET impuesto_pleno = u.impuesto
                  FROM (SELECT DISTINCT ON (i.placa_compania_id, p.periodo) i.placa_compania_id, p.periodo::int AS vigencia, p.impuesto
                          FROM impuestos.liquidacion_periodos p
                          JOIN impuestos.liquidacion_items i ON i.id = p.item_id
                         WHERE p.impuesto IS NOT NULL AND NOT p.no_liquidable AND p.periodo ~ '^[0-9]{4}$' AND i.placa_compania_id IS NOT NULL
                         ORDER BY i.placa_compania_id, p.periodo, i.actualizado_en DESC, p.intento_numero DESC) u
                 WHERE u.placa_compania_id = f.placa_compania_id AND u.vigencia = f.vigencia;
                """);
            migrationBuilder.Sql("UPDATE impuestos.obligaciones_fiscales SET impuesto_pleno = impuesto_inicial WHERE impuesto_pleno IS NULL AND impuesto_inicial IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "impuesto_pleno",
                schema: "impuestos",
                table: "obligaciones_fiscales");
        }
    }
}

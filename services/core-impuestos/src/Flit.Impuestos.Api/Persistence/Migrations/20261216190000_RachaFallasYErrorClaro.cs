using Flit.Impuestos.Api.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(ImpuestosDb))]
    [Migration("20261216190000_RachaFallasYErrorClaro")]
    public partial class RachaFallasYErrorClaro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "error_detalle",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "error_http_status",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "error_detalle",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "error_http_status",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "rachas_departamento",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    departamento_codigo = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    departamento_nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    conteo = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    avisada = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    placas = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    frase = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rachas_departamento", x => x.id);
                },
                comment: "Racha de fallas del portal por compañía y departamento (épica 15107).");

            migrationBuilder.CreateIndex(
                name: "ux_rachas_departamento_tenant_codigo",
                schema: "impuestos",
                table: "rachas_departamento",
                columns: new[] { "tenant_id", "departamento_codigo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rachas_departamento",
                schema: "impuestos");

            migrationBuilder.DropColumn(
                name: "error_detalle",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "error_http_status",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "error_detalle",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropColumn(
                name: "error_http_status",
                schema: "impuestos",
                table: "liquidacion_item_intentos");
        }
    }
}

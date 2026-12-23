using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CatalogoTarifas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "catalogos_tarifas",
                schema: "impuestos",
                columns: table => new
                {
                    anio = table.Column<int>(type: "integer", nullable: false),
                    ipc_optimista = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    ipc_base = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    ipc_conservador = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    depreciacion = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    validado = table.Column<bool>(type: "boolean", nullable: false),
                    validado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true, comment: "@pii:medium Nombre del usuario interno (en claro por decisión del usuario)"),
                    validado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, comment: "@pii:medium Nombre del usuario interno (en claro por decisión del usuario)"),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_catalogos_tarifas", x => x.anio);
                },
                comment: "Catálogo de tarifas del simulador por vigencia (G1). Global, solo Super Admin. Sin tramos de descuento.");

            migrationBuilder.CreateTable(
                name: "beneficios_vigencia",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    codigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    porcentaje = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    fuente = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_beneficios_vigencia", x => x.id);
                    table.CheckConstraint("ck_beneficios_fuente", "length(btrim(fuente)) > 0");
                    table.CheckConstraint("ck_beneficios_porcentaje", "porcentaje BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "fk_beneficios_vigencia_catalogo",
                        column: x => x.anio,
                        principalSchema: "impuestos",
                        principalTable: "catalogos_tarifas",
                        principalColumn: "anio",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "Beneficios tributarios de cada vigencia para el simulador (G1).");

            migrationBuilder.CreateTable(
                name: "tarifas_vigencia",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    avaluo_desde = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    avaluo_hasta = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    tarifa_milaje = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    fuente = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tarifas_vigencia", x => x.id);
                    table.CheckConstraint("ck_tarifas_fuente", "length(btrim(fuente)) > 0");
                    table.CheckConstraint("ck_tarifas_milaje", "tarifa_milaje >= 0");
                    table.CheckConstraint("ck_tarifas_rango", "avaluo_desde >= 0 AND (avaluo_hasta IS NULL OR avaluo_hasta > avaluo_desde)");
                    table.ForeignKey(
                        name: "fk_tarifas_vigencia_catalogo",
                        column: x => x.anio,
                        principalSchema: "impuestos",
                        principalTable: "catalogos_tarifas",
                        principalColumn: "anio",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "Tarifas por rango de avalúo de cada vigencia (G1). Sin tramos de descuento.");

            migrationBuilder.CreateIndex(
                name: "ux_beneficios_vigencia_codigo",
                schema: "impuestos",
                table: "beneficios_vigencia",
                columns: new[] { "anio", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_tarifas_vigencia_desde",
                schema: "impuestos",
                table: "tarifas_vigencia",
                columns: new[] { "anio", "avaluo_desde" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "beneficios_vigencia",
                schema: "impuestos");

            migrationBuilder.DropTable(
                name: "tarifas_vigencia",
                schema: "impuestos");

            migrationBuilder.DropTable(
                name: "catalogos_tarifas",
                schema: "impuestos");
        }
    }
}

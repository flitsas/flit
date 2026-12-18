using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_ResolucionesHU14757 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "resolucion",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    id_resolucion_fuente = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    tipo_resolucion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    fecha_resolucion = table.Column<DateOnly>(type: "date", nullable: true),
                    valor_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    nit_consultado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    identificacion_monitoreada_id = table.Column<Guid>(type: "uuid", nullable: true),
                    comparendo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    numero_comparendo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    estado_fuente = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    secretaria = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    canal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ultimo_ciclo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ultima_vez_vista_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_resolucion", x => x.id);
                    table.CheckConstraint("ck_resolucion_valor_no_negativo", "valor_total IS NULL OR valor_total >= 0");
                    table.ForeignKey(
                        name: "fk_resolucion_comparendo_comparendo_id",
                        column: x => x.comparendo_id,
                        principalSchema: "comparendos",
                        principalTable: "comparendo",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_resolucion_comparendo_id",
                schema: "comparendos",
                table: "resolucion",
                column: "comparendo_id");

            migrationBuilder.CreateIndex(
                name: "ix_resolucion_tenant_id_nit_consultado",
                schema: "comparendos",
                table: "resolucion",
                columns: new[] { "tenant_id", "nit_consultado" });

            migrationBuilder.CreateIndex(
                name: "ux_resolucion_tenant_numero",
                schema: "comparendos",
                table: "resolucion",
                columns: new[] { "tenant_id", "numero" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resolucion",
                schema: "comparendos");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class R4_ConsultasRunt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "consulta_runt_id",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "consultas_runt",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, comment: "@pii:low Placa normalizada (S16)."),
                    consultado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, comment: "Instante de la consulta al RUNT."),
                    dia_consulta = table.Column<DateOnly>(type: "date", nullable: false, comment: "Día calendario de consultado_en en America/Bogota (llave del reuso del día)."),
                    datos_cifrado = table.Column<byte[]>(type: "bytea", nullable: false, comment: "@pii:high Datos del RUNT del propietario y el vehículo (documento, nombre, correo, teléfono, dirección y demás), cifrados (impuestos.pii.v1)."),
                    formato = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1, comment: "Versión del formato del JSON cifrado.")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consultas_runt", x => x.id);
                    table.CheckConstraint("ck_consultas_runt_dia", "dia_consulta = (consultado_en AT TIME ZONE 'America/Bogota')::date");
                },
                comment: "Consultas al RUNT con resultado, cifradas, una fila por consulta real (ADR-0098). Solo se agregan filas; se reutilizan el mismo día en Colombia por compañía y placa. Excepción E8: sin created_by/updated_by/deleted_at.");

            migrationBuilder.CreateIndex(
                name: "ix_liquidacion_items_consulta_runt",
                schema: "impuestos",
                table: "liquidacion_items",
                column: "consulta_runt_id",
                filter: "consulta_runt_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_consultas_runt_tenant_placa_dia",
                schema: "impuestos",
                table: "consultas_runt",
                columns: new[] { "tenant_id", "placa", "dia_consulta", "consultado_en" },
                descending: new[] { false, false, false, true });

            migrationBuilder.AddForeignKey(
                name: "fk_liquidacion_items_consultas_runt",
                schema: "impuestos",
                table: "liquidacion_items",
                column: "consulta_runt_id",
                principalSchema: "impuestos",
                principalTable: "consultas_runt",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_liquidacion_items_consultas_runt",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropTable(
                name: "consultas_runt",
                schema: "impuestos");

            migrationBuilder.DropIndex(
                name: "ix_liquidacion_items_consulta_runt",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "consulta_runt_id",
                schema: "impuestos",
                table: "liquidacion_items");
        }
    }
}

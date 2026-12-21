using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU15171_ProgramacionesYEnviosConsulta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "programaciones_consulta",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consulta_id = table.Column<Guid>(type: "uuid", nullable: false),
                    periodicidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dias_semana = table.Column<int[]>(type: "integer[]", nullable: false),
                    dia_mes = table.Column<int>(type: "integer", nullable: true),
                    hora = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    para = table.Column<string[]>(type: "text[]", nullable: false),
                    cc = table.Column<string[]>(type: "text[]", nullable: false),
                    asunto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    cuerpo = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    activa = table.Column<bool>(type: "boolean", nullable: false),
                    proxima_ejecucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultimo_envio = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_programaciones_consulta", x => x.id);
                    table.CheckConstraint("ck_programaciones_consulta_dia_mes", "dia_mes IS NULL OR dia_mes BETWEEN 1 AND 31");
                    table.CheckConstraint("ck_programaciones_consulta_mensual", "(periodicidad = 'mensual' AND dia_mes IS NOT NULL) OR (periodicidad <> 'mensual' AND dia_mes IS NULL)");
                    table.CheckConstraint("ck_programaciones_consulta_para", "cardinality(para) BETWEEN 1 AND 20 AND cardinality(cc) <= 20");
                    table.CheckConstraint("ck_programaciones_consulta_periodicidad", "periodicidad IN ('diaria','semanal','mensual')");
                    table.CheckConstraint("ck_programaciones_consulta_semanal", "(periodicidad = 'semanal' AND cardinality(dias_semana) > 0) OR (periodicidad <> 'semanal' AND cardinality(dias_semana) = 0)");
                    table.ForeignKey(
                        name: "fk_programaciones_consulta_consultas_guardadas",
                        column: x => x.consulta_id,
                        principalSchema: "iruc",
                        principalTable: "consultas_guardadas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "Programación del envío por correo de una consulta guardada. Los correos van en columnas propias; no se guarda el cuerpo armado ni las filas.");

            migrationBuilder.CreateTable(
                name: "envios_consulta",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    programacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    programada_para = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    estado = table.Column<int>(type: "integer", nullable: false),
                    intentos = table.Column<int>(type: "integer", nullable: false),
                    claim_hasta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    enviado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_envios_consulta", x => x.id);
                    table.CheckConstraint("ck_envios_consulta_estado", "estado IN (1, 2, 3)");
                    table.CheckConstraint("ck_envios_consulta_intentos", "intentos >= 0");
                    table.ForeignKey(
                        name: "fk_envios_consulta_programaciones_consulta",
                        column: x => x.programacion_id,
                        principalSchema: "iruc",
                        principalTable: "programaciones_consulta",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "Cola de envíos de una programación: una fila por ejecución, para reintentar sin duplicar correos.");

            migrationBuilder.CreateIndex(
                name: "ix_envios_consulta_estado_claim_hasta",
                schema: "iruc",
                table: "envios_consulta",
                columns: new[] { "estado", "claim_hasta" });

            migrationBuilder.CreateIndex(
                name: "ix_envios_consulta_tenant_id",
                schema: "iruc",
                table: "envios_consulta",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "uq_envios_consulta_programacion_id_programada_para",
                schema: "iruc",
                table: "envios_consulta",
                columns: new[] { "programacion_id", "programada_para" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_programaciones_consulta_consulta_id",
                schema: "iruc",
                table: "programaciones_consulta",
                column: "consulta_id");

            migrationBuilder.CreateIndex(
                name: "ix_programaciones_consulta_proxima_ejecucion",
                schema: "iruc",
                table: "programaciones_consulta",
                column: "proxima_ejecucion",
                filter: "activa");

            migrationBuilder.CreateIndex(
                name: "ix_programaciones_consulta_tenant_id",
                schema: "iruc",
                table: "programaciones_consulta",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "envios_consulta",
                schema: "iruc");

            migrationBuilder.DropTable(
                name: "programaciones_consulta",
                schema: "iruc");
        }
    }
}

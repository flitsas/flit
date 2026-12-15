using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F6InformeProgramado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "informe_programado",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                    periodicidad = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    dia_mes = table.Column<int>(type: "integer", nullable: true),
                    dias_semana = table.Column<List<int>>(type: "integer[]", nullable: false),
                    hora = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    destinatarios = table.Column<List<string>>(type: "text[]", nullable: false),
                    cc = table.Column<List<string>>(type: "text[]", nullable: false),
                    asunto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    cuerpo = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    activa = table.Column<bool>(type: "boolean", nullable: false),
                    ultima_ejecucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    proxima_ejecucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultimo_resultado = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_informe_programado", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_informe_programado_activa_proxima_ejecucion",
                schema: "comparendos",
                table: "informe_programado",
                columns: new[] { "activa", "proxima_ejecucion" });

            migrationBuilder.CreateIndex(
                name: "ix_informe_programado_tenant_id",
                schema: "comparendos",
                table: "informe_programado",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "informe_programado",
                schema: "comparendos");
        }
    }
}

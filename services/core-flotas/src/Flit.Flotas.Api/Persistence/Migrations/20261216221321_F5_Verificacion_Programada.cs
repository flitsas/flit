using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F5_Verificacion_Programada : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "verificacion_programada",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    habilitada = table.Column<bool>(type: "boolean", nullable: false),
                    hora_bogota = table.Column<int>(type: "integer", nullable: false),
                    lote = table.Column<int>(type: "integer", nullable: false),
                    pausa_segundos = table.Column<int>(type: "integer", nullable: false),
                    ultimo_dia = table.Column<DateOnly>(type: "date", nullable: true),
                    ultimo_inicio = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultimo_fin = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultimo_resumen = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_verificacion_programada", x => x.id);
                    table.CheckConstraint("ck_verificacion_hora", "hora_bogota BETWEEN 0 AND 23");
                    table.CheckConstraint("ck_verificacion_lote", "lote BETWEEN 1 AND 100");
                    table.CheckConstraint("ck_verificacion_pausa", "pausa_segundos BETWEEN 0 AND 600");
                    table.CheckConstraint("ck_verificacion_unica", "id = 1");
                });

            migrationBuilder.InsertData(
                schema: "flotas",
                table: "verificacion_programada",
                columns: new[] { "id", "habilitada", "hora_bogota", "lote", "pausa_segundos", "ultimo_dia", "ultimo_fin", "ultimo_inicio", "ultimo_resumen" },
                values: new object[] { 1, false, 2, 50, 5, null, null, null, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "verificacion_programada",
                schema: "flotas");
        }
    }
}

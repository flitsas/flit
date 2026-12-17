using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F5_Alertas_Vencimientos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alertas_vencimientos",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    habilitada = table.Column<bool>(type: "boolean", nullable: false),
                    correos = table.Column<string[]>(type: "text[]", nullable: false),
                    ultimo_envio = table.Column<DateOnly>(type: "date", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alertas_vencimientos", x => x.tenant_id);
                    table.CheckConstraint("ck_alertas_correos", "cardinality(correos) <= 5 AND (NOT habilitada OR cardinality(correos) > 0)");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alertas_vencimientos",
                schema: "flotas");
        }
    }
}

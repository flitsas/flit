using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Consultas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU14848_CuposConsulta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cupos_consulta",
                schema: "consultas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    servicio = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    total = table.Column<long>(type: "bigint", nullable: false),
                    consumido = table.Column<long>(type: "bigint", nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cupos_consulta", x => new { x.tenant_id, x.servicio });
                    table.CheckConstraint("ck_cupos_consulta_rango", "total >= 0 AND consumido >= 0 AND consumido <= total");
                },
                comment: "Cupo de consultas por (empresa, servicio) para IRUC. Contador atómico; sin datos personales. Épica #14780.");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cupos_consulta",
                schema: "consultas");
        }
    }
}

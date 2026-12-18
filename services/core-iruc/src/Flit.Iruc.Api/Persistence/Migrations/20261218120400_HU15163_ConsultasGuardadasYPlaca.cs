using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU15163_ConsultasGuardadasYPlaca : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "placa",
                schema: "iruc",
                table: "usage_records",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "consultas_guardadas",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    propietario = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    filtros = table.Column<string>(type: "jsonb", nullable: false),
                    columnas = table.Column<string>(type: "jsonb", nullable: false),
                    creada = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizada = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consultas_guardadas", x => x.id);
                },
                comment: "Consultas personalizadas guardadas por usuario: solo filtros y columnas, sin datos de consultas.");

            migrationBuilder.CreateIndex(
                name: "ix_usage_records_tenant_id_placa",
                schema: "iruc",
                table: "usage_records",
                columns: new[] { "tenant_id", "placa" },
                filter: "placa IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_consultas_guardadas_tenant_id_propietario_nombre",
                schema: "iruc",
                table: "consultas_guardadas",
                columns: new[] { "tenant_id", "propietario", "nombre" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consultas_guardadas",
                schema: "iruc");

            migrationBuilder.DropIndex(
                name: "ix_usage_records_tenant_id_placa",
                schema: "iruc",
                table: "usage_records");

            migrationBuilder.DropColumn(
                name: "placa",
                schema: "iruc",
                table: "usage_records");
        }
    }
}

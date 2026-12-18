using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F6_Avisos_Frentes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "frentes",
                schema: "flotas",
                table: "alertas_vencimientos",
                type: "text[]",
                nullable: false,
                defaultValueSql: "ARRAY['soat','rtm']::text[]");

            migrationBuilder.CreateTable(
                name: "avisos",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    frente = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    placa = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    severidad = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    huella = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    leido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_avisos", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_avisos_tenant_id_huella",
                schema: "flotas",
                table: "avisos",
                columns: new[] { "tenant_id", "huella" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_avisos_tenant_id_leido_en_creado_en",
                schema: "flotas",
                table: "avisos",
                columns: new[] { "tenant_id", "leido_en", "creado_en" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "avisos",
                schema: "flotas");

            migrationBuilder.DropColumn(
                name: "frentes",
                schema: "flotas",
                table: "alertas_vencimientos");
        }
    }
}

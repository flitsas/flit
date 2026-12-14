using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F2DominiosOrganismo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "organismo_transito_dominio",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organismo_transito_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dominio = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    correo_entrante_id = table.Column<Guid>(type: "uuid", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organismo_transito_dominio", x => x.id);
                    table.ForeignKey(
                        name: "fk_organismo_transito_dominio_organismo_transito_organismo_tra",
                        column: x => x.organismo_transito_id,
                        principalSchema: "comparendos",
                        principalTable: "organismo_transito",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_organismo_transito_dominio_dominio",
                schema: "comparendos",
                table: "organismo_transito_dominio",
                column: "dominio");

            migrationBuilder.CreateIndex(
                name: "ix_organismo_transito_dominio_organismo_transito_id_dominio",
                schema: "comparendos",
                table: "organismo_transito_dominio",
                columns: new[] { "organismo_transito_id", "dominio" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "organismo_transito_dominio",
                schema: "comparendos");
        }
    }
}

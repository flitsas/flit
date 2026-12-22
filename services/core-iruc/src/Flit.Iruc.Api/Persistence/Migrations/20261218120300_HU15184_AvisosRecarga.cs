using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HU15184_AvisosRecarga : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "avisos_recarga",
                schema: "iruc",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    recarga_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destinatario = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    estado = table.Column<int>(type: "integer", nullable: false),
                    intentos = table.Column<int>(type: "integer", nullable: false),
                    proximo_intento_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ultimo_error = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    enviado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_avisos_recarga", x => x.id);
                    table.CheckConstraint("ck_avisos_recarga_estado", "estado IN (1, 2)");
                    table.CheckConstraint("ck_avisos_recarga_intentos", "intentos >= 0");
                    table.ForeignKey(
                        name: "fk_avisos_recarga_recharges",
                        column: x => x.recarga_id,
                        principalSchema: "iruc",
                        principalTable: "recharges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "Aviso de recarga por destinatario (cola de la outbox). El correo solo se usa para este aviso; nunca en logs.");

            migrationBuilder.CreateIndex(
                name: "ix_avisos_recarga_estado_proximo_intento_en",
                schema: "iruc",
                table: "avisos_recarga",
                columns: new[] { "estado", "proximo_intento_en" });

            migrationBuilder.CreateIndex(
                name: "ix_avisos_recarga_tenant_id",
                schema: "iruc",
                table: "avisos_recarga",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "uq_avisos_recarga_recarga_id_destinatario",
                schema: "iruc",
                table: "avisos_recarga",
                columns: new[] { "recarga_id", "destinatario" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "avisos_recarga",
                schema: "iruc");
        }
    }
}

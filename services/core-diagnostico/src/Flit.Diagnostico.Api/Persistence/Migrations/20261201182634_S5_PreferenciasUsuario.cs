using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Diagnostico.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class S5_PreferenciasUsuario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "preferencias_usuario",
                schema: "diagnostico",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, comment: "uuid v7 generado por la aplicación."),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false, comment: "Empresa del token dueña de la preferencia (filtro global, ADR-0072)."),
                    usuario_id = table.Column<Guid>(type: "uuid", nullable: false, comment: "@pii:low Dueño de la preferencia: seudónimo uuid (claim sub); sin FK (otra base)."),
                    clave = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, comment: "Qué preferencia es: EXCEL_COLUMNAS (columnas del Excel del lote)."),
                    valor = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb", comment: "@pii:none Objeto según la clave; EXCEL_COLUMNAS: {\"version\":1,\"excluidas\":[códigos de columna]}."),
                    actualizada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, comment: "Instante del último guardado; el autor es usuario_id."),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_preferencias_usuario", x => x.id);
                    table.CheckConstraint("ck_preferencias_usuario_clave", "clave IN ('EXCEL_COLUMNAS')");
                    table.CheckConstraint("ck_preferencias_usuario_valor", "jsonb_typeof(valor) = 'object' AND octet_length(valor::text) <= 8192 AND (clave <> 'EXCEL_COLUMNAS' OR jsonb_typeof(valor -> 'excluidas') = 'array')");
                },
                comment: "Preferencias de Diagnóstico por usuario y empresa (clase (a) de ADR-0072, F#14804): hoy solo EXCEL_COLUMNAS con las columnas excluidas del Excel del lote. Sin PII más allá del seudónimo.");

            migrationBuilder.CreateIndex(
                name: "ux_preferencias_usuario",
                schema: "diagnostico",
                table: "preferencias_usuario",
                columns: new[] { "tenant_id", "usuario_id", "clave" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "preferencias_usuario",
                schema: "diagnostico");
        }
    }
}

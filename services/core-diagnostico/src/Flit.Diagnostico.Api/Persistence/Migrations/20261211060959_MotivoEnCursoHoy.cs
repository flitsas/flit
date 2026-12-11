using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Diagnostico.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MotivoEnCursoHoy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_motivo_na",
                schema: "diagnostico",
                table: "consultas");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_motivo_na",
                schema: "diagnostico",
                table: "consultas",
                sql: "motivo_na IS NULL OR motivo_na IN ('SERVICIO_PUBLICO', 'DEPARTAMENTO_NO_SOPORTADO', 'SIN_DOCUMENTO_LOCATARIO', 'YA_LIQUIDADA_HOY', 'EN_CURSO_HOY')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // EN_CURSO_HOY no existía antes de esta migración: vuelve como YA_LIQUIDADA_HOY, su equivalente más cercano.
            migrationBuilder.Sql("UPDATE diagnostico.consultas SET motivo_na = 'YA_LIQUIDADA_HOY' WHERE motivo_na = 'EN_CURSO_HOY';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_motivo_na",
                schema: "diagnostico",
                table: "consultas");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_motivo_na",
                schema: "diagnostico",
                table: "consultas",
                sql: "motivo_na IS NULL OR motivo_na IN ('SERVICIO_PUBLICO', 'DEPARTAMENTO_NO_SOPORTADO', 'SIN_DOCUMENTO_LOCATARIO', 'YA_LIQUIDADA_HOY')");
        }
    }
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14777 — prueba de vida de la captura manual: 2 rutas de foto (giro derecho e izquierdo) + resultado informativo
/// (4 columnas NULL + CHECK). DDL: <c>211-Epica14777-identidad-prueba-de-vida.sql</c>. Atributos inline (sin Designer).
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261201140000_Epica14777_IdentidadPruebaDeVida")]
public partial class Epica14777_IdentidadPruebaDeVida : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("211-Epica14777-identidad-prueba-de-vida.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE tramites.procedure_instance_biometric_validations
                DROP CONSTRAINT IF EXISTS ck_biometric_validations_life_check;
            ALTER TABLE tramites.procedure_instance_biometric_validations
                DROP COLUMN IF EXISTS life_right_photo_path,
                DROP COLUMN IF EXISTS life_left_photo_path,
                DROP COLUMN IF EXISTS life_check_status,
                DROP COLUMN IF EXISTS life_check_reason;
            """);
}

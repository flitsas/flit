using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Bug #15020 — conserva el id de la verificación Kyverum que cancela el flujo manual (columna nullable
/// <c>kyverum_verification_id_previous</c>). DDL: <c>218-Bug15020-kyverum-verification-id-previous.sql</c>. Atributos inline (sin Designer).
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261212100000_Bug15020_KyverumVerificationIdPrevious")]
public partial class Bug15020_KyverumVerificationIdPrevious : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("218-Bug15020-kyverum-verification-id-previous.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE tramites.procedure_instance_biometric_validations
                DROP COLUMN IF EXISTS kyverum_verification_id_previous;
            """);
}

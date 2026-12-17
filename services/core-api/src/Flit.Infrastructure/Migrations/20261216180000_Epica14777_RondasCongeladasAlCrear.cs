using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14777 — congela el tope de rondas en cada validación de identidad al crearla.
/// DDL: <c>222-Epica14777-rondas-congeladas-al-crear.sql</c>. Atributos inline (sin Designer).
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261216180000_Epica14777_RondasCongeladasAlCrear")]
public partial class Epica14777_RondasCongeladasAlCrear : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("222-Epica14777-rondas-congeladas-al-crear.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE tramites.procedure_instance_biometric_validations
                DROP CONSTRAINT IF EXISTS ck_biometric_validations_rondas_aplicables;
            ALTER TABLE tramites.procedure_instance_biometric_validations
                DROP COLUMN IF EXISTS limite_rondas_activo;
            ALTER TABLE tramites.procedure_instance_biometric_validations
                DROP COLUMN IF EXISTS rondas_maximas_aplicables;
            """);
}

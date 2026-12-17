using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// ADR-0102 (Flotas): producto <c>flotas</c> y rol <c>admin_flotas</c> asignado a los AdminCompany, para que el
/// Administrador de Compañía entre a Flotas cuando el producto esté encendido para su empresa (mismo patrón que
/// HU #12967). DDL: <c>222-flotas-producto-y-admin.sql</c>. Sin cambio de esquema.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261216120000_Flotas_AdminProducto")]
public partial class Flotas_AdminProducto : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("222-flotas-producto-y-admin.sql"));

    /// <inheritdoc />
    /// <remarks>
    /// Retira las asignaciones y el rol admin_flotas. El producto <c>flotas</c> no se borra: puede tener habilitaciones y
    /// datos propios de Flotas que dependen de él.
    /// </remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DELETE FROM security.user_role_assignments
             WHERE role_id IN (SELECT id FROM security.roles WHERE code = 'admin_flotas' AND target_entity_type = 'COMPANY');
            DELETE FROM security.roles WHERE code = 'admin_flotas' AND target_entity_type = 'COMPANY';
            """);
}

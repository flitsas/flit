using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14780 (IRUC): producto <c>iruc</c> y rol <c>admin_iruc</c> asignado a los AdminCompany, para que el
/// Administrador de Compañía entre a IRUC cuando el producto esté encendido para su empresa (mismo patrón que
/// HU #12967). DDL: <c>210-iruc-producto-y-admin.sql</c>. Sin cambio de esquema.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261204120000_Epica14780_IrucAdminProducto")]
public partial class Epica14780_IrucAdminProducto : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("210-iruc-producto-y-admin.sql"));

    /// <inheritdoc />
    /// <remarks>
    /// Retira las asignaciones y el rol admin_iruc. El producto <c>iruc</c> no se borra: puede tener habilitaciones y
    /// datos propios de IRUC que dependen de él.
    /// </remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DELETE FROM security.user_role_assignments
             WHERE role_id IN (SELECT id FROM security.roles WHERE code = 'admin_iruc' AND target_entity_type = 'COMPANY');
            DELETE FROM security.roles WHERE code = 'admin_iruc' AND target_entity_type = 'COMPANY';
            """);
}

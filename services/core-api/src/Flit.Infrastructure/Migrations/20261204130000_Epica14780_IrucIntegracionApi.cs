using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14780 (IRUC): el tipo <c>iruc</c> en <c>integrations.external_clients</c>, para clientes de API ligados a una
/// compañía. DDL: <c>211-iruc-integracion-api-por-compania.sql</c>. Sin cambio de esquema en las tablas.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261204130000_Epica14780_IrucIntegracionApi")]
public partial class Epica14780_IrucIntegracionApi : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("211-iruc-integracion-api-por-compania.sql"));

    /// <inheritdoc />
    /// <remarks>Quita los clientes de tipo iruc (son de esta épica) y vuelve a la restricción de la DDL 162.</remarks>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DELETE FROM integrations.external_clients WHERE tipo = 'iruc';
            ALTER TABLE integrations.external_clients DROP CONSTRAINT IF EXISTS ck_external_clients_tipo;
            ALTER TABLE integrations.external_clients
                ADD CONSTRAINT ck_external_clients_tipo CHECK (tipo IN ('externa', 'persona_natural'));
            """);
}

using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// HU #14790 (Feature #14787) — <c>admin.mandate_signer_identity_expiry_notices</c>: auditoría e idempotencia de los avisos
/// diarios de vencimiento de la identidad del mandatario. DDL: <c>208-HU14790-mandate-signer-identity-expiry-notices.sql</c>.
/// Lleva los atributos inline (sin Designer): sin ellos EF no la descubre y no corre al arrancar. La tabla se accede con SQL
/// parametrizado (sin entidad EF), así que el snapshot del modelo no cambia.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261130100000_HU14790_MandateSignerIdentityExpiryNotices")]
public partial class HU14790_MandateSignerIdentityExpiryNotices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("208-HU14790-mandate-signer-identity-expiry-notices.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE IF EXISTS admin.mandate_signer_identity_expiry_notices;");
}

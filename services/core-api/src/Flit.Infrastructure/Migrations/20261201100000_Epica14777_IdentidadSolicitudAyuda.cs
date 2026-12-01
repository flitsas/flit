using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #14777 — <c>tramites.identity_help_requests</c> / <c>identity_help_request_entries</c>: solicitud de ayuda del cliente en la
/// captura manual de identidad. DDL: <c>209-Epica14777-identidad-solicitud-ayuda.sql</c>. Lleva los atributos inline (sin Designer):
/// sin ellos EF no la descubre y no corre al arrancar. Las tablas se acceden con SQL parametrizado (sin entidad EF), así que el
/// snapshot del modelo no cambia.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261201100000_Epica14777_IdentidadSolicitudAyuda")]
public partial class Epica14777_IdentidadSolicitudAyuda : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("209-Epica14777-identidad-solicitud-ayuda.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            "DROP TABLE IF EXISTS tramites.identity_help_request_entries; DROP TABLE IF EXISTS tramites.identity_help_requests;");
}

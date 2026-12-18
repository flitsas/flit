using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    /// <remarks>
    /// Alinea el ModelSnapshot con el modelo CLR (FK Resolucion→Comparendo ya declarada
    /// en 20261127184942_GDC_ResolucionesHU14757). Sin esto, MigrateAsync aborta con
    /// PendingModelChangesWarning y el pod CrashLoopBackOff en PDN.
    /// </remarks>
    public partial class Hotfix_PendingModelComparendosDb : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Intencional: solo sincroniza snapshot; el DDL de la FK vive en GDC_ResolucionesHU14757.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}

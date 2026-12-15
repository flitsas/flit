using Flit.Infrastructure.Migrations;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>
/// Épica #14676 (ruta «ver archivo») — la migración del evento <c>archivo_abierto</c> es descubrible y su reversión NO destruye la
/// auditoría (append-only, evidencia de la Ley 1581): restaura el CHECK original con <c>NOT VALID</c> y no borra filas.
/// </summary>
public sealed class CargaDocumentosAuditArchivoAbiertoMigrationTests
{
    [Fact]
    public void LaMigracionEsDescubribleYElUpAmpliaElCheck()
    {
        var m = new Epica14676_CargaDocumentosAuditArchivoAbierto();
        m.GetType().GetCustomAttributes(typeof(DbContextAttribute), false).Cast<DbContextAttribute>()
            .Should().ContainSingle().Which.ContextType.Should().Be<FlitDbContext>();
        m.GetType().GetCustomAttributes(typeof(MigrationAttribute), false).Cast<MigrationAttribute>()
            .Should().ContainSingle().Which.Id.Should().Be("20261214100000_Epica14676_CargaDocumentosAuditArchivoAbierto");
        m.UpOperations.OfType<SqlOperation>().Single().Sql.Should().Contain("archivo_abierto").And.NotContain("DELETE");
    }

    [Fact]
    public void ElDownNoBorraFilasYRestauraElCheckConNotValid()
    {
        var down = new Epica14676_CargaDocumentosAuditArchivoAbierto().DownOperations.OfType<SqlOperation>().Single().Sql;

        down.Should().NotContainEquivalentOf("DELETE").And.NotContainEquivalentOf("TRUNCATE").And.NotContainEquivalentOf("DROP TABLE");
        down.Should().Contain("NOT VALID").And.NotContain("archivo_abierto").And.Contain("idempotencia_repetida");
    }
}

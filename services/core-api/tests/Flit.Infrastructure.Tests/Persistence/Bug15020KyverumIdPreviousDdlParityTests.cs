using System.Reflection;
using System.Text;
using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>
/// Bug #15020 — el DDL 218 y el modelo no se desalinean: <c>kyverum_verification_id_previous</c> existe en el script (aditivo e
/// idempotente), está mapeada nullable en EF y la migración lleva los atributos inline (sin Designer no se descubre y no corre).
/// </summary>
public sealed class Bug15020KyverumIdPreviousDdlParityTests
{
    private const string Script = "218-Bug15020-kyverum-verification-id-previous.sql";
    private const string MigrationId = "20261212100000_Bug15020_KyverumVerificationIdPrevious";

    private static string LoadDdl()
    {
        using var stream = typeof(FlitDbContext).Assembly
            .GetManifestResourceStream($"Flit.Infrastructure.Persistence.Sql.Ddl.{Script}");
        stream.Should().NotBeNull($"el DDL embebido {Script} debe existir");
        using var reader = new StreamReader(stream!, Encoding.UTF8);
        return string.Join('\n', reader.ReadToEnd().Split('\n').Select(l =>
        {
            var corte = l.IndexOf("--", StringComparison.Ordinal);
            return corte >= 0 ? l[..corte] : l;
        }));
    }

    [Fact]
    public void Bug15020_ElDdlAgregaLaColumnaDeFormaIdempotenteYAditiva()
    {
        var ddl = LoadDdl();

        ddl.Should().Contain("ADD COLUMN IF NOT EXISTS kyverum_verification_id_previous varchar(200) NULL");
        ddl.Should().NotContain("DROP ").And.NotContain("UPDATE ").And.NotContain("CREATE TABLE").And.NotContain("INDEX");
    }

    [Fact]
    public void Bug15020_ElModeloEfMapeaLaColumnaNullableSinIndiceUnico()
    {
        using var db = new FlitDbContext(
            new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(nameof(Bug15020KyverumIdPreviousDdlParityTests)).Options);
        var entity = db.Model.FindEntityType(typeof(ProcedureInstanceBiometricValidation))!;

        var p = entity.FindProperty(nameof(ProcedureInstanceBiometricValidation.KyverumVerificationIdPrevious))!;
        p.GetColumnName().Should().Be("kyverum_verification_id_previous");
        p.IsNullable.Should().BeTrue();
        p.GetMaxLength().Should().Be(200);
        entity.GetIndexes().Where(i => i.Properties.Contains(p)).Should().BeEmpty("solo es trazabilidad, sin índice");
    }

    [Fact]
    public void Bug15020_LaMigracionSeDescubreSinDesignerPorSusAtributosInline()
    {
        var tipo = typeof(FlitDbContext).Assembly.GetTypes()
            .Single(t => t.GetCustomAttribute<MigrationAttribute>()?.Id == MigrationId);

        tipo.GetCustomAttribute<DbContextAttribute>()!.ContextType.Should().Be<FlitDbContext>();
        tipo.IsSubclassOf(typeof(Migration)).Should().BeTrue();
    }

    [Fact]
    public void Bug15020_ElNumeroDelDdlNoChocaConOtroScript()
    {
        var recursos = typeof(FlitDbContext).Assembly.GetManifestResourceNames()
            .Where(n => n.Contains(".Sql.Ddl.218-", StringComparison.Ordinal))
            .ToList();

        recursos.Should().ContainSingle().Which.Should().EndWith(Script);
    }
}

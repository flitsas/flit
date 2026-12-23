using System.Text;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>Épica FLITO #15142 — el DDL 224 propaga los cambios de prenda a la versión del trámite.</summary>
public sealed class SyncPrendaSchemaTests
{
    private const string DdlResource = "Flit.Infrastructure.Persistence.Sql.Ddl.224-Epica15142-sync-prenda.sql";

    [Theory]
    [InlineData("INSERT", "ins")]
    [InlineData("UPDATE", "upd")]
    [InlineData("DELETE", "del")]
    public void HayUnTriggerPorEventoConLaFuncionDeLasHijas(string evento, string sufijo)
    {
        using var stream = typeof(FlitDbContext).Assembly.GetManifestResourceStream(DdlResource);
        stream.Should().NotBeNull($"el DDL embebido {DdlResource} debe existir");
        using var reader = new StreamReader(stream!, Encoding.UTF8);
        var sql = reader.ReadToEnd();

        sql.Should().Contain(
            $"CREATE TRIGGER tr_procedure_instance_prenda_sync_touch_{sufijo} AFTER {evento} ON tramites.procedure_instance_prenda");
        sql.Should().Contain("EXECUTE FUNCTION tramites.trg_procedure_child_sync_touch()");
    }
}

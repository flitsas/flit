using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #14838 — persistencia del catálogo contra Postgres real (base efímera propia, migrada con las migraciones
/// reales). Sin motor se omite en local y falla en CI (mismo criterio que ServicioHostTests).
/// </summary>
public sealed class CatalogoRepositorioTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private string _database = string.Empty;
    private string? _skip;

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core") ?? $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        _database = new NpgsqlConnectionStringBuilder(server) { Database = $"flit_cat_{Guid.NewGuid():N}"[..30] }.ConnectionString;
        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(_database).Database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        catch (NpgsqlException ex) when (!string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            _skip = $"Postgres no alcanzable: {ex.Message}";
            return;
        }

        await using var db = NuevoContexto();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_skip is not null)
            return;
        NpgsqlConnection.ClearAllPools();
        await using var db = NuevoContexto();
        await db.Database.EnsureDeletedAsync();
    }

    private IrucDb NuevoContexto()
    {
        var options = new DbContextOptionsBuilder<IrucDb>();
        IrucDb.Configure(options, _database);
        return new IrucDb(options.Options);
    }

    private async Task<Proveedor> CrearProveedorAsync()
    {
        await using var db = NuevoContexto();
        var p = Proveedor.Crear("Proveedor de prueba", "https://api.proveedor.test", TipoAutenticacion.Bearer, "secretos/prueba", "sistema", Ahora);
        await new CatalogoRepositorio(db).AgregarProveedorAsync(p, TestContext.Current.CancellationToken);
        return p;
    }

    [Fact]
    public async Task CatalogoVacio_CrearServicioConCodigoUnico_QuedaGuardado()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var proveedor = await CrearProveedorAsync();

        await using (var db = NuevoContexto())
        {
            (await new CatalogoRepositorio(db).ListarServiciosAsync(1, 10, ct)).Should().BeEmpty();
            await new CatalogoRepositorio(db).AgregarServicioAsync(
                ServicioCatalogo.Crear("consulta-uno", "Consulta uno", "Consultas", proveedor.Id, "sistema", Ahora), ct);
        }

        await using var lectura = NuevoContexto();
        var guardado = await new CatalogoRepositorio(lectura).ObtenerServicioPorCodigoAsync("CONSULTA-UNO", ct);
        guardado.Should().NotBeNull();
        guardado!.Proveedor!.ReferenciaSecreto.Should().Be("secretos/prueba");
        guardado.Estado.Should().Be(EstadoServicio.Activo);
    }

    [Fact]
    public async Task CodigoYaExistente_SeRechaza_ConLaRestriccionDeLaBase()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var proveedor = await CrearProveedorAsync();

        await using (var db = NuevoContexto())
            await new CatalogoRepositorio(db).AgregarServicioAsync(
                ServicioCatalogo.Crear("COD-DUP", "Primero", "Consultas", proveedor.Id, "sistema", Ahora), ct);

        await using var db2 = NuevoContexto();
        var act = () => new CatalogoRepositorio(db2).AgregarServicioAsync(
            ServicioCatalogo.Crear("cod-dup", "Segundo", "Otra", proveedor.Id, "sistema", Ahora), ct);

        (await act.Should().ThrowAsync<CodigoServicioDuplicadoException>()).Which.Codigo.Should().Be("COD-DUP");

        await using var lectura = NuevoContexto();
        (await new CatalogoRepositorio(lectura).ListarServiciosAsync(1, 10, ct)).Should().ContainSingle();
    }

    [Fact]
    public async Task ProveedorInexistente_SeRechaza()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        await using var db = NuevoContexto();
        var act = () => new CatalogoRepositorio(db).AgregarServicioAsync(
            ServicioCatalogo.Crear("COD-X", "X", "Cat", Guid.NewGuid(), "sistema", Ahora), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ProveedorInexistenteException>();
    }
}

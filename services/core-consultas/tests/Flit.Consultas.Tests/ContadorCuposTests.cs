using Flit.Consultas.Api.Cupos;
using Flit.Consultas.Api.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Consultas.Tests;

/// <summary>
/// Épica #14780, HU #14848 — contador atómico de cupos contra Postgres real (base efímera migrada con las migraciones reales).
/// Sin motor: se omite en local y falla en CI, igual que el resto de pruebas con base.
/// </summary>
public sealed class ContadorCuposTests : IAsyncLifetime
{
    private static readonly Guid Empresa = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private const string Servicio = "CONSULTA-IRUC";
    private string _database = string.Empty;
    private string? _skip;

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core") ?? $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        _database = new NpgsqlConnectionStringBuilder(server) { Database = $"flit_cup_{Guid.NewGuid():N}"[..30] }.ConnectionString;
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

        await using var db = Nuevo();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_skip is not null)
            return;
        NpgsqlConnection.ClearAllPools();
        await using var db = Nuevo();
        await db.Database.EnsureDeletedAsync();
    }

    private ConsultasDb Nuevo() => new(new DbContextOptionsBuilder<ConsultasDb>().UseNpgsql(_database).Options);

    private static ContadorCupos Contador(ConsultasDb db) => new(db, TimeProvider.System);

    [Fact]
    public async Task CupoAgotado_ReservaFalla_YNoDescuenta()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = Nuevo();
        var c = Contador(db);
        await c.FijarTotalAsync(Empresa, Servicio, 1, ct);
        (await c.ReservarAsync(Empresa, Servicio, ct)).Reservado.Should().BeTrue();

        var (reservado, estado) = await c.ReservarAsync(Empresa, Servicio, ct);

        reservado.Should().BeFalse();
        estado.Should().Be(new EstadoDeCupo(true, 1, 1));
    }

    [Fact]
    public async Task DosReservasSimultaneas_ConUnCupoRestante_SoloUnaGana()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using (var db = Nuevo())
            await Contador(db).FijarTotalAsync(Empresa, Servicio, 1, ct);

        var intentos = Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = Nuevo();
            return (await Contador(db).ReservarAsync(Empresa, Servicio, ct)).Reservado;
        }).ToArray();
        var resultados = await Task.WhenAll(intentos);

        resultados.Count(r => r).Should().Be(1);
        await using var lectura = Nuevo();
        (await Contador(lectura).ObtenerAsync(Empresa, Servicio, ct)).Should().Be(new EstadoDeCupo(true, 1, 1));
    }

    [Fact]
    public async Task Devolver_RestauraElCupo_YNuncaBajaDeCero()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = Nuevo();
        var c = Contador(db);
        await c.FijarTotalAsync(Empresa, Servicio, 2, ct);
        await c.ReservarAsync(Empresa, Servicio, ct);

        (await c.DevolverAsync(Empresa, Servicio, ct)).Consumido.Should().Be(0);
        (await c.DevolverAsync(Empresa, Servicio, ct)).Consumido.Should().Be(0);
        (await c.ReservarAsync(Empresa, Servicio, ct)).Reservado.Should().BeTrue();
    }

    [Fact]
    public async Task FijarTotal_EsIdempotente_YNoToca_LoConsumido_YElCupoEsPorEmpresa()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var otra = Guid.Parse("22222222-2222-4222-8222-222222222222");
        await using var db = Nuevo();
        var c = Contador(db);
        await c.FijarTotalAsync(Empresa, Servicio, 5, ct);
        await c.ReservarAsync(Empresa, Servicio, ct);
        await c.FijarTotalAsync(Empresa, Servicio, 5, ct);
        var tras = await c.FijarTotalAsync(Empresa, Servicio, 8, ct);

        tras.Should().Be(new EstadoDeCupo(true, 8, 1));
        (await c.ReservarAsync(otra, Servicio, ct)).Reservado.Should().BeFalse("la otra empresa no tiene cupo");
        (await c.ObtenerAsync(otra, Servicio, ct)).Existe.Should().BeFalse();
    }

    [Fact]
    public async Task FijarTotalPorDebajoDeLoConsumido_LoRechazaLaBase()
    {
        Assert.SkipWhen(_skip is not null, _skip ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = Nuevo();
        var c = Contador(db);
        await c.FijarTotalAsync(Empresa, Servicio, 3, ct);
        await c.ReservarAsync(Empresa, Servicio, ct);
        await c.ReservarAsync(Empresa, Servicio, ct);

        var fijar = () => c.FijarTotalAsync(Empresa, Servicio, 1, ct);

        await fijar.Should().ThrowAsync<Exception>();
    }
}

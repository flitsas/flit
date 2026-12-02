using Flit.Iruc.Api.Catalogo;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Flit.Iruc.Api.Persistence;

/// <summary>
/// Base del servicio: SOLO su esquema (<c>iruc</c>), del que es dueño su usuario de base (HU #13330). Nace con la
/// outbox y la bandeja de entrada del SDK; las tablas propias se agregan aquí con su migración.
/// </summary>
public sealed class IrucDb(DbContextOptions<IrucDb> options) : DbContext(options)
{
    public const string Schema = ServicioSettings.Codigo;

    public DbSet<Proveedor> Proveedores => Set<Proveedor>();
    public DbSet<ServicioCatalogo> Servicios => Set<ServicioCatalogo>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new ProveedorConfiguration());
        modelBuilder.ApplyConfiguration(new ServicioCatalogoConfiguration());
        modelBuilder.AddFlitOutbox(Schema);
        modelBuilder.AddFlitInbox(Schema);
    }

    /// <summary>Opciones comunes: Npgsql con la tabla de migraciones dentro del propio esquema.</summary>
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, npgsql =>
        {
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", Schema);
            npgsql.EnableRetryOnFailure(3);
        });
}

/// <summary>Para <c>dotnet ef migrations add</c>: no necesita una base de verdad.</summary>
internal sealed class IrucDbDesignFactory : IDesignTimeDbContextFactory<IrucDb>
{
    public IrucDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IrucDb>();
        IrucDb.Configure(options, "Host=localhost;Database=diseno");
        return new IrucDb(options.Options);
    }
}

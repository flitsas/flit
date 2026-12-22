using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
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
    public DbSet<PrecioBase> PreciosBase => Set<PrecioBase>();
    public DbSet<PlanServicio> Planes => Set<PlanServicio>();
    public DbSet<HistorialPrecio> HistorialPrecios => Set<HistorialPrecio>();
    public DbSet<CompraCupos> Compras => Set<CompraCupos>();
    public DbSet<PrecioPactado> PreciosPactados => Set<PrecioPactado>();
    public DbSet<HistorialPrecioPactado> HistorialPreciosPactados => Set<HistorialPrecioPactado>();
    public DbSet<Habilitacion> Habilitaciones => Set<Habilitacion>();
    public DbSet<Recarga> Recargas => Set<Recarga>();
    public DbSet<CredencialCliente> CredencialesCliente => Set<CredencialCliente>();
    public DbSet<PlantillaAviso> PlantillasAviso => Set<PlantillaAviso>();
    public DbSet<AvisoCupo> AvisosCupo => Set<AvisoCupo>();
    public DbSet<Consumo> Consumos => Set<Consumo>();
    public DbSet<AvisoRecarga> AvisosRecarga => Set<AvisoRecarga>();
    public DbSet<ConsultaGuardada> ConsultasGuardadas => Set<ConsultaGuardada>();
    public DbSet<ProgramacionConsulta> ProgramacionesConsulta => Set<ProgramacionConsulta>();
    public DbSet<EnvioConsulta> EnviosConsulta => Set<EnvioConsulta>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new ProveedorConfiguration());
        modelBuilder.ApplyConfiguration(new ServicioCatalogoConfiguration());
        modelBuilder.ApplyConfiguration(new PrecioBaseConfiguration());
        modelBuilder.ApplyConfiguration(new PlanServicioConfiguration());
        modelBuilder.ApplyConfiguration(new HistorialPrecioConfiguration());
        modelBuilder.ApplyConfiguration(new CompraCuposConfiguration());
        modelBuilder.ApplyConfiguration(new PrecioPactadoConfiguration());
        modelBuilder.ApplyConfiguration(new HistorialPrecioPactadoConfiguration());
        modelBuilder.ApplyConfiguration(new HabilitacionConfiguration());
        modelBuilder.ApplyConfiguration(new RecargaConfiguration());
        modelBuilder.ApplyConfiguration(new CredencialClienteConfiguration());
        modelBuilder.ApplyConfiguration(new PlantillaAvisoConfiguration());
        modelBuilder.ApplyConfiguration(new AvisoCupoConfiguration());
        modelBuilder.ApplyConfiguration(new ConsumoConfiguration());
        modelBuilder.ApplyConfiguration(new AvisoRecargaConfiguration());
        modelBuilder.ApplyConfiguration(new ConsultaGuardadaConfiguration());
        modelBuilder.ApplyConfiguration(new ProgramacionConsultaConfiguration());
        modelBuilder.ApplyConfiguration(new EnvioConsultaConfiguration());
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

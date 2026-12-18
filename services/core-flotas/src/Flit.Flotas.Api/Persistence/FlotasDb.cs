using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Comun;
using Flit.Flotas.Api.Modulos.Conductores;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Modulos.Pesv;
using Flit.Flotas.Api.Modulos.Alertas;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.SoloFlotas;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Modulos.Webhooks;
using Flit.Platform.Sdk.Messaging;
using Flit.Platform.Sdk.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Flit.Flotas.Api.Persistence;

/// <summary>
/// Base del servicio: SOLO su esquema (<c>flotas</c>), del que es dueño su usuario de base (HU #13330). Nace con la outbox y la
/// bandeja de entrada del SDK. Toda entidad con <c>tenant_id</c> implementa <see cref="IEntidadDeEmpresa"/>: el filtro por la
/// empresa del token y la validación al guardar los pone <see cref="TenantFilter"/> (ADR-0072).
/// </summary>
public sealed class FlotasDb(DbContextOptions<FlotasDb> options, IPlatformTenantAccessor empresa) : DbContext(options)
{
    public const string Schema = ServicioSettings.Codigo;

    public DbSet<Vehiculo> Vehiculos => Set<Vehiculo>();

    public DbSet<AuditoriaFlota> Auditoria => Set<AuditoriaFlota>();

    public DbSet<Siniestro> Siniestros => Set<Siniestro>();

    public DbSet<Mantenimiento> Mantenimientos => Set<Mantenimiento>();

    public DbSet<LecturaOdometro> Lecturas => Set<LecturaOdometro>();

    public DbSet<Contrato> Contratos => Set<Contrato>();

    public DbSet<Recobro> Recobros => Set<Recobro>();

    public DbSet<Conductor> Conductores => Set<Conductor>();

    public DbSet<Asignacion> Asignaciones => Set<Asignacion>();

    public DbSet<PesvConfig> PesvConfigs => Set<PesvConfig>();

    public DbSet<PesvPaso> PesvPasos => Set<PesvPaso>();

    public DbSet<PesvMeta> PesvMetas => Set<PesvMeta>();

    public DbSet<PesvActividad> PesvActividades => Set<PesvActividad>();

    public DbSet<PesvMedicion> PesvMediciones => Set<PesvMedicion>();

    public DbSet<PesvHallazgo> PesvHallazgos => Set<PesvHallazgo>();

    public DbSet<AlertaVencimientos> Alertas => Set<AlertaVencimientos>();

    public DbSet<Aviso> Avisos => Set<Aviso>();

    public DbSet<SoloFlotasEmpresa> SoloFlotasEmpresas => Set<SoloFlotasEmpresa>();

    public DbSet<ConsultaExterna> ConsultasExternas => Set<ConsultaExterna>();

    public DbSet<ConsumoExterno> ConsumosExternos => Set<ConsumoExterno>();

    public DbSet<ConsultaImpuestoExterna> ConsultasImpuestoExternas => Set<ConsultaImpuestoExterna>();

    public DbSet<OrganismoTransito> Organismos => Set<OrganismoTransito>();

    public DbSet<WebhookEmpresa> Webhooks => Set<WebhookEmpresa>();

    public DbSet<EntregaWebhook> Entregas => Set<EntregaWebhook>();

    /// <summary>Programación de la verificación nocturna (fila única, sin empresa).</summary>
    public DbSet<ProgramacionVerificacion> ProgramacionVerificacion => Set<ProgramacionVerificacion>();

    /// <summary>Empresa del token de la petición en curso; null si no hay (entonces el filtro no deja ver nada).</summary>
    public Guid? EmpresaActual => empresa.Current.TenantId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.AddFlitOutbox(Schema);
        modelBuilder.AddFlitInbox(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FlotasDb).Assembly);
        TenantFilter.Aplicar(modelBuilder, this);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        TenantFilter.ValidarEscritura(ChangeTracker, EmpresaActual);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        TenantFilter.ValidarEscritura(ChangeTracker, EmpresaActual);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Opciones comunes: Npgsql con la tabla de migraciones dentro del propio esquema.</summary>
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, npgsql =>
        {
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", Schema);
            npgsql.EnableRetryOnFailure(3);
        });
}

/// <summary>Para <c>dotnet ef migrations add</c>: no necesita una base de verdad ni una empresa.</summary>
internal sealed class FlotasDbDesignFactory : IDesignTimeDbContextFactory<FlotasDb>
{
    public FlotasDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FlotasDb>();
        FlotasDb.Configure(options, "Host=localhost;Database=diseno");
        return new FlotasDb(options.Options, new SinEmpresa());
    }

    private sealed class SinEmpresa : IPlatformTenantAccessor
    {
        public PlatformTenantContext Current => PlatformTenantContext.None;
    }
}

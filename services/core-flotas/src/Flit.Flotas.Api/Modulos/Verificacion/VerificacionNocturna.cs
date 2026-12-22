using Flit.Flotas.Api.Modulos.Configuracion;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Flit.Platform.Sdk.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Modulos.Verificacion;

/// <summary>
/// Programación de la verificación nocturna de SOAT y técnico-mecánica (F5, ADR-0059): fila única en BD (cadencia editable sin redeploy; apagada por
/// defecto). <c>UltimoDia</c> es el día (America/Bogota) de la última corrida reclamada: el <c>UPDATE</c> condicionado que la reclama es el claim
/// entre réplicas, y es lo que impide correr dos veces el mismo día.
/// </summary>
public sealed class ProgramacionVerificacion
{
    public int Id { get; set; } = 1;

    public bool Habilitada { get; set; }

    /// <summary>Hora (0–23, Bogotá) desde la que puede correr cada día.</summary>
    public int HoraBogota { get; set; } = 2;

    /// <summary>Placas por lote (1–100); entre lote y lote hay una pausa para no saturar a core-consultas.</summary>
    public int Lote { get; set; } = 50;

    public int PausaSegundos { get; set; } = 5;

    public DateOnly? UltimoDia { get; set; }

    public DateTimeOffset? UltimoInicio { get; set; }

    public DateTimeOffset? UltimoFin { get; set; }

    /// <summary>Conteos de la última corrida (JSON); nunca placas ni datos personales.</summary>
    public string? UltimoResumen { get; set; }
}

internal sealed class ProgramacionVerificacionConfiguracion : IEntityTypeConfiguration<ProgramacionVerificacion>
{
    public void Configure(EntityTypeBuilder<ProgramacionVerificacion> b)
    {
        b.ToTable("verificacion_programada", t =>
        {
            t.HasCheckConstraint("ck_verificacion_unica", "id = 1");
            t.HasCheckConstraint("ck_verificacion_hora", "hora_bogota BETWEEN 0 AND 23");
            t.HasCheckConstraint("ck_verificacion_lote", "lote BETWEEN 1 AND 100");
            t.HasCheckConstraint("ck_verificacion_pausa", "pausa_segundos BETWEEN 0 AND 600");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.Habilitada).HasColumnName("habilitada");
        b.Property(x => x.HoraBogota).HasColumnName("hora_bogota");
        b.Property(x => x.Lote).HasColumnName("lote");
        b.Property(x => x.PausaSegundos).HasColumnName("pausa_segundos");
        b.Property(x => x.UltimoDia).HasColumnName("ultimo_dia");
        b.Property(x => x.UltimoInicio).HasColumnName("ultimo_inicio");
        b.Property(x => x.UltimoFin).HasColumnName("ultimo_fin");
        b.Property(x => x.UltimoResumen).HasColumnName("ultimo_resumen").HasMaxLength(2000);
        b.HasData(new ProgramacionVerificacion());
    }
}

/// <summary>Resultado de una corrida nocturna: conteos sumados de todas las empresas.</summary>
public sealed record ResumenNocturno(int Empresas, int Placas, int Ok, int SinDatos, int Errores);

/// <summary>
/// Corrida nocturna (ADR-0059): <c>BackgroundService</c> del servicio dueño que relee la fila de <see cref="ProgramacionVerificacion"/> en cada ciclo,
/// reclama el día con un <c>UPDATE</c> condicionado (varias réplicas: solo una corre) y verifica las placas de cada empresa en lotes con pausa, primero
/// las que nunca se verificaron o llevan más tiempo sin verificarse. Un fallo de una empresa no detiene a las demás. Sin <see cref="IFuenteRunt.Disponible"/>
/// no hace nada (y no gasta el día). Los registros no llevan placas.
/// </summary>
internal sealed partial class TrabajadorVerificacionNocturna(IServiceProvider servicios, TimeProvider reloj, ILogger<TrabajadorVerificacionNocturna> log) : BackgroundService
{
    public const string ClaveTrabajador = "Flotas:Verificacion:Trabajador";
    public const string ClaveSondeoSegundos = "Flotas:Verificacion:SondeoSegundos";
    public static readonly Guid Actor = Guid.Empty;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sondeo = TimeSpan.FromSeconds(Math.Clamp(servicios.GetRequiredService<IConfiguration>().GetValue(ClaveSondeoSegundos, 300), 15, 3600));
        using var temporizador = new PeriodicTimer(sondeo);
        try
        {
            do
            {
                try
                {
                    await EjecutarSiTocaAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    FalloCiclo(log, ex);
                }
            }
            while (await temporizador.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Apagado del servicio.
        }
    }

    /// <summary>Una vuelta del ciclo: si la programación está encendida y hoy no corrió, la reclama y la ejecuta. Null si no tocaba.</summary>
    internal async Task<ResumenNocturno?> EjecutarSiTocaAsync(CancellationToken ct)
    {
        await using var scope = servicios.CreateAsyncScope();
        var runt = scope.ServiceProvider.GetRequiredService<IFuenteRunt>();
        if (!runt.Disponible)
            return null;
        var opciones = scope.ServiceProvider.GetRequiredService<DbContextOptions<FlotasDb>>();
        await using var general = new FlotasDb(opciones, new EmpresaDelProceso(null));
        var programacion = await general.Set<ProgramacionVerificacion>().AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (programacion is not { Habilitada: true })
            return null;

        var ahora = reloj.GetUtcNow();
        var local = ZonaBogota.Local(ahora);
        var hoy = DateOnly.FromDateTime(local);
        if (local.Hour < programacion.HoraBogota)
            return null;
        var reclamada = await general.Database.ExecuteSqlAsync(
            $"UPDATE flotas.verificacion_programada SET ultimo_dia = {hoy}, ultimo_inicio = {ahora}, ultimo_fin = NULL WHERE id = 1 AND habilitada AND (ultimo_dia IS NULL OR ultimo_dia < {hoy})", ct).ConfigureAwait(false);
        if (reclamada == 0)
            return null;

        var empresas = await general.Database.SqlQuery<Guid>($"SELECT DISTINCT tenant_id AS \"Value\" FROM flotas.vehiculos").ToListAsync(ct).ConfigureAwait(false);
        int placas = 0, ok = 0, sinDatos = 0, errores = 0, conFlota = 0;
        foreach (var empresa in empresas)
        {
            try
            {
                var r = await VerificarEmpresaAsync(opciones, runt, empresa, programacion, ct).ConfigureAwait(false);
                conFlota++;
                placas += r.Placas;
                ok += r.Ok;
                sinDatos += r.SinDatos;
                errores += r.Errores;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errores++;
                FalloEmpresa(log, ex);
            }
        }

        var resumen = new ResumenNocturno(conFlota, placas, ok, sinDatos, errores);
        var fin = reloj.GetUtcNow();
        var json = System.Text.Json.JsonSerializer.Serialize(resumen);
        await general.Database.ExecuteSqlAsync($"UPDATE flotas.verificacion_programada SET ultimo_fin = {fin}, ultimo_resumen = {json} WHERE id = 1", ct).ConfigureAwait(false);
        Corrida(log, resumen.Empresas, resumen.Placas, resumen.Errores);
        return resumen;
    }

    private async Task<ResumenNocturno> VerificarEmpresaAsync(DbContextOptions<FlotasDb> opciones, IFuenteRunt runt, Guid empresa, ProgramacionVerificacion programacion, CancellationToken ct)
    {
        await using var db = new FlotasDb(opciones, new EmpresaDelProceso(empresa));
        var nits = await ConfiguracionNitsEndpoints.ObtenerNitsActivosAsync(db, ct).ConfigureAwait(false);
        var ahora = reloj.GetUtcNow();
        var hoy = DateOnly.FromDateTime(ZonaBogota.Local(ahora));
        var candidatos = await db.Vehiculos.AsNoTracking()
            .OrderBy(v => v.DocumentosAt == null ? 0 : 1).ThenBy(v => v.DocumentosAt).ThenBy(v => v.Placa)
            .Select(v => new { v.Placa, v.DocumentosAt, v.SoatVence, v.RtmVence })
            .ToListAsync(ct).ConfigureAwait(false);
        var tecnicos = await FlotaEndpoints.CargarTecnicosRuntAsync(db, candidatos.Select(c => c.Placa).ToList(), ct).ConfigureAwait(false);
        var orden = candidatos
            .Where(v =>
            {
                var tec = tecnicos.GetValueOrDefault(v.Placa);
                var rtmExenta = v.RtmVence is null && !PoliticaFrecuenciaConsultas.DebeConsultarRtm(v.RtmVence, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo, hoy);
                if (rtmExenta && v.SoatVence is { } soat && soat > hoy.AddDays(Vencimientos.AvisoDias) && v.DocumentosAt is not null)
                    return false;
                return PoliticaFrecuenciaConsultas.DebeConsultarRunt(v.DocumentosAt, v.SoatVence, v.RtmVence, hoy, ahora);
            })
            .Select(v => v.Placa)
            .ToList();
        int ok = 0, sinDatos = 0, errores = 0;
        var primero = true;
        foreach (var lote in orden.Chunk(programacion.Lote))
        {
            if (!primero && programacion.PausaSegundos > 0)
                await Task.Delay(TimeSpan.FromSeconds(programacion.PausaSegundos), reloj, ct).ConfigureAwait(false);
            primero = false;
            var vehiculos = await db.Vehiculos.Where(v => lote.Contains(v.Placa)).ToDictionaryAsync(v => v.Placa, StringComparer.Ordinal, ct).ConfigureAwait(false);
            var r = await ServicioVerificacion.VerificarAsync(runt, lote, vehiculos, reloj.GetUtcNow(), ct, nits, db, empresa, Actor).ConfigureAwait(false);
            ok += r.Ok;
            sinDatos += r.SinDatos;
            errores += r.Errores;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        Auditoria.Registrar(db, empresa, Actor, "flota.verificada_nocturna", new { placas = orden.Count, ok, sinDatos, errores }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new ResumenNocturno(1, orden.Count, ok, sinDatos, errores);
    }

    [LoggerMessage(EventId = 138010, Level = LogLevel.Error, Message = "Falló un ciclo de la verificación nocturna de SOAT y técnico-mecánica")]
    private static partial void FalloCiclo(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 138011, Level = LogLevel.Error, Message = "Falló la verificación nocturna de una empresa; sigue con las demás")]
    private static partial void FalloEmpresa(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 138012, Level = LogLevel.Information, Message = "Verificación nocturna terminada: {Empresas} empresas, {Placas} placas, {Errores} errores")]
    private static partial void Corrida(ILogger logger, int empresas, int placas, int errores);
}

/// <summary>Empresa fija del proceso en segundo plano: sin petición no hay token; el worker elige la empresa de cada lote (null = sin empresa, el filtro no deja ver nada).</summary>
internal sealed class EmpresaDelProceso(Guid? empresa) : IPlatformTenantAccessor
{
    public PlatformTenantContext Current { get; } = new(empresa, IsSuperAdmin: false, IsService: true);
}

internal static class RegistroVerificacionNocturna
{
    /// <summary>Registra el trabajador (a menos que <see cref="TrabajadorVerificacionNocturna.ClaveTrabajador"/> sea false). La programación nace apagada.</summary>
    public static IServiceCollection AddVerificacionNocturna(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.GetValue(TrabajadorVerificacionNocturna.ClaveTrabajador, true))
            services.AddHostedService<TrabajadorVerificacionNocturna>();
        return services;
    }
}

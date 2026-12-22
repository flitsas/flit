using System.Text.Json;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Alertas;

/// <summary>
/// Envío automático del Informe Mensual de Pendientes el día 7 de cada mes (§2.12 y §3.9 de mejoras.md).
/// Usa PlantillaCorreoInstitucional y registra claim mensual en flotas.auditoria para evitar envíos duplicados entre réplicas.
/// </summary>
internal sealed partial class TrabajadorInformeMensualDia7(
    IServiceProvider servicios,
    TimeProvider reloj,
    ILogger<TrabajadorInformeMensualDia7> log) : BackgroundService
{
    public const string AccionClaim = "flota.informe_mensual_dia7";
    public const int DiaEnvio = 7;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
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
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Apagado del servicio
        }
    }

    internal async Task<int> EjecutarSiTocaAsync(CancellationToken ct)
    {
        var local = ZonaBogota.Local(reloj.GetUtcNow());
        if (local.Day != DiaEnvio || local.Hour < 7)
            return 0;

        var mesClave = $"{local:yyyy-MM}";
        var hoy = DateOnly.FromDateTime(local);
        await using var scope = servicios.CreateAsyncScope();
        var cfg = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var opciones = scope.ServiceProvider.GetRequiredService<DbContextOptions<FlotasDb>>();
        var urlBase = cfg[TrabajadorAlertasVencimientos.ClaveUrlFrontend] ?? "https://flotas.flitsas.com";

        await using var general = new FlotasDb(opciones, new EmpresaDelProceso(null));
        var empresasAlertas = await general.Database.SqlQuery<Guid>(
            $"SELECT tenant_id AS \"Value\" FROM flotas.alertas_vencimientos WHERE habilitada AND cardinality(correos) > 0").ToListAsync(ct).ConfigureAwait(false);
        var empresasDia7 = await general.Database.SqlQuery<Guid>(
            $"SELECT DISTINCT tenant_id AS \"Value\" FROM flotas.auditoria WHERE accion = {AlertasEndpoints.AccionConfigDia7}").ToListAsync(ct).ConfigureAwait(false);
        var empresas = empresasAlertas.Union(empresasDia7).Distinct().ToList();

        var enviadas = 0;
        foreach (var empresa in empresas)
        {
            try
            {
                await using var db = new FlotasDb(opciones, new EmpresaDelProceso(empresa));
                var yaEnviado = await db.Auditoria.AsNoTracking()
                    .AnyAsync(a => a.Accion == AccionClaim && a.Detalle.Contains(mesClave), ct).ConfigureAwait(false);
                if (yaEnviado) continue;

                var (cfgDia7, _) = await AlertasEndpoints.LeerInformeDia7Async(db, ct).ConfigureAwait(false);
                var alerta = await db.Alertas.AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
                var activa = cfgDia7?.Habilitada ?? (alerta?.Habilitada ?? false);
                var destinatarios = cfgDia7?.Correos ?? alerta?.Correos ?? [];
                if (!activa || destinatarios.Length == 0) continue;
                var vehiculos = await db.Vehiculos.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
                var pilares = scope.ServiceProvider.GetRequiredService<ServicioPilares>();
                var datosPilares = pilares.Habilitado && vehiculos.Count > 0
                    ? await pilares.ParaFlotaAsync(empresa, vehiculos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false)
                    : null;

                var filasCorreo = new List<FilaPendienteCorreo>();
                decimal deudaTotal = 0m;
                int bloqueados = 0, alDia = 0;

                foreach (var v in vehiculos)
                {
                    var soat = Vencimientos.Estado(v.SoatVence, hoy);
                    var rtm = Vencimientos.Estado(v.RtmVence, hoy);
                    var pl = datosPilares?.GetValueOrDefault(v.Placa);
                    var tieneBloqueo = soat.Clave == ClaveVencimiento.Vencido || rtm.Clave == ClaveVencimiento.Vencido;

                    if (soat.Clave is ClaveVencimiento.Vencido or ClaveVencimiento.PorVencer)
                        filasCorreo.Add(new("SOAT", v.Placa, soat.Clave == ClaveVencimiento.Vencido ? "Vencido" : "Por vencer", $"Vence {v.SoatVence:yyyy-MM-dd}", soat.Dias < 0 ? Math.Abs(soat.Dias.Value) : 0, null, v.DocumentosAt?.ToString("yyyy-MM-dd")));
                    if (rtm.Clave is ClaveVencimiento.Vencido or ClaveVencimiento.PorVencer)
                        filasCorreo.Add(new("RTM", v.Placa, rtm.Clave == ClaveVencimiento.Vencido ? "Vencida" : "Por vencer", $"Vence {v.RtmVence:yyyy-MM-dd}", rtm.Dias < 0 ? Math.Abs(rtm.Dias.Value) : 0, null, v.DocumentosAt?.ToString("yyyy-MM-dd")));
                    if (pl is not null && pl.Comparendos.Estado == EstadoPilar.Ok && pl.Comparendos.Pendientes > 0)
                    {
                        deudaTotal += pl.Comparendos.Valor;
                        if (pl.Comparendos.Coactivo > 0) tieneBloqueo = true;
                        filasCorreo.Add(new("Multas", v.Placa, pl.Comparendos.Coactivo > 0 ? "Coactivo" : "Pendiente", $"{pl.Comparendos.Pendientes} comparendos", null, pl.Comparendos.Valor, null));
                    }

                    if (pl is not null && (pl.Impuesto.ConDeuda || pl.Impuesto.Situacion == "COACTIVO"))
                    {
                        deudaTotal += pl.Impuesto.Total ?? 0m;
                        if (pl.Impuesto.Situacion == "COACTIVO") tieneBloqueo = true;
                        filasCorreo.Add(new("Impuestos", v.Placa, pl.Impuesto.Situacion ?? "En mora", "Obligación tributaria pendiente", null, pl.Impuesto.Total, null));
                    }

                    if (tieneBloqueo) bloqueados++;
                    else if (soat.Clave == ClaveVencimiento.Vigente && rtm.Clave == ClaveVencimiento.Vigente) alDia++;
                }

                var assetsBaseUrl = cfg["Notifications:EmailAssets:BaseUrl"];
                var html = PlantillaCorreoInstitucional.Renderizar(
                    new ResumenCorreoInstitucional("Flota Empresarial", hoy, vehiculos.Count, alDia, bloqueados, deudaTotal, urlBase, assetsBaseUrl),
                    filasCorreo);

                var outboxDb = scope.ServiceProvider.GetRequiredService<FlotasDb>();
                var outbox = scope.ServiceProvider.GetRequiredService<IPlatformOutbox>();
                await outboxDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    outboxDb.ChangeTracker.Clear();
                    await using var tx = await outboxDb.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                    foreach (var correo in destinatarios)
                    {
                        outbox.EnqueueJob(ResumenVencimientos.TipoTrabajo, 1, empresa, new
                        {
                            plantilla = ResumenVencimientos.Plantilla,
                            canal = ResumenVencimientos.Canal,
                            destinatario = new { email = correo, nombre = correo },
                            asunto = $"FLIT Flotas · Informe mensual de pendientes ({mesClave})",
                            html,
                        });
                    }

                    await outboxDb.SaveChangesAsync(ct).ConfigureAwait(false);
                    await tx.CommitAsync(ct).ConfigureAwait(false);
                }).ConfigureAwait(false);

                db.Auditoria.Add(new AuditoriaFlota
                {
                    TenantId = empresa,
                    UsuarioId = Guid.Empty,
                    Accion = AccionClaim,
                    Detalle = JsonSerializer.Serialize(new { mes = mesClave, destinatarios = destinatarios.Length, pendientes = filasCorreo.Count }),
                    Fecha = reloj.GetUtcNow(),
                });
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                enviadas++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FalloEmpresa(log, ex);
            }
        }

        return enviadas;
    }

    [LoggerMessage(EventId = 138030, Level = LogLevel.Error, Message = "Falló el ciclo del informe mensual día 7")]
    private static partial void FalloCiclo(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 138031, Level = LogLevel.Warning, Message = "Falló el envío del informe mensual día 7 para una empresa")]
    private static partial void FalloEmpresa(ILogger logger, Exception ex);
}

using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Alertas;

/// <summary>
/// Resumen diario de vencimientos (F5, ADR-0059): cada ciclo busca las empresas con alertas encendidas que hoy (Bogotá, desde <see cref="ClaveHora"/>) no
/// recibieron su resumen, y por cada una reclama el día con un <c>UPDATE</c> condicionado y deja un trabajo <c>notificaciones.email.send</c> por correo, todo
/// en una misma transacción (si algo falla, ni se marca el día ni se encola). Si no hay nada vencido ni por vencer, el día se marca y no se manda correo.
/// Los registros no llevan placas ni correos.
/// </summary>
internal sealed partial class TrabajadorAlertasVencimientos(IServiceProvider servicios, TimeProvider reloj, ILogger<TrabajadorAlertasVencimientos> log) : BackgroundService
{
    public const string ClaveTrabajador = "Flotas:Alertas:Trabajador";
    public const string ClaveHora = "Flotas:Alertas:HoraBogota";
    public const string ClaveUrlFrontend = "Flotas:Alertas:UrlFrontend";
    public const string ClaveSondeoSegundos = "Flotas:Alertas:SondeoSegundos";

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
                    await EnviarPendientesAsync(stoppingToken).ConfigureAwait(false);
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

    /// <summary>Una vuelta del ciclo; devuelve cuántas empresas recibieron su resumen (con correos encolados).</summary>
    internal async Task<int> EnviarPendientesAsync(CancellationToken ct)
    {
        await using var scope = servicios.CreateAsyncScope();
        var configuracion = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var local = ZonaBogota.Local(reloj.GetUtcNow());
        if (local.Hour < Math.Clamp(configuracion.GetValue(ClaveHora, 7), 0, 23))
            return 0;
        var hoy = DateOnly.FromDateTime(local);
        var opciones = scope.ServiceProvider.GetRequiredService<DbContextOptions<FlotasDb>>();
        await using var general = new FlotasDb(opciones, new EmpresaDelProceso(null));
        var empresas = await general.Database.SqlQuery<Guid>(
            $"SELECT tenant_id AS \"Value\" FROM flotas.alertas_vencimientos WHERE habilitada AND cardinality(correos) > 0 AND (ultimo_envio IS NULL OR ultimo_envio < {hoy})").ToListAsync(ct).ConfigureAwait(false);
        var enviadas = 0;
        foreach (var empresa in empresas)
        {
            try
            {
                if (await EnviarAsync(scope.ServiceProvider, opciones, empresa, hoy, configuracion[ClaveUrlFrontend], ct).ConfigureAwait(false))
                    enviadas++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FalloEmpresa(log, ex);
            }
        }

        return enviadas;
    }

    private async Task<bool> EnviarAsync(IServiceProvider proveedor, DbContextOptions<FlotasDb> opciones, Guid empresa, DateOnly hoy, string? url, CancellationToken ct)
    {
        await using var propia = new FlotasDb(opciones, new EmpresaDelProceso(empresa));
        var config = await propia.Alertas.AsNoTracking().Select(a => new { a.Correos, a.Frentes }).SingleAsync(ct).ConfigureAwait(false);
        var correos = config.Correos;
        var vehiculos = await propia.Vehiculos.AsNoTracking().Select(v => new ResumenVencimientos.Fila(v.Placa, v.SoatVence, v.RtmVence)).ToListAsync(ct).ConfigureAwait(false);
        var html = ResumenVencimientos.Html(vehiculos, hoy, url);

        // Bandeja web: avisos de los frentes elegidos. Los de comparendos e impuesto salen de los pilares (apagados por defecto), ya resueltos antes de abrir la transacción.
        var avisos = new List<GeneradorDeAvisos.Nuevo>(GeneradorDeAvisos.Documentos(vehiculos.Select(v => (v.Placa, v.Soat, v.Rtm)), hoy, config.Frentes));
        var pilares = proveedor.GetRequiredService<Flit.Flotas.Api.Modulos.Pilares.ServicioPilares>();
        if (pilares.Habilitado && vehiculos.Count > 0 && (config.Frentes.Contains(FrentesAlerta.Comparendos) || config.Frentes.Contains(FrentesAlerta.Impuesto)))
        {
            var datos = await pilares.ParaFlotaAsync(empresa, vehiculos.Take(pilares.TopeExposicion).Select(v => v.Placa).ToList(), ct).ConfigureAwait(false);
            avisos.AddRange(GeneradorDeAvisos.DePilares(datos, config.Frentes, hoy));
        }

        // El claim y el encolado van juntos en la base del outbox (la del proveedor): atómicos.
        var db = proveedor.GetRequiredService<FlotasDb>();
        var outbox = proveedor.GetRequiredService<IPlatformOutbox>();
        // La estrategia de reintentos de EF exige que la transacción corra dentro de ella; al reintentar se descarta lo ya encolado en el contexto.
        var reclamadaYEncolada = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var reclamada = await db.Database.ExecuteSqlAsync(
                $"UPDATE flotas.alertas_vencimientos SET ultimo_envio = {hoy} WHERE tenant_id = {empresa} AND habilitada AND (ultimo_envio IS NULL OR ultimo_envio < {hoy})", ct).ConfigureAwait(false);
            if (reclamada == 0)
                return false;
            var ahora = reloj.GetUtcNow();
            var conWebhook = await db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM flotas.webhook_empresa WHERE tenant_id = {empresa} AND habilitado").AnyAsync(ct).ConfigureAwait(false);
            foreach (var a in avisos.Take(GeneradorDeAvisos.MaximoPorCiclo))
            {
                var id = Guid.NewGuid();
                var nuevo = await db.Database.ExecuteSqlAsync(
                    $"INSERT INTO flotas.avisos (id, tenant_id, frente, placa, severidad, titulo, huella, creado_en) VALUES ({id}, {empresa}, {a.Frente}, {a.Placa}, {a.Severidad}, {a.Titulo}, {a.Huella}, {ahora}) ON CONFLICT (tenant_id, huella) DO NOTHING", ct).ConfigureAwait(false);
                if (nuevo > 0 && conWebhook)
                {
                    var cuerpo = Webhooks.ReglasWebhook.CuerpoDeAviso(id, a.Frente, a.Placa, a.Severidad, a.Titulo, ahora);
                    await db.Database.ExecuteSqlAsync(
                        $"INSERT INTO flotas.webhook_entrega (id, tenant_id, aviso_id, cuerpo, estado, intentos, proximo_intento, creado_en) VALUES ({Guid.NewGuid()}, {empresa}, {id}, {cuerpo}, 'pendiente', 0, {ahora}, {ahora})", ct).ConfigureAwait(false);
                }
            }

            if (html is not null)
            {
                foreach (var correo in correos)
                {
                    outbox.EnqueueJob(ResumenVencimientos.TipoTrabajo, 1, empresa, new
                    {
                        plantilla = ResumenVencimientos.Plantilla,
                        canal = ResumenVencimientos.Canal,
                        destinatario = new { email = correo, nombre = correo },
                        asunto = ResumenVencimientos.Asunto,
                        html,
                    });
                }
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        if (!reclamadaYEncolada)
            return false;
        Enviado(log, html is null ? 0 : correos.Length);
        return html is not null;
    }

    [LoggerMessage(EventId = 138020, Level = LogLevel.Error, Message = "Falló un ciclo de las alertas de vencimientos")]
    private static partial void FalloCiclo(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 138021, Level = LogLevel.Error, Message = "Falló el resumen de vencimientos de una empresa; sigue con las demás")]
    private static partial void FalloEmpresa(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 138022, Level = LogLevel.Information, Message = "Resumen de vencimientos: {Correos} correos encolados")]
    private static partial void Enviado(ILogger logger, int correos);
}

internal static class RegistroAlertas
{
    public static IServiceCollection AddAlertasVencimientos(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.GetValue(TrabajadorAlertasVencimientos.ClaveTrabajador, true))
            services.AddHostedService<TrabajadorAlertasVencimientos>();
        return services;
    }
}

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Persistence;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Alertas;

/// <summary>
/// Avisos de recibos por vencer (HU #14959 G5; plan D.5 mejora 1): con las obligaciones ABIERTAS cuya fecha límite cae dentro de la
/// ventana de la compañía (D5; sin <c>dueDate</c> no entran), un aviso al día en la campana («12 placas con recibo por vencer · $14,2 M»,
/// sin lote) y un resumen semanal por la outbox de <c>flit.notificaciones</c> a los correos de aviso de la compañía. Sin placas ni PII
/// en el correo: solo conteos y montos por departamento. Usa el contexto del scope con la compañía fijada (un scope por compañía).
/// </summary>
/// <example>
/// <code>
/// await avisos.EmitirAsync(empresa, reloj.GetUtcNow(), ct);
/// </code>
/// </example>
public sealed partial class AvisosRecibosPorVencer(ImpuestosDb db, Plataforma.EmpresaDelTrabajo empresaDelTrabajo, IPlatformOutbox outbox, ILogger<AvisosRecibosPorVencer> log)
{
    public const string TipoNotificacion = "RECIBOS_POR_VENCER";
    public const string Plantilla = "impuestos.recibos.por_vencer";
    public const string Asunto = "Impuestos: recibos por vencer de la semana";

    private static readonly HtmlEncoder Codificador = HtmlEncoder.Create(UnicodeRanges.All);

    public async Task EmitirAsync(Guid empresa, DateTimeOffset ahora, CancellationToken ct)
    {
        // La outbox va en el contexto del scope: el aviso y los correos se guardan juntos.
        empresaDelTrabajo.Fijar(empresa);
        var grupos = await ServicioAlertas.CalcularAsync(db, empresa, ahora, ct, ServicioAlertas.ReciboPorVencer).ConfigureAwait(false);
        if (grupos.Count == 0)
            return;
        var config = await db.Set<ConfiguracionEmpresa>().SingleOrDefaultAsync(c => c.TenantId == empresa, ct).ConfigureAwait(false);
        if (config is null)
            return;
        var placas = grupos.Sum(g => g.Conteo);
        var monto = grupos.Any(g => g.Monto is not null) ? grupos.Sum(g => g.Monto ?? 0m) : (decimal?)null;
        var hoy = RangoDias.DiaDe(ahora);
        var correos = 0;
        if (config.AvisoRecibosUltimoEn is not { } ultimo || RangoDias.DiaDe(ultimo) < hoy)
        {
            db.Add(new Notificacion
            {
                TenantId = empresa, Tipo = TipoNotificacion, CreadaEn = ahora, Texto = ServicioAlertas.TextoRecibos(placas, monto, null),
                Referencia = JsonSerializer.Serialize(new
                {
                    ventanaDias = config.VentanaReciboPorVencerDias, placas, monto,
                    departamentos = grupos.Where(g => g.Codigo is not null).Select(g => g.Codigo).ToArray(),
                }),
            });
            config.AvisoRecibosUltimoEn = ahora;
        }

        if (config.CorreosAviso.Length > 0 && (config.ResumenSemanalUltimoEn is not { } semanal || ahora - semanal >= TimeSpan.FromDays(7)))
        {
            var html = Html(grupos, placas, monto, config.VentanaReciboPorVencerDias);
            foreach (var correo in config.CorreosAviso.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                outbox.EnqueueJob(Avisos.AvisoLoteTerminado.TipoTrabajo, 1, empresa, new
                {
                    plantilla = Plantilla, canal = Avisos.AvisoLoteTerminado.Canal, destinatario = new { email = correo, nombre = correo }, asunto = Asunto, html,
                });
                correos++;
            }

            config.ResumenSemanalUltimoEn = ahora;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        Emitido(log, empresa, placas, correos);
    }

    /// <summary>Resumen por departamento: placas, total a desembolsar y días hasta la primera fecha límite (sin placas).</summary>
    public static string Html(IReadOnlyList<AlertaDto> grupos, int placas, decimal? monto, int ventana)
    {
        ArgumentNullException.ThrowIfNull(grupos);
        static string E(string v) => Codificador.Encode(v);
        var html = $"<p>{E(ServicioAlertas.TextoRecibos(placas, monto, null))} en los próximos {ventana.ToString(CultureInfo.InvariantCulture)} días.</p><ul>";
        foreach (var g in grupos)
        {
            var depto = g.Departamento?.Nombre ?? "Sin departamento";
            var dias = g.DiasMinimos is { } d ? $" (el primero vence en {d.ToString(CultureInfo.InvariantCulture)} días)" : string.Empty;
            html += $"<li>{E(depto)}: {E(ServicioAlertas.TextoRecibos(g.Conteo, g.Monto, null))}{E(dias)}</li>";
        }

        return html + "</ul>";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "G5: la compañía {Empresa} tiene {Placas} placas con recibo por vencer; {Correos} correos encolados.")]
    private static partial void Emitido(ILogger logger, Guid empresa, int placas, int correos);
}

/// <summary>Cada hora recorre las compañías con configuración y emite <see cref="AvisosRecibosPorVencer"/> y corre <see cref="ReliquidacionProgramada"/> (G7).</summary>
internal sealed partial class TrabajadorAvisosFlota(IServiceScopeFactory scopes, TimeProvider reloj, ILogger<TrabajadorAvisosFlota> log) : BackgroundService
{
    public const string ActivoKey = "Impuestos:Alertas:TrabajadorActivo";

    private static readonly TimeSpan Intervalo = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RondaAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fallo(log, ex.GetType().Name);
            }

            await Task.Delay(Intervalo, reloj, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task RondaAsync(CancellationToken ct)
    {
        List<Guid> empresas;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var global = scope.ServiceProvider.GetRequiredService<ImpuestosDb>();
            empresas = await global.Database.SqlQuery<Guid>($"SELECT tenant_id AS \"Value\" FROM impuestos.configuracion_empresa").ToListAsync(ct).ConfigureAwait(false);
        }

        foreach (var empresa in empresas)
        {
            await using var scope = scopes.CreateAsyncScope();
            var ahora = reloj.GetUtcNow();
            await scope.ServiceProvider.GetRequiredService<AvisosRecibosPorVencer>().EmitirAsync(empresa, ahora, ct).ConfigureAwait(false);
            await scope.ServiceProvider.GetRequiredService<ReliquidacionProgramada>().EjecutarAsync(empresa, ahora, ct).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trabajador de avisos de flota: la ronda falló ({Tipo}); se reintenta en una hora.")]
    private static partial void Fallo(ILogger logger, string tipo);
}

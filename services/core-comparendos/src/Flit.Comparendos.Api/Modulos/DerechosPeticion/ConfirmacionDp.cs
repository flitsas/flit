using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>Confirma tras tres consultas programadas completas de una misma clave; el trabajo diario recupera cierres pendientes.</summary>
public sealed partial class ConfirmacionDp(ComparendosDb db, Timeline timeline, Reloj reloj, ILogger<ConfirmacionDp> logger) : IEjecutorTrabajo
{
    public const int ConsultasMinimas = 3;
    public const string MotivoConfirmacion = "Tercera consulta completa y exitosa de la frecuencia de la compañía";

    public bool Atiende(TipoTrabajo tipo) => tipo == TipoTrabajo.ConfirmacionDp;

    public async Task EjecutarAsync(SolicitudTrabajo solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var r = await ConfirmarAsync(solicitud.TenantId, ct).ConfigureAwait(false);
        LogResumen(logger, r.Confirmados, r.Revertidos, r.EnEspera);
        await db.TrabajosProgramados.Where(t => t.Tipo == TipoTrabajo.ConfirmacionDp)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UltimoResultado, ResultadoCiclo.Exitoso), CancellationToken.None).ConfigureAwait(false);
    }

    public sealed record Resultado(int Confirmados, int Revertidos, int EnEspera);

    /// <summary>Ciclos programados, completos y exitosos de una clave (canal + identificación o placa + municipio).</summary>
    public sealed record Evidencia(CanalIngesta Canal, int Cantidad);

    /// <summary>
    /// Por cada clave que traía el comparendo, cuántas consultas suman para confirmarlo desde <paramref name="desde"/>. Lo
    /// usan el confirmador y el detalle: el «2 de 3» de la pantalla sale de la misma cuenta que decide.
    /// </summary>
    public static async Task<IReadOnlyList<Evidencia>> ConsultasQueCuentanAsync(ComparendosDb db, Guid comparendoId, Guid tenantId, DateTimeOffset desde, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        // El resultado del ciclo completo puede ser parcial por OTRA clave. Exitoso en el log garantiza todas sus variantes.
        var claves = await (from l in db.LogMigracion.AsNoTracking()
                            join ciclo in db.CiclosIngesta.AsNoTracking() on l.CicloId equals ciclo.Id
                            where l.TenantId == tenantId && l.Resultado == ResultadoCiclo.Exitoso
                                // Frente 5: ni la consulta de referencia tras cambiar de proveedor, ni una con cobertura o
                                // desaparición masiva sin revisar, prueban que el comparendo ya no exista.
                                && !l.ConsultaDeReferenciaProveedor
                                && l.CoberturaProveedor != CoberturaCambioProveedor.Pendiente
                                && !l.DesaparicionMasivaPendiente
                                && (l.RevisionProveedor == null || l.CoberturaProveedor != null)
                                && l.FinEn != null && l.FinEn >= desde
                                && ciclo.Disparo == Disparo.Programado && ciclo.FinEn != null
                                && ciclo.FinEn >= desde && ciclo.Resultado != ResultadoCiclo.EnCurso
                                && db.ComparendoFuentes.Any(f => f.ComparendoId == comparendoId && f.TenantId == tenantId
                                    && f.Canal == l.Canal && f.IdentificacionMonitoreadaId == l.IdentificacionMonitoreadaId
                                    && f.PlacaMonitoreadaId == l.PlacaMonitoreadaId && f.MunicipioCodigo == l.MunicipioCodigo
                                    // HU #15206: solo consultas en que la clave NO lo trajo, desde que dejó de aparecer
                                    // (incluida la que lo detectó: misma marca de tiempo, por eso >=).
                                    && !f.Presente && f.AusenteDesde != null && l.FinEn >= f.AusenteDesde
                                    && (l.CoberturaProveedor != CoberturaCambioProveedor.SoloRevisionActual
                                        || l.RevisionProveedor == null || l.RevisionProveedor == f.RevisionProveedor))
                            group l by new { l.Canal, l.IdentificacionMonitoreadaId, l.PlacaMonitoreadaId, l.MunicipioCodigo } into g
                            select new { g.Key.Canal, Cantidad = g.Select(l => l.CicloId).Distinct().Count() })
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. claves.Select(x => new Evidencia(x.Canal, x.Cantidad))];
    }

    /// <summary>Una corrida (todas las empresas o una), con transición y evento atómicos por DP.</summary>
    public async Task<Resultado> ConfirmarAsync(Guid? tenantId, CancellationToken ct)
    {
        var candidatos = await db.DerechosPeticion.AsNoTracking()
            .Where(d => d.Estado == EstadoDp.Respondido && d.RespuestaSentido == SentidoRespuestaOt.FavorablePorConfirmar
                && d.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion && d.RespuestaRegistradaEn != null
                && (tenantId == null || d.TenantId == tenantId))
            .Select(d => new { d.Id, d.ComparendoId, d.TenantId }).ToListAsync(ct).ConfigureAwait(false);
        int confirmados = 0, revertidos = 0, enEspera = 0;
        foreach (var candidato in candidatos)
        {
            Resultado resultado;
            try
            {
            resultado = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                // Mismo orden de candados que la confirmación manual. Revalidar después de adquirirlos evita eventos dobles.
                var reclamado = await db.Database.SqlQuery<Guid>($"""
                    SELECT c.id AS "Value" FROM comparendos.comparendo c
                    JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id
                    WHERE c.id = {candidato.ComparendoId} AND c.tenant_id = {candidato.TenantId} AND d.id = {candidato.Id}
                    FOR UPDATE OF c, d SKIP LOCKED
                    """).ToListAsync(ct).ConfigureAwait(false);
                if (reclamado.Count == 0)
                    return new Resultado(0, 0, 0);
                var c = await db.Comparendos.SingleAsync(c => c.Id == candidato.ComparendoId, ct).ConfigureAwait(false);
                var dp = await db.DerechosPeticion.SingleAsync(d => d.Id == candidato.Id, ct).ConfigureAwait(false);
                if (!RespuestaAutomaticaDp.EsAutomatica(dp) || dp.RespuestaSentido != SentidoRespuestaOt.FavorablePorConfirmar
                    || dp.RespuestaRegistradaEn is null)
                    return new Resultado(0, 0, 0);
                Resultado r;
                if (c.Pagado || await db.Pagos.AnyAsync(p => p.ComparendoId == c.Id, ct).ConfigureAwait(false))
                {
                    RespuestaAutomaticaDp.Revertir(c, dp, TipoEventoTimeline.DpRevertidoPago, Actor.Sistema, timeline);
                    r = new Resultado(0, 1, 0);
                }
                else if (c.EstadoCambioContraventor == EstadoCambioContraventor.AceptadoOt)
                {
                    RespuestaAutomaticaDp.Revertir(c, dp, TipoEventoTimeline.DpRevertidoTraslado, Actor.Sistema, timeline);
                    r = new Resultado(0, 1, 0);
                }
                else
                {
                    var fotos = await db.ComparendoFuentes.AsNoTracking().Where(f => f.ComparendoId == c.Id && f.TenantId == c.TenantId)
                        .ToListAsync(ct).ConfigureAwait(false);
                    if (fotos.Any(f => f.Presente) || RespuestaAutomaticaDp.EnCobroCoactivo(c) || RespuestaAutomaticaDp.HayPagoEnCurso(c))
                        return new Resultado(0, 0, 1);
                    var evidencia = await ConsultasQueCuentanAsync(db, c.Id, c.TenantId, dp.RespuestaRegistradaEn.Value, ct).ConfigureAwait(false);
                    if (!evidencia.Any(e => e.Cantidad >= ConsultasMinimas))
                        return new Resultado(0, 0, 1);
                    RespuestaAutomaticaDp.Confirmar(c, dp, MotivoConfirmacion, Actor.Sistema, reloj.Ahora, timeline);
                    r = new Resultado(1, 0, 0);
                }
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return r;
            }).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Un DP que falla no puede dejar sin confirmar a los demás; queda en el log y se reintenta.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                LogFalloCandidato(logger, candidato.Id, ex);
                continue;
            }
            confirmados += resultado.Confirmados;
            revertidos += resultado.Revertidos;
            enEspera += resultado.EnEspera;
        }
        return new Resultado(confirmados, revertidos, enEspera);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la confirmación del DP {Dp}; se sigue con los demás.")]
    private static partial void LogFalloCandidato(ILogger logger, Guid dp, Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "Confirmación de DP: {Confirmados} confirmados, {Revertidos} revertidos por pago, {EnEspera} siguen por confirmar.")]
    private static partial void LogResumen(ILogger logger, int confirmados, int revertidos, int enEspera);
}

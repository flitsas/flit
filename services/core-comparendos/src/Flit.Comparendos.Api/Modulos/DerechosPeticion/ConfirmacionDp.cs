using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>
/// Frente 2 (HU #15030), trabajo <see cref="TipoTrabajo.ConfirmacionDp"/>: confirma los «favorable por confirmar» que
/// llevan al menos <see cref="DiasMinimos"/> días sin aparecer y tuvieron después una consulta completa (exitosa) de una
/// de sus fuentes sin reaparecer, sin pago (registrado o en curso según la fuente), sin traslado aceptado y sin cobro
/// coactivo. No consulta la fuente: espera al ciclo programado de la empresa (decisión del equipo). Si encuentra un pago,
/// lo revierte como lo haría el registro del pago.
/// </summary>
public sealed partial class ConfirmacionDp(ComparendosDb db, Timeline timeline, Reloj reloj, ILogger<ConfirmacionDp> logger) : IEjecutorTrabajo
{
    public const int DiasMinimos = 3;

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

    /// <summary>Una corrida (todas las empresas o una). Guarda al final.</summary>
    public async Task<Resultado> ConfirmarAsync(Guid? tenantId, CancellationToken ct)
    {
        var ahora = reloj.Ahora;
        var limite = ahora.AddDays(-DiasMinimos);
        var dps = await db.DerechosPeticion
            .Where(d => d.Estado == EstadoDp.Respondido && d.RespuestaSentido == SentidoRespuestaOt.FavorablePorConfirmar
                && d.RespuestaOrigen == OrigenRespuestaOt.AutomaticaDesaparicion && d.RespuestaRegistradaEn != null && d.RespuestaRegistradaEn <= limite
                && (tenantId == null || d.TenantId == tenantId))
            .ToListAsync(ct).ConfigureAwait(false);
        if (dps.Count == 0)
            return new Resultado(0, 0, 0);

        var ids = dps.Select(d => d.ComparendoId).ToList();
        var comparendos = await db.Comparendos.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct).ConfigureAwait(false);
        var pagados = await db.Pagos.Where(p => ids.Contains(p.ComparendoId)).Select(p => p.ComparendoId).ToHashSetAsync(ct).ConfigureAwait(false);
        var fotos = (await db.ComparendoFuentes.AsNoTracking().Where(f => ids.Contains(f.ComparendoId)).ToListAsync(ct).ConfigureAwait(false))
            .ToLookup(f => f.ComparendoId);
        // Una sola consulta (sin N+1): la última consulta completa de cada clave de estas empresas, posterior a la más antigua
        // desaparición. Si el proveedor no tiene presencia previa en esa clave, la evidencia se limita a su revisión.
        var tenants = dps.Select(d => d.TenantId).Distinct().ToList();
        var desde = dps.Min(d => d.RespuestaRegistradaEn!.Value);
        var ultimas = (await db.LogMigracion.AsNoTracking()
                .Where(l => tenants.Contains(l.TenantId) && l.Resultado == ResultadoCiclo.Exitoso && !l.ConsultaDeReferenciaProveedor
                    && l.CoberturaProveedor != CoberturaCambioProveedor.Pendiente
                    && !l.DesaparicionMasivaPendiente
                    && (l.RevisionProveedor == null || l.CoberturaProveedor != null) && l.InicioEn > desde)
                .GroupBy(l => new
                {
                    l.TenantId, l.Canal, l.IdentificacionMonitoreadaId, l.PlacaMonitoreadaId, l.MunicipioCodigo,
                    RevisionRequerida = l.CoberturaProveedor == CoberturaCambioProveedor.SoloRevisionActual ? l.RevisionProveedor : null,
                })
                .Select(g => new { g.Key, Ultima = g.Max(l => l.InicioEn) })
                .ToListAsync(ct).ConfigureAwait(false))
            .ToLookup(x => (x.Key.TenantId, x.Key.Canal, x.Key.IdentificacionMonitoreadaId, x.Key.PlacaMonitoreadaId, x.Key.MunicipioCodigo));

        int confirmados = 0, revertidos = 0, enEspera = 0;
        foreach (var dp in dps)
        {
            var c = comparendos[dp.ComparendoId];
            if (c.Pagado || pagados.Contains(c.Id))
            {
                RespuestaAutomaticaDp.Revertir(c, dp, TipoEventoTimeline.DpRevertidoPago, Actor.Sistema, timeline);
                revertidos++;
                continue;
            }

            if (c.EstadoCambioContraventor == EstadoCambioContraventor.AceptadoOt)
            {
                RespuestaAutomaticaDp.Revertir(c, dp, TipoEventoTimeline.DpRevertidoTraslado, Actor.Sistema, timeline);
                revertidos++;
                continue;
            }

            // Una consulta completa (todas sus variantes respondieron bien, la que marca ausentes) de alguna de las claves que lo
            // traían, iniciada después de que desapareció: siguió sin aparecer en ella.
            var suyas = fotos[c.Id].ToList();
            if (suyas.Any(f => f.Presente) || c.EstadoCambioContraventor == EstadoCambioContraventor.AceptadoOt
                || RespuestaAutomaticaDp.EnCobroCoactivo(c) || RespuestaAutomaticaDp.HayPagoEnCurso(c)
                || !suyas.Any(f => ultimas[(c.TenantId, f.Canal, f.IdentificacionMonitoreadaId, f.PlacaMonitoreadaId, f.MunicipioCodigo)]
                    .Any(u => u.Ultima > dp.RespuestaRegistradaEn!.Value && (u.Key.RevisionRequerida is null || u.Key.RevisionRequerida == f.RevisionProveedor))))
            {
                enEspera++;
                continue;
            }

            var dias = (int)(ahora - dp.RespuestaRegistradaEn!.Value).TotalDays;
            RespuestaAutomaticaDp.Confirmar(c, dp, $"Confirmado por el sistema: lleva {dias} días sin aparecer en la fuente, sin pago ni traslado.", Actor.Sistema, ahora, timeline);
            confirmados++;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new Resultado(confirmados, revertidos, enEspera);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Confirmación de DP: {Confirmados} confirmados, {Revertidos} revertidos por pago, {EnEspera} siguen por confirmar.")]
    private static partial void LogResumen(ILogger logger, int confirmados, int revertidos, int enEspera);
}

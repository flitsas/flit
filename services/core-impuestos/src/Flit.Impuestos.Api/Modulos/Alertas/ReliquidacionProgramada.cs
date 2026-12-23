using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Alertas;

/// <summary>
/// Reliquidación programada después del vencimiento (HU #14959 G7, D17; plan D.5 mejora 2): solo si la compañía la activó
/// (<c>reliquidacion_activa</c>, apagada por defecto) y pasaron sus días de frecuencia desde la última corrida, crea una ejecución
/// <c>LIQUIDAR_AHORA</c> por cada placa con obligaciones ABIERTAS cuya fecha límite del recibo ya pasó (sin <c>dueDate</c> no entra).
/// Acorta el intervalo del pago inferido. Una placa que no se puede liquidar (regla de negocio) se registra y no detiene las demás.
/// </summary>
/// <example>
/// <code>
/// var placas = await reliquidacion.EjecutarAsync(empresa, reloj.GetUtcNow(), ct);
/// </code>
/// </example>
public sealed partial class ReliquidacionProgramada(
    AlmacenCredenciales almacen, CrearLiquidacionIndividual crear, AmbitoDeLaEmpresa ambito, ILogger<ReliquidacionProgramada> log)
{
    /// <summary>Actor de las ejecuciones programadas (no es un usuario).</summary>
    public const string Actor = "Reliquidación programada";

    public async Task<IReadOnlyList<string>> EjecutarAsync(Guid empresa, DateTimeOffset ahora, CancellationToken ct)
    {
        List<string> placas;
        await using (var db = almacen.ContextoDe(empresa))
        {
            var config = await db.Set<ConfiguracionEmpresa>().SingleOrDefaultAsync(c => c.TenantId == empresa, ct).ConfigureAwait(false);
            if (config is not { ReliquidacionActiva: true, ReliquidacionFrecuenciaDias: { } dias }
                || (config.ReliquidacionUltimaEn is { } ultima && ahora - ultima < TimeSpan.FromDays(dias)))
                return [];
            var hoy = RangoDias.DiaDe(ahora);
            placas = await db.Set<ObligacionFiscal>().AsNoTracking()
                .Where(o => o.Estado == EstadosObligacion.Abierta && o.VencimientoRecibo != null && o.VencimientoRecibo < hoy)
                .Join(db.Set<PlacaCompania>(), o => o.PlacaCompaniaId, p => p.Id, (o, p) => p.Placa)
                .Distinct().OrderBy(p => p).ToListAsync(ct).ConfigureAwait(false);
            config.ReliquidacionUltimaEn = ahora;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        if (placas.Count == 0)
            return placas;
        var identificada = await ambito.IdentificarAsync(empresa, ct).ConfigureAwait(false);
        var referencia = new ReferenciaDto(identificada.Id, identificada.Nombre);
        var creadas = new List<string>();
        foreach (var placa in placas)
        {
            try
            {
                await crear.CrearAsync(empresa, placa, Guid.Empty, referencia, ct, Actor, Disparo.LiquidarAhora).ConfigureAwait(false);
                creadas.Add(placa);
            }
            catch (ReglaException ex)
            {
                NoCreada(log, empresa, ex.Codigo);
            }
        }

        Corrida(log, empresa, creadas.Count, placas.Count);
        return creadas;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "G7: la compañía {Empresa} reliquidó {Creadas} de {Placas} placas con el recibo vencido.")]
    private static partial void Corrida(ILogger logger, Guid empresa, int creadas, int placas);

    [LoggerMessage(Level = LogLevel.Warning, Message = "G7: la compañía {Empresa} no pudo reliquidar una placa ({Codigo}).")]
    private static partial void NoCreada(ILogger logger, Guid empresa, string codigo);
}

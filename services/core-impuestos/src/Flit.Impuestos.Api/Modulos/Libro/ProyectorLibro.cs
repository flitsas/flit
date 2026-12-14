using System.Globalization;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>
/// Proyección del libro mayor (HU #14959 E3) dentro de la transacción de quien la llama (<see cref="AplicadorResultado"/> o el
/// <see cref="BackfillLibroMayor"/>): bloquea la placa (<c>FOR UPDATE</c>), descarta una ejecución anterior a la última proyectada o
/// la misma con un <c>attempt</c> no mayor, concilia con <see cref="ConciliadorObligaciones"/> y deja la marca en la placa. No
/// guarda: el llamador hace <c>SaveChanges</c> y el commit.
/// </summary>
/// <example>
/// <code>
/// await ProyectorLibro.ProyectarAsync(db, ProyectorLibro.Observacion(item, intento, resultado, ahora), ct);
/// </code>
/// </example>
public static class ProyectorLibro
{
    public static async Task<bool> ProyectarAsync(ImpuestosDb db, ObservacionLibro obs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(obs);
        if (!obs.Proyectable)
            return false;
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM impuestos.placas_compania WHERE id = {obs.PlacaCompaniaId} AND tenant_id = {obs.TenantId} FOR UPDATE", ct).ConfigureAwait(false);
        var placa = await db.Set<PlacaCompania>().SingleOrDefaultAsync(p => p.Id == obs.PlacaCompaniaId, ct).ConfigureAwait(false);
        if (placa is null)
            return false;
        if (placa.LibroObservadoEn is { } ultima && obs.Instante < ultima)
            return false;
        if (placa.LibroIntentoId == obs.IntentoId && obs.Attempt <= (placa.LibroAttempt ?? 0))
            return false;

        var obligaciones = await db.Set<ObligacionFiscal>().Where(o => o.PlacaCompaniaId == obs.PlacaCompaniaId).ToListAsync(ct).ConfigureAwait(false);
        // Las creadas en esta misma transacción (backfill de varias ejecuciones) aún no están en la base.
        obligaciones.AddRange(db.Set<ObligacionFiscal>().Local.Where(o => o.PlacaCompaniaId == obs.PlacaCompaniaId && !obligaciones.Contains(o)).ToList());
        foreach (var nueva in ConciliadorObligaciones.Conciliar(obligaciones, obs))
            db.Add(nueva);
        placa.LibroIntentoId = obs.IntentoId;
        placa.LibroAttempt = obs.Attempt;
        placa.LibroObservadoEn = obs.Instante;
        return true;
    }

    /// <summary>La observación de un resultado recién aplicado: <c>t</c> = <c>consultedAt</c> o el fin del intento.</summary>
    public static ObservacionLibro? Observacion(LiquidacionItem item, LiquidacionItemIntento intento, ResultadoLeido r, DateTimeOffset terminado)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(intento);
        ArgumentNullException.ThrowIfNull(r);
        if (item.PlacaCompaniaId is not { } placa)
            return null;
        var vigencias = r.Periodos.Select(p => Vigencia(
                p.Periodo, p.Avaluo, p.Impuesto, p.Sancion, p.Intereses, p.Descuentos, p.TotalAPagar, p.Vencimiento, p.NoLiquidable, p.ProcesosFiscales.Count > 0))
            .OfType<VigenciaObservada>().ToList();
        var pago = r.UltimoPago is { Vigencia: { } vp } up ? new UltimoPagoObservado(vp, up.Fecha, up.Monto) : null;
        return new ObservacionLibro(item.TenantId, placa, intento.Id, r.Attempt, r.ConsultadoEn ?? terminado, r.Status, r.ResultadoStatus,
            r.StatusMotivo, item.DepartamentoCodigo ?? r.DepartamentoCodigo, vigencias, pago);
    }

    internal static VigenciaObservada? Vigencia(
        string periodo, decimal? avaluo, decimal? impuesto, decimal? sancion, decimal? intereses, decimal? descuento, decimal? total,
        DateOnly? vencimiento, bool noLiquidable, bool conProcesoFiscal = false) =>
        int.TryParse(periodo, NumberStyles.None, CultureInfo.InvariantCulture, out var anio) && anio is >= 1900 and <= 2100
            ? new VigenciaObservada(anio, avaluo, impuesto, sancion, intereses, descuento, total, vencimiento, noLiquidable, conProcesoFiscal)
            : null;
}

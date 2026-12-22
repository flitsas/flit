using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Un servicio de la compañía en «Mi cupo». <see cref="Saldo"/> es lo que vale en dinero el cupo disponible
/// (<see cref="CuposDisponibles"/> × <see cref="PrecioUnitario"/>); <see cref="SaldoAFavor"/> es el sobrante de recargas que aún
/// no alcanza para un cupo. <see cref="AlcanzaDias"/> = saldo / gasto diario promedio de los últimos 30 días (nulo sin consumo).
/// <see cref="DiasParaVencer"/> es nulo si el periodo ya venció o no tiene fin.
/// </summary>
public sealed record ServicioMiCupo(
    Guid HabilitacionId, string ServicioCodigo, string ServicioNombre, string Estado, decimal Saldo, long CuposDisponibles, long CupoTotal,
    long Consumido, decimal PrecioUnitario, decimal SaldoAFavor, DateOnly PeriodoInicio, DateOnly? PeriodoFin, int? DiasParaVencer, int? AlcanzaDias);

public sealed record MiCupoVista(IReadOnlyList<ServicioMiCupo> Servicios);

public sealed record PaginaRecargas(int Total, int Pagina, int Tamano, IReadOnlyList<FilaRecarga> Filas);

/// <summary>
/// «Mi cupo» (precio, saldo, vencimiento y recargas de la compañía). Solo lo ve quien ve dinero: el Super Admin (que elige la
/// compañía) o el administrador de la compañía. Nunca expone quién registró una recarga ni costo o margen.
/// </summary>
public sealed class MiCupoHandler(
    ICatalogoRepositorio catalogo, IHabilitacionesRepositorio habilitaciones, IConsumosRepositorio consumos, IContadorCupos contador,
    TimeProvider reloj, ILogger<MiCupoHandler> logger)
{
    public const int DiasDeRitmo = 30;
    public const int TamanoPorDefecto = 20;
    public const int TamanoMaximo = 100;

    public async Task<ResultadoOperacion<MiCupoVista>> ObtenerAsync(Alcance quien, Guid? tenantPedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (tenant, falla) = Resolver<MiCupoVista>(quien, tenantPedido);
        if (tenant is null)
            return falla!;

        var ahora = reloj.GetUtcNow();
        // «Hoy» es el día de Colombia: de 7:00 p. m. a medianoche el día UTC ya cambió y el vencimiento saldría un día corrido.
        var hoy = DateOnly.FromDateTime(ahora.ToOffset(ReglasConsulta.ZonaColombia).DateTime);
        var lista = new List<Habilitacion>();
        for (var pagina = 1; ; pagina++)
        {
            // Todas las páginas: ninguna compañía queda recortada en silencio.
            var tramo = await habilitaciones.ListarAsync(tenant, pagina, TamanoMaximo, ct).ConfigureAwait(false);
            lista.AddRange(tramo);
            if (tramo.Count < TamanoMaximo)
                break;
        }

        var servicios = (await catalogo.ObtenerServiciosAsync([.. lista.Select(h => h.ServicioId).Distinct()], ct).ConfigureAwait(false)).ToDictionary(s => s.Id);
        var gastos = await consumos.GastoPorHabilitacionAsync(tenant.Value, ahora.AddDays(-DiasDeRitmo), ct).ConfigureAwait(false);

        var filas = new List<ServicioMiCupo>();
        foreach (var h in lista.OrderBy(h => servicios.TryGetValue(h.ServicioId, out var n) ? n.Nombre : string.Empty, StringComparer.CurrentCulture))
        {
            if (!servicios.TryGetValue(h.ServicioId, out var s))
                continue;
            CupoContador? estado = null;
            try
            {
                estado = await contador.ObtenerAsync(h.TenantId, s.Codigo, ct).ConfigureAwait(false);
            }
            catch (ContadorNoDisponibleException ex)
            {
                IrucLog.ContadorNoLeido(logger, s.Codigo, ex);
            }

            var consumido = estado?.Consumido ?? 0;
            var disponibles = Math.Max(0, h.CupoTotal - consumido);
            var saldo = disponibles * h.PrecioUnitario;
            var calculado = EstadoDeCupo.Calcular(h.Estado == EstadoHabilitacion.Pausada, h.Vigente(hoy), h.CupoTotal, consumido);
            filas.Add(new ServicioMiCupo(
                h.Id, s.Codigo, s.Nombre, calculado.ToString(), saldo, disponibles, h.CupoTotal, consumido, h.PrecioUnitario, h.SaldoAFavor,
                h.PeriodoInicio, h.PeriodoFin, DiasParaVencer(h.PeriodoFin, hoy), AlcanzaDias(saldo, gastos.GetValueOrDefault(h.Id))));
        }

        return ResultadoOperacion<MiCupoVista>.Ok(new MiCupoVista(filas));
    }

    public async Task<ResultadoOperacion<PaginaRecargas>> RecargasAsync(
        Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, int? pagina, int? tamano, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (tenant, falla) = Resolver<PaginaRecargas>(quien, tenantPedido);
        if (tenant is null)
            return falla!;
        var p = pagina ?? 1;
        var t = tamano ?? TamanoPorDefecto;
        if (t < 1 || t > TamanoMaximo)
            return ResultadoOperacion<PaginaRecargas>.Falla(EstadoOperacion.Invalido, "tamano", $"El tamaño de página debe estar entre 1 y {TamanoMaximo}.");
        if (p < 1 || p > int.MaxValue / t)
            return ResultadoOperacion<PaginaRecargas>.Falla(EstadoOperacion.Invalido, "pagina", "La página no es válida.");
        if (desde is { } d && hasta is { } h && d > h)
            return ResultadoOperacion<PaginaRecargas>.Falla(EstadoOperacion.Invalido, "desde", "La fecha inicial no puede ser posterior a la final.");

        var (total, filas) = await habilitaciones.RecargasAsync(
            tenant.Value, desde?.ToUniversalTime(), hasta?.ToUniversalTime(), (p - 1) * t, t, ct).ConfigureAwait(false);
        return ResultadoOperacion<PaginaRecargas>.Ok(new PaginaRecargas(total, p, t, filas));
    }

    internal static int? DiasParaVencer(DateOnly? fin, DateOnly hoy) =>
        fin is { } f && f >= hoy ? f.DayNumber - hoy.DayNumber : null;

    /// <summary>Días que alcanza el saldo al ritmo de gasto de los últimos 30 días; nulo si no hubo gasto.</summary>
    internal static int? AlcanzaDias(decimal saldo, decimal gastoUltimos30Dias)
    {
        if (gastoUltimos30Dias <= 0)
            return null;
        var porDia = gastoUltimos30Dias / DiasDeRitmo;
        return (int)Math.Min(int.MaxValue, decimal.Floor(saldo / porDia));
    }

    private static (Guid? Tenant, ResultadoOperacion<T>? Falla) Resolver<T>(Alcance quien, Guid? pedida)
    {
        var (permitido, tenant) = quien.Resolver(pedida);
        if (!permitido)
            return (null, ResultadoOperacion<T>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía."));
        if (!quien.VeDinero)
            return (null, ResultadoOperacion<T>.Falla(EstadoOperacion.Prohibido, "rol", "Solo el administrador de la compañía puede ver el cupo y las recargas."));
        if (tenant is null || tenant == Guid.Empty)
            return (null, ResultadoOperacion<T>.Falla(EstadoOperacion.Invalido, "tenantId", "Elige la compañía."));
        return (tenant, null);
    }
}

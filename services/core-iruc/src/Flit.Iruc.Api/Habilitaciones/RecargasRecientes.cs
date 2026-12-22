using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>Recargas recientes de las compañías para el Inicio del administrador de FLIT. Sin correos ni quién registró la recarga.</summary>
public sealed record ReporteRecargasRecientes(
    DateTimeOffset GeneradoEn, int Total, bool Truncado, decimal TotalMes, int CantidadMes, IReadOnlyList<RecargaReciente> Recargas);

/// <summary>
/// Las últimas 20 recargas del rango (todas las compañías o la que se pida) y, aparte, cuánto y cuántas se recargaron en el mes
/// calendario actual en hora de Colombia. Solo el Super Admin.
/// </summary>
public sealed class RecargasRecientesHandler(IHabilitacionesRepositorio habilitaciones, TimeProvider reloj)
{
    public const int Tope = 20;

    public async Task<ResultadoOperacion<ReporteRecargasRecientes>> ListarAsync(Alcance quien, Guid? tenantPedido, DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        if (!quien.EsSuperAdmin)
            return ResultadoOperacion<ReporteRecargasRecientes>.Falla(EstadoOperacion.Prohibido, "rol", "Solo el administrador de FLIT puede ver las recargas de todas las compañías.");
        var ahora = reloj.GetUtcNow();
        var (inicio, fin, error) = ReportesHandler.Rango(desde, hasta, ahora);
        if (error is not null)
            return ResultadoOperacion<ReporteRecargasRecientes>.Falla(EstadoOperacion.Invalido, "desde", error);
        var hoy = ahora.ToOffset(ReglasConsulta.ZonaColombia);
        var mesDesde = new DateTimeOffset(hoy.Year, hoy.Month, 1, 0, 0, 0, ReglasConsulta.ZonaColombia).ToUniversalTime();
        var d = await habilitaciones.RecargasRecientesAsync(tenantPedido == Guid.Empty ? null : tenantPedido, inicio, fin, mesDesde, Tope, ct).ConfigureAwait(false);
        return ResultadoOperacion<ReporteRecargasRecientes>.Ok(new ReporteRecargasRecientes(
            ahora, d.Total, d.Total > d.Recargas.Count, d.TotalMes, d.CantidadMes, d.Recargas));
    }
}

using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>Pestaña «Seguimiento diario» de Reportes (épica #15278). Solo SuperAdmin y siempre de una empresa.</summary>
public static class SeguimientoEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/admin/reportes/seguimiento", Seguimiento).RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
    }

    /// <param name="desde">«aaaa-MM-ddTHH:mm» en hora de Colombia. Vacío: las 8:00 a. m. del día hábil anterior.</param>
    /// <param name="hasta">Vacío: hasta ahora.</param>
    private static async Task<IResult> Seguimiento(Guid? empresa, string? desde, DateOnly? hasta, UsuarioActual usuario, ServicioSeguimiento seguimiento, Reloj reloj, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(empresa)!.Value;
        var periodo = await seguimiento.PeriodoAsync(desde, hasta, ct).ConfigureAwait(false);
        var d = await seguimiento.CalcularAsync(tenant, periodo, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            d.Empresa,
            periodo = new { periodo.Desde, periodo.Hasta, periodo.HastaAhora, periodo.DesdeElCorte },
            mensaje = MensajeSeguimiento.Armar(d, reloj.Ahora),
            d.Consultas,
            d.Rondas,
            d.ActivosAlInicio,
            d.Activos,
            d.Entraron,
            d.Salieron,
            d.Descuentos,
            d.EnRevision,
        });
    }
}

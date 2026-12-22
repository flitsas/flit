using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Configuracion;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Verificacion;

public sealed record VerificarRequest(List<string>? Placas);

/// <summary>
/// Verificación de SOAT y técnico-mecánica contra el RUNT (F5, ADR-0102; reemplaza <c>documentosVehiculo</c> y el cron de Kyverum). Consulta
/// a core-consultas (<c>RuntIntempoService</c>) por placa y guarda solo las dos fechas: con resultado <c>ok</c> las actualiza (sin borrar la
/// que el RUNT no trae) y marca el origen <c>plataforma</c>; con <c>sin_datos</c> solo deja el resultado; ante un error no toca nada.
/// </summary>
internal static class VerificacionEndpoints
{
    public const int MaximoPlacas = 100;

    public static void Map(RouteGroupBuilder api) =>
        api.MapPost("/flota/verificar", VerificarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("VerificarDocumentos");

    private static async Task<IResult> VerificarAsync(VerificarRequest cuerpo, FlotasDb db, IFuenteRunt runt, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        if (!runt.Disponible)
            throw new ReglaException("VERIFICACION_NO_DISPONIBLE", "La verificación en el RUNT no está conectada en este ambiente.", StatusCodes.Status409Conflict);
        var pedidas = (cuerpo?.Placas ?? []).Select(p => Placas.Normalizar(p ?? string.Empty)).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (pedidas.Count is 0 or > MaximoPlacas)
            throw new ReglaException("LIMITE_SUPERADO", $"Una verificación admite de 1 a {MaximoPlacas} placas.") { Campo = "placas" };

        var nits = await ConfiguracionNitsEndpoints.ObtenerNitsActivosAsync(db, ct).ConfigureAwait(false);
        var vehiculos = await db.Vehiculos.Where(v => pedidas.Contains(v.Placa)).ToDictionaryAsync(v => v.Placa, StringComparer.Ordinal, ct).ConfigureAwait(false);
        var ahora = reloj.GetUtcNow();
        var (resultados, ok, sinDatos, errores, actualizados) = await ServicioVerificacion.VerificarAsync(runt, pedidas, vehiculos, ahora, ct, nits, db, empresa, actor).ConfigureAwait(false);

        Auditoria.Registrar(db, empresa, actor, "flota.verificada", new { placas = pedidas.Count, ok, sinDatos, errores }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok, sinDatos, errores, actualizados, fueraDeFlota = pedidas.Count - vehiculos.Count, resultados });
    }
}

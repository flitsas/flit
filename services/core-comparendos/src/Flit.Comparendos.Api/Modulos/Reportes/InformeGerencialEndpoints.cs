using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>
/// Informe gerencial en PDF (Epic #14971, Feature #14974). Dueña: S3. Responde 501 hasta que S3 lo implemente; el alcance
/// (empresa, NIT, periodo) se resuelve con <see cref="ReportesEndpoints.AlcanceAsync"/>, igual que el resto de Reportes.
/// </summary>
public static class InformeGerencialEndpoints
{
    public static void Map(RouteGroupBuilder g) =>
        g.MapGet("/informe-gerencial.pdf", () => Results.StatusCode(StatusCodes.Status501NotImplemented)).RequirePermiso(Permisos.ReportesVer);
}

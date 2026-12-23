using Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>
/// Informe gerencial en PDF (Epic #14971, Feature #14974, HU #14984): <c>GET /reportes/informe-gerencial.pdf?empresa&amp;nit&amp;desde&amp;hasta</c>.
/// Mismo permiso (<c>ReportesVer</c>) y mismo alcance que el resto de Reportes (<see cref="ReportesEndpoints.AlcanceAsync"/>: otra
/// empresa 403, sin el módulo de reportes 403, rango inválido 400). El informe es de una empresa: el SuperAdmin debe elegirla
/// (400 EMPRESA_REQUERIDA). Si la generación falla, 500 con un texto claro: nunca un archivo parcial.
/// </summary>
public static partial class InformeGerencialEndpoints
{
    public const string FalloGeneracion = "No se pudo generar el informe gerencial. Intenta de nuevo en unos minutos.";

    public static void Map(RouteGroupBuilder g) =>
        g.MapGet("/informe-gerencial.pdf", Pdf).RequirePermiso(Permisos.ReportesVer).DescargaSegura();

    private static async Task<IResult> Pdf(Guid? empresa, Guid? nit, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, Capacidades capacidades,
        ComparendosDb db, ServicioReportes reportes, Bandeja.ConsultaBandeja bandeja, IMarcaEmpresa marca, Reloj reloj, ILoggerFactory loggers, CancellationToken ct)
    {
        if (usuario.EsSuperAdmin && empresa is null)
            throw new ReglaException("EMPRESA_REQUERIDA", "Elige una empresa para generar el informe gerencial.", StatusCodes.Status400BadRequest);
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, nit, desde, hasta, reloj, ct).ConfigureAwait(false);
        try
        {
            var (pdf, archivo) = await new InformeGerencialServicio(db, reportes, bandeja, marca, reloj).GenerarAsync(a, ct).ConfigureAwait(false);
            return Results.File(pdf, "application/pdf", archivo);
        }
        catch (ReglaException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Sin datos de la empresa en el log: el tipo basta para buscar la traza.
            LogFallo(loggers.CreateLogger("InformeGerencial"), ex.GetType().Name);
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Internal Server Error", detail: FalloGeneracion);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo generar el informe gerencial ({Tipo}).")]
    private static partial void LogFallo(ILogger logger, string tipo);
}

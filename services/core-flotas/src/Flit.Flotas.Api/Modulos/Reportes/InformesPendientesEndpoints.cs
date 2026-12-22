using System.Globalization;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Reportes;

public sealed record InformePendientesRequest(IReadOnlyList<string>? Placas, IReadOnlyList<string>? Frentes, string? Formato, string? Grupo = null, string? Estado = null);

/// <summary>
/// Generación de informes completos o parciales de pendientes bajo demanda (Oleada 1 — Plan Maestro §2.12):
/// permite elegir un subconjunto de placas y/o frentes (soat, rtm, impuestos, multas) en .xlsx o .pdf.
/// </summary>
internal static class InformesPendientesEndpoints
{
    public static void Map(RouteGroupBuilder api) =>
        api.MapPost("/flota/informes/pendientes", GenerarAsync).RequirePermiso(Permisos.FlotaVer).WithName("GenerarInformePendientes");

    private static async Task<IResult> GenerarAsync(
        InformePendientesRequest req,
        FlotasDb db,
        ServicioPilares pilares,
        UsuarioActual usuario,
        TimeProvider reloj,
        CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var frentes = (req.Frentes is { Count: > 0 } ? req.Frentes : ["soat", "rtm", "impuestos", "multas"])
            .Select(f => f.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var formato = string.Equals(req.Formato, "pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "xlsx";

        IQueryable<Vehiculo> consulta = db.Vehiculos.AsNoTracking();
        if (string.Equals(req.Grupo, "propios", StringComparison.OrdinalIgnoreCase))
            consulta = consulta.Where(v => v.DocumentosResultado != "otro_propietario");
        else if (string.Equals(req.Grupo, "administrados", StringComparison.OrdinalIgnoreCase))
            consulta = consulta.Where(v => v.DocumentosResultado == "otro_propietario");
        if (req.Placas is { Count: > 0 })
        {
            var placas = req.Placas.Select(p => Placas.Normalizar(p)).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).Take(2000).ToList();
            consulta = consulta.Where(v => placas.Contains(v.Placa));
        }

        var vehiculos = await consulta.OrderBy(v => v.Placa).Take(ReportesEndpoints.MaximoFilasExporte).ToListAsync(ct).ConfigureAwait(false);
        var tecnicos = await FlotaEndpoints.CargarTecnicosRuntAsync(db, vehiculos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false);
        var datosPilares = pilares.Habilitado && vehiculos.Count > 0 && (frentes.Contains("impuestos") || frentes.Contains("multas"))
            ? await pilares.ParaFlotaAsync(usuario.EmpresaPropia(), vehiculos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false)
            : null;

        var estFiltro = (req.Estado ?? string.Empty).Trim().ToLowerInvariant();
        var filas = new List<(string Placa, EstadoVencimiento Soat, EstadoVencimiento Rtm, Vehiculo V, PilaresDePlaca? Pilares)>();
        foreach (var v in vehiculos)
        {
            var tec = tecnicos.GetValueOrDefault(v.Placa);
            var soat = Vencimientos.Estado(v.SoatVence, hoy);
            var rtm = Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
            var pl = datosPilares?.GetValueOrDefault(v.Placa);
            var pendienteSoat = frentes.Contains("soat") && soat.Clave is ClaveVencimiento.Vencido or ClaveVencimiento.PorVencer;
            var pendienteRtm = frentes.Contains("rtm") && rtm.Clave is ClaveVencimiento.Vencido or ClaveVencimiento.PorVencer;
            var pendienteImp = frentes.Contains("impuestos") && pl is not null && (pl.Impuesto.ConDeuda || pl.Impuesto.Situacion == "COACTIVO");
            var pendienteMul = frentes.Contains("multas") && pl is not null && pl.Comparendos.Estado == EstadoPilar.Ok && pl.Comparendos.Pendientes > 0;
            if (!(pendienteSoat || pendienteRtm || pendienteImp || pendienteMul))
                continue;

            var cumpleEstado = estFiltro switch
            {
                "vencidos" => soat.Clave == ClaveVencimiento.Vencido || rtm.Clave == ClaveVencimiento.Vencido || pendienteImp || pendienteMul,
                "por_vencer" => soat.Clave == ClaveVencimiento.PorVencer || rtm.Clave == ClaveVencimiento.PorVencer,
                "coactivo" => (pl?.Comparendos.Coactivo ?? 0) > 0 || pl?.Impuesto.Situacion == "COACTIVO",
                _ => true,
            };
            if (cumpleEstado)
                filas.Add((v.Placa, soat, rtm, v, pl));
        }

        if (formato == "pdf")
        {
            var resumen = new ResumenConstancia(
                vehiculos.Count,
                filas.Count(f => f.Soat.Clave == ClaveVencimiento.Vencido || f.Rtm.Clave == ClaveVencimiento.Vencido),
                filas.Count(f => f.Soat.Clave == ClaveVencimiento.PorVencer || f.Rtm.Clave == ClaveVencimiento.PorVencer),
                vehiculos.Count(v => v.SoatVence is null && v.RtmVence is null));
            var pdf = Constancias.Flota(
                usuario.EmpresaNombre ?? "Empresa",
                ZonaBogota.Local(reloj.GetUtcNow()),
                resumen,
                filas.Count,
                filas.Take(ReportesEndpoints.MaximoFilasConstancia).Select(f => new LineaConstancia(
                    f.Placa,
                    ReportesEndpoints.Fecha(f.V.SoatVence),
                    ReportesEndpoints.Etiqueta(f.Soat),
                    ReportesEndpoints.Fecha(f.V.RtmVence),
                    ReportesEndpoints.Etiqueta(f.Rtm),
                    pilares.Habilitado ? ReportesEndpoints.ComparendosTexto(f.Pilares?.Comparendos) : null,
                    pilares.Habilitado ? ReportesEndpoints.ImpuestoTexto(f.Pilares?.Impuesto) : null)).ToList(),
                pilares.Habilitado);
            return Results.File(pdf, "application/pdf", $"informe-pendientes-{hoy:yyyyMMdd}.pdf");
        }

        var encabezados = new List<string> { "Placa", "Tipo activo", "SOAT", "Días SOAT", "Días mora SOAT", "RTM", "Días RTM", "Días mora RTM", "Comparendos pendientes", "Valor comparendos (COP)", "Impuesto", "Valor impuesto (COP)", "Última verificación" };
        var libro = LibroXlsx.Escribir("Pendientes", encabezados, filas.Select(f => new object?[]
        {
            f.Placa,
            f.V.DocumentosResultado == "otro_propietario" ? "Administrado en flota" : "Activo propio",
            ReportesEndpoints.Etiqueta(f.Soat),
            f.Soat.Dias,
            f.Soat.Dias is < 0 ? Math.Abs(f.Soat.Dias.Value) : 0,
            ReportesEndpoints.Etiqueta(f.Rtm),
            f.Rtm.Dias,
            f.Rtm.Dias is < 0 ? Math.Abs(f.Rtm.Dias.Value) : 0,
            f.Pilares?.Comparendos.Pendientes ?? 0,
            f.Pilares?.Comparendos.Valor ?? 0m,
            ReportesEndpoints.ImpuestoTexto(f.Pilares?.Impuesto),
            f.Pilares?.Impuesto.Total ?? 0m,
            f.V.DocumentosAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty,
        }));
        return Results.File(libro, LibroXlsx.ContentType, $"informe-pendientes-{hoy:yyyyMMdd}.xlsx");
    }
}

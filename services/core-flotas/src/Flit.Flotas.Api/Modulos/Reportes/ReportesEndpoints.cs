using System.Globalization;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Reportes;

/// <summary>
/// Reportería de Flotas (Fase 2 de los monitores): exportes <c>.xlsx</c> de la vista con sus filtros, lectura de <c>.xlsx</c> para las cargas y
/// constancias en PDF por flota y por placa. Todo sale de la base propia de Flotas y, si están encendidos, de los pilares de comparendos e impuesto
/// (<see cref="ServicioPilares"/>): no hay llamadas nuevas a otros productos. Leer exige <see cref="Permisos.FlotaVer"/>; convertir un archivo, <see cref="Permisos.FlotaGestionar"/>.
/// </summary>
internal static class ReportesEndpoints
{
    public const int MaximoFilasExporte = 20_000;
    public const int MaximoBytesLibro = 5 * 1024 * 1024;
    public const int MaximoFilasConstancia = 1_000;

    public static void Map(RouteGroupBuilder api)
    {
        var flota = api.MapGroup("/flota");
        flota.MapGet("/exportar", ExportarAsync).RequirePermiso(Permisos.FlotaVer).WithName("ExportarFlotaXlsx");
        flota.MapGet("/constancia", ConstanciaFlotaAsync).RequirePermiso(Permisos.FlotaVer).WithName("ConstanciaFlotaPdf");
        flota.MapGet("/vehiculos/{placa}/constancia", ConstanciaPlacaAsync).RequirePermiso(Permisos.FlotaVer).WithName("ConstanciaPlacaPdf");
        api.MapPost("/archivos/xlsx-a-csv", XlsxACsvAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("XlsxACsv");
    }

    internal static string Etiqueta(EstadoVencimiento e) => e.Clave switch
    {
        ClaveVencimiento.Vencido => "Vencido",
        ClaveVencimiento.PorVencer => "Por vencer",
        ClaveVencimiento.Vigente => "Vigente",
        _ => "Sin fecha",
    };

    internal static string Fecha(DateOnly? f) => f?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    internal static string ComparendosTexto(PilarComparendos? p) => p is null ? string.Empty : p.Estado switch
    {
        EstadoPilar.Ok => p.Pendientes == 0 ? "Sin pendientes" : "Con pendientes",
        EstadoPilar.SinProducto => "Producto no activo",
        _ => "No disponible",
    };

    internal static string ImpuestoTexto(PilarImpuesto? p) => p is null ? string.Empty : p.Estado switch
    {
        EstadoPilar.Ok => p.Situacion ?? "SIN_INFORMACION",
        EstadoPilar.SinDato => "Placa sin consulta",
        EstadoPilar.SinProducto => "Producto no activo",
        _ => "No disponible",
    };

    private sealed record FilaReporte(Vehiculo V, EstadoVencimiento Soat, EstadoVencimiento Rtm, PilaresDePlaca? Pilares);

    private static async Task<(List<FilaReporte> Filas, int Total)> CargarAsync(
        FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, string? q, string? doc, int tope, CancellationToken ct, string? mes = null, string? pilar = null)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var consulta = FlotaEndpoints.Filtrar(db.Vehiculos.AsNoTracking(), q, doc, hoy, mes);
        var total = await consulta.CountAsync(ct).ConfigureAwait(false);
        var vehiculos = await consulta.OrderBy(v => v.Placa).Take(tope).ToListAsync(ct).ConfigureAwait(false);
        var delasPlacas = pilares.Habilitado && vehiculos.Count > 0
            ? await pilares.ParaFlotaAsync(usuario.EmpresaPropia(), vehiculos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false)
            : null;
        var filas = vehiculos.Select(v => new FilaReporte(v, Vencimientos.Estado(v.SoatVence, hoy), Vencimientos.Estado(v.RtmVence, hoy), delasPlacas?.GetValueOrDefault(v.Placa))).ToList();
        if (!string.IsNullOrWhiteSpace(pilar) && pilares.Habilitado)
        {
            filas = filas.Where(f => FlotaEndpoints.CoincidePilar(f.Pilares, pilar)).ToList();
            total = filas.Count;
        }
        return (filas, total);
    }

    private static async Task<IResult> ExportarAsync(
        FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, string? q, string? doc, string? mes, string? pilar, string? frente, CancellationToken ct)
    {
        var (filas, total) = await CargarAsync(db, pilares, usuario, reloj, q, doc, MaximoFilasExporte, ct, mes, pilar).ConfigureAwait(false);
        if (total > MaximoFilasExporte)
            throw new ReglaException("LIMITE_SUPERADO", $"El exporte admite hasta {MaximoFilasExporte:N0} vehículos; filtra la vista para reducirlo.");
        var conPilares = pilares.Habilitado;
        var encabezados = new List<string>
        {
            "Placa", "SOAT vence", "Estado SOAT", "Días SOAT", "Revisión técnico-mecánica vence", "Estado revisión", "Días revisión",
            "Fuente de las fechas", "Última verificación",
        };
        if (conPilares)
            encabezados.AddRange(["Comparendos", "Comparendos pendientes", "Valor pendiente (COP)", "En cobro coactivo", "Impuesto vehicular", "Impuesto a pagar (COP)"]);
        var libro = LibroXlsx.Escribir("Flota", encabezados, filas.Select(f =>
        {
            var fila = new List<object?>
            {
                f.V.Placa, Fecha(f.V.SoatVence), Etiqueta(f.Soat), f.Soat.Dias, Fecha(f.V.RtmVence), Etiqueta(f.Rtm), f.Rtm.Dias,
                f.V.DocumentosAt is null ? string.Empty : f.V.DocumentosOrigen == "plataforma" ? "Verificado en RUNT" : "Cargado por la empresa",
                f.V.DocumentosAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty,
            };
            if (conPilares)
                fila.AddRange([
                    ComparendosTexto(f.Pilares?.Comparendos), f.Pilares?.Comparendos.Pendientes, f.Pilares?.Comparendos.Valor, f.Pilares?.Comparendos.Coactivo,
                    ImpuestoTexto(f.Pilares?.Impuesto), f.Pilares?.Impuesto.Total,
                ]);
            return fila;
        }));
        var prefijo = string.IsNullOrWhiteSpace(frente) ? "flota" : $"flota-{frente.Trim().ToLowerInvariant()}";
        return Results.File(libro, LibroXlsx.ContentType, $"{prefijo}-{FlotaEndpoints.Hoy(reloj):yyyyMMdd}.xlsx");
    }

    private static async Task<IResult> ConstanciaFlotaAsync(
        FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, string? q, string? doc, CancellationToken ct)
    {
        var (filas, total) = await CargarAsync(db, pilares, usuario, reloj, q, doc, MaximoFilasConstancia, ct).ConfigureAwait(false);
        var hoy = FlotaEndpoints.Hoy(reloj);
        var todos = db.Vehiculos.AsNoTracking();
        var resumen = new ResumenConstancia(
            await todos.CountAsync(ct).ConfigureAwait(false), await todos.CountAsync(FlotaEndpoints.Vencidos(hoy), ct).ConfigureAwait(false),
            await todos.CountAsync(FlotaEndpoints.PorVencer(hoy), ct).ConfigureAwait(false), await todos.CountAsync(FlotaEndpoints.SinDato(), ct).ConfigureAwait(false));
        var pdf = Constancias.Flota(usuario.EmpresaNombre ?? "Empresa", ZonaBogota.Local(reloj.GetUtcNow()), resumen, total, filas.Select(f => new LineaConstancia(
            f.V.Placa, Fecha(f.V.SoatVence), Etiqueta(f.Soat), Fecha(f.V.RtmVence), Etiqueta(f.Rtm), pilares.Habilitado ? ComparendosTexto(f.Pilares?.Comparendos) : null,
            pilares.Habilitado ? ImpuestoTexto(f.Pilares?.Impuesto) : null)).ToList(), pilares.Habilitado);
        return Results.File(pdf, "application/pdf", $"constancia-flota-{hoy:yyyyMMdd}.pdf");
    }

    private static async Task<IResult> ConstanciaPlacaAsync(
        string placa, FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var normal = Placas.Normalizar(placa);
        var (filas, _) = await CargarAsync(db, pilares, usuario, reloj, normal, null, 50, ct).ConfigureAwait(false);
        var f = filas.FirstOrDefault(x => x.V.Placa == normal) ?? throw ReglaException.NoEncontrado("El vehículo");
        var pdf = Constancias.Placa(usuario.EmpresaNombre ?? "Empresa", ZonaBogota.Local(reloj.GetUtcNow()), new LineaConstancia(
            f.V.Placa, Fecha(f.V.SoatVence), Etiqueta(f.Soat), Fecha(f.V.RtmVence), Etiqueta(f.Rtm), pilares.Habilitado ? ComparendosTexto(f.Pilares?.Comparendos) : null,
            pilares.Habilitado ? ImpuestoTexto(f.Pilares?.Impuesto) : null),
            f.Soat.Dias, f.Rtm.Dias, f.V.DocumentosAt is null ? "Sin verificación" : f.V.DocumentosOrigen == "plataforma" ? "Verificado en el RUNT" : "Cargado por la empresa",
            f.V.DocumentosAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), f.Pilares);
        return Results.File(pdf, "application/pdf", $"constancia-{normal}.pdf");
    }

    /// <summary>Convierte el primer libro de un .xlsx (cuerpo binario) en texto CSV para el mismo flujo de carga que un CSV.</summary>
    private static async Task<IResult> XlsxACsvAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is > MaximoBytesLibro)
            throw new ReglaException("ARCHIVO_GRANDE", $"El archivo supera {MaximoBytesLibro / (1024 * 1024)} MB.");
        using var memoria = new MemoryStream();
        await request.Body.CopyToAsync(memoria, ct).ConfigureAwait(false);
        if (memoria.Length is 0 or > MaximoBytesLibro)
            throw new ReglaException("ARCHIVO_INVALIDO", "El archivo está vacío o supera el tamaño permitido.");
        memoria.Position = 0;
        try
        {
            return Results.Ok(new { texto = LibroXlsx.LeerComoCsv(memoria) });
        }
        catch (Exception ex) when (ex is InvalidDataException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException or FormatException or InvalidOperationException)
        {
            throw new ReglaException("ARCHIVO_INVALIDO", ex is InvalidDataException ? ex.Message : "No se pudo leer el archivo: no parece un libro .xlsx válido.");
        }
    }
}

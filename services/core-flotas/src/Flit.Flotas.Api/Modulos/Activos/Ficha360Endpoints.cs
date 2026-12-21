using System.Globalization;
using System.Text.Json;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Modulos.Reportes;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Activos;

public sealed record CambioVehiculo(string Campo, string? Antes, string? Ahora);

/// <summary>
/// Capacidades 360° de la Oleada 1 sobre la base existente de Flotas (sin migraciones destructivas):
/// - POST /activos/vehiculos/{placa}/revalidar: consulta fresca en RUNT, diff antes/ahora y registro en auditoría.
/// - GET  /activos/vehiculos/{placa}/historial: línea de tiempo de cambios y revalidaciones de la placa.
/// - GET  /activos/vehiculos/{placa}/ficha-360.pdf: PDF Ejecutivo 360° consolidado.
/// </summary>
internal static class Ficha360Endpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var activos = api.MapGroup("/activos");
        activos.MapPost("/vehiculos/{placa}/revalidar", RevalidarAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("RevalidarVehiculo");
        activos.MapGet("/vehiculos/{placa}/historial", HistorialAsync).RequirePermiso(Permisos.ActivosVer).WithName("HistorialVehiculo");
        activos.MapGet("/vehiculos/{placa}/ficha-360.pdf", FichaPdfAsync).RequirePermiso(Permisos.ActivosVer).WithName("FichaEjecutiva360Pdf");
    }

    private static async Task<IResult> RevalidarAsync(
        string placa,
        FlotasDb db,
        IFuenteRunt runt,
        UsuarioActual usuario,
        TimeProvider reloj,
        CancellationToken ct)
    {
        if (!runt.Disponible)
            throw new ReglaException("RUNT_NO_DISPONIBLE", "La verificación en el RUNT no está habilitada en este ambiente.", StatusCodes.Status503ServiceUnavailable);

        var p = Validacion.Placa(placa);
        var v = await db.Vehiculos.FirstOrDefaultAsync(x => x.Placa == p, ct).ConfigureAwait(false)
            ?? throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);

        var res = await runt.ConsultarAsync(p, ct).ConfigureAwait(false);
        if (res.Resultado == ResultadosVerificacion.Error)
            throw new ReglaException("ERROR_RUNT", "No fue posible consultar el RUNT en este momento. Intenta de nuevo.", StatusCodes.Status502BadGateway);

        var cambios = new List<CambioVehiculo>();
        void Registrar(string campo, string? antes, string? ahora)
        {
            if (!string.Equals(antes ?? string.Empty, ahora ?? string.Empty, StringComparison.Ordinal))
                cambios.Add(new CambioVehiculo(campo, antes, ahora));
        }

        var ahora = reloj.GetUtcNow();
        var soatAntes = v.SoatVence?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var rtmAntes = v.RtmVence?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (res.SoatVence is not null)
        {
            Registrar("SOAT", soatAntes, res.SoatVence.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            v.SoatVence = res.SoatVence;
        }

        if (res.RtmVence is not null)
        {
            Registrar("RTM", rtmAntes, res.RtmVence.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            v.RtmVence = res.RtmVence;
        }

        if (res.Tecnicos is { } t)
        {
            if (!string.IsNullOrWhiteSpace(t.Marca) && t.Marca.Length <= 40)
            {
                Registrar("Marca", v.Marca, t.Marca);
                v.Marca = t.Marca;
            }

            if (!string.IsNullOrWhiteSpace(t.Linea) && t.Linea.Length <= 60)
            {
                Registrar("Línea", v.Linea, t.Linea);
                v.Linea = t.Linea;
            }
        }

        Registrar("Resultado RUNT", v.DocumentosResultado, res.Resultado);
        v.DocumentosResultado = res.Resultado;
        v.DocumentosOrigen = "plataforma";
        v.DocumentosAt = ahora;

        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = usuario.EmpresaPropia(),
            UsuarioId = usuario.Id,
            Accion = "flota.vehiculo.revalidado",
            Detalle = JsonSerializer.Serialize(new { placa = p, fuente = "runt", huboCambios = cambios.Count > 0, cambios }),
            Fecha = ahora,
        });

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            placa = p,
            fuente = "runt",
            resultado = res.Resultado,
            huboCambios = cambios.Count > 0,
            cambios,
            actualizadoEn = ahora,
        });
    }

    private static async Task<IResult> HistorialAsync(string placa, FlotasDb db, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var existe = await db.Vehiculos.AsNoTracking().AnyAsync(x => x.Placa == p, ct).ConfigureAwait(false);
        if (!existe)
            throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);

        var eventos = await db.Auditoria.AsNoTracking()
            .Where(a => a.Detalle.Contains(p))
            .OrderByDescending(a => a.Fecha)
            .Take(50)
            .Select(a => new { a.Id, a.Accion, a.Detalle, a.Fecha })
            .ToListAsync(ct).ConfigureAwait(false);

        return Results.Ok(new { placa = p, eventos });
    }

    private static async Task<IResult> FichaPdfAsync(
        string placa,
        FlotasDb db,
        CalculadoraRiesgo riesgo,
        ServicioPilares pilares,
        UsuarioActual usuario,
        TimeProvider reloj,
        CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var v = await db.Vehiculos.AsNoTracking().FirstOrDefaultAsync(x => x.Placa == p, ct).ConfigureAwait(false)
            ?? throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);

        var hoy = FlotaEndpoints.Hoy(reloj);
        var hace12 = hoy.AddYears(-1);
        var calculado = (await riesgo.TodosAsync(hoy, p, ct).ConfigureAwait(false)).Single();
        var siniestros = await db.Siniestros.AsNoTracking().Where(s => s.Placa == p && s.Ocurrido >= hace12).ToListAsync(ct).ConfigureAwait(false);
        var mantenimientos = await db.Mantenimientos.AsNoTracking().Where(m => m.Placa == p && m.Fecha >= hace12).ToListAsync(ct).ConfigureAwait(false);
        var lecturas = await db.Lecturas.AsNoTracking().Where(l => l.Placa == p).OrderByDescending(l => l.Leido).Take(20).ToListAsync(ct).ConfigureAwait(false);

        int? kmMes = null;
        if (lecturas.Count >= 2)
        {
            var dias = lecturas[0].Leido.DayNumber - lecturas[^1].Leido.DayNumber;
            if (dias >= 15)
                kmMes = (int)Math.Round((lecturas[0].Kilometraje - lecturas[^1].Kilometraje) * 30.0 / dias);
        }

        var costoSiniestros = siniestros.Sum(s => Math.Max(0m, (s.CostoDirecto ?? 0m) - (s.Indemnizado ?? 0m)));
        var costoMantenimientos = mantenimientos.Sum(m => m.Costo ?? 0m);
        string? compTxt = null;
        string? impTxt = null;
        decimal costoExterno = 0m;
        if (pilares.Habilitado)
        {
            var datos = await pilares.ParaPlacasAsync(usuario.EmpresaPropia(), [p], ct).ConfigureAwait(false);
            if (datos.TryGetValue(p, out var pl))
            {
                compTxt = ReportesEndpoints.ComparendosTexto(pl.Comparendos);
                impTxt = ReportesEndpoints.ImpuestoTexto(pl.Impuesto);
                if (pl.Comparendos.Estado == EstadoPilar.Ok) costoExterno += pl.Comparendos.Valor;
                if (pl.Impuesto.Estado == EstadoPilar.Ok && pl.Impuesto.Total is > 0) costoExterno += pl.Impuesto.Total.Value;
            }
        }

        var soatEst = Vencimientos.Estado(v.SoatVence, hoy);
        var rtmEst = Vencimientos.Estado(v.RtmVence, hoy);
        var pdf = Constancias.FichaEjecutiva360(
            usuario.EmpresaNombre ?? "Empresa",
            ZonaBogota.Local(reloj.GetUtcNow()),
            p,
            string.Join(" ", new[] { v.Marca, v.Linea }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } vl ? vl : "Sin marca/línea registrada",
            v.Vin ?? "No registrado",
            v.EstadoActivo,
            v.DocumentosAt is null ? "Sin verificación" : v.DocumentosOrigen == "plataforma" ? "Verificado en RUNT" : "Cargado por empresa",
            $"{ReportesEndpoints.Etiqueta(soatEst)}{(v.SoatVence is not null ? $" ({v.SoatVence:yyyy-MM-dd})" : string.Empty)}",
            $"{ReportesEndpoints.Etiqueta(rtmEst)}{(v.RtmVence is not null ? $" ({v.RtmVence:yyyy-MM-dd})" : string.Empty)}",
            RiesgoActivo.Codigo(calculado.Nivel),
            calculado.Motivos.Select(m => m.Texto).ToList(),
            costoSiniestros + costoMantenimientos + costoExterno,
            siniestros.Count,
            mantenimientos.Count,
            lecturas.FirstOrDefault()?.Kilometraje,
            kmMes,
            compTxt,
            impTxt);

        return Results.File(pdf, "application/pdf", $"ficha-360-{p}-{hoy:yyyyMMdd}.pdf");
    }
}

using System.Globalization;
using System.Text.Json;
using Flit.Flotas.Api.Modulos.Configuracion;
using Flit.Flotas.Api.Modulos.Contratos;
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
/// Capacidades 360° consolidadas del vehículo (§2.9, §2.10, §3.2, §3.7):
/// - POST /activos/vehiculos/{placa}/revalidar: consulta fresca en RUNT, validación contra NITs propios, diff completo antes/ahora y registro en auditoría.
/// - GET  /activos/vehiculos/{placa}/runt: ficha técnica RUNT capturada.
/// - GET  /activos/vehiculos/{placa}/historial: línea de tiempo de cambios y revalidaciones de la placa.
/// - GET  /activos/vehiculos/{placa}/ficha-360.pdf: PDF Ejecutivo 360° de presentación con RUNT, vigencias de impuesto, multas, frenos/neumáticos, fotos, reseñas y datos manuales auditados.
/// </summary>
internal static class Ficha360Endpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var activos = api.MapGroup("/activos");
        activos.MapPost("/vehiculos/{placa}/revalidar", RevalidarAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("RevalidarVehiculo");
        activos.MapGet("/vehiculos/{placa}/runt", RuntTecnicosAsync).RequirePermiso(Permisos.ActivosVer).WithName("RuntTecnicosVehiculo");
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

        var tecPrevio = (await FlotaEndpoints.CargarTecnicosRuntAsync(db, [p], ct).ConfigureAwait(false)).GetValueOrDefault(p);
        var nitsEmpresa = await ConfiguracionNitsEndpoints.ObtenerNitsActivosAsync(db, ct).ConfigureAwait(false);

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

            if (tecPrevio is not null)
            {
                Registrar("Modelo", tecPrevio.Modelo, t.Modelo);
                Registrar("Servicio", tecPrevio.TipoServicio, t.TipoServicio);
                Registrar("Secretaría RUNT", tecPrevio.OrganismoTransito, t.OrganismoTransito);
                Registrar("Prendas", tecPrevio.Prendas, t.Prendas);
                Registrar("Gravámenes", tecPrevio.TieneGravamenes, t.TieneGravamenes);
                Registrar("Estado vehículo RUNT", tecPrevio.EstadoVehiculo, t.EstadoVehiculo);
            }
        }

        var resultadoPropiedad = res.Resultado;
        if (res.Resultado == ResultadosVerificacion.Ok && nitsEmpresa.Count > 0 && res.NitsPropietarios is { Count: > 0 })
        {
            var coincideNit = res.NitsPropietarios.Any(nit =>
                nitsEmpresa.Contains(nit) || (nit.Length > 9 && nitsEmpresa.Contains(nit[..^1])));
            if (!coincideNit)
                resultadoPropiedad = "otro_propietario";
        }

        Registrar("Propiedad / Resultado RUNT", v.DocumentosResultado, resultadoPropiedad);
        v.DocumentosResultado = resultadoPropiedad;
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

        if (res.Tecnicos is not null)
        {
            db.Auditoria.Add(new AuditoriaFlota
            {
                TenantId = usuario.EmpresaPropia(),
                UsuarioId = usuario.Id,
                Accion = "flota.vehiculo.runt_tecnicos",
                Detalle = JsonSerializer.Serialize(new { placa = p, tecnicos = res.Tecnicos }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Fecha = ahora,
            });
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            placa = p,
            fuente = "runt",
            resultado = resultadoPropiedad,
            huboCambios = cambios.Count > 0,
            cambios,
            actualizadoEn = ahora,
        });
    }

    private static async Task<IResult> RuntTecnicosAsync(string placa, FlotasDb db, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var existe = await db.Vehiculos.AsNoTracking().AnyAsync(x => x.Placa == p, ct).ConfigureAwait(false);
        if (!existe)
            throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);

        var ultimo = await db.Auditoria.AsNoTracking()
            .Where(a => a.Accion == "flota.vehiculo.runt_tecnicos" && a.Detalle.Contains(p))
            .OrderByDescending(a => a.Fecha)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);

        if (ultimo is null)
            return Results.Ok(new { placa = p, disponible = false, tecnicos = (DatosTecnicosRunt?)null, consultadoEn = (DateTimeOffset?)null });

        using var doc = JsonDocument.Parse(ultimo.Detalle);
        var tecnicos = doc.RootElement.TryGetProperty("tecnicos", out var el)
            ? JsonSerializer.Deserialize<DatosTecnicosRunt>(el.GetRawText(), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            : null;
        return Results.Ok(new { placa = p, disponible = tecnicos is not null, tecnicos, consultadoEn = ultimo.Fecha });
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
        IFuenteDeImpuestos fuenteImpuestos,
        IFuenteDeComparendos fuenteComparendos,
        IHttpClientFactory httpFactory,
        IConfiguration cfg,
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
        var tec = (await FlotaEndpoints.CargarTecnicosRuntAsync(db, [p], ct).ConfigureAwait(false)).GetValueOrDefault(p);
        var ext = await Ficha360ExtendidaEndpoints.LeerExtensionesAsync(db, p, ct).ConfigureAwait(false);

        var siniestros = await db.Siniestros.AsNoTracking().Where(s => s.Placa == p && s.Ocurrido >= hace12).ToListAsync(ct).ConfigureAwait(false);
        var mantenimientos = await db.Mantenimientos.AsNoTracking().Where(m => m.Placa == p && m.Fecha >= hace12).ToListAsync(ct).ConfigureAwait(false);
        var lecturas = await db.Lecturas.AsNoTracking().Where(l => l.Placa == p).OrderByDescending(l => l.Leido).Take(20).ToListAsync(ct).ConfigureAwait(false);

        int? kmMes = null;
        if (lecturas.Count >= 2)
        {
            var dias = lecturas[0].Leido.DayNumber - lecturas[^1].Leido.DayNumber;
            if (dias >= 15 && lecturas[0].Kilometraje >= lecturas[^1].Kilometraje)
                kmMes = (int)Math.Round((lecturas[0].Kilometraje - lecturas[^1].Kilometraje) * 30.0 / dias);
        }

        var costoSiniestros = siniestros.Sum(s => Math.Max(0m, (s.CostoDirecto ?? 0m) - (s.Indemnizado ?? 0m)));
        var costoMantenimientos = mantenimientos.Sum(m => m.Costo ?? 0m);
        string? compTxt = null;
        string? impTxt = null;
        decimal costoExterno = 0m;
        IReadOnlyList<PeriodoImpuestoDePlaca> periodosImp = [];
        IReadOnlyList<ComparendoDeFlota> multasDetalle = [];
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

            periodosImp = await fuenteImpuestos.ObtenerPeriodosPlacaAsync(p, ct).ConfigureAwait(false);
            multasDetalle = await fuenteComparendos.ParaPlacasAsync([p], ct).ConfigureAwait(false);
        }

        // Extraer hasta 2 imágenes embebibles (data:image o descarga desde MinIO) para presentarlas visualmente en el PDF
        var fotosPdf = new List<(string Etiqueta, string? Descripcion, byte[]? Bytes)>();
        foreach (var (_, _, f) in ext.Fotos.Take(4))
        {
            byte[]? bytes = null;
            try
            {
                var url = await Ficha360ExtendidaEndpoints.ResolverUrlLecturaFotoAsync(f, httpFactory, cfg, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(url))
                {
                    if (url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                    {
                        var coma = url.IndexOf(',', StringComparison.Ordinal);
                        if (coma > 0) bytes = Convert.FromBase64String(url[(coma + 1)..]);
                    }
                    else if (fotosPdf.Count(x => x.Bytes is not null) < 2 && Uri.TryCreate(url, UriKind.Absolute, out var uImg))
                    {
                        var http = httpFactory.CreateClient("FileManager");
                        bytes = await http.GetByteArrayAsync(uImg, ct).ConfigureAwait(false);
                    }
                }
            }
            catch
            {
                // Si la imagen remota no está alcanzable, igual se documenta su referencia y etiqueta en el PDF
            }

            fotosPdf.Add((f.Etiqueta, f.Descripcion, bytes));
        }

        var soatEst = Vencimientos.Estado(v.SoatVence, hoy);
        var rtmEst = Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
        var rtmAplicaDesde = Vencimientos.RtmAplicaDesde(tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
        var textoRtm = rtmEst.Clave == ClaveVencimiento.NoAplicaAun && rtmAplicaDesde is not null
            ? $"No aplica aún (primera revisión desde {rtmAplicaDesde:yyyy-MM-dd})"
            : $"{ReportesEndpoints.Etiqueta(rtmEst)}{(v.RtmVence is not null ? $" ({v.RtmVence:yyyy-MM-dd})" : string.Empty)}";

        var pdf = Constancias.FichaEjecutiva360Completa(new Constancias.DatosFichaEjecutiva360(
            Empresa: usuario.EmpresaNombre ?? "Empresa",
            Corte: ZonaBogota.Local(reloj.GetUtcNow()),
            Placa: p,
            Vehiculo: string.Join(" ", new[] { v.Marca ?? tec?.Marca, v.Linea ?? tec?.Linea }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } vl ? vl : "Sin marca/línea registrada",
            Vin: v.Vin ?? tec?.Vin ?? tec?.NoChasis ?? "No registrado",
            EsActivoPropio: v.DocumentosResultado != "otro_propietario",
            EstadoInventario: v.EstadoActivo,
            OrigenDatos: v.DocumentosAt is null ? "Sin verificación automática" : v.DocumentosOrigen == "plataforma" ? "Automático · Verificado en RUNT" : "Manual · Cargado por empresa",
            Soat: $"{ReportesEndpoints.Etiqueta(soatEst)}{(v.SoatVence is not null ? $" ({v.SoatVence:yyyy-MM-dd})" : string.Empty)}",
            Rtm: textoRtm,
            NivelRiesgo: RiesgoActivo.Codigo(calculado.Nivel),
            MotivosRiesgo: calculado.Motivos.Select(m => m.Texto).ToList(),
            Costo12m: costoSiniestros + costoMantenimientos + costoExterno,
            Siniestros12m: siniestros.Count,
            Mantenimientos12m: mantenimientos.Count,
            Kilometraje: lecturas.FirstOrDefault()?.Kilometraje,
            KmMes: kmMes,
            ComparendosResumen: compTxt,
            ImpuestoResumen: impTxt,
            Tecnicos: tec,
            Inspeccion: ext.Inspeccion,
            PeriodosImpuesto: periodosImp,
            Multas: multasDetalle,
            Resenas: ext.Resenas.Select(r => r.Datos).ToList(),
            DatosManuales: ext.DatosManuales.Select(m => m.Datos).ToList(),
            Fotos: fotosPdf));

        return Results.File(pdf, "application/pdf", $"ficha-360-{p}-{hoy:yyyyMMdd}.pdf");
    }
}

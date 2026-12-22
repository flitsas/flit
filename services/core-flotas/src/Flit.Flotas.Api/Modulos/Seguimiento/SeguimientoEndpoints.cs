using System.Text.Json;
using Flit.Consultas.Grpc.V1;
using Flit.Flotas.Api.Modulos.Configuracion;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Seguimiento;

public sealed record OportunidadComercialRequest(string ProductoObjetivo, string Etapa, string? Nota);

/// <summary>
/// Consola transversal de Seguimiento, Gestión y Control (§1.4, §2.11, §4 de mejoras.md):
/// consolida consultas, consumo desde core-consultas (incluyendo caché, errores, latencia y fuentes ATM/Google),
/// costos estimados, proveedores, actividad de usuarios y seguimiento comercial (planes, cupos y oportunidades).
/// </summary>
internal static class SeguimientoEndpoints
{
    private const string AccionOportunidad = "flota.comercial.oportunidad";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/admin/seguimiento/resumen", ResumenAsync).RequirePermiso(Permisos.FlotaVer).WithName("SeguimientoConsultasResumen");
        api.MapPost("/admin/seguimiento/oportunidades", RegistrarOportunidadAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("RegistrarOportunidadComercial");
    }

    private static async Task<IResult> ResumenAsync(
        FlotasDb db,
        IServiceProvider servicios,
        IProductosHabilitados productos,
        UsuarioActual usuario,
        TimeProvider reloj,
        int? dias,
        CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var ventana = Math.Clamp(dias ?? 30, 1, 90);
        var hoy = FlotaEndpoints.Hoy(reloj);
        var desdeFecha = hoy.AddDays(-ventana);
        var ahoraUtc = reloj.GetUtcNow();
        var desdeUtc = ahoraUtc.AddDays(-ventana);

        var consumos = await db.ConsumosExternos.AsNoTracking()
            .Where(c => c.Dia >= desdeFecha)
            .OrderByDescending(c => c.Dia)
            .ToListAsync(ct).ConfigureAwait(false);

        var consultasComparendos = await db.ConsultasExternas.AsNoTracking()
            .CountAsync(c => c.ConsultadoEn >= desdeUtc, ct).ConfigureAwait(false);
        var consultasImpuestos = await db.ConsultasImpuestoExternas.AsNoTracking()
            .CountAsync(c => c.ConsultadoEn >= desdeUtc, ct).ConfigureAwait(false);
        var revalidacionesRunt = await db.Auditoria.AsNoTracking()
            .CountAsync(a => (a.Accion == "flota.vehiculo.revalidado" || a.Accion == "flota.verificada" || a.Accion == "flota.verificada_nocturna") && a.Fecha >= desdeUtc, ct).ConfigureAwait(false);
        var consultasEnVivo = await db.Auditoria.AsNoTracking()
            .CountAsync(a => a.Accion == "flota.comparendo.detalle_vivo" && a.Fecha >= desdeUtc, ct).ConfigureAwait(false);

        // Telemetría centralizada real desde core-consultas (incluye caché, errores, latencia y fuentes vehiculares/multas/avalúos/ATM/Google)
        var telemetriaCentral = new List<ConsumoAgregado>();
        var adminConsultas = servicios.GetService<ConsultasAdminService.ConsultasAdminServiceClient>();
        if (adminConsultas is not null)
        {
            try
            {
                var resp = await adminConsultas.ObtenerConsumoAsync(new ObtenerConsumoRequest
                {
                    Desde = Timestamp.FromDateTimeOffset(desdeUtc),
                    Hasta = Timestamp.FromDateTimeOffset(ahoraUtc),
                }, cancellationToken: ct).ConfigureAwait(false);
                telemetriaCentral.AddRange(resp.Consumos);
            }
            catch
            {
                // Si core-consultas no está alcanzable en local, se informa con las métricas locales de Flotas
            }
        }

        long SumarFuente(params string[] claves) =>
            telemetriaCentral.Where(x => claves.Any(k => x.Fuente.Contains(k, StringComparison.OrdinalIgnoreCase))).Sum(x => x.Total);
        long SumarCache(params string[] claves) =>
            telemetriaCentral.Where(x => claves.Any(k => x.Fuente.Contains(k, StringComparison.OrdinalIgnoreCase))).Sum(x => x.DesdeCache);
        long LatenciaProm(params string[] claves)
        {
            var m = telemetriaCentral.Where(x => claves.Any(k => x.Fuente.Contains(k, StringComparison.OrdinalIgnoreCase)) && x.LatenciaPromedioMs > 0).ToList();
            return m.Count == 0 ? 0 : (long)Math.Round(m.Average(x => x.LatenciaPromedioMs));
        }

        var runtTotal = Math.Max(revalidacionesRunt, (int)SumarFuente("vehiculo", "runt"));
        var simitTotal = Math.Max(consultasComparendos, (int)SumarFuente("multas", "simit"));
        var atmGoogleTotal = (int)SumarFuente("atm", "google", "avaluos", "rnmc", "rues");

        var totalExternas = consumos.Sum(c => c.Consultas) + (int)telemetriaCentral.Sum(t => t.Total);
        var porIntegracion = new[]
        {
            new { integracion = "RUNT (Vehicular / Intempo)", consultas = runtTotal, desdeCache = (int)SumarCache("vehiculo", "runt"), latenciaMs = (int)LatenciaProm("vehiculo", "runt"), costoEstimadoCop = runtTotal * 650m },
            new { integracion = "SIMIT / Comparendos (Solo Flotas + Consultas)", consultas = simitTotal, desdeCache = (int)SumarCache("multas", "simit"), latenciaMs = (int)LatenciaProm("multas", "simit"), costoEstimadoCop = simitTotal * 450m },
            new { integracion = "Impuesto Vehicular (Gobernaciones / Solo Flotas)", consultas = consultasImpuestos, desdeCache = 0, latenciaMs = 0, costoEstimadoCop = consultasImpuestos * 1300m },
            new { integracion = "Comparendos (Detalle PII en vivo)", consultas = consultasEnVivo, desdeCache = 0, latenciaMs = 0, costoEstimadoCop = 0m },
            new { integracion = "ATM / Google / Avalúos (Fuentes complementarias)", consultas = atmGoogleTotal, desdeCache = (int)SumarCache("atm", "google", "avaluos"), latenciaMs = (int)LatenciaProm("atm", "google", "avaluos"), costoEstimadoCop = atmGoogleTotal * 350m },
        };

        var serieDiaria = consumos
            .GroupBy(c => c.Dia)
            .Select(g => new { dia = g.Key.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), consultas = g.Sum(x => x.Consultas) })
            .OrderBy(x => x.dia)
            .ToList();

        var actividadUsuarios = await db.Auditoria.AsNoTracking()
            .Where(a => a.Fecha >= desdeUtc && a.UsuarioId != Guid.Empty)
            .GroupBy(a => a.UsuarioId)
            .Select(g => new
            {
                usuarioId = g.Key,
                acciones = g.Count(),
                revalidaciones = g.Count(x => x.Accion == "flota.vehiculo.revalidado"),
                consultasVivo = g.Count(x => x.Accion == "flota.comparendo.detalle_vivo"),
                ultimaActividad = g.Max(x => x.Fecha),
            })
            .OrderByDescending(x => x.acciones)
            .Take(25)
            .ToListAsync(ct).ConfigureAwait(false);

        var proveedores = new[]
        {
            new { proveedor = "RUNT (Intempo vía core-consultas)", estado = "Conectado", tipo = "Vehicular, Propiedad y Documentos", consultas = runtTotal },
            new { proveedor = "SIMIT / Federación (core-comparendos + Solo Flotas)", estado = "Conectado", tipo = "Multas, Modalidad e Infracciones", consultas = simitTotal + consultasEnVivo },
            new { proveedor = "Gobernaciones / Hacienda (core-impuestos + Solo Flotas)", estado = "Conectado", tipo = "Liquidación Tributaria y Vigencias", consultas = consultasImpuestos },
            new { proveedor = "ATM / Google / Fasecolda (core-consultas)", estado = adminConsultas is not null ? "Conectado" : "Monitoreo pasivo", tipo = "Georreferenciación, Avalúos y Enriquecimiento", consultas = atmGoogleTotal },
        };

        // Seguimiento Comercial (§4): productos activos, plan de NITs, tamaño de flota y oportunidades comerciales registradas
        var activosSuite = (await productos.ProductosActivosAsync(empresa, ct).ConfigureAwait(false))?.ToList() ?? ["flotas"];
        var totalVehiculos = await db.Vehiculos.AsNoTracking().CountAsync(ct).ConfigureAwait(false);
        var nitsActivos = await ConfiguracionNitsEndpoints.ObtenerNitsActivosAsync(db, ct).ConfigureAwait(false);
        var oportunidadesEv = await db.Auditoria.AsNoTracking()
            .Where(a => a.Accion == AccionOportunidad)
            .OrderByDescending(a => a.Fecha)
            .Take(25)
            .ToListAsync(ct).ConfigureAwait(false);

        var oportunidades = new List<object>();
        foreach (var ev in oportunidadesEv)
        {
            try
            {
                var op = JsonSerializer.Deserialize<OportunidadComercialRequest>(ev.Detalle, JsonOpts);
                if (op is not null)
                    oportunidades.Add(new { id = ev.Id, fecha = ev.Fecha, op.ProductoObjetivo, op.Etapa, op.Nota });
            }
            catch { /* ignore */ }
        }

        var sugerencias = new List<string>();
        if (!activosSuite.Contains("comparendos", StringComparer.OrdinalIgnoreCase))
            sugerencias.Add("Activar Suite Comparendos (monitoreo continuo por NIT y gestión jurídica completa)");
        if (!activosSuite.Contains("impuestos", StringComparer.OrdinalIgnoreCase))
            sugerencias.Add("Activar Suite Impuestos (liquidación automática masiva de vigencias tributarias)");
        if (nitsActivos.Count > 1)
            sugerencias.Add("Plan Corporativo Multi-NIT activo (expansión de cupo para holdings o leasing)");

        return Results.Ok(new
        {
            ventanaDias = ventana,
            totalConsultasExternas = totalExternas,
            costoTotalEstimadoCop = porIntegracion.Sum(x => x.costoEstimadoCop),
            porIntegracion,
            serieDiaria,
            actividadUsuarios,
            proveedores,
            comercial = new
            {
                productosActivos = activosSuite,
                vehiculosEnFlota = totalVehiculos,
                nitsConfigurados = nitsActivos.Count,
                sugerenciasUpsell = sugerencias,
                oportunidades,
            },
        });
    }

    private static async Task<IResult> RegistrarOportunidadAsync(
        OportunidadComercialRequest req,
        FlotasDb db,
        UsuarioActual u,
        TimeProvider reloj,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ProductoObjetivo) || string.IsNullOrWhiteSpace(req.Etapa))
            throw new Activos.ReglaException("OPORTUNIDAD_INVALIDA", "Producto objetivo y etapa comercial son obligatorios.", StatusCodes.Status400BadRequest);
        var ahora = reloj.GetUtcNow();
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = u.EmpresaPropia(),
            UsuarioId = u.UsuarioPropio(),
            Accion = AccionOportunidad,
            Detalle = JsonSerializer.Serialize(req, JsonOpts),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, fecha = ahora });
    }
}

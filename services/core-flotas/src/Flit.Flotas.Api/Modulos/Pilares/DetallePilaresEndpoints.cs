using System.Text.Json;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Pilares;

/// <summary>
/// Endpoints detallados cross-suite (Oleada 2B):
/// - GET /flota/vehiculos/{placa}/multas: comparendos detallados con modalidad, secretaría, saldo cero y fotodetección.
/// - GET /flota/vehiculos/{placa}/impuestos: situación detallada con departamento y fecha de consulta.
/// - GET /flota/comparendos/{numero}/detalle-vivo?placa=...: consulta PII en vivo sin persistir en core-flotas (Ley 1581).
/// - GET /flota/monitores/agregados-pilares: Top 12 Secretarías en Multas + concentración por departamento en Impuestos.
/// </summary>
internal static class DetallePilaresEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/flota/vehiculos/{placa}/multas", MultasPlacaAsync).RequirePermiso(Permisos.FlotaVer).WithName("MultasDePlaca");
        api.MapGet("/flota/vehiculos/{placa}/impuestos", ImpuestosPlacaAsync).RequirePermiso(Permisos.FlotaVer).WithName("ImpuestosDePlaca");
        api.MapGet("/flota/comparendos/{numero}/detalle-vivo", DetalleVivoAsync).RequirePermiso(Permisos.FlotaVer).WithName("DetalleComparendoEnVivo");
        api.MapGet("/flota/monitores/agregados-pilares", AgregadosPilaresAsync).RequirePermiso(Permisos.FlotaVer).WithName("AgregadosPilaresMonitores");
    }

    private static async Task<IResult> MultasPlacaAsync(string placa, FlotasDb db, IFuenteDeComparendos comparendos, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var existe = await db.Vehiculos.AsNoTracking().AnyAsync(v => v.Placa == p, ct).ConfigureAwait(false);
        if (!existe)
            throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);
        var filas = await comparendos.ParaPlacasAsync([p], ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            placa = p,
            total = filas.Count,
            pendientes = filas.Count(f => f.EsPendiente),
            valorPendiente = filas.Where(f => f.EsPendiente).Sum(f => f.Valor),
            filas = filas.Select(f => new
            {
                numero = f.Numero,
                placa = f.Placa,
                fecha = f.Fecha,
                valor = f.Valor,
                situacion = f.Situacion,
                codigoInfraccion = f.CodigoInfraccion,
                descripcion = f.Descripcion,
                pendiente = f.EsPendiente,
                coactivo = f.EnCobroCoactivo,
                organismoTransito = f.OrganismoTransito,
                modalidadCobro = f.ModalidadCobro,
                saldoCero = f.SaldoCero,
                consultadoEn = f.ConsultadoEn,
                fotodeteccion = f.Fotodeteccion,
                fechaNotificacion = f.FechaNotificacion,
                direccionInfraccion = f.DireccionInfraccion,
            }),
        });
    }

    private static async Task<IResult> ImpuestosPlacaAsync(string placa, FlotasDb db, IFuenteDeImpuestos impuestos, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var existe = await db.Vehiculos.AsNoTracking().AnyAsync(v => v.Placa == p, ct).ConfigureAwait(false);
        if (!existe)
            throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);
        var filas = await impuestos.ParaPlacasAsync([p], ct).ConfigureAwait(false);
        var periodos = await impuestos.ObtenerPeriodosPlacaAsync(p, ct).ConfigureAwait(false);
        var imp = filas.Count > 0 ? filas[0] : null;
        return Results.Ok(new
        {
            placa = p,
            disponible = imp is not null || periodos.Count > 0,
            situacion = imp?.Situacion,
            conDeuda = imp?.ConDeuda ?? false,
            totalAPagar = imp?.TotalAPagar,
            departamentoCodigo = imp?.DepartamentoCodigo,
            departamentoNombre = imp?.DepartamentoNombre,
            consultadoEn = imp?.ConsultadoEn,
            periodos = periodos.Select(x => new
            {
                vigencia = x.Vigencia,
                estado = x.Estado,
                valor = x.Valor,
                conProcesoFiscal = x.ConProcesoFiscal,
                departamentoCodigo = x.DepartamentoCodigo,
            }),
        });
    }

    private static async Task<IResult> DetalleVivoAsync(
        string numero,
        string placa,
        FlotasDb db,
        IFuenteDeComparendos comparendos,
        UsuarioActual usuario,
        TimeProvider reloj,
        CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var n = (numero ?? string.Empty).Trim();
        if (n.Length == 0)
            throw new ReglaException("NUMERO_REQUERIDO", "El número de comparendo es obligatorio.", StatusCodes.Status400BadRequest);

        var detalle = await comparendos.ObtenerDetalleEnVivoAsync(n, p, ct).ConfigureAwait(false);

        // Auditoría de acceso a consulta en vivo (sin guardar ningún dato personal — Ley 1581).
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = usuario.EmpresaPropia(),
            UsuarioId = usuario.Id,
            Accion = "flota.comparendo.detalle_vivo",
            Detalle = JsonSerializer.Serialize(new { placa = p, encontrado = detalle is not null }),
            Fecha = reloj.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        if (detalle is null)
            return Results.Ok(new { encontrado = false });

        return Results.Ok(new
        {
            encontrado = true,
            comparendo = new
            {
                numero = detalle.Comparendo.Numero,
                placa = detalle.Comparendo.Placa,
                fecha = detalle.Comparendo.Fecha,
                valor = detalle.Comparendo.Valor,
                situacion = detalle.Comparendo.Situacion,
                codigoInfraccion = detalle.Comparendo.CodigoInfraccion,
                descripcion = detalle.Comparendo.Descripcion,
                organismoTransito = detalle.Comparendo.OrganismoTransito,
                modalidadCobro = detalle.Comparendo.ModalidadCobro,
                saldoCero = detalle.Comparendo.SaldoCero,
                fotodeteccion = detalle.Comparendo.Fotodeteccion,
            },
            persona = new
            {
                tipoDocumento = detalle.TipoDocumentoInfractor,
                numeroDocumento = detalle.NumeroDocumentoInfractor,
                nombre = detalle.NombreInfractor,
            },
            direccionInfraccion = detalle.DireccionInfraccion,
        });
    }

    private static async Task<IResult> AgregadosPilaresAsync(
        FlotasDb db,
        IFuenteDeComparendos comparendos,
        IFuenteDeImpuestos impuestos,
        CancellationToken ct)
    {
        var placas = await db.Vehiculos.AsNoTracking().OrderBy(v => v.Placa).Select(v => v.Placa).Take(2000).ToListAsync(ct).ConfigureAwait(false);
        if (placas.Count == 0)
            return Results.Ok(new { topSecretarias = Array.Empty<object>(), porDepartamento = Array.Empty<object>() });

        var multas = await comparendos.ParaPlacasAsync(placas, ct).ConfigureAwait(false);
        var topSecretarias = multas
            .Where(m => m.EsPendiente)
            .GroupBy(m => string.IsNullOrWhiteSpace(m.OrganismoTransito) ? "Sin secretaría reportada" : m.OrganismoTransito!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                secretaria = g.Key,
                comparendos = g.Count(),
                placas = g.Select(x => x.Placa).Distinct(StringComparer.Ordinal).Count(),
                valor = g.Sum(x => x.Valor),
                coactivo = g.Count(x => x.EnCobroCoactivo),
            })
            .OrderByDescending(x => x.valor)
            .ThenByDescending(x => x.comparendos)
            .Take(12)
            .ToList();

        var imp = await impuestos.ParaPlacasAsync(placas, ct).ConfigureAwait(false);
        var porDepartamento = imp
            .GroupBy(i => string.IsNullOrWhiteSpace(i.DepartamentoNombre) ? "Sin departamento" : i.DepartamentoNombre!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                departamento = g.Key,
                placas = g.Count(),
                conDeuda = g.Count(x => x.ConDeuda || x.EnCobro),
                coactivo = g.Count(x => x.EnCobro),
                total = g.Sum(x => x.TotalAPagar ?? 0m),
            })
            .OrderByDescending(x => x.total)
            .ThenByDescending(x => x.conDeuda)
            .Take(15)
            .ToList();

        return Results.Ok(new { topSecretarias, porDepartamento });
    }
}

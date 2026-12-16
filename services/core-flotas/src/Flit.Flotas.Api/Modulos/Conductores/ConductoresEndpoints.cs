using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Conductores;

public sealed record FilaAsignacion(string? Placa, string? Conductor, DateOnly? Desde, DateOnly? Hasta);

public sealed record FilaLicencia(string? Conductor, string? Categoria, DateOnly? Vence);

public sealed record CargarConductoresRequest(List<FilaAsignacion>? Asignaciones, List<FilaLicencia>? Licencias);

/// <summary>
/// Módulo Conductores (F4, ADR-0102): cada conductor es un código interno de la empresa (sin nombres ni documentos), con la categoría y
/// el vencimiento de su licencia, y qué vehículo tuvo en qué fechas. Con eso cada comparendo se atribuye al conductor que tenía el
/// vehículo ese día. Migrado del router <c>conductores</c> de Kyverum. El tenedor cifrado de Kyverum no se migra: es dato personal de
/// un tercero y su uso (consultar portales de impuesto departamental) depende de integraciones de F5.
/// </summary>
internal static class ConductoresEndpoints
{
    private const int PorPagina = 50;
    private static readonly DateOnly Primera = new(1990, 1, 1);
    private static readonly DateOnly Ultima = new(2100, 12, 31);
    private static readonly string[] Vistas = ["todos", "vencida", "por_vencer", "con_pendientes"];

    public static void Map(RouteGroupBuilder api)
    {
        var c = api.MapGroup("/conductores");
        c.MapGet("/resumen", ResumenAsync).RequirePermiso(Permisos.ConductoresVer).WithName("ResumenConductores");
        c.MapGet("/", ListarAsync).RequirePermiso(Permisos.ConductoresVer).WithName("ListarConductores");
        c.MapGet("/{codigo}/comparendos", ComparendosAsync).RequirePermiso(Permisos.ConductoresVer).WithName("ComparendosDeConductor");
        c.MapPost("/carga", CargarAsync).RequirePermiso(Permisos.ConductoresGestionar).WithName("CargarConductores");
        c.MapDelete("/{codigo}", RetirarAsync).RequirePermiso(Permisos.ConductoresGestionar).WithName("RetirarConductor");
    }

    private static bool Pendiente(ComparendoDeFlota k) => string.Equals(k.Situacion, "Pendiente", StringComparison.OrdinalIgnoreCase);

    /// <summary>Atribuye cada comparendo al conductor que tenía la placa el día de la infracción; si hay dos, el de inicio más reciente.</summary>
    private static async Task<List<(ComparendoDeFlota K, string? Conductor, bool PlacaConAsignaciones)>> AtribuirAsync(FlotasDb db, IFuenteDeComparendos fuente, CancellationToken ct)
    {
        var placas = await db.Vehiculos.AsNoTracking().Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false);
        var lista = await fuente.ParaPlacasAsync(placas, ct).ConfigureAwait(false);
        if (lista.Count == 0)
            return [];
        var asignaciones = (await db.Asignaciones.AsNoTracking().ToListAsync(ct).ConfigureAwait(false)).ToLookup(a => a.Placa, StringComparer.Ordinal);
        return [.. lista.Select(k =>
        {
            var propias = asignaciones[k.Placa].ToList();
            var a = propias.Where(x => x.VigenteEl(k.Fecha)).OrderByDescending(x => x.Desde).ThenByDescending(x => x.CreadoEn).FirstOrDefault();
            return (k, a?.Conductor, propias.Count > 0);
        })];
    }

    private static string Estado(DateOnly? vence, DateOnly hoy)
    {
        if (vence is not { } v)
            return "sin_dato";
        var dias = v.DayNumber - hoy.DayNumber;
        return dias < 0 ? "vencida" : dias <= Vencimientos.AvisoDias ? "por_vencer" : "vigente";
    }

    private static async Task<IResult> ResumenAsync(FlotasDb db, IFuenteDeComparendos fuente, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var conductores = await db.Conductores.AsNoTracking().Select(c => c.LicenciaVence).ToListAsync(ct).ConfigureAwait(false);
        var asignados = await db.Asignaciones.AsNoTracking().Where(a => a.Desde <= hoy && (a.Hasta == null || a.Hasta >= hoy)).Select(a => a.Placa).Distinct().CountAsync(ct).ConfigureAwait(false);
        var atribuidos = await AtribuirAsync(db, fuente, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            conductores = conductores.Count,
            vencidas = conductores.Count(v => Estado(v, hoy) == "vencida"),
            porVencer = conductores.Count(v => Estado(v, hoy) == "por_vencer"),
            sinLicencia = conductores.Count(v => v is null),
            asignados,
            atribuidos = atribuidos.Count(x => x.Conductor is not null),
            atribuidosPendientes = atribuidos.Count(x => x.Conductor is not null && Pendiente(x.K)),
            sinConductor = atribuidos.Count(x => x.Conductor is null && x.PlacaConAsignaciones && Pendiente(x.K)),
            avisoDias = Vencimientos.AvisoDias,
        });
    }

    /// <summary>Conductores, de quien más comparendos pendientes acumula a quien menos.</summary>
    private static async Task<IResult> ListarAsync(string? q, string? ver, int? pagina, FlotasDb db, IFuenteDeComparendos fuente, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var vista = ver ?? "todos";
        if (!Vistas.Contains(vista, StringComparer.Ordinal))
            throw Validacion.Invalido("La vista no es válida.", "ver");
        var busqueda = (q ?? string.Empty).Trim().ToUpperInvariant();
        if (busqueda.Length > 20)
            throw Validacion.Invalido("La búsqueda puede tener máximo 20 caracteres.", "q");

        var conductores = await db.Conductores.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var asignaciones = await db.Asignaciones.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var suyos = (await AtribuirAsync(db, fuente, ct).ConfigureAwait(false)).Where(x => x.Conductor is not null).ToLookup(x => x.Conductor!, StringComparer.Ordinal);
        var placasDe = asignaciones.ToLookup(a => a.Conductor, StringComparer.Ordinal);

        var filas = conductores.Select(c =>
        {
            var mios = suyos[c.Codigo].ToList();
            var pend = mios.Where(x => Pendiente(x.K)).ToList();
            var codigos = mios.Select(x => x.K.CodigoInfraccion).Where(x => x is not null).GroupBy(x => x!).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).FirstOrDefault();
            return new
            {
                codigo = c.Codigo,
                categoria = c.Categoria,
                vence = c.LicenciaVence,
                estado = Estado(c.LicenciaVence, hoy),
                placas = placasDe[c.Codigo].Where(a => a.VigenteEl(hoy)).Select(a => a.Placa).Distinct().Order(StringComparer.Ordinal).ToList(),
                total = mios.Count,
                pendientes = pend.Count,
                valor = pend.Sum(x => x.K.Valor),
                ultimo = mios.Count == 0 ? (DateOnly?)null : mios.Max(x => x.K.Fecha),
                masFrecuente = codigos,
            };
        });
        if (busqueda.Length > 0)
            filas = filas.Where(f => f.codigo.Contains(busqueda, StringComparison.Ordinal) || placasDe[f.codigo].Any(a => a.Placa.Contains(busqueda, StringComparison.Ordinal)));
        filas = vista switch
        {
            "vencida" => filas.Where(f => f.estado == "vencida"),
            "por_vencer" => filas.Where(f => f.estado == "por_vencer"),
            "con_pendientes" => filas.Where(f => f.pendientes > 0),
            _ => filas,
        };
        var ordenadas = filas.OrderByDescending(f => f.pendientes).ThenByDescending(f => f.total).ThenBy(f => f.codigo, StringComparer.Ordinal).ToList();
        var p = Math.Clamp(pagina ?? 1, 1, 100_000);
        return Results.Ok(new { total = ordenadas.Count, porPagina = PorPagina, filas = ordenadas.Skip((p - 1) * PorPagina).Take(PorPagina).ToList() });
    }

    /// <summary>Los comparendos atribuidos a un conductor, para conversar con él o pedirle que asuma los de cámara.</summary>
    private static async Task<IResult> ComparendosAsync(string codigo, FlotasDb db, IFuenteDeComparendos fuente, CancellationToken ct)
    {
        var cod = Validacion.CodigoConductor(codigo, "codigo") ?? throw Validacion.Invalido("Indica el código del conductor.", "codigo");
        var atribuidos = await AtribuirAsync(db, fuente, ct).ConfigureAwait(false);
        var filas = atribuidos.Where(x => x.Conductor == cod).Select(x => x.K)
            .OrderByDescending(k => Pendiente(k)).ThenByDescending(k => k.Fecha).Take(500)
            .Select(k => new { k.Numero, k.Placa, k.Fecha, codigo = k.CodigoInfraccion, k.Descripcion, k.Situacion, k.Valor, pendiente = Pendiente(k) });
        return Results.Ok(filas);
    }

    /// <summary>Carga por tandas desde un archivo: asignaciones (placa, conductor, fechas) y, si vienen, licencias. Vacío no borra.</summary>
    private static async Task<IResult> CargarAsync(CargarConductoresRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var asignaciones = cuerpo?.Asignaciones ?? [];
        var licencias = cuerpo?.Licencias ?? [];
        if (asignaciones.Count + licencias.Count is 0 or > Validacion.MaximoFilasPorCarga * 2 || asignaciones.Count > Validacion.MaximoFilasPorCarga || licencias.Count > Validacion.MaximoFilasPorCarga)
            throw new ReglaException("LIMITE_SUPERADO", $"Una carga admite de 1 a {Validacion.MaximoFilasPorCarga} filas de cada tipo.") { Campo = "asignaciones" };

        var porAsignacion = new Dictionary<(string, string, DateOnly), DateOnly?>();
        foreach (var f in asignaciones)
        {
            var placa = Validacion.Placa(f.Placa, "asignaciones");
            var conductor = Validacion.CodigoConductor(f.Conductor, "asignaciones") ?? throw Validacion.Invalido("Una asignación no trae el código del conductor.", "asignaciones");
            if (f.Desde is not { } desde || desde < Primera || desde > Ultima)
                throw Validacion.Invalido("Una fecha de inicio no es válida.", "asignaciones");
            if (f.Hasta is { } hasta && (hasta < desde || hasta > Ultima))
                throw Validacion.Invalido("La fecha de fin es anterior al inicio o no es válida.", "asignaciones");
            porAsignacion[(placa, conductor, desde)] = f.Hasta;
        }

        var porLicencia = new Dictionary<string, (string? Categoria, DateOnly? Vence)>(StringComparer.Ordinal);
        foreach (var f in licencias)
        {
            var conductor = Validacion.CodigoConductor(f.Conductor, "licencias") ?? throw Validacion.Invalido("Una licencia no trae el código del conductor.", "licencias");
            var categoria = string.IsNullOrWhiteSpace(f.Categoria) ? null : Validacion.Elegir(f.Categoria.Trim().ToUpperInvariant(), Categorias.Licencia, "La categoría de licencia no es válida.", "licencias");
            if (f.Vence is { } v && (v < Primera || v > Ultima))
                throw Validacion.Invalido("Una fecha de vencimiento de licencia no es válida.", "licencias");
            var previo = porLicencia.GetValueOrDefault(conductor);
            porLicencia[conductor] = (categoria ?? previo.Categoria, f.Vence ?? previo.Vence);
        }

        var ahora = reloj.GetUtcNow();
        var codigos = porAsignacion.Keys.Select(k => k.Item2).Concat(porLicencia.Keys).Distinct(StringComparer.Ordinal).ToList();
        var existentes = await db.Conductores.Where(c => codigos.Contains(c.Codigo)).ToDictionaryAsync(c => c.Codigo, StringComparer.Ordinal, ct).ConfigureAwait(false);
        var nuevos = 0;
        foreach (var codigo in codigos.Where(c => !existentes.ContainsKey(c)))
        {
            var c = new Conductor { TenantId = empresa, Codigo = codigo, CreadoEn = ahora, ActualizadoEn = ahora };
            db.Conductores.Add(c);
            existentes[codigo] = c;
            nuevos++;
        }

        var licenciasActualizadas = 0;
        foreach (var (codigo, (categoria, vence)) in porLicencia)
        {
            var c = existentes[codigo];
            if (categoria is null && vence is null)
                continue;
            c.Categoria = categoria ?? c.Categoria;
            c.LicenciaVence = vence ?? c.LicenciaVence;
            c.ActualizadoEn = ahora;
            licenciasActualizadas++;
        }

        var placas = porAsignacion.Keys.Select(k => k.Item1).Distinct().ToList();
        var previas = (await db.Asignaciones.Where(a => placas.Contains(a.Placa)).ToListAsync(ct).ConfigureAwait(false)).ToDictionary(a => (a.Placa, a.Conductor, a.Desde));
        var asignacionesGuardadas = 0;
        foreach (var ((placa, conductor, desde), hasta) in porAsignacion)
        {
            if (previas.TryGetValue((placa, conductor, desde), out var a))
                a.Hasta = hasta;
            else
                db.Asignaciones.Add(new Asignacion { TenantId = empresa, Placa = placa, Conductor = conductor, Desde = desde, Hasta = hasta, CreadoEn = ahora });
            asignacionesGuardadas++;
        }

        Auditoria.Registrar(db, empresa, actor, "conductores.cargados", new { conductoresNuevos = nuevos, licencias = licenciasActualizadas, asignaciones = asignacionesGuardadas }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { conductoresNuevos = nuevos, licencias = licenciasActualizadas, asignaciones = asignacionesGuardadas });
    }

    /// <summary>Retira un conductor y sus asignaciones (en cascada). No toca los comparendos: son de Comparendos.</summary>
    private static async Task<IResult> RetirarAsync(string codigo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var cod = Validacion.CodigoConductor(codigo, "codigo") ?? throw Validacion.Invalido("Indica el código del conductor.", "codigo");
        var c = await db.Conductores.FirstOrDefaultAsync(x => x.Codigo == cod, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El conductor");
        var asignaciones = await db.Asignaciones.Where(a => a.Conductor == cod).ToListAsync(ct).ConfigureAwait(false);
        db.Asignaciones.RemoveRange(asignaciones);
        db.Conductores.Remove(c);
        Auditoria.Registrar(db, empresa, actor, "conductores.retirado", new { asignaciones = asignaciones.Count }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }
}

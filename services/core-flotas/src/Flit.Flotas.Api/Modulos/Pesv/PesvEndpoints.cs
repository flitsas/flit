using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Conductores;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Reportes;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Pesv;

public sealed record GuardarConfigRequest(int? Misionalidad, int? Conductores, int? Colaboradores, int? Contratistas, int? Vehiculos, string? CargoLider);

public sealed record GuardarPasoRequest(int? Anio, int? Paso, string? Estado, string? Evidencia, string? Responsable, DateOnly? Revisado);

public sealed record CrearMetaRequest(int? Anio, string? Descripcion, int? Indicador);

public sealed record MarcarMetaRequest(bool? Alcanzada);

public sealed record CrearActividadRequest(int? Anio, int? Paso, string? Tipo, string? Descripcion, string? Responsable, DateOnly? Programada);

public sealed record EjecutarRequest(DateOnly? Fecha);

public sealed record GuardarMedicionRequest(int? Anio, int? Indicador, string? Periodo, decimal? Numerador, decimal? Denominador, string? Nota);

public sealed record CrearHallazgoRequest(int? Anio, string? Origen, string? Descripcion, string? Accion, string? Responsable, DateOnly? Vence);

/// <summary>
/// Módulo PESV (F4, ADR-0102): Plan Estratégico de Seguridad Vial (Res. 40595 de 2022): nivel por tamaño, avance de los 24 pasos por
/// año, metas, plan anual, hallazgos y los 13 indicadores mínimos. Los que dependen de datos de Flotas (siniestros, kilometraje, metas,
/// plan, auditoría) los calcula el sistema; los demás se registran a mano por periodo. Los responsables van por cargo, nunca por nombre.
/// </summary>
internal static class PesvEndpoints
{
    private static readonly string[] QueSeQuita = ["meta", "actividad", "hallazgo"];

    public static void Map(RouteGroupBuilder api)
    {
        var p = api.MapGroup("/pesv");
        p.MapGet("/tablero", TableroAsync).RequirePermiso(Permisos.PesvVer).WithName("TableroPesv");
        p.MapGet("/indicadores", IndicadoresAsync).RequirePermiso(Permisos.PesvVer).WithName("IndicadoresPesv");
        p.MapGet("/infracciones", InfraccionesAsync).RequirePermiso(Permisos.PesvVer).WithName("InfraccionesPesv");
        p.MapGet("/reporte/{anio:int}/pdf", ReportePdfAsync).RequirePermiso(Permisos.PesvVer).WithName("ReporteAnualPesvPdf");
        p.MapPut("/config", GuardarConfigAsync).RequirePermiso(Permisos.PesvGestionar).WithName("GuardarConfigPesv");
        p.MapPut("/pasos", GuardarPasoAsync).RequirePermiso(Permisos.PesvGestionar).WithName("GuardarPasoPesv");
        p.MapPost("/metas", CrearMetaAsync).RequirePermiso(Permisos.PesvGestionar).WithName("CrearMetaPesv");
        p.MapPut("/metas/{id:guid}", MarcarMetaAsync).RequirePermiso(Permisos.PesvGestionar).WithName("MarcarMetaPesv");
        p.MapPost("/actividades", CrearActividadAsync).RequirePermiso(Permisos.PesvGestionar).WithName("CrearActividadPesv");
        p.MapPut("/actividades/{id:guid}/ejecutar", EjecutarActividadAsync).RequirePermiso(Permisos.PesvGestionar).WithName("EjecutarActividadPesv");
        p.MapPut("/mediciones", GuardarMedicionAsync).RequirePermiso(Permisos.PesvGestionar).WithName("GuardarMedicionPesv");
        p.MapPost("/hallazgos", CrearHallazgoAsync).RequirePermiso(Permisos.PesvGestionar).WithName("CrearHallazgoPesv");
        p.MapPut("/hallazgos/{id:guid}/cerrar", CerrarHallazgoAsync).RequirePermiso(Permisos.PesvGestionar).WithName("CerrarHallazgoPesv");
        p.MapDelete("/{que}/{id:guid}", QuitarAsync).RequirePermiso(Permisos.PesvGestionar).WithName("QuitarPesv");
    }

    private static int Anio(int? anio, DateOnly hoy)
    {
        var a = anio ?? hoy.Year;
        return a is >= 2022 and <= 2100 ? a : throw Validacion.Invalido("El año no es válido.", "anio");
    }

    private static DateOnly Dia(DateOnly? valor, string campo) =>
        valor is { } v && v >= new DateOnly(2022, 1, 1) && v <= new DateOnly(2100, 12, 31) ? v : throw Validacion.Invalido("La fecha no es válida.", campo);

    private static string Obligatorio(string? valor, int maximo, string nombre, string campo)
    {
        var t = (valor ?? string.Empty).Trim();
        if (t.Length < 3)
            throw Validacion.Invalido($"Escribe {nombre}.", campo);
        return t.Length > maximo ? throw Validacion.Invalido($"{nombre} puede tener máximo {maximo} caracteres.", campo) : t;
    }

    private static int Conteo(int? valor, string campo) =>
        valor is >= 0 and <= 1_000_000 ? valor.Value : throw Validacion.Invalido("La cantidad no es válida.", campo);

    /// <summary>Configuración, tamaño y nivel del PESV. Sin vehículos propios, cuentan los de la flota en el inventario.</summary>
    private static async Task<Situacion> SituacionAsync(FlotasDb db, CancellationToken ct)
    {
        var cfg = await db.PesvConfigs.AsNoTracking().FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var enFlota = await db.Vehiculos.AsNoTracking().CountAsync(v => v.EstadoActivo == EstadosActivo.Activo || v.EstadoActivo == EstadosActivo.PorAclarar, ct).ConfigureAwait(false);
        var codigos = await db.Conductores.AsNoTracking().CountAsync(ct).ConfigureAwait(false);
        var misionalidad = cfg?.Misionalidad ?? 2;
        var vehiculos = cfg?.Vehiculos ?? enFlota;
        var conductores = cfg is { Conductores: > 0 } ? cfg.Conductores : codigos;
        return new Situacion(cfg is not null, misionalidad, vehiculos, enFlota, cfg?.Vehiculos, conductores, cfg?.Colaboradores ?? 0, cfg?.Contratistas ?? 0, cfg?.CargoLider, NivelesPesv.Calcular(misionalidad, vehiculos, conductores));
    }

    private sealed record Situacion(bool Configurado, int Misionalidad, int Vehiculos, int VehiculosFlota, int? VehiculosPropios, int Conductores, int Colaboradores, int Contratistas, string? CargoLider, string? Nivel);

    private static async Task<List<object>> PasosAsync(FlotasDb db, int anio, string? nivel, CancellationToken ct)
    {
        var filas = await db.PesvPasos.AsNoTracking().Where(x => x.Anio == anio).ToDictionaryAsync(x => x.Paso, ct).ConfigureAwait(false);
        return [.. CatalogoPesv.Pasos.Select(p =>
        {
            var aplica = CatalogoPesv.PasoAplica(p.N, nivel);
            filas.TryGetValue(p.N, out var f);
            return (object)new { n = p.N, nombre = p.Nombre, fase = p.Fase, niveles = p.Niveles, aplica, estado = f?.Estado ?? (aplica ? "pendiente" : "no_aplica"), evidencia = f?.Evidencia, responsable = f?.Responsable, revisado = f?.Revisado };
        })];
    }

    private static async Task<IResult> TableroAsync(int? anio, FlotasDb db, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var a = Anio(anio, hoy);
        var sit = await SituacionAsync(db, ct).ConfigureAwait(false);
        var pasos = await PasosAsync(db, a, sit.Nivel, ct).ConfigureAwait(false);
        var metas = await db.PesvMetas.AsNoTracking().Where(x => x.Anio == a).OrderBy(x => x.CreadoEn).Select(x => new { x.Id, x.Descripcion, x.Indicador, x.Alcanzada }).ToListAsync(ct).ConfigureAwait(false);
        var actividades = await db.PesvActividades.AsNoTracking().Where(x => x.Anio == a).OrderBy(x => x.Programada).ThenBy(x => x.CreadoEn).Select(x => new { x.Id, x.Paso, x.Tipo, x.Descripcion, x.Responsable, x.Programada, x.Ejecutada }).ToListAsync(ct).ConfigureAwait(false);
        var hallazgos = await db.PesvHallazgos.AsNoTracking().Where(x => x.Anio == a).ToListAsync(ct).ConfigureAwait(false);
        var ordenados = hallazgos.OrderBy(h => h.Cerrado is not null).ThenBy(h => h.Vence ?? DateOnly.MaxValue).ThenBy(h => h.CreadoEn)
            .Select(h => new { h.Id, h.Origen, h.Descripcion, h.Accion, h.Responsable, h.Vence, h.Cerrado }).ToList();
        var aplicables = pasos.Select(p => (dynamic)p).Where(p => p.aplica && p.estado != "no_aplica").ToList();
        return Results.Ok(new
        {
            anio = a,
            hoy,
            sit.Configurado,
            sit.Misionalidad,
            sit.Vehiculos,
            sit.VehiculosFlota,
            sit.VehiculosPropios,
            sit.Conductores,
            sit.Colaboradores,
            sit.Contratistas,
            sit.CargoLider,
            sit.Nivel,
            pasos,
            avance = new { cumplidos = aplicables.Count(p => p.estado == "cumplido"), enCurso = aplicables.Count(p => p.estado == "en_curso"), aplicables = aplicables.Count },
            metas,
            actividades,
            hallazgos = ordenados,
            atrasadas = actividades.Count(x => x.Ejecutada is null && x.Programada < hoy),
            hallazgosAbiertos = hallazgos.Count(h => h.Cerrado is null),
            hallazgosVencidos = hallazgos.Count(h => h.Cerrado is null && h.Vence is { } v && v < hoy),
        });
    }

    private static async Task<IResult> IndicadoresAsync(int? anio, FlotasDb db, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var a = Anio(anio, hoy);
        var sit = await SituacionAsync(db, ct).ConfigureAwait(false);
        return Results.Ok(new { anio = a, sit.Nivel, indicadores = await IndicadoresDeAsync(db, a, sit.Nivel, hoy, ct).ConfigureAwait(false) });
    }

    private sealed record Valor(string Periodo, double? Cifra, string Detalle);

    /// <summary>Los 13 indicadores de un año: por trimestre y en el año, calculados o tomados de lo registrado a mano.</summary>
    private static async Task<List<object>> IndicadoresDeAsync(FlotasDb db, int anio, string? nivel, DateOnly hoy, CancellationToken ct)
    {
        var desde = new DateOnly(anio, 1, 1);
        var hasta = new DateOnly(anio + 1, 1, 1);
        var siniestros = await db.Siniestros.AsNoTracking().Where(s => s.Ocurrido >= desde && s.Ocurrido < hasta && s.Tipo != "hurto").ToListAsync(ct).ConfigureAwait(false);
        var metas = await db.PesvMetas.AsNoTracking().Where(m => m.Anio == anio).ToListAsync(ct).ConfigureAwait(false);
        var actividades = await db.PesvActividades.AsNoTracking().Where(m => m.Anio == anio).ToListAsync(ct).ConfigureAwait(false);
        var hallazgos = await db.PesvHallazgos.AsNoTracking().Where(m => m.Anio == anio && m.Origen == "auditoria").ToListAsync(ct).ConfigureAwait(false);
        var mediciones = await db.PesvMediciones.AsNoTracking().Where(m => m.Anio == anio).ToListAsync(ct).ConfigureAwait(false);
        var lecturas = await db.Lecturas.AsNoTracking().Where(l => l.Leido < hasta).Select(l => new { l.Placa, l.Leido, l.Kilometraje }).ToListAsync(ct).ConfigureAwait(false);

        // Kilómetros por trimestre y vehículo: la última lectura del trimestre menos la última anterior a él (o la primera del trimestre).
        double Km(int? t)
        {
            var total = 0d;
            foreach (var trimestre in t is { } uno ? [uno] : new[] { 1, 2, 3, 4 })
            {
                var ini = new DateOnly(anio, (trimestre - 1) * 3 + 1, 1);
                var fin = ini.AddMonths(3);
                foreach (var g in lecturas.Where(l => l.Leido < fin).GroupBy(l => l.Placa, StringComparer.Ordinal))
                {
                    var dentro = g.Where(l => l.Leido >= ini).ToList();
                    if (dentro.Count == 0)
                        continue;
                    var final = g.Max(l => l.Kilometraje);
                    var previas = g.Where(l => l.Leido < ini).Select(l => l.Kilometraje).ToList();
                    var inicio = previas.Count > 0 ? previas.Max() : dentro.Min(l => l.Kilometraje);
                    total += Math.Max(final - inicio, 0);
                }
            }

            return total;
        }

        IEnumerable<Siniestro> Sin(int? t, string? tipo = null) =>
            siniestros.Where(s => (t is null || CatalogoPesv.TrimestreDe(s.Ocurrido) == t) && (tipo is null || s.Tipo == tipo));

        static string Etiqueta(int? t) => t is null ? "A" : $"T{t}";

        (int Ejecutadas, int Programadas) Plan(string[]? tipos, int? t)
        {
            var filas = actividades.Where(x => (tipos is null || tipos.Contains(x.Tipo, StringComparer.Ordinal)) && (t is null || CatalogoPesv.TrimestreDe(x.Programada) == t) && x.Programada <= hoy).ToList();
            return (filas.Count(x => x.Ejecutada is not null), filas.Count);
        }

        int?[] periodos = [1, 2, 3, 4, null];

        List<Valor> Calculado(int n)
        {
            switch (n)
            {
                case 1:
                    return [.. periodos.Select(t =>
                    {
                        var total = Sin(t).Count();
                        var km = Km(t);
                        var porNivel = string.Join(", ", CatalogoPesv.NivelesPerdida.Select(x => $"{x.Texto.ToLowerInvariant()} {Sin(t, x.Clave).Count()}"));
                        return new Valor(Etiqueta(t), CatalogoPesv.TasaSiniestros(total, km), km > 0 ? $"{total} siniestros en {km:N0} km ({porNivel})" : $"{total} siniestros; sin kilometraje registrado no se puede calcular la tasa");
                    })];
                case 2:
                    return [.. periodos.Select(t => new Valor(Etiqueta(t), (double)Sin(t).Sum(s => (s.CostoDirecto ?? 0) + (s.CostoIndirecto ?? 0)),
                        string.Join(", ", CatalogoPesv.NivelesPerdida.Select(x => $"{x.Texto.ToLowerInvariant()} ${Sin(t, x.Clave).Sum(s => (s.CostoDirecto ?? 0) + (s.CostoIndirecto ?? 0)):N0}"))))];
                case 4:
                    var alcanzadas = metas.Count(m => m.Alcanzada == true);
                    return [new Valor("A", CatalogoPesv.Porcentaje(alcanzadas, metas.Count), $"{alcanzadas} de {metas.Count} metas alcanzadas")];
                case 5:
                    return [.. periodos.Select(t => { var r = Plan(null, t); return new Valor(Etiqueta(t), CatalogoPesv.Porcentaje(r.Ejecutadas, r.Programadas), $"{r.Ejecutadas} de {r.Programadas} actividades programadas a la fecha"); })];
                case 10:
                    return [.. periodos.Select(t => { var r = Plan(["mantenimiento"], t); return new Valor(Etiqueta(t), CatalogoPesv.Porcentaje(r.Ejecutadas, r.Programadas), $"{r.Ejecutadas} de {r.Programadas} actividades de mantenimiento preventivo programadas a la fecha"); })];
                case 11:
                    return [.. periodos.Select(t => { var r = Plan(["formacion"], t); return new Valor(Etiqueta(t), CatalogoPesv.Porcentaje(r.Ejecutadas, r.Programadas), $"{r.Ejecutadas} de {r.Programadas} capacitaciones programadas a la fecha"); })];
                case 13:
                    var cerradas = hallazgos.Count(h => h.Cerrado is not null);
                    return [new Valor("A", CatalogoPesv.Porcentaje(cerradas, hallazgos.Count), $"{cerradas} de {hallazgos.Count} no conformidades de auditoría cerradas")];
                default:
                    return [];
            }
        }

        return [.. CatalogoPesv.Indicadores.Select(ind => (object)new
        {
            n = ind.N,
            nombre = ind.Nombre,
            formula = ind.Formula,
            frecuencia = ind.Frecuencia,
            niveles = ind.Niveles,
            fuente = ind.Fuente,
            unidad = ind.Unidad,
            aplica = nivel is not null && ind.Niveles.Contains(nivel, StringComparer.Ordinal),
            valores = ind.Fuente == "sistema" ? Calculado(ind.N).Select(v => new { periodo = v.Periodo, valor = v.Cifra, detalle = v.Detalle }).ToList() : [],
            manuales = mediciones.Where(m => m.Indicador == ind.N).OrderBy(m => m.Periodo, StringComparer.Ordinal).Select(m => new
            {
                periodo = m.Periodo,
                numerador = m.Numerador,
                denominador = m.Denominador,
                nota = m.Nota,
                valor = ind.Unidad == "%" ? (m.Denominador is null ? (double?)null : CatalogoPesv.Porcentaje((double)m.Numerador, (double)m.Denominador.Value)) : (double)m.Numerador,
            }).ToList(),
        })];
    }

    /// <summary>Infracciones del año por código, de los vehículos de la organización (paso 20, literal k del reporte anual).</summary>
    private static async Task<IResult> InfraccionesAsync(int? anio, FlotasDb db, IFuenteDeComparendos fuente, TimeProvider reloj, CancellationToken ct)
    {
        var a = Anio(anio, FlotaEndpoints.Hoy(reloj));
        var placas = await db.Vehiculos.AsNoTracking().Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false);
        var lista = (await fuente.ParaPlacasAsync(placas, ct).ConfigureAwait(false)).Where(k => k.Fecha.Year == a).ToList();
        var asignaciones = (await db.Asignaciones.AsNoTracking().ToListAsync(ct).ConfigureAwait(false)).ToLookup(x => x.Placa, StringComparer.Ordinal);
        var filas = lista.GroupBy(k => k.CodigoInfraccion ?? "Sin código").Select(g => new
        {
            codigo = g.Key,
            descripcion = g.Select(k => k.Descripcion).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d)),
            n = g.Count(),
            conConductor = g.Count(k => asignaciones[k.Placa].Any(x => x.VigenteEl(k.Fecha))),
            valor = g.Sum(k => k.Valor),
        }).OrderByDescending(x => x.n).ThenBy(x => x.codigo, StringComparer.Ordinal);
        return Results.Ok(filas);
    }

    private static async Task<IResult> GuardarConfigAsync(GuardarConfigRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var mision = cuerpo?.Misionalidad is 1 or 2 ? cuerpo.Misionalidad.Value : throw Validacion.Invalido("La misionalidad debe ser 1 o 2.", "misionalidad");
        var conductores = Conteo(cuerpo.Conductores, "conductores");
        var colaboradores = Conteo(cuerpo.Colaboradores, "colaboradores");
        var contratistas = Conteo(cuerpo.Contratistas, "contratistas");
        int? vehiculos = cuerpo.Vehiculos is null ? null : Conteo(cuerpo.Vehiculos, "vehiculos");
        var cargo = Validacion.Texto(cuerpo.CargoLider, 120, "El cargo del líder", "cargoLider");
        var ahora = reloj.GetUtcNow();
        var cfg = await db.PesvConfigs.FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (cfg is null)
        {
            cfg = new PesvConfig { TenantId = empresa };
            db.PesvConfigs.Add(cfg);
        }

        cfg.Misionalidad = mision;
        cfg.Conductores = conductores;
        cfg.Colaboradores = colaboradores;
        cfg.Contratistas = contratistas;
        cfg.Vehiculos = vehiculos;
        cfg.CargoLider = cargo;
        cfg.ActualizadoEn = ahora;
        cfg.ActualizadoPor = actor;
        Auditoria.Registrar(db, empresa, actor, "pesv.config", new { misionalidad = mision }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> GuardarPasoAsync(GuardarPasoRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var hoy = FlotaEndpoints.Hoy(reloj);
        var anio = Anio(cuerpo?.Anio ?? throw Validacion.Invalido("Indica el año.", "anio"), hoy);
        var paso = cuerpo.Paso is >= 1 and <= 24 ? cuerpo.Paso.Value : throw Validacion.Invalido("El paso debe estar entre 1 y 24.", "paso");
        var estado = Validacion.Elegir(cuerpo.Estado, CatalogoPesv.EstadosPaso, "El estado no es válido.", "estado");
        var evidencia = Validacion.Texto(cuerpo.Evidencia, 600, "La evidencia", "evidencia");
        var responsable = Validacion.Texto(cuerpo.Responsable, 120, "El responsable", "responsable");
        DateOnly? revisado = cuerpo.Revisado is null ? null : Dia(cuerpo.Revisado, "revisado");
        var ahora = reloj.GetUtcNow();
        var fila = await db.PesvPasos.FirstOrDefaultAsync(x => x.Anio == anio && x.Paso == paso, ct).ConfigureAwait(false);
        if (fila is null)
        {
            fila = new PesvPaso { TenantId = empresa, Anio = anio, Paso = paso };
            db.PesvPasos.Add(fila);
        }

        fila.Estado = estado;
        fila.Evidencia = evidencia;
        fila.Responsable = responsable;
        fila.Revisado = revisado;
        fila.ActualizadoEn = ahora;
        fila.ActualizadoPor = actor;
        Auditoria.Registrar(db, empresa, actor, "pesv.paso", new { anio, paso, estado }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> CrearMetaAsync(CrearMetaRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var anio = Anio(cuerpo?.Anio ?? throw Validacion.Invalido("Indica el año.", "anio"), FlotaEndpoints.Hoy(reloj));
        var descripcion = Obligatorio(cuerpo.Descripcion, 300, "la meta", "descripcion");
        if (cuerpo.Indicador is < 1 or > 13)
            throw Validacion.Invalido("El indicador debe estar entre 1 y 13.", "indicador");
        var meta = new PesvMeta { TenantId = empresa, Anio = anio, Descripcion = descripcion, Indicador = cuerpo.Indicador, CreadoEn = reloj.GetUtcNow() };
        db.PesvMetas.Add(meta);
        Auditoria.Registrar(db, empresa, actor, "pesv.meta", new { meta = meta.Id }, meta.CreadoEn);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { meta.Id });
    }

    private static async Task<IResult> MarcarMetaAsync(Guid id, MarcarMetaRequest cuerpo, FlotasDb db, CancellationToken ct)
    {
        var meta = await db.PesvMetas.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La meta");
        meta.Alcanzada = cuerpo?.Alcanzada;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> CrearActividadAsync(CrearActividadRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var anio = Anio(cuerpo?.Anio ?? throw Validacion.Invalido("Indica el año.", "anio"), FlotaEndpoints.Hoy(reloj));
        if (cuerpo.Paso is < 1 or > 24)
            throw Validacion.Invalido("El paso debe estar entre 1 y 24.", "paso");
        var tipo = Validacion.Elegir(cuerpo.Tipo ?? "general", CatalogoPesv.TiposActividad, "El tipo de actividad no es válido.", "tipo");
        var descripcion = Obligatorio(cuerpo.Descripcion, 300, "la actividad", "descripcion");
        var programada = Dia(cuerpo.Programada, "programada");
        if (programada.Year != anio)
            throw Validacion.Invalido("La fecha programada debe ser del año del plan.", "programada");
        var a = new PesvActividad
        {
            TenantId = empresa,
            Anio = anio,
            Paso = cuerpo.Paso,
            Tipo = tipo,
            Descripcion = descripcion,
            Responsable = Validacion.Texto(cuerpo.Responsable, 120, "El responsable", "responsable"),
            Programada = programada,
            CreadoEn = reloj.GetUtcNow(),
        };
        db.PesvActividades.Add(a);
        Auditoria.Registrar(db, empresa, actor, "pesv.actividad", new { actividad = a.Id }, a.CreadoEn);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { a.Id });
    }

    private static async Task<IResult> EjecutarActividadAsync(Guid id, EjecutarRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var hoy = FlotaEndpoints.Hoy(reloj);
        DateOnly? fecha = cuerpo?.Fecha is null ? null : Dia(cuerpo.Fecha, "fecha");
        if (fecha > hoy)
            throw Validacion.Invalido("La fecha de ejecución no puede ser futura.", "fecha");
        var a = await db.PesvActividades.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La actividad");
        a.Ejecutada = fecha;
        Auditoria.Registrar(db, empresa, actor, "pesv.actividad_ejecutada", new { actividad = id, ejecutada = fecha }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> GuardarMedicionAsync(GuardarMedicionRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var anio = Anio(cuerpo?.Anio ?? throw Validacion.Invalido("Indica el año.", "anio"), FlotaEndpoints.Hoy(reloj));
        var n = cuerpo.Indicador is >= 1 and <= 13 ? cuerpo.Indicador.Value : throw Validacion.Invalido("El indicador debe estar entre 1 y 13.", "indicador");
        var periodo = cuerpo.Periodo ?? string.Empty;
        if (!PeriodoValido(periodo))
            throw Validacion.Invalido("El periodo no es válido.", "periodo");
        var ind = CatalogoPesv.Indicadores[n - 1];
        if (ind.Fuente == "sistema")
            throw Validacion.Invalido("Este indicador lo calcula el sistema con los datos de la plataforma.", "indicador");
        var numerador = cuerpo.Numerador is >= 0 and <= 1e13m ? cuerpo.Numerador.Value : throw Validacion.Invalido("El numerador no es válido.", "numerador");
        if (cuerpo.Denominador is < 0 or > 1e13m)
            throw Validacion.Invalido("El denominador no es válido.", "denominador");
        if (ind.Unidad == "%" && cuerpo.Denominador is null or 0)
            throw Validacion.Invalido("Indica el denominador: sin él no se puede calcular el porcentaje.", "denominador");
        if (ind.Unidad == "%" && numerador > cuerpo.Denominador)
            throw Validacion.Invalido("El numerador no puede ser mayor que el denominador.", "numerador");
        var nota = Validacion.Texto(cuerpo.Nota, 300, "La nota", "nota");
        var ahora = reloj.GetUtcNow();
        var fila = await db.PesvMediciones.FirstOrDefaultAsync(x => x.Anio == anio && x.Indicador == n && x.Periodo == periodo, ct).ConfigureAwait(false);
        if (fila is null)
        {
            fila = new PesvMedicion { TenantId = empresa, Anio = anio, Indicador = n, Periodo = periodo };
            db.PesvMediciones.Add(fila);
        }

        fila.Numerador = numerador;
        fila.Denominador = cuerpo.Denominador;
        fila.Nota = nota;
        fila.ActualizadoEn = ahora;
        fila.ActualizadoPor = actor;
        Auditoria.Registrar(db, empresa, actor, "pesv.medicion", new { anio, indicador = n, periodo }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    /// <summary><c>A</c> (año), <c>T1</c>..<c>T4</c> o <c>M01</c>..<c>M12</c>.</summary>
    internal static bool PeriodoValido(string p) =>
        p == "A" || (p.Length == 2 && p[0] == 'T' && p[1] is >= '1' and <= '4') || (p.Length == 3 && p[0] == 'M' && int.TryParse(p.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 12);

    private static async Task<IResult> CrearHallazgoAsync(CrearHallazgoRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var anio = Anio(cuerpo?.Anio ?? throw Validacion.Invalido("Indica el año.", "anio"), FlotaEndpoints.Hoy(reloj));
        var h = new PesvHallazgo
        {
            TenantId = empresa,
            Anio = anio,
            Origen = Validacion.Elegir(cuerpo.Origen, CatalogoPesv.OrigenesHallazgo, "El origen del hallazgo no es válido.", "origen"),
            Descripcion = Obligatorio(cuerpo.Descripcion, 400, "el hallazgo", "descripcion"),
            Accion = Validacion.Texto(cuerpo.Accion, 400, "La acción", "accion"),
            Responsable = Validacion.Texto(cuerpo.Responsable, 120, "El responsable", "responsable"),
            Vence = cuerpo.Vence is null ? null : Dia(cuerpo.Vence, "vence"),
            CreadoEn = reloj.GetUtcNow(),
        };
        db.PesvHallazgos.Add(h);
        Auditoria.Registrar(db, empresa, actor, "pesv.hallazgo", new { hallazgo = h.Id, origen = h.Origen }, h.CreadoEn);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { h.Id });
    }

    private static async Task<IResult> CerrarHallazgoAsync(Guid id, EjecutarRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        DateOnly? fecha = cuerpo?.Fecha is null ? null : Dia(cuerpo.Fecha, "fecha");
        if (fecha > FlotaEndpoints.Hoy(reloj))
            throw Validacion.Invalido("La fecha de cierre no puede ser futura.", "fecha");
        var h = await db.PesvHallazgos.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El hallazgo");
        h.Cerrado = fecha;
        Auditoria.Registrar(db, empresa, actor, "pesv.hallazgo_cerrado", new { hallazgo = id, cerrado = fecha }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    /// <summary>Quita una meta, una actividad o un hallazgo registrado por error.</summary>
    private static async Task<IResult> QuitarAsync(string que, Guid id, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        if (!QueSeQuita.Contains(que, StringComparer.Ordinal))
            throw Validacion.Invalido("Solo se quitan metas, actividades u hallazgos.", "que");
        switch (que)
        {
            case "meta":
                db.PesvMetas.Remove(await db.PesvMetas.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La meta"));
                break;
            case "actividad":
                db.PesvActividades.Remove(await db.PesvActividades.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La actividad"));
                break;
            default:
                db.PesvHallazgos.Remove(await db.PesvHallazgos.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El hallazgo"));
                break;
        }

        Auditoria.Registrar(db, empresa, actor, $"pesv.{que}_quitada", new { id }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    /// <summary>Borrador del Reporte Anual PESV en PDF (Resolución 40595 de 2022).</summary>
    private static async Task<IResult> ReportePdfAsync(int anio, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var a = Anio(anio, hoy);
        var sit = await SituacionAsync(db, ct).ConfigureAwait(false);
        var pasosDb = await db.PesvPasos.AsNoTracking().Where(x => x.Anio == a).ToDictionaryAsync(x => x.Paso, ct).ConfigureAwait(false);
        var metas = await db.PesvMetas.AsNoTracking().Where(x => x.Anio == a).ToListAsync(ct).ConfigureAwait(false);
        var actividades = await db.PesvActividades.AsNoTracking().Where(x => x.Anio == a).ToListAsync(ct).ConfigureAwait(false);
        var hallazgos = await db.PesvHallazgos.AsNoTracking().Where(x => x.Anio == a).ToListAsync(ct).ConfigureAwait(false);

        var filas = CatalogoPesv.Pasos.Select(cat =>
        {
            pasosDb.TryGetValue(cat.N, out var g);
            var aplica = sit.Nivel is null || cat.Niveles.Contains(sit.Nivel, StringComparer.Ordinal);
            var est = !aplica ? "No aplica" : (g?.Estado ?? "pendiente") switch
            {
                "cumplido" => "Cumplido",
                "en_curso" => "En curso",
                "no_aplica" => "No aplica",
                _ => "Pendiente",
            };
            return new Constancias.PasoReportePesv(cat.N, cat.Fase, cat.Nombre, est, g?.Evidencia, g?.Responsable);
        }).ToList();

        var aplicables = CatalogoPesv.Pasos.Count(cat => sit.Nivel is null || cat.Niveles.Contains(sit.Nivel, StringComparer.Ordinal));
        var cumplidos = filas.Count(f => f.Estado == "Cumplido");
        var nivelTexto = sit.Nivel switch { "basico" => "Básico", "estandar" => "Estándar", "avanzado" => "Avanzado", _ => "Sin obligación por tamaño" };

        var pdf = Constancias.ReportePesv(
            usuario.EmpresaNombre ?? "Empresa", a, ZonaBogota.Local(reloj.GetUtcNow()), nivelTexto, sit.CargoLider,
            sit.Vehiculos, sit.Conductores, cumplidos, aplicables,
            metas.Count(m => m.Alcanzada == true), metas.Count,
            actividades.Count(x => x.Ejecutada is not null), actividades.Count,
            hallazgos.Count(h => h.Cerrado is not null), hallazgos.Count,
            filas);
        return Results.File(pdf, "application/pdf", $"reporte-pesv-{a}.pdf");
    }
}

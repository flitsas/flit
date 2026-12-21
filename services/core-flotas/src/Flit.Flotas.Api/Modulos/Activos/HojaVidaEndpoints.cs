using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Activos;

/// <summary>
/// Hoja de vida del vehículo (F2): siniestros declarados, mantenimientos y lecturas del odómetro, a mano o por archivo. No se guardan
/// personas: un siniestro cuenta heridos y fallecidos y, si se sabe, el conductor va por su código interno. Migrado del router
/// <c>hojaVida</c> de Kyverum.
/// </summary>
internal static class HojaVidaEndpoints
{
    private const int PorPagina = 50;

    public static void Map(RouteGroupBuilder activos)
    {
        activos.MapGet("/siniestros", ListarSiniestrosAsync).RequirePermiso(Permisos.ActivosVer).WithName("ListarSiniestros");
        activos.MapPost("/siniestros", (SiniestroRequest c, FlotasDb db, UsuarioActual u, TimeProvider r, CancellationToken ct) => GuardarSiniestroAsync(null, c, db, u, r, ct))
            .RequirePermiso(Permisos.ActivosGestionar).WithName("RegistrarSiniestro");
        activos.MapPut("/siniestros/{id:guid}", (Guid id, SiniestroRequest c, FlotasDb db, UsuarioActual u, TimeProvider r, CancellationToken ct) => GuardarSiniestroAsync(id, c, db, u, r, ct))
            .RequirePermiso(Permisos.ActivosGestionar).WithName("CorregirSiniestro");
        activos.MapDelete("/siniestros/{id:guid}", QuitarSiniestroAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("QuitarSiniestro");
        activos.MapPost("/siniestros/carga", CargarSiniestrosAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("CargarSiniestros");

        activos.MapGet("/mantenimientos", ListarMantenimientosAsync).RequirePermiso(Permisos.ActivosVer).WithName("ListarMantenimientos");
        activos.MapPost("/mantenimientos", RegistrarMantenimientoAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("RegistrarMantenimiento");
        activos.MapPut("/mantenimientos/{id:guid}", CorregirMantenimientoAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("CorregirMantenimiento");
        activos.MapDelete("/mantenimientos/{id:guid}", QuitarMantenimientoAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("QuitarMantenimiento");
        activos.MapPost("/mantenimientos/carga", CargarMantenimientosAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("CargarMantenimientos");

        activos.MapPost("/lecturas", RegistrarLecturaAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("RegistrarLectura");
    }

    // ── Proyecciones (compartidas con la ficha) ──────────────────────────────────────────────────────────────────────────
    internal static object DeSiniestro(Siniestro s) => new
    {
        s.Id, s.Placa, s.Ocurrido, s.Municipio, s.Tipo, s.Heridos, s.Fallecidos, s.Laboral, s.Conductor,
        directo = s.CostoDirecto, indirecto = s.CostoIndirecto, s.Indemnizado, s.Reclamo, s.Origen, s.Nota,
    };

    internal static object DeMantenimiento(Mantenimiento m) => new
    {
        m.Id, m.Placa, m.Fecha, m.Kilometraje, m.Tipo, descripcion = m.Descripcion.Length == 0 ? null : m.Descripcion, m.Taller, m.Costo, m.Origen,
    };

    /// <summary>
    /// Registra una lectura del odómetro si es coherente con las vecinas (no menor que una anterior ni mayor que una posterior); si
    /// ya hay una del mismo día, queda la mayor. Devuelve false si se descarta por incoherente.
    /// </summary>
    internal static bool RegistrarLectura(FlotasDb db, List<LecturaOdometro> conocidas, Guid empresa, string placa, DateOnly leido, int km, string origen, DateTimeOffset ahora)
    {
        var propias = conocidas.Where(l => l.Placa == placa).ToList();
        if (propias.Any(l => l.Leido < leido && l.Kilometraje > km) || propias.Any(l => l.Leido > leido && l.Kilometraje < km))
            return false;
        var delDia = propias.FirstOrDefault(l => l.Leido == leido);
        if (delDia is null)
        {
            var nueva = new LecturaOdometro { TenantId = empresa, Placa = placa, Leido = leido, Kilometraje = km, Origen = origen, CreadoEn = ahora };
            db.Lecturas.Add(nueva);
            conocidas.Add(nueva);
        }
        else if (km > delDia.Kilometraje)
        {
            delDia.Kilometraje = km;
            delDia.Origen = origen;
        }

        return true;
    }

    private static ReglaException OdometroIncoherente() =>
        new("ODOMETRO_INCOHERENTE", "El kilometraje no es coherente con las lecturas anteriores o posteriores: el odómetro no retrocede.") { Campo = "kilometraje" };

    private static async Task EnFlotaAsync(FlotasDb db, string placa, CancellationToken ct) => _ = await ActivosEndpoints.VehiculoAsync(db, placa, ct).ConfigureAwait(false);

    // ── Siniestros ───────────────────────────────────────────────────────────────────────────────────────────────────────
    private static async Task<IResult> ListarSiniestrosAsync(FlotasDb db, TimeProvider reloj, string? q, string? tipo, int? pagina, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var consulta = db.Siniestros.AsNoTracking();
        if (Placas.Normalizar(q ?? string.Empty) is { Length: > 0 } buscada)
        {
            var patron = $"%{buscada}%";
            consulta = consulta.Where(s => s.Placa.Contains(buscada) || (s.Municipio != null && EF.Functions.ILike(s.Municipio, patron)));
        }
        if (!string.IsNullOrEmpty(tipo))
        {
            var t = Validacion.Elegir(tipo, TiposSiniestro.Todos, "El tipo no es válido.", "tipo");
            consulta = consulta.Where(s => s.Tipo == t);
        }

        var desde = hoy.AddDays(-365);
        var graves = TiposSiniestro.Graves;
        var anio = await db.Siniestros.AsNoTracking().Where(s => s.Ocurrido >= desde).ToListAsync(ct).ConfigureAwait(false);
        var total = await consulta.CountAsync(ct).ConfigureAwait(false);
        var filas = await consulta.OrderByDescending(s => s.Ocurrido).ThenByDescending(s => s.CreadoEn)
            .Skip((Math.Max(pagina ?? 1, 1) - 1) * PorPagina).Take(PorPagina).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            total,
            porPagina = PorPagina,
            ultimoAnio = new
            {
                siniestros = anio.Count,
                graves = anio.Count(s => graves.Contains(s.Tipo)),
                heridos = anio.Sum(s => s.Heridos),
                fallecidos = anio.Sum(s => s.Fallecidos),
                costo = anio.Sum(s => (s.CostoDirecto ?? 0) + (s.CostoIndirecto ?? 0)),
                indemnizado = anio.Sum(s => s.Indemnizado ?? 0),
                enTramite = anio.Count(s => s.Reclamo == "en_tramite"),
                vehiculos = anio.Select(s => s.Placa).Distinct().Count(),
            },
            filas = filas.Select(DeSiniestro),
        });
    }

    public sealed record SiniestroRequest(
        string? Placa, DateOnly? Ocurrido, string? Municipio, string? Tipo, int? Heridos, int? Fallecidos, bool? Laboral, string? Conductor,
        decimal? CostoDirecto, decimal? CostoIndirecto, decimal? Indemnizado, string? Reclamo, string? Origen, string? Nota);

    private static async Task<IResult> GuardarSiniestroAsync(Guid? id, SiniestroRequest c, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(c);
        var hoy = FlotaEndpoints.Hoy(reloj);
        var placa = Validacion.Placa(c.Placa);
        var ocurrido = Validacion.Pasado(c.Ocurrido, hoy, "ocurrido");
        var tipo = Validacion.Elegir(c.Tipo, TiposSiniestro.Todos, "Elige el tipo de siniestro.", "tipo");
        var heridos = c.Heridos ?? 0;
        var fallecidos = c.Fallecidos ?? 0;
        Validacion.Cantidad(heridos, "heridos");
        Validacion.Cantidad(fallecidos, "fallecidos");
        if (tipo == "fatalidad" && fallecidos == 0)
            throw Validacion.Invalido("Un siniestro con víctimas fatales necesita el número de fallecidos.", "fallecidos");
        if (tipo is "heridos_leves" or "heridos_graves" && heridos == 0)
            throw Validacion.Invalido("Indica cuántos heridos hubo.", "heridos");
        var origen = Validacion.Elegir(c.Origen, OrigenesSiniestro.Todos, "Indica quién reportó el siniestro.", "origen");
        var reclamo = Validacion.Elegir(c.Reclamo ?? "sin_reclamo", Reclamos.Todos, "El estado de la reclamación no es válido.", "reclamo");
        await EnFlotaAsync(db, placa, ct).ConfigureAwait(false);

        var ahora = reloj.GetUtcNow();
        Siniestro s;
        if (id is { } existente)
            s = await db.Siniestros.FirstOrDefaultAsync(x => x.Id == existente, ct).ConfigureAwait(false)
                ?? throw ReglaException.NoEncontrado("El siniestro");
        else
        {
            s = new Siniestro { TenantId = empresa, CreadoEn = ahora, CreadoPor = actor };
            db.Siniestros.Add(s);
        }

        s.Placa = placa;
        s.Ocurrido = ocurrido;
        s.Municipio = Validacion.Texto(c.Municipio, 80, "El municipio", "municipio");
        s.Tipo = tipo;
        s.Heridos = heridos;
        s.Fallecidos = fallecidos;
        s.Laboral = c.Laboral;
        s.Conductor = Validacion.CodigoConductor(c.Conductor);
        s.CostoDirecto = Validacion.Pesos(c.CostoDirecto, "costoDirecto");
        s.CostoIndirecto = Validacion.Pesos(c.CostoIndirecto, "costoIndirecto");
        s.Indemnizado = Validacion.Pesos(c.Indemnizado, "indemnizado");
        s.Reclamo = reclamo;
        s.Origen = origen;
        s.Nota = Validacion.Texto(c.Nota, 300, "La nota", "nota");
        s.ActualizadoEn = ahora;
        Auditoria.Registrar(db, empresa, actor, id is null ? "siniestros.registrado" : "siniestros.corregido", new { placa, tipo }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { id = s.Id });
    }

    private static async Task<IResult> QuitarSiniestroAsync(Guid id, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var s = await db.Siniestros.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El siniestro");
        db.Siniestros.Remove(s);
        Auditoria.Registrar(db, empresa, actor, "siniestros.quitado", new { placa = s.Placa }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    public sealed record FilaSiniestro(string? Placa, DateOnly? Ocurrido, string? Tipo, int? Heridos, int? Fallecidos, string? Municipio, decimal? CostoDirecto, decimal? Indemnizado, string? Reclamo);

    public sealed record CargarSiniestrosRequest(IReadOnlyList<FilaSiniestro>? Filas, string? Origen);

    /// <summary>Carga por archivo de los siniestros de la aseguradora. El mismo siniestro (placa, fecha y tipo) no se repite.</summary>
    private static async Task<IResult> CargarSiniestrosAsync(CargarSiniestrosRequest c, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var filas = c?.Filas ?? [];
        if (filas.Count is 0 or > Validacion.MaximoFilasPorCarga)
            throw new ReglaException("LIMITE_SUPERADO", $"Una carga admite de 1 a {Validacion.MaximoFilasPorCarga} filas.") { Campo = "filas" };
        var origen = Validacion.Elegir(c!.Origen, OrigenesSiniestro.Todos, "Indica quién reportó los siniestros.", "origen");
        var hoy = FlotaEndpoints.Hoy(reloj);
        var ahora = reloj.GetUtcNow();

        var validas = filas.Select(f =>
        {
            Validacion.Cantidad(f.Heridos ?? 0, "filas");
            Validacion.Cantidad(f.Fallecidos ?? 0, "filas");
            return new
            {
                Placa = Validacion.Placa(f.Placa, "filas"),
                Ocurrido = Validacion.Pasado(f.Ocurrido, hoy, "filas"),
                Tipo = Validacion.Elegir(f.Tipo, TiposSiniestro.Todos, "El tipo de siniestro no es válido.", "filas"),
                Heridos = f.Heridos ?? 0,
                Fallecidos = f.Fallecidos ?? 0,
                Municipio = Validacion.Texto(f.Municipio, 80, "El municipio", "filas"),
                Costo = Validacion.Pesos(f.CostoDirecto, "filas"),
                Indemnizado = Validacion.Pesos(f.Indemnizado, "filas"),
                Reclamo = Validacion.Elegir(f.Reclamo ?? "sin_reclamo", Reclamos.Todos, "El estado de la reclamación no es válido.", "filas"),
            };
        }).ToList();

        var placas = validas.Select(v => v.Placa).Distinct().ToList();
        var enFlota = (await db.Vehiculos.AsNoTracking().Where(v => placas.Contains(v.Placa)).Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var existentes = (await db.Siniestros.AsNoTracking().Where(s => placas.Contains(s.Placa)).Select(s => new { s.Placa, s.Ocurrido, s.Tipo }).ToListAsync(ct).ConfigureAwait(false))
            .Select(s => (s.Placa, s.Ocurrido, s.Tipo)).ToHashSet();
        int nuevos = 0, fuera = 0;
        foreach (var v in validas)
        {
            if (!enFlota.Contains(v.Placa))
            {
                fuera++;
                continue;
            }

            if (!existentes.Add((v.Placa, v.Ocurrido, v.Tipo)))
                continue;
            db.Siniestros.Add(new Siniestro
            {
                TenantId = empresa, Placa = v.Placa, Ocurrido = v.Ocurrido, Tipo = v.Tipo, Heridos = v.Heridos, Fallecidos = v.Fallecidos, Municipio = v.Municipio,
                CostoDirecto = v.Costo, Indemnizado = v.Indemnizado, Reclamo = v.Reclamo, Origen = origen, CreadoEn = ahora, CreadoPor = actor, ActualizadoEn = ahora,
            });
            nuevos++;
        }

        Auditoria.Registrar(db, empresa, actor, "siniestros.cargados", new { origen, nuevos, fueraDeFlota = fuera }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { nuevos, yaEstaban = validas.Count - nuevos - fuera, fueraDeFlota = fuera });
    }

    // ── Mantenimientos ───────────────────────────────────────────────────────────────────────────────────────────────────
    private static async Task<IResult> ListarMantenimientosAsync(FlotasDb db, TimeProvider reloj, string? q, string? tipo, int? pagina, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var consulta = db.Mantenimientos.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var buscada = q.Trim().ToUpperInvariant();
            var patron = $"%{buscada.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            consulta = consulta.Where(m => m.Placa.Contains(buscada) || (m.Taller != null && EF.Functions.ILike(m.Taller, patron)) || EF.Functions.ILike(m.Descripcion, patron));
        }

        if (!string.IsNullOrEmpty(tipo))
        {
            var t = Validacion.Elegir(tipo, TiposMantenimiento.Todos, "El tipo no es válido.", "tipo");
            consulta = consulta.Where(m => m.Tipo == t);
        }

        var desde = hoy.AddDays(-365);
        var anio = await db.Mantenimientos.AsNoTracking().Where(m => m.Fecha >= desde).Select(m => new { m.Tipo, m.Costo, m.Placa }).ToListAsync(ct).ConfigureAwait(false);
        var flota = await db.Vehiculos.CountAsync(v => v.EstadoActivo == EstadosActivo.Activo || v.EstadoActivo == EstadosActivo.PorAclarar, ct).ConfigureAwait(false);
        var total = await consulta.CountAsync(ct).ConfigureAwait(false);
        var filas = await consulta.OrderByDescending(m => m.Fecha).ThenByDescending(m => m.CreadoEn)
            .Skip((Math.Max(pagina ?? 1, 1) - 1) * PorPagina).Take(PorPagina).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            total,
            porPagina = PorPagina,
            ultimoAnio = new
            {
                preventivos = anio.Count(m => m.Tipo == "preventivo"),
                correctivos = anio.Count(m => m.Tipo == "correctivo"),
                costo = anio.Sum(m => m.Costo ?? 0),
                vehiculos = anio.Select(m => m.Placa).Distinct().Count(),
                flota,
            },
            filas = filas.Select(DeMantenimiento),
        });
    }

    public sealed record MantenimientoRequest(string? Placa, DateOnly? Fecha, int? Kilometraje, string? Tipo, string? Descripcion, string? Taller, decimal? Costo);

    /// <summary>Registra un mantenimiento; si trae kilometraje, queda también como lectura del odómetro de ese día.</summary>
    private static async Task<IResult> RegistrarMantenimientoAsync(MantenimientoRequest c, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(c);
        var placa = Validacion.Placa(c.Placa);
        var fecha = Validacion.Pasado(c.Fecha, FlotaEndpoints.Hoy(reloj), "fecha");
        var tipo = Validacion.Elegir(c.Tipo, TiposMantenimiento.Todos, "Elige si fue preventivo o correctivo.", "tipo");
        var km = Validacion.Kilometraje(c.Kilometraje, "kilometraje");
        var descripcion = Validacion.Texto(c.Descripcion, 300, "La descripción", "descripcion") ?? string.Empty;
        await EnFlotaAsync(db, placa, ct).ConfigureAwait(false);
        if (await db.Mantenimientos.AnyAsync(m => m.Placa == placa && m.Fecha == fecha && m.Tipo == tipo && m.Descripcion == descripcion, ct).ConfigureAwait(false))
            throw new ReglaException("YA_REGISTRADO", "Ese mantenimiento ya está registrado para esa placa y esa fecha.", StatusCodes.Status409Conflict);

        var ahora = reloj.GetUtcNow();
        var m = new Mantenimiento
        {
            TenantId = empresa, Placa = placa, Fecha = fecha, Kilometraje = km, Tipo = tipo, Descripcion = descripcion,
            Taller = Validacion.Texto(c.Taller, 80, "El taller", "taller"), Costo = Validacion.Pesos(c.Costo, "costo"), Origen = "empresa", CreadoEn = ahora, CreadoPor = actor,
        };
        db.Mantenimientos.Add(m);
        if (km is { } k)
        {
            var lecturas = await db.Lecturas.Where(l => l.Placa == placa).ToListAsync(ct).ConfigureAwait(false);
            if (!RegistrarLectura(db, lecturas, empresa, placa, fecha, k, "mantenimiento", ahora))
                throw OdometroIncoherente();
        }

        Auditoria.Registrar(db, empresa, actor, "mantenimientos.registrado", new { placa, tipo }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { id = m.Id });
    }

    private static async Task<IResult> CorregirMantenimientoAsync(Guid id, MantenimientoRequest c, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(c);
        var m = await db.Mantenimientos.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El mantenimiento");
        var placa = Validacion.Placa(c.Placa);
        var fecha = Validacion.Pasado(c.Fecha, FlotaEndpoints.Hoy(reloj), "fecha");
        var tipo = Validacion.Elegir(c.Tipo, TiposMantenimiento.Todos, "Elige si fue preventivo o correctivo.", "tipo");
        var km = Validacion.Kilometraje(c.Kilometraje, "kilometraje");
        var descripcion = Validacion.Texto(c.Descripcion, 300, "La descripción", "descripcion") ?? string.Empty;
        await EnFlotaAsync(db, placa, ct).ConfigureAwait(false);

        m.Placa = placa;
        m.Fecha = fecha;
        m.Tipo = tipo;
        m.Kilometraje = km;
        m.Descripcion = descripcion;
        m.Taller = Validacion.Texto(c.Taller, 80, "El taller", "taller");
        m.Costo = Validacion.Pesos(c.Costo, "costo");
        Auditoria.Registrar(db, empresa, actor, "mantenimientos.corregido", new { placa, tipo }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { id = m.Id });
    }

    private static async Task<IResult> QuitarMantenimientoAsync(Guid id, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var m = await db.Mantenimientos.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El mantenimiento");
        db.Mantenimientos.Remove(m);
        Auditoria.Registrar(db, empresa, actor, "mantenimientos.quitado", new { placa = m.Placa }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    public sealed record FilaMantenimiento(string? Placa, DateOnly? Fecha, string? Tipo, int? Kilometraje, string? Descripcion, string? Taller, decimal? Costo);

    public sealed record CargarMantenimientosRequest(IReadOnlyList<FilaMantenimiento>? Filas);

    /// <summary>Carga por archivo de los mantenimientos del taller. Una fila ya cargada no se duplica; su kilometraje alimenta el odómetro.</summary>
    private static async Task<IResult> CargarMantenimientosAsync(CargarMantenimientosRequest c, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var filas = c?.Filas ?? [];
        if (filas.Count is 0 or > Validacion.MaximoFilasPorCarga)
            throw new ReglaException("LIMITE_SUPERADO", $"Una carga admite de 1 a {Validacion.MaximoFilasPorCarga} filas.") { Campo = "filas" };
        var hoy = FlotaEndpoints.Hoy(reloj);
        var ahora = reloj.GetUtcNow();
        var validas = filas.Select(f => new
        {
            Placa = Validacion.Placa(f.Placa, "filas"),
            Fecha = Validacion.Pasado(f.Fecha, hoy, "filas"),
            Tipo = Validacion.Elegir(f.Tipo, TiposMantenimiento.Todos, "El tipo de mantenimiento no es válido.", "filas"),
            Km = Validacion.Kilometraje(f.Kilometraje, "filas"),
            Descripcion = Validacion.Texto(f.Descripcion, 300, "La descripción", "filas") ?? string.Empty,
            Taller = Validacion.Texto(f.Taller, 80, "El taller", "filas"),
            Costo = Validacion.Pesos(f.Costo, "filas"),
        }).ToList();

        var placas = validas.Select(v => v.Placa).Distinct().ToList();
        var enFlota = (await db.Vehiculos.AsNoTracking().Where(v => placas.Contains(v.Placa)).Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var existentes = (await db.Mantenimientos.AsNoTracking().Where(m => placas.Contains(m.Placa)).Select(m => new { m.Placa, m.Fecha, m.Tipo, m.Descripcion }).ToListAsync(ct).ConfigureAwait(false))
            .Select(m => (m.Placa, m.Fecha, m.Tipo, m.Descripcion)).ToHashSet();
        var lecturas = await db.Lecturas.Where(l => placas.Contains(l.Placa)).ToListAsync(ct).ConfigureAwait(false);
        int nuevos = 0, fuera = 0;
        foreach (var v in validas)
        {
            if (!enFlota.Contains(v.Placa))
            {
                fuera++;
                continue;
            }

            if (!existentes.Add((v.Placa, v.Fecha, v.Tipo, v.Descripcion)))
                continue;
            db.Mantenimientos.Add(new Mantenimiento
            {
                TenantId = empresa, Placa = v.Placa, Fecha = v.Fecha, Kilometraje = v.Km, Tipo = v.Tipo, Descripcion = v.Descripcion, Taller = v.Taller, Costo = v.Costo,
                Origen = "archivo", CreadoEn = ahora, CreadoPor = actor,
            });
            nuevos++;
            if (v.Km is { } km)
                RegistrarLectura(db, lecturas, empresa, v.Placa, v.Fecha, km, "mantenimiento", ahora);
        }

        Auditoria.Registrar(db, empresa, actor, "mantenimientos.cargados", new { nuevos, fueraDeFlota = fuera }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { nuevos, yaEstaban = validas.Count - nuevos - fuera, fueraDeFlota = fuera });
    }

    // ── Odómetro ─────────────────────────────────────────────────────────────────────────────────────────────────────────
    public sealed record LecturaRequest(string? Placa, DateOnly? Leido, int? Kilometraje);

    /// <summary>Una lectura del odómetro. No puede ser menor que una anterior ni mayor que una posterior; el mismo día se corrige.</summary>
    private static async Task<IResult> RegistrarLecturaAsync(LecturaRequest c, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(c);
        var placa = Validacion.Placa(c.Placa);
        var leido = Validacion.Pasado(c.Leido, FlotaEndpoints.Hoy(reloj), "leido");
        var km = Validacion.Kilometraje(c.Kilometraje, "kilometraje") ?? throw Validacion.Invalido("Indica el kilometraje.", "kilometraje");
        await EnFlotaAsync(db, placa, ct).ConfigureAwait(false);
        var lecturas = await db.Lecturas.Where(l => l.Placa == placa).ToListAsync(ct).ConfigureAwait(false);
        // Un mismo día se corrige (vale lo nuevo); contra las demás fechas se exige coherencia.
        var delDia = lecturas.FirstOrDefault(l => l.Leido == leido);
        if (lecturas.Any(l => l.Leido < leido && l.Kilometraje > km) || lecturas.Any(l => l.Leido > leido && l.Kilometraje < km))
            throw OdometroIncoherente();
        if (delDia is null)
            db.Lecturas.Add(new LecturaOdometro { TenantId = empresa, Placa = placa, Leido = leido, Kilometraje = km, Origen = "empresa", CreadoEn = reloj.GetUtcNow() });
        else
        {
            delDia.Kilometraje = km;
            delDia.Origen = "empresa";
        }

        Auditoria.Registrar(db, empresa, actor, "odometro.registrado", new { placa, leido }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }
}

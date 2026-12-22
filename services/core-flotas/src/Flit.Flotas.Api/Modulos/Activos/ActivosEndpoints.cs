using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Activos;

/// <summary>
/// Módulo Activos (F2, ADR-0102): riesgo de cada vehículo para la empresa propietaria, su ficha, la conciliación del estado en el
/// inventario y la carga masiva de datos del activo. Migrado del router <c>activos</c> de Kyverum. Las señales de comparendos e
/// impuesto llegan por <see cref="IFuentesDeSenales"/> (F5).
/// </summary>
internal static class ActivosEndpoints
{
    private const int TamanoPagina = 50;
    private const int MaximoPagina = 200;

    private static readonly Dictionary<string, string[]> Grupos = new(StringComparer.Ordinal)
    {
        ["documentos_vencidos"] = [RiesgoActivo.ClaveSoatVencido, RiesgoActivo.ClaveRtmVencida],
        ["con_pendientes"] = [RiesgoActivo.ClavePendientes, RiesgoActivo.ClaveCobroCoactivo],
    };

    public static void Map(RouteGroupBuilder api)
    {
        var activos = api.MapGroup("/activos");
        activos.MapGet("/resumen", ResumenAsync).RequirePermiso(Permisos.ActivosVer).WithName("ResumenActivos");
        activos.MapGet("/vehiculos", ListarAsync).RequirePermiso(Permisos.ActivosVer).WithName("ListarActivos");
        activos.MapGet("/conciliacion", ConciliacionAsync).RequirePermiso(Permisos.ActivosVer).WithName("ListarConciliacionActivos");
        activos.MapPut("/conciliacion", ConciliarLoteAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("ConciliarLoteActivos");
        activos.MapGet("/vehiculos/{placa}", FichaAsync).RequirePermiso(Permisos.ActivosVer).WithName("FichaActivo");
        activos.MapPut("/vehiculos/{placa}", GuardarDatosAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("GuardarDatosActivo");
        activos.MapPut("/vehiculos/{placa}/estado", CambiarEstadoAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("CambiarEstadoActivo");
        activos.MapPost("/datos", CargarDatosAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("CargarDatosActivos");
        HojaVidaEndpoints.Map(activos);
    }

    internal static async Task<Vehiculo> VehiculoAsync(FlotasDb db, string placa, CancellationToken ct) =>
        await db.Vehiculos.FirstOrDefaultAsync(v => v.Placa == placa, ct).ConfigureAwait(false)
        ?? throw new ReglaException("NO_EN_FLOTA", $"{placa} no está en la flota de la empresa.", StatusCodes.Status404NotFound);

    private static async Task<IResult> ResumenAsync(FlotasDb db, CalculadoraRiesgo riesgo, TimeProvider reloj, string? grupo, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var universo = await riesgo.TodosAsync(hoy, null, ct).ConfigureAwait(false);
        var propiosCount = universo.Count(a => a.EsPropio);
        var administradosCount = universo.Count - propiosCount;
        var todos = string.Equals(grupo, "propios", StringComparison.OrdinalIgnoreCase)
            ? universo.Where(a => a.EsPropio).ToList()
            : string.Equals(grupo, "administrados", StringComparison.OrdinalIgnoreCase)
                ? universo.Where(a => !a.EsPropio).ToList()
                : universo;
        var placasGrupo = todos.Select(a => a.Placa).ToHashSet(StringComparer.Ordinal);
        var desde = hoy.AddDays(-365);
        var sinAnio = await db.Siniestros.AsNoTracking().Where(s => s.Ocurrido >= desde)
            .Select(s => new { s.Placa, s.CostoDirecto, s.CostoIndirecto, s.Indemnizado }).ToListAsync(ct).ConfigureAwait(false);
        var mantAnio = await db.Mantenimientos.AsNoTracking().Where(m => m.Fecha >= desde)
            .Select(m => new { m.Placa, Costo = m.Costo ?? 0m }).ToListAsync(ct).ConfigureAwait(false);
        var siniestrosNeto = sinAnio.Where(s => placasGrupo.Contains(s.Placa)).Sum(s => Math.Max(0m, (s.CostoDirecto ?? 0m) + (s.CostoIndirecto ?? 0m) - (s.Indemnizado ?? 0m)));
        var mantenimiento = mantAnio.Where(m => placasGrupo.Contains(m.Placa)).Sum(m => m.Costo);
        var motivos = todos.SelectMany(a => a.Motivos)
            .GroupBy(m => m.Clave)
            .Select(g => new { clave = g.Key, texto = g.First().Texto, nivel = g.First().Nivel, vehiculos = g.Count() })
            .OrderByDescending(m => m.vehiculos)
            .ToList();

        return Results.Ok(new
        {
            total = todos.Count,
            propios = propiosCount,
            administrados = administradosCount,
            alto = todos.Count(a => a.Nivel == Nivel.Alto),
            medio = todos.Count(a => a.Nivel == Nivel.Medio),
            bajo = todos.Count(a => a.Nivel == Nivel.Bajo),
            porEstado = EstadosActivo.Todos.ToDictionary(e => e, e => todos.Count(a => a.Estado == e)),
            porMotivo = motivos.ToDictionary(m => m.clave, m => m.vehiculos),
            motivos,
            costo12m = new { total = siniestrosNeto + mantenimiento, siniestrosNeto, mantenimiento },
        });
    }

    private static async Task<IResult> ListarAsync(
        FlotasDb db, CalculadoraRiesgo riesgo, TimeProvider reloj, string? q, string? nivel, string? estado, string? motivo, string? grupo, int? pagina, int? tamano, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        IEnumerable<ActivoConRiesgo> filas = await riesgo.TodosAsync(hoy, null, ct).ConfigureAwait(false);
        if (string.Equals(grupo, "propios", StringComparison.OrdinalIgnoreCase))
            filas = filas.Where(a => a.EsPropio);
        else if (string.Equals(grupo, "administrados", StringComparison.OrdinalIgnoreCase))
            filas = filas.Where(a => !a.EsPropio);
        if (Placas.Normalizar(q ?? string.Empty) is { Length: > 0 } buscada)
            filas = filas.Where(a => a.Placa.Contains(buscada, StringComparison.Ordinal));
        if (!string.IsNullOrEmpty(nivel))
        {
            var n = Validacion.Elegir(nivel, ["alto", "medio", "bajo"], "El nivel no es válido.", "nivel");
            filas = filas.Where(a => RiesgoActivo.Codigo(a.Nivel) == n);
        }

        if (!string.IsNullOrEmpty(estado))
        {
            var e = Validacion.Elegir(estado, EstadosActivo.Todos, "El estado no es válido.", "estado");
            filas = filas.Where(a => a.Estado == e);
        }

        if (!string.IsNullOrEmpty(motivo))
        {
            var claves = Grupos.TryGetValue(motivo, out var grupoMotivo) ? grupoMotivo : [motivo];
            filas = filas.Where(a => a.Motivos.Any(m => claves.Contains(m.Clave, StringComparer.Ordinal)));
        }

        var ordenadas = filas.OrderByDescending(a => a.Nivel).ThenBy(a => a.Placa, StringComparer.Ordinal).ToList();
        var porPagina = Math.Clamp(tamano ?? TamanoPagina, 1, MaximoPagina);
        var paginaFilas = ordenadas.Skip((Math.Max(pagina ?? 1, 1) - 1) * porPagina).Take(porPagina).ToList();
        var placasPagina = paginaFilas.Select(a => a.Placa).ToList();
        var desde = hoy.AddDays(-365);
        var sinPorPlaca = (await db.Siniestros.AsNoTracking().Where(s => placasPagina.Contains(s.Placa) && s.Ocurrido >= desde)
            .Select(s => new { s.Placa, Neto = (s.CostoDirecto ?? 0m) + (s.CostoIndirecto ?? 0m) - (s.Indemnizado ?? 0m) }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(s => s.Placa).ToDictionary(g => g.Key, g => g.Sum(x => Math.Max(0m, x.Neto)), StringComparer.Ordinal);
        var mantPorPlaca = (await db.Mantenimientos.AsNoTracking().Where(m => placasPagina.Contains(m.Placa) && m.Fecha >= desde)
            .Select(m => new { m.Placa, Costo = m.Costo ?? 0m }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(m => m.Placa).ToDictionary(g => g.Key, g => g.Sum(x => x.Costo), StringComparer.Ordinal);

        return Results.Ok(new
        {
            total = ordenadas.Count,
            filas = paginaFilas.Select(a => new
            {
                a.Id, a.Placa, a.Marca, a.Linea, a.Estado,
                esActivoPropio = a.EsPropio,
                nivel = RiesgoActivo.Codigo(a.Nivel),
                motivos = a.Motivos,
                costo12m = sinPorPlaca.GetValueOrDefault(a.Placa) + mantPorPlaca.GetValueOrDefault(a.Placa),
            }),
        });
    }

    private static async Task<IResult> ConciliacionAsync(FlotasDb db, string? filtro, string? q, CancellationToken ct)
    {
        var todos = await db.Vehiculos.AsNoTracking().OrderBy(v => v.Placa)
            .Select(v => new { v.Id, v.Placa, v.Marca, v.Linea, v.EstadoActivo, v.EstadoNota, v.EstadoDesde, v.DocumentosResultado })
            .ToListAsync(ct).ConfigureAwait(false);
        var porConciliar = todos.Where(v => v.DocumentosResultado == "otro_propietario" && v.EstadoActivo == EstadosActivo.Activo).ToList();
        var porAclarar = todos.Where(v => v.EstadoActivo == EstadosActivo.PorAclarar).ToList();
        var fuera = todos.Where(v => EstadosActivo.FueraDelInventario.Contains(v.EstadoActivo)).ToList();

        var seleccion = (filtro ?? "por_conciliar") switch
        {
            "por_aclarar" => porAclarar,
            "fuera" => fuera,
            _ => porConciliar,
        };
        if (Placas.Normalizar(q ?? string.Empty) is { Length: > 0 } buscada)
            seleccion = seleccion.Where(v => v.Placa.Contains(buscada, StringComparison.Ordinal)).ToList();

        return Results.Ok(new
        {
            conteos = new { porConciliar = porConciliar.Count, porAclarar = porAclarar.Count, fuera = fuera.Count },
            filas = seleccion.Select(v => new
            {
                v.Id, v.Placa, v.Marca, v.Linea,
                estado = v.EstadoActivo,
                nota = v.EstadoNota,
                desde = v.EstadoDesde,
                otroPropietario = v.DocumentosResultado == "otro_propietario",
            }),
        });
    }

    public sealed record ConciliarLoteRequest(IReadOnlyList<string>? Placas, string? Estado, string? Nota, DateOnly? Desde);

    private static async Task<IResult> ConciliarLoteAsync(
        ConciliarLoteRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(cuerpo);
        var placas = (cuerpo.Placas ?? []).Select(p => Validacion.Placa(p, "placas")).Distinct(StringComparer.Ordinal).ToList();
        if (placas.Count is 0 or > 500)
            throw new ReglaException("LIMITE_SUPERADO", "Selecciona entre 1 y 500 placas para conciliar en lote.") { Campo = "placas" };
        var estado = Validacion.Elegir(cuerpo.Estado, EstadosActivo.Todos, "Elige el estado del vehículo.", "estado");
        var nota = Validacion.Texto(cuerpo.Nota, 300, "La nota", "nota");
        var hoy = FlotaEndpoints.Hoy(reloj);
        if (cuerpo.Desde is { } desde && (desde > hoy || desde < new DateOnly(1990, 1, 1)))
            throw Validacion.Invalido("La fecha no es válida o es futura.", "desde");

        var vehiculos = await db.Vehiculos.Where(v => placas.Contains(v.Placa)).ToListAsync(ct).ConfigureAwait(false);
        var ahora = reloj.GetUtcNow();
        foreach (var v in vehiculos)
        {
            v.EstadoActivo = estado;
            v.EstadoNota = nota;
            v.EstadoDesde = cuerpo.Desde;
            v.EstadoAt = ahora;
            v.EstadoPor = actor;
        }

        Auditoria.Registrar(db, empresa, actor, "activos.conciliacion.lote", new { estado, actualizados = vehiculos.Count }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, actualizados = vehiculos.Count, estado });
    }

    private static async Task<IResult> FichaAsync(string placa, FlotasDb db, CalculadoraRiesgo riesgo, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var v = await db.Vehiculos.AsNoTracking().FirstOrDefaultAsync(x => x.Placa == p, ct).ConfigureAwait(false)
            ?? throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);
        var hoy = FlotaEndpoints.Hoy(reloj);
        var calculado = (await riesgo.TodosAsync(hoy, p, ct).ConfigureAwait(false)).Single();
        var siniestros = await db.Siniestros.AsNoTracking().Where(s => s.Placa == p).OrderByDescending(s => s.Ocurrido).ThenByDescending(s => s.CreadoEn).Take(50)
            .ToListAsync(ct).ConfigureAwait(false);
        var mantenimientos = await db.Mantenimientos.AsNoTracking().Where(m => m.Placa == p).OrderByDescending(m => m.Fecha).ThenByDescending(m => m.CreadoEn).Take(50)
            .ToListAsync(ct).ConfigureAwait(false);
        var lecturas = await db.Lecturas.AsNoTracking().Where(l => l.Placa == p).OrderByDescending(l => l.Leido).Take(50)
            .Select(l => new { l.Leido, l.Kilometraje, l.Origen }).ToListAsync(ct).ConfigureAwait(false);

        int? kmMes = null;
        if (lecturas.Count >= 2)
        {
            var ultima = lecturas[0];
            var primera = lecturas[^1];
            var dias = ultima.Leido.DayNumber - primera.Leido.DayNumber;
            if (dias >= 15 && ultima.Kilometraje >= primera.Kilometraje)
                kmMes = (int)Math.Round((ultima.Kilometraje - primera.Kilometraje) * 30.0 / dias);
        }

        var desde12m = hoy.AddDays(-365);
        var sinNeto12m = siniestros.Where(s => s.Ocurrido >= desde12m).Sum(s => Math.Max(0m, (s.CostoDirecto ?? 0m) + (s.CostoIndirecto ?? 0m) - (s.Indemnizado ?? 0m)));
        var mant12m = mantenimientos.Where(m => m.Fecha >= desde12m).Sum(m => m.Costo ?? 0m);
        PilaresDePlaca? pilaresPlaca = null;
        if (pilares.Habilitado)
        {
            var mapa = await pilares.ParaPlacasAsync(usuario.EmpresaPropia(), [p], ct).ConfigureAwait(false);
            pilaresPlaca = mapa.GetValueOrDefault(p);
        }

        var tec = (await FlotaEndpoints.CargarTecnicosRuntAsync(db, [p], ct).ConfigureAwait(false)).GetValueOrDefault(p);
        var rtmEst = Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
        var rtmAplicaDesde = Vencimientos.RtmAplicaDesde(tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);

        return Results.Ok(new
        {
            v.Id, v.Placa, v.Marca, v.Linea, v.Vin, v.Entregado, valor = v.ValorActivo,
            estado = new { clave = v.EstadoActivo, nota = v.EstadoNota, desde = v.EstadoDesde, en = v.EstadoAt },
            otroPropietario = v.DocumentosResultado == "otro_propietario",
            soatVence = v.SoatVence, rtmVence = v.RtmVence,
            rtmAplicaDesde,
            soat = Vencimientos.Estado(v.SoatVence, hoy) is var s ? new { clave = s.Codigo, dias = s.Dias } : null,
            rtm = new { clave = rtmEst.Codigo, dias = rtmEst.Dias },
            riesgo = new { nivel = RiesgoActivo.Codigo(calculado.Nivel), motivos = calculado.Motivos },
            kilometraje = lecturas.Count > 0 ? lecturas[0].Kilometraje : (int?)null,
            kmMes,
            costo12m = new { total = sinNeto12m + mant12m, siniestrosNeto = sinNeto12m, mantenimiento = mant12m },
            comparendos = pilaresPlaca?.Comparendos,
            impuesto = pilaresPlaca?.Impuesto,
            siniestros = siniestros.Select(HojaVidaEndpoints.DeSiniestro).ToList(),
            mantenimientos = mantenimientos.Select(HojaVidaEndpoints.DeMantenimiento).ToList(),
            lecturas,
        });
    }

    public sealed record DatosActivoRequest(string? Marca, string? Linea, string? Vin, DateOnly? Entregado, decimal? Valor);

    /// <summary>Corrige los datos del activo. Aquí un campo vacío sí borra el dato.</summary>
    private static async Task<IResult> GuardarDatosAsync(
        string placa, DatosActivoRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(cuerpo);
        var p = Validacion.Placa(placa);
        var v = await VehiculoAsync(db, p, ct).ConfigureAwait(false);
        v.Marca = Validacion.Texto(cuerpo.Marca, 40, "La marca", "marca");
        v.Linea = Validacion.Texto(cuerpo.Linea, 60, "La línea", "linea");
        v.Vin = Validacion.Vin(cuerpo.Vin);
        v.Entregado = cuerpo.Entregado;
        v.ValorActivo = Validacion.Pesos(cuerpo.Valor, "valor");
        Auditoria.Registrar(db, empresa, actor, "activos.datos.editados", new { placa = p }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    public sealed record CambiarEstadoRequest(string? Estado, string? Nota, DateOnly? Desde);

    /// <summary>Concilia el vehículo en el inventario: lo marca en la flota, por aclarar, vendido, traspasado o dado de baja.</summary>
    private static async Task<IResult> CambiarEstadoAsync(
        string placa, CambiarEstadoRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(cuerpo);
        var p = Validacion.Placa(placa);
        var estado = Validacion.Elegir(cuerpo.Estado, EstadosActivo.Todos, "Elige el estado del vehículo.", "estado");
        var nota = Validacion.Texto(cuerpo.Nota, 300, "La nota", "nota");
        var hoy = FlotaEndpoints.Hoy(reloj);
        if (cuerpo.Desde is { } desde && (desde > hoy || desde < new DateOnly(1990, 1, 1)))
            throw Validacion.Invalido("La fecha no es válida o es futura.", "desde");
        var v = await VehiculoAsync(db, p, ct).ConfigureAwait(false);
        var anterior = v.EstadoActivo;
        v.EstadoActivo = estado;
        v.EstadoNota = nota;
        v.EstadoDesde = cuerpo.Desde;
        v.EstadoAt = reloj.GetUtcNow();
        v.EstadoPor = actor;
        Auditoria.Registrar(db, empresa, actor, "activos.estado.cambiado", new { placa = p, de = anterior, a = estado }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, estado });
    }

    public sealed record FilaActivo(string? Placa, string? Marca, string? Linea, string? Vin, DateOnly? Entregado, decimal? Valor, int? Kilometraje);

    public sealed record CargarDatosRequest(IReadOnlyList<FilaActivo>? Filas);

    /// <summary>Carga por archivo: pone marca, línea, VIN, entrega, valor y kilometraje. Un dato vacío no borra el que ya estaba.</summary>
    private static async Task<IResult> CargarDatosAsync(
        CargarDatosRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var filas = cuerpo?.Filas ?? [];
        if (filas.Count is 0 or > Validacion.MaximoFilasPorCarga)
            throw new ReglaException("LIMITE_SUPERADO", $"Una carga admite de 1 a {Validacion.MaximoFilasPorCarga} filas.") { Campo = "filas" };
        var hoy = FlotaEndpoints.Hoy(reloj);
        var ahora = reloj.GetUtcNow();

        var porPlaca = new Dictionary<string, FilaActivo>(StringComparer.Ordinal);
        foreach (var f in filas)
        {
            var placa = Validacion.Placa(f.Placa, "filas");
            var nueva = new FilaActivo(placa, Validacion.Texto(f.Marca, 40, "La marca", "filas"), Validacion.Texto(f.Linea, 60, "La línea", "filas"),
                Validacion.Vin(f.Vin, "filas"), f.Entregado, Validacion.Pesos(f.Valor, "filas"), Validacion.Kilometraje(f.Kilometraje, "filas"));
            porPlaca[placa] = porPlaca.TryGetValue(placa, out var previa)
                ? new FilaActivo(placa, nueva.Marca ?? previa.Marca, nueva.Linea ?? previa.Linea, nueva.Vin ?? previa.Vin, nueva.Entregado ?? previa.Entregado, nueva.Valor ?? previa.Valor, nueva.Kilometraje ?? previa.Kilometraje)
                : nueva;
        }

        var placas = porPlaca.Keys.ToList();
        var vehiculos = await db.Vehiculos.Where(v => placas.Contains(v.Placa)).ToListAsync(ct).ConfigureAwait(false);
        var lecturas = await db.Lecturas.Where(l => placas.Contains(l.Placa)).ToListAsync(ct).ConfigureAwait(false);
        var kmDescartados = 0;
        foreach (var v in vehiculos)
        {
            var f = porPlaca[v.Placa];
            v.Marca = f.Marca ?? v.Marca;
            v.Linea = f.Linea ?? v.Linea;
            v.Vin = f.Vin ?? v.Vin;
            v.Entregado = f.Entregado ?? v.Entregado;
            v.ValorActivo = f.Valor ?? v.ValorActivo;
            if (f.Kilometraje is { } km && !HojaVidaEndpoints.RegistrarLectura(db, lecturas, empresa, v.Placa, hoy, km, "archivo", ahora))
                kmDescartados++;
        }

        Auditoria.Registrar(db, empresa, actor, "activos.datos.cargados", new { recibidas = filas.Count, actualizados = vehiculos.Count }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { recibidas = filas.Count, actualizados = vehiculos.Count, fueraDeFlota = placas.Count - vehiculos.Count, kmDescartados });
    }
}

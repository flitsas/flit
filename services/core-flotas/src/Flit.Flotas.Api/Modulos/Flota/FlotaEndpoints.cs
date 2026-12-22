using System.Linq.Expressions;
using System.Text.Json;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Flota;

/// <summary>
/// Módulo Flota (F1, ADR-0102): los vehículos de la empresa y los vencimientos de su seguro obligatorio y revisión
/// técnico-mecánica. Migrado de los routers <c>flota</c> y <c>vencimientos</c> de Kyverum. Leer exige <see cref="Permisos.FlotaVer"/>;
/// escribir, <see cref="Permisos.FlotaGestionar"/>. Toda consulta pasa por el filtro global por empresa de <see cref="FlotasDb"/>.
/// </summary>
internal static class FlotaEndpoints
{
    public const int TamanoPagina = 50;
    public const int MaximoPagina = 200;
    public const int MaximoFilasVencimientos = 2000;

    public static void Map(RouteGroupBuilder api)
    {
        var flota = api.MapGroup("/flota");
        flota.MapGet("/resumen", ResumenAsync).RequirePermiso(Permisos.FlotaVer).WithName("ResumenFlota");
        flota.MapGet("/exposicion", ExposicionAsync).RequirePermiso(Permisos.FlotaVer).WithName("ExposicionFlota");
        flota.MapGet("/vehiculos", ListarAsync).RequirePermiso(Permisos.FlotaVer).WithName("ListarVehiculosFlota");
        flota.MapPost("/vehiculos", AgregarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("AgregarPlacasFlota");
        flota.MapDelete("/vehiculos/{id:guid}", QuitarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("QuitarVehiculoFlota");
        flota.MapPut("/vehiculos/{id:guid}/vencimientos", EditarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("EditarVencimientosVehiculo");
        flota.MapPost("/vencimientos", CargarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("CargarVencimientosFlota");
    }

    /// <summary>Hoy en Colombia: los vencimientos se cuentan por día calendario de Bogotá, no por el reloj del servidor.</summary>
    public static DateOnly Hoy(TimeProvider reloj)
    {
        return ZonaBogota.Hoy(reloj);
    }

    // ── Filtros por documentos (equivalentes a DOCUMENTOS de server/vencimientos.ts) ─────────────────────────────────────
    internal static Expression<Func<Vehiculo, bool>> Vencidos(DateOnly hoy) =>
        v => (v.SoatVence != null && v.SoatVence < hoy) || (v.RtmVence != null && v.RtmVence < hoy);

    internal static Expression<Func<Vehiculo, bool>> PorVencer(DateOnly hoy)
    {
        var limite = hoy.AddDays(Vencimientos.AvisoDias);
        return v => !((v.SoatVence != null && v.SoatVence < hoy) || (v.RtmVence != null && v.RtmVence < hoy))
            && ((v.SoatVence != null && v.SoatVence <= limite) || (v.RtmVence != null && v.RtmVence <= limite));
    }

    internal static Expression<Func<Vehiculo, bool>> SinDato() => v => v.SoatVence == null && v.RtmVence == null;

    /// <summary>Búsqueda por placa/marca/línea y filtro por documentos, comunes a la tabla y a los exportes.</summary>
    internal static IQueryable<Vehiculo> Filtrar(IQueryable<Vehiculo> consulta, string? q, string? doc, DateOnly hoy, string? mes = null)
    {
        var texto = (q ?? string.Empty).Trim();
        if (texto.Length > 0)
        {
            var normal = Placas.Normalizar(texto);
            var patron = $"%{texto}%";
            consulta = consulta.Where(v =>
                (normal.Length > 0 && v.Placa.Contains(normal))
                || (v.Marca != null && EF.Functions.ILike(v.Marca, patron))
                || (v.Linea != null && EF.Functions.ILike(v.Linea, patron)));
        }

        if (!string.IsNullOrWhiteSpace(mes) && mes.Length == 7 && mes[4] == '-'
            && int.TryParse(mes[..4], out var anio) && int.TryParse(mes[5..], out var m) && m is >= 1 and <= 12)
        {
            var inicioMes = new DateOnly(anio, m, 1);
            var finMes = inicioMes.AddMonths(1).AddDays(-1);
            consulta = consulta.Where(v =>
                (v.SoatVence != null && v.SoatVence >= inicioMes && v.SoatVence <= finMes)
                || (v.RtmVence != null && v.RtmVence >= inicioMes && v.RtmVence <= finMes));
        }

        var d7 = hoy.AddDays(7);
        var d30 = hoy.AddDays(Vencimientos.AvisoDias);
        var d60 = hoy.AddDays(60);
        return doc switch
        {
            "vencidos" => consulta.Where(Vencidos(hoy)),
            "por_vencer" => consulta.Where(PorVencer(hoy)),
            "sin_dato" => consulta.Where(SinDato()),
            "al_dia" => consulta.Where(v => v.SoatVence != null && v.SoatVence > d30 && v.RtmVence != null && v.RtmVence > d30),
            "sin_conciliar" => consulta.Where(v => v.DocumentosResultado == "otro_propietario" || v.EstadoActivo == EstadosActivo.PorAclarar),
            "soat_vencido" => consulta.Where(v => v.SoatVence != null && v.SoatVence < hoy),
            "soat_7" => consulta.Where(v => v.SoatVence != null && v.SoatVence >= hoy && v.SoatVence <= d7),
            "soat_30" => consulta.Where(v => v.SoatVence != null && v.SoatVence > d7 && v.SoatVence <= d30),
            "soat_hasta30" => consulta.Where(v => v.SoatVence != null && v.SoatVence >= hoy && v.SoatVence <= d30),
            "soat_60" => consulta.Where(v => v.SoatVence != null && v.SoatVence > d30 && v.SoatVence <= d60),
            "soat_mas60" => consulta.Where(v => v.SoatVence != null && v.SoatVence > d60),
            "soat_al_dia" => consulta.Where(v => v.SoatVence != null && v.SoatVence > d30),
            "soat_sin_dato" => consulta.Where(v => v.SoatVence == null),
            "rtm_vencido" => consulta.Where(v => v.RtmVence != null && v.RtmVence < hoy),
            "rtm_7" => consulta.Where(v => v.RtmVence != null && v.RtmVence >= hoy && v.RtmVence <= d7),
            "rtm_30" => consulta.Where(v => v.RtmVence != null && v.RtmVence > d7 && v.RtmVence <= d30),
            "rtm_hasta30" => consulta.Where(v => v.RtmVence != null && v.RtmVence >= hoy && v.RtmVence <= d30),
            "rtm_60" => consulta.Where(v => v.RtmVence != null && v.RtmVence > d30 && v.RtmVence <= d60),
            "rtm_mas60" => consulta.Where(v => v.RtmVence != null && v.RtmVence > d60),
            "rtm_al_dia" => consulta.Where(v => v.RtmVence != null && v.RtmVence > d30),
            "rtm_sin_dato" or "rtm_no_aplica" => consulta.Where(v => v.RtmVence == null),
            "propios" => consulta.Where(v => v.DocumentosResultado != "otro_propietario"),
            "administrados" => consulta.Where(v => v.DocumentosResultado == "otro_propietario"),
            null or "" => consulta,
            _ => throw new ReglaException("FILTRO_INVALIDO", "El filtro de documentos no es válido.") { Campo = "doc" },
        };
    }

    // ── Lectura ──────────────────────────────────────────────────────────────────────────────────────────────────────────
    private static async Task<IResult> ResumenAsync(FlotasDb db, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = Hoy(reloj);
        var vehiculos = db.Vehiculos.AsNoTracking();
        return Results.Ok(new
        {
            vehiculos = await vehiculos.CountAsync(ct).ConfigureAwait(false),
            vencidos = await vehiculos.CountAsync(Vencidos(hoy), ct).ConfigureAwait(false),
            porVencer = await vehiculos.CountAsync(PorVencer(hoy), ct).ConfigureAwait(false),
            sinDato = await vehiculos.CountAsync(SinDato(), ct).ConfigureAwait(false),
            conSoat = await vehiculos.CountAsync(v => v.SoatVence != null, ct).ConfigureAwait(false),
            conRtm = await vehiculos.CountAsync(v => v.RtmVence != null, ct).ConfigureAwait(false),
            ultimaCarga = await vehiculos.MaxAsync(v => v.DocumentosAt, ct).ConfigureAwait(false),
            avisoDias = Vencimientos.AvisoDias,
        });
    }

    /// <summary>
    /// Cifras de comparendos e impuesto de toda la flota (hasta el tope configurado). Solo lee lo que Comparendos e Impuestos ya informan a
    /// Flotas; con los pilares apagados responde <c>habilitado: false</c> y no pregunta nada.
    /// </summary>
    private static async Task<IResult> ExposicionAsync(FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, CancellationToken ct)
    {
        if (!pilares.Habilitado)
            return Results.Ok(new { habilitado = false });
        var tope = pilares.TopeExposicion;
        var placas = await db.Vehiculos.AsNoTracking().OrderBy(v => v.Placa).Select(v => v.Placa).Take(tope + 1).ToListAsync(ct).ConfigureAwait(false);
        var truncada = placas.Count > tope;
        if (truncada)
            placas.RemoveAt(placas.Count - 1);
        var e = await pilares.ExposicionAsync(usuario.EmpresaPropia(), placas, truncada, ct).ConfigureAwait(false);
        return Results.Ok(new { habilitado = true, exposicion = e });
    }

    private static async Task<IResult> ListarAsync(
        FlotasDb db, ServicioPilares pilares, UsuarioActual usuario, TimeProvider reloj, string? q, string? doc, string? mes, string? pilar, int? pagina, int? tamano, CancellationToken ct)
    {
        var hoy = Hoy(reloj);
        var consulta = Filtrar(db.Vehiculos.AsNoTracking(), q, doc, hoy, mes);

        var porPagina = Math.Clamp(tamano ?? TamanoPagina, 1, MaximoPagina);
        var pag = Math.Max(pagina ?? 1, 1);

        if (!string.IsNullOrWhiteSpace(pilar) && pilares.Habilitado)
        {
            var todos = await consulta.OrderBy(v => v.Placa).Take(pilares.TopeExposicion)
                .Select(v => new { v.Id, v.Placa, v.Origen, v.Marca, v.Linea, v.ValorActivo, v.EstadoActivo, v.DocumentosResultado, v.SoatVence, v.RtmVence, v.DocumentosAt, v.DocumentosOrigen })
                .ToListAsync(ct).ConfigureAwait(false);
            var delasPlacas = todos.Count > 0
                ? await pilares.ParaFlotaAsync(usuario.EmpresaPropia(), todos.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false)
                : new Dictionary<string, PilaresDePlaca>(StringComparer.Ordinal);
            var filtrados = todos.Where(v => CoincidePilar(delasPlacas.GetValueOrDefault(v.Placa), pilar)).ToList();
            var paginaFilas = filtrados.Skip((pag - 1) * porPagina).Take(porPagina).ToList();
            var placasPilar = paginaFilas.Select(v => v.Placa).ToList();
            var tecPilar = await CargarTecnicosRuntAsync(db, placasPilar, ct).ConfigureAwait(false);
            var contratosPilar = await CargarContratosVigentesAsync(db, placasPilar, hoy, ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                total = filtrados.Count,
                hoy,
                avisoDias = Vencimientos.AvisoDias,
                pilares = true,
                filas = paginaFilas.Select(v =>
                {
                    var tec = tecPilar.GetValueOrDefault(v.Placa);
                    var s = Vencimientos.Estado(v.SoatVence, hoy);
                    var r = Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
                    return new
                    {
                        comparendos = delasPlacas.GetValueOrDefault(v.Placa)?.Comparendos,
                        impuesto = delasPlacas.GetValueOrDefault(v.Placa)?.Impuesto,
                        v.Id,
                        v.Placa,
                        v.Origen,
                        v.Marca,
                        v.Linea,
                        v.ValorActivo,
                        v.EstadoActivo,
                        v.DocumentosResultado,
                        esActivoPropio = v.DocumentosResultado != "otro_propietario",
                        organismoTransito = tec?.OrganismoTransito,
                        contratoVigente = contratosPilar.GetValueOrDefault(v.Placa),
                        rtmAplicaDesde = Vencimientos.RtmAplicaDesde(tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo),
                        soatVence = v.SoatVence,
                        rtmVence = v.RtmVence,
                        soat = new { clave = s.Codigo, dias = s.Dias },
                        rtm = new { clave = r.Codigo, dias = r.Dias },
                        documentosAt = v.DocumentosAt,
                        documentosOrigen = v.DocumentosOrigen,
                    };
                }),
            });
        }

        if (doc is "rtm_no_aplica" or "rtm_sin_dato")
        {
            var sinRtm = await consulta.OrderBy(v => v.Placa)
                .Select(v => new { v.Id, v.Placa, v.Origen, v.Marca, v.Linea, v.ValorActivo, v.EstadoActivo, v.DocumentosResultado, v.SoatVence, v.RtmVence, v.DocumentosAt, v.DocumentosOrigen })
                .ToListAsync(ct).ConfigureAwait(false);
            var tecSinRtm = await CargarTecnicosRuntAsync(db, sinRtm.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false);
            var filtradosRtm = sinRtm.Where(v =>
            {
                var tec = tecSinRtm.GetValueOrDefault(v.Placa);
                var est = Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
                return doc == "rtm_no_aplica" ? est.Clave == ClaveVencimiento.NoAplicaAun : est.Clave != ClaveVencimiento.NoAplicaAun;
            }).ToList();
            var pagRtm = filtradosRtm.Skip((pag - 1) * porPagina).Take(porPagina).ToList();
            var plRtm = pagRtm.Select(v => v.Placa).ToList();
            var pilRtm = pilares.Habilitado ? await pilares.ParaPlacasAsync(usuario.EmpresaPropia(), plRtm, ct).ConfigureAwait(false) : null;
            var contRtm = await CargarContratosVigentesAsync(db, plRtm, hoy, ct).ConfigureAwait(false);
            return Results.Ok(new
            {
                total = filtradosRtm.Count,
                hoy,
                avisoDias = Vencimientos.AvisoDias,
                pilares = pilares.Habilitado,
                filas = pagRtm.Select(v =>
                {
                    var tec = tecSinRtm.GetValueOrDefault(v.Placa);
                    var s = Vencimientos.Estado(v.SoatVence, hoy);
                    var r = Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
                    return new
                    {
                        comparendos = pilRtm?.GetValueOrDefault(v.Placa)?.Comparendos,
                        impuesto = pilRtm?.GetValueOrDefault(v.Placa)?.Impuesto,
                        v.Id, v.Placa, v.Origen, v.Marca, v.Linea, v.ValorActivo, v.EstadoActivo, v.DocumentosResultado,
                        esActivoPropio = v.DocumentosResultado != "otro_propietario",
                        organismoTransito = tec?.OrganismoTransito,
                        contratoVigente = contRtm.GetValueOrDefault(v.Placa),
                        rtmAplicaDesde = Vencimientos.RtmAplicaDesde(tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo),
                        soatVence = v.SoatVence, rtmVence = v.RtmVence,
                        soat = new { clave = s.Codigo, dias = s.Dias },
                        rtm = new { clave = r.Codigo, dias = r.Dias },
                        documentosAt = v.DocumentosAt, documentosOrigen = v.DocumentosOrigen,
                    };
                }),
            });
        }

        var total = await consulta.CountAsync(ct).ConfigureAwait(false);
        var filas = await consulta.OrderBy(v => v.Placa).Skip((pag - 1) * porPagina).Take(porPagina)
            .Select(v => new { v.Id, v.Placa, v.Origen, v.Marca, v.Linea, v.ValorActivo, v.EstadoActivo, v.DocumentosResultado, v.SoatVence, v.RtmVence, v.DocumentosAt, v.DocumentosOrigen })
            .ToListAsync(ct).ConfigureAwait(false);
        var pilaresPagina = pilares.Habilitado
            ? await pilares.ParaPlacasAsync(usuario.EmpresaPropia(), filas.Select(v => v.Placa).ToList(), ct).ConfigureAwait(false)
            : null;
        var placasPagina = filas.Select(v => v.Placa).ToList();
        var tecnicosPorPlaca = await CargarTecnicosRuntAsync(db, placasPagina, ct).ConfigureAwait(false);
        var contratosPorPlaca = await CargarContratosVigentesAsync(db, placasPagina, hoy, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            total,
            hoy,
            avisoDias = Vencimientos.AvisoDias,
            pilares = pilares.Habilitado,
            filas = filas.Select(v =>
            {
                var tec = tecnicosPorPlaca.GetValueOrDefault(v.Placa);
                var s = Vencimientos.Estado(v.SoatVence, hoy);
                var r = Vencimientos.EstadoRtm(v.RtmVence, hoy, tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo);
                return new
                {
                    comparendos = pilaresPagina?.GetValueOrDefault(v.Placa)?.Comparendos,
                    impuesto = pilaresPagina?.GetValueOrDefault(v.Placa)?.Impuesto,
                    v.Id,
                    v.Placa,
                    v.Origen,
                    v.Marca,
                    v.Linea,
                    v.ValorActivo,
                    v.EstadoActivo,
                    v.DocumentosResultado,
                    esActivoPropio = v.DocumentosResultado != "otro_propietario",
                    organismoTransito = tec?.OrganismoTransito,
                    contratoVigente = contratosPorPlaca.GetValueOrDefault(v.Placa),
                    rtmAplicaDesde = Vencimientos.RtmAplicaDesde(tec?.FechaMatricula, tec?.TipoServicio, tec?.ClaseVehiculo),
                    soatVence = v.SoatVence,
                    rtmVence = v.RtmVence,
                    soat = new { clave = s.Codigo, dias = s.Dias },
                    rtm = new { clave = r.Codigo, dias = r.Dias },
                    documentosAt = v.DocumentosAt,
                    documentosOrigen = v.DocumentosOrigen,
                };
            }),
        });
    }

    private static async Task<Dictionary<string, string>> CargarContratosVigentesAsync(FlotasDb db, IReadOnlyList<string> placas, DateOnly hoy, CancellationToken ct)
    {
        if (placas.Count == 0) return [];
        var lista = await db.Contratos.AsNoTracking()
            .Where(c => placas.Contains(c.Placa) && c.Desde <= hoy && (c.Hasta == null || c.Hasta >= hoy))
            .ToListAsync(ct).ConfigureAwait(false);
        return lista.GroupBy(c => c.Placa, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Desde).First().Referencia, StringComparer.Ordinal);
    }

    internal static async Task<Dictionary<string, DatosTecnicosRunt>> CargarTecnicosRuntAsync(FlotasDb db, IReadOnlyList<string> placas, CancellationToken ct)
    {
        if (placas.Count == 0) return [];
        var eventos = await db.Auditoria.AsNoTracking()
            .Where(a => a.Accion == "flota.vehiculo.runt_tecnicos")
            .OrderByDescending(a => a.Fecha)
            .Take(500)
            .Select(a => a.Detalle)
            .ToListAsync(ct).ConfigureAwait(false);
        var mapa = new Dictionary<string, DatosTecnicosRunt>(StringComparer.Ordinal);
        var buscadas = placas.ToHashSet(StringComparer.Ordinal);
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var raw in eventos)
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("placa", out var pEl)) continue;
                var pl = pEl.GetString();
                if (string.IsNullOrEmpty(pl) || !buscadas.Contains(pl) || mapa.ContainsKey(pl)) continue;
                if (doc.RootElement.TryGetProperty("tecnicos", out var tEl))
                {
                    var tec = JsonSerializer.Deserialize<DatosTecnicosRunt>(tEl.GetRawText(), opts);
                    if (tec is not null) mapa[pl] = tec;
                }
            }
            catch
            {
                // Ignorar filas malformadas
            }
        }

        return mapa;
    }

    internal static bool CoincidePilar(PilaresDePlaca? p, string pilar) => pilar switch
    {
        "impuesto_mora" => p?.Impuesto.ConDeuda == true,
        "impuesto_coactivo" => p?.Impuesto.Situacion == "COACTIVO",
        "impuesto_al_dia" => p?.Impuesto.Estado == EstadoPilar.Ok && p.Impuesto.Situacion == "AL_DIA",
        "impuesto_sin_cobertura" => p?.Impuesto.Estado == EstadoPilar.SinDato || p?.Impuesto.Situacion is "NO_APLICA" or "SIN_COBERTURA",
        "multas_con" => p?.Comparendos.Estado == EstadoPilar.Ok && p.Comparendos.Pendientes > 0,
        "multas_coactivo" => p?.Comparendos.Estado == EstadoPilar.Ok && p.Comparendos.Coactivo > 0,
        "multas_al_dia" => p?.Comparendos.Estado == EstadoPilar.Ok && p.Comparendos.Pendientes == 0,
        _ => true,
    };

    // ── Escritura ────────────────────────────────────────────────────────────────────────────────────────────────────────
    public sealed record AgregarPlacasRequest(string? Placas);

    private static async Task<IResult> AgregarAsync(
        AgregarPlacasRequest cuerpo, FlotasDb db, ColaVerificacionInicial cola, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var leidas = Placas.Leer(cuerpo?.Placas ?? string.Empty);
        if (leidas.Placas.Count == 0)
            throw new ReglaException("SIN_PLACAS", "No se encontró ninguna placa en el texto.") { Campo = "placas" };
        if (leidas.Placas.Count > Placas.MaximoPorSolicitud)
            throw new ReglaException("LIMITE_SUPERADO", $"Una solicitud admite hasta {Placas.MaximoPorSolicitud} placas.") { Campo = "placas" };

        var existentes = (await db.Vehiculos.AsNoTracking().Where(v => leidas.Placas.Contains(v.Placa)).Select(v => v.Placa)
            .ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var ahora = reloj.GetUtcNow();
        var nuevas = leidas.Placas.Where(p => !existentes.Contains(p)).ToList();
        db.Vehiculos.AddRange(nuevas.Select(p => new Vehiculo { TenantId = empresa, Placa = p, CreadoEn = ahora, CreadoPor = actor }));
        Auditar(db, empresa, actor, "flota.agregada", new { recibidas = leidas.Placas.Count, nuevas = nuevas.Count }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (nuevas.Count > 0)
            cola.Encolar(empresa, actor, nuevas);
        return Results.Ok(new { recibidas = leidas.Placas.Count, nuevas = nuevas.Count, leidas.Descartes, leidas.Repetidas, verificacionAutomatica = nuevas.Count > 0 });
    }

    private static async Task<IResult> QuitarAsync(Guid id, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var vehiculo = await db.Vehiculos.FirstOrDefaultAsync(v => v.Id == id, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El vehículo");
        db.Vehiculos.Remove(vehiculo);
        Auditar(db, empresa, actor, "flota.quitada", new { placa = vehiculo.Placa }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, placa = vehiculo.Placa });
    }

    public sealed record EditarVencimientosRequest(DateOnly? Soat, DateOnly? Rtm);

    /// <summary>Corrige las fechas de un vehículo. Aquí una fecha vacía sí la borra.</summary>
    private static async Task<IResult> EditarAsync(
        Guid id, EditarVencimientosRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        ArgumentNullException.ThrowIfNull(cuerpo);
        ValidarFecha(cuerpo.Soat, "soat");
        ValidarFecha(cuerpo.Rtm, "rtm");
        var vehiculo = await db.Vehiculos.FirstOrDefaultAsync(v => v.Id == id, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El vehículo");
        var ahora = reloj.GetUtcNow();
        vehiculo.SoatVence = cuerpo.Soat;
        vehiculo.RtmVence = cuerpo.Rtm;
        vehiculo.DocumentosAt = ahora;
        vehiculo.DocumentosOrigen = "empresa";
        Auditar(db, empresa, actor, "flota.vencimientos.editados", new { placa = vehiculo.Placa }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    public sealed record FilaVencimiento(string? Placa, DateOnly? Soat, DateOnly? Rtm);

    public sealed record CargarVencimientosRequest(IReadOnlyList<FilaVencimiento>? Filas, bool Agregar);

    /// <summary>Carga por tandas desde un archivo. Una fecha vacía no borra la que ya estaba.</summary>
    private static async Task<IResult> CargarAsync(
        CargarVencimientosRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var filas = cuerpo?.Filas ?? [];
        if (filas.Count is 0 or > MaximoFilasVencimientos)
            throw new ReglaException("LIMITE_SUPERADO", $"Una carga admite de 1 a {MaximoFilasVencimientos} filas.") { Campo = "filas" };

        // Por placa gana la última fila; una fecha vacía de una fila posterior no borra la anterior.
        var porPlaca = new Dictionary<string, (DateOnly? Soat, DateOnly? Rtm)>(StringComparer.Ordinal);
        foreach (var fila in filas)
        {
            var placa = Placas.Normalizar(fila.Placa ?? string.Empty);
            if (!Placas.EsPlaca(placa))
                throw new ReglaException("PLACA_INVALIDA", "Una de las placas no es válida.") { Campo = "filas" };
            ValidarFecha(fila.Soat, "filas");
            ValidarFecha(fila.Rtm, "filas");
            porPlaca.TryGetValue(placa, out var previa);
            porPlaca[placa] = (fila.Soat ?? previa.Soat, fila.Rtm ?? previa.Rtm);
        }

        var ahora = reloj.GetUtcNow();
        var placas = porPlaca.Keys.ToList();
        var vehiculos = await db.Vehiculos.Where(v => placas.Contains(v.Placa)).ToDictionaryAsync(v => v.Placa, StringComparer.Ordinal, ct)
            .ConfigureAwait(false);
        var agregados = 0;
        if (cuerpo!.Agregar)
        {
            foreach (var placa in placas.Where(p => !vehiculos.ContainsKey(p)))
            {
                var nuevo = new Vehiculo { TenantId = empresa, Placa = placa, CreadoEn = ahora, CreadoPor = actor };
                db.Vehiculos.Add(nuevo);
                vehiculos[placa] = nuevo;
                agregados++;
            }
        }

        foreach (var (placa, vehiculo) in vehiculos)
        {
            var (soat, rtm) = porPlaca[placa];
            vehiculo.SoatVence = soat ?? vehiculo.SoatVence;
            vehiculo.RtmVence = rtm ?? vehiculo.RtmVence;
            vehiculo.DocumentosAt = ahora;
            vehiculo.DocumentosOrigen = "empresa";
        }

        Auditar(db, empresa, actor, "flota.vencimientos.cargados",
            new { recibidas = filas.Count, actualizados = vehiculos.Count, agregados }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { recibidas = filas.Count, actualizados = vehiculos.Count, agregados, fuera = placas.Count - vehiculos.Count });
    }

    private static void ValidarFecha(DateOnly? fecha, string campo)
    {
        if (!Vencimientos.FechaValida(fecha))
            throw new ReglaException("FECHA_INVALIDA", "La fecha no es válida.") { Campo = campo };
    }

    private static void Auditar(FlotasDb db, Guid empresa, Guid actor, string accion, object detalle, DateTimeOffset ahora) =>
        Auditoria.Registrar(db, empresa, actor, accion, detalle, ahora);
}

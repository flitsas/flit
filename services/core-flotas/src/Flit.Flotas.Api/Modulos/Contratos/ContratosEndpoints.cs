using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Reportes;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Contratos;

/// <summary>
/// Módulo Contratos y recobro (F3, ADR-0102): en qué fechas cada placa estuvo bajo un contrato, a quién atribuir cada comparendo, el
/// control de lo cobrado al cliente, el cumplimiento por contrato y los indicadores de gerencia. Migrado del router <c>contratos</c> y
/// de <c>activos.cumplimiento</c>/<c>resumen</c> de Kyverum. Los comparendos los informa <see cref="IFuenteDeComparendos"/> (F5).
/// </summary>
internal static partial class ContratosEndpoints
{
    private const int PorPagina = 50;
    private const int MaximoNumeros = 500;
    private static readonly DateOnly Primera = new(1990, 1, 1);
    private static readonly DateOnly Ultima = new(2100, 12, 31);

    [GeneratedRegex("^[A-Z0-9]{5,7}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaPlaca();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 ._/-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaReferencia();

    [GeneratedRegex("^[A-Za-z0-9-]{4,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaNumero();

    public static void Map(RouteGroupBuilder api)
    {
        var c = api.MapGroup("/contratos");
        c.MapGet("/resumen", ResumenAsync).RequirePermiso(Permisos.ContratosVer).WithName("ResumenContratos");
        c.MapGet("/", ListarAsync).RequirePermiso(Permisos.ContratosVer).WithName("ListarContratos");
        c.MapPost("/carga", CargarAsync).RequirePermiso(Permisos.ContratosGestionar).WithName("CargarContratos");
        c.MapDelete("/{id:guid}", QuitarAsync).RequirePermiso(Permisos.ContratosGestionar).WithName("QuitarContrato");
        c.MapGet("/recobro", RecobroAsync).RequirePermiso(Permisos.ContratosVer).WithName("ListarRecobro");
        c.MapGet("/recobro/exportar", ExportarRecobroAsync).RequirePermiso(Permisos.ContratosVer).WithName("ExportarRecobroXlsx");
        c.MapPost("/recobro/marcar", MarcarAsync).RequirePermiso(Permisos.ContratosGestionar).WithName("MarcarRecobro");
        c.MapPost("/recobro/marcar-filtro", MarcarPorFiltroAsync).RequirePermiso(Permisos.ContratosGestionar).WithName("MarcarRecobroPorFiltro");
        c.MapGet("/cumplimiento", CumplimientoAsync).RequirePermiso(Permisos.ContratosVer).WithName("CumplimientoContratos");
        api.MapGet("/activos/indicadores", IndicadoresAsync).RequirePermiso(Permisos.ActivosVer).WithName("IndicadoresGerencia");
    }

    private static object Cifra(IEnumerable<ComparendoAtribuido> filas, string estado)
    {
        var x = filas.Where(k => k.Estado == estado).ToList();
        return new { n = x.Count, valor = x.Sum(k => k.Valor) };
    }

    private static async Task<IResult> ResumenAsync(FlotasDb db, ServicioRecobro recobro, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var contratos = await db.Contratos.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var enFlota = (await db.Vehiculos.AsNoTracking().Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var comparendos = await recobro.TodosAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            contratos = contratos.Count,
            vigentes = contratos.Count(c => c.VigenteEl(hoy)),
            placas = contratos.Where(c => enFlota.Contains(c.Placa)).Select(c => c.Placa).Distinct().Count(),
            fueraDeFlota = contratos.Where(c => !enFlota.Contains(c.Placa)).Select(c => c.Placa).Distinct().Count(),
            porCobrar = Cifra(comparendos, EstadosRecobro.PorCobrar),
            cobrado = Cifra(comparendos, EstadosRecobro.Cobrado),
            recuperado = Cifra(comparendos, EstadosRecobro.Recuperado),
            noAplica = Cifra(comparendos, EstadosRecobro.NoAplica),
            sinContrato = Cifra(comparendos, EstadosRecobro.SinContrato),
        });
    }

    private static async Task<IResult> ListarAsync(FlotasDb db, ServicioRecobro recobro, TimeProvider reloj, string? q, int? pagina, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var consulta = db.Contratos.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToUpperInvariant();
            var patron = $"%{t.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            consulta = consulta.Where(c => c.Placa.Contains(t) || EF.Functions.ILike(c.Referencia, patron));
        }

        var total = await consulta.CountAsync(ct).ConfigureAwait(false);
        var todos = await consulta.ToListAsync(ct).ConfigureAwait(false);
        var comparendos = (await recobro.TodosAsync(ct).ConfigureAwait(false)).Where(k => k.Referencia is not null).ToList();
        var filas = todos.Select(c =>
        {
            var suyos = comparendos.Where(k => k.Placa == c.Placa && k.Referencia == c.Referencia && c.VigenteEl(k.Fecha)).ToList();
            return new { c.Id, c.Placa, c.Referencia, c.Desde, c.Hasta, vigente = c.VigenteEl(hoy), comparendos = suyos.Count, valor = suyos.Sum(k => k.Valor) };
        }).OrderByDescending(c => c.valor).ThenBy(c => c.Placa, StringComparer.Ordinal).ThenByDescending(c => c.Desde)
            .Skip((Math.Max(pagina ?? 1, 1) - 1) * PorPagina).Take(PorPagina).ToList();
        return Results.Ok(new { total, porPagina = PorPagina, contratos = filas });
    }

    public sealed record FilaContrato(string? Placa, string? Referencia, DateOnly? Desde, DateOnly? Hasta);

    public sealed record CargarContratosRequest(IReadOnlyList<FilaContrato>? Filas, bool Agregar);

    /// <summary>Carga por tandas desde un archivo. Un contrato que ya estaba (misma placa y referencia) actualiza sus fechas.</summary>
    private static async Task<IResult> CargarAsync(CargarContratosRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var filas = cuerpo?.Filas ?? [];
        if (filas.Count is 0 or > Validacion.MaximoFilasPorCarga)
            throw new ReglaException("LIMITE_SUPERADO", $"Una carga admite de 1 a {Validacion.MaximoFilasPorCarga} filas.") { Campo = "filas" };

        var porClave = new Dictionary<(string, string), (DateOnly Desde, DateOnly? Hasta)>();
        foreach (var f in filas)
        {
            var placa = Flota.Placas.Normalizar(f.Placa ?? string.Empty);
            if (!FormaPlaca().IsMatch(placa))
                throw Validacion.Invalido("Una de las placas no es válida.", "filas");
            var referencia = (f.Referencia ?? string.Empty).Trim();
            if (!FormaReferencia().IsMatch(referencia))
                throw Validacion.Invalido("Una de las referencias de contrato no es válida.", "filas");
            if (f.Desde is not { } desde || desde < Primera || desde > Ultima)
                throw Validacion.Invalido("Una fecha de inicio no es válida.", "filas");
            if (f.Hasta is { } hasta && (hasta < desde || hasta > Ultima))
                throw Validacion.Invalido("La fecha de fin es anterior al inicio o no es válida.", "filas");
            porClave[(placa, referencia)] = (desde, f.Hasta);
        }

        var ahora = reloj.GetUtcNow();
        var placas = porClave.Keys.Select(k => k.Item1).Distinct().ToList();
        var vehiculos = (await db.Vehiculos.AsNoTracking().Where(v => placas.Contains(v.Placa)).Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var agregados = 0;
        if (cuerpo!.Agregar)
        {
            foreach (var p in placas.Where(p => !vehiculos.Contains(p)))
            {
                db.Vehiculos.Add(new Vehiculo { TenantId = empresa, Placa = p, CreadoEn = ahora, CreadoPor = actor });
                vehiculos.Add(p);
                agregados++;
            }
        }

        var existentes = (await db.Contratos.Where(c => placas.Contains(c.Placa)).ToListAsync(ct).ConfigureAwait(false)).ToDictionary(c => (c.Placa, c.Referencia));
        int nuevos = 0, actualizados = 0;
        foreach (var ((placa, referencia), (desde, hasta)) in porClave)
        {
            if (existentes.TryGetValue((placa, referencia), out var c))
            {
                c.Desde = desde;
                c.Hasta = hasta;
                c.ActualizadoEn = ahora;
                actualizados++;
            }
            else
            {
                db.Contratos.Add(new Contrato { TenantId = empresa, Placa = placa, Referencia = referencia, Desde = desde, Hasta = hasta, CreadoEn = ahora, ActualizadoEn = ahora });
                nuevos++;
            }
        }

        var fuera = placas.Where(p => !vehiculos.Contains(p)).Order(StringComparer.Ordinal).ToList();
        Auditoria.Registrar(db, empresa, actor, "contratos.cargados", new { recibidos = filas.Count, nuevos, actualizados, agregados, fueraDeFlota = fuera.Count }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { nuevos, actualizados, agregados, fueraDeFlota = fuera });
    }

    private static async Task<IResult> QuitarAsync(Guid id, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var c = await db.Contratos.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El contrato");
        db.Contratos.Remove(c);
        Auditoria.Registrar(db, empresa, actor, "contratos.quitado", new { placa = c.Placa }, reloj.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> RecobroAsync(ServicioRecobro recobro, string? estado, string? q, int? pagina, CancellationToken ct)
    {
        var e = string.IsNullOrEmpty(estado) ? EstadosRecobro.PorCobrar
            : Validacion.Elegir(estado, [.. EstadosRecobro.Todos, EstadosRecobro.SinContrato], "El estado de recobro no es válido.", "estado");
        var filas = (await recobro.TodosAsync(ct).ConfigureAwait(false)).Where(k => k.Estado == e);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToUpperInvariant();
            filas = filas.Where(k => k.Placa.Contains(t, StringComparison.Ordinal) || k.Numero.Contains(t, StringComparison.OrdinalIgnoreCase)
                || (k.Referencia?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var lista = filas.OrderBy(k => k.Referencia is null).ThenBy(k => k.Referencia, StringComparer.Ordinal).ThenByDescending(k => k.Fecha).ThenBy(k => k.Numero, StringComparer.Ordinal).ToList();
        return Results.Ok(new
        {
            total = lista.Count,
            valor = lista.Sum(k => k.Valor),
            porPagina = PorPagina,
            filas = lista.Skip((Math.Max(pagina ?? 1, 1) - 1) * PorPagina).Take(PorPagina),
        });
    }

    public sealed record MarcarRequest(IReadOnlyList<string>? Numeros, string? Estado, string? Nota);

    /// <summary>Cambia el estado de recobro de varios comparendos. Solo cuentan los que tienen contrato en su fecha y cuyo estado actual permite el paso.</summary>
    private static async Task<IResult> MarcarAsync(MarcarRequest cuerpo, FlotasDb db, ServicioRecobro recobro, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var numeros = cuerpo?.Numeros ?? [];
        if (numeros.Count is 0 or > MaximoNumeros || numeros.Any(n => !FormaNumero().IsMatch(n ?? string.Empty)))
            throw new ReglaException("LIMITE_SUPERADO", $"Indica de 1 a {MaximoNumeros} números de comparendo válidos.") { Campo = "numeros" };
        var estado = Validacion.Elegir(cuerpo!.Estado, EstadosRecobro.Todos, "Elige el estado de recobro.", "estado");
        var nota = Validacion.Texto(cuerpo.Nota, 300, "La nota", "nota");
        var origenes = EstadosRecobro.OrigenesDe(estado);
        var pedidos = numeros.ToHashSet(StringComparer.Ordinal);
        var propios = (await recobro.TodosAsync(ct).ConfigureAwait(false))
            .Where(k => pedidos.Contains(k.Numero) && k.Referencia is not null && origenes.Contains(k.Estado, StringComparer.Ordinal)).Select(k => k.Numero).ToHashSet(StringComparer.Ordinal);
        if (propios.Count == 0)
            return Results.Ok(new { cambiados = 0 });

        var ahora = reloj.GetUtcNow();
        var actuales = await db.Recobros.Where(r => propios.Contains(r.Numero)).ToListAsync(ct).ConfigureAwait(false);
        if (estado == EstadosRecobro.PorCobrar)
            db.Recobros.RemoveRange(actuales);
        else
        {
            foreach (var numero in propios)
            {
                var r = actuales.FirstOrDefault(a => a.Numero == numero);
                if (r is null)
                {
                    r = new Recobro { TenantId = empresa, Numero = numero };
                    db.Recobros.Add(r);
                }

                r.Estado = estado;
                r.Nota = nota;
                r.ActualizadoEn = ahora;
                r.ActualizadoPor = actor;
            }
        }

        Auditoria.Registrar(db, empresa, actor, "recobro.marcado", new { estado, comparendos = propios.Count }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { cambiados = propios.Count });
    }

    private static async Task<IResult> ExportarRecobroAsync(ServicioRecobro recobro, TimeProvider reloj, string? estado, string? q, CancellationToken ct)
    {
        var e = string.IsNullOrEmpty(estado) ? EstadosRecobro.PorCobrar
            : Validacion.Elegir(estado, [.. EstadosRecobro.Todos, EstadosRecobro.SinContrato], "El estado de recobro no es válido.", "estado");
        var filas = (await recobro.TodosAsync(ct).ConfigureAwait(false)).Where(k => k.Estado == e);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToUpperInvariant();
            filas = filas.Where(k => k.Placa.Contains(t, StringComparison.Ordinal) || k.Numero.Contains(t, StringComparison.OrdinalIgnoreCase)
                || (k.Referencia?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false));
        }
        var lista = filas.OrderBy(k => k.Referencia is null).ThenBy(k => k.Referencia, StringComparer.Ordinal).ThenByDescending(k => k.Fecha).Take(ReportesEndpoints.MaximoFilasExporte).ToList();
        var encabezados = new[] { "Comparendo", "Placa", "Contrato", "Fecha", "Situación", "Estado recobro", "Valor (COP)", "Nota" };
        var libro = LibroXlsx.Escribir("Recobro", encabezados, lista.Select(k => new object?[]
        {
            k.Numero, k.Placa, k.Referencia ?? string.Empty, k.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), k.Situacion, k.Estado, k.Valor, k.Nota ?? string.Empty,
        }));
        return Results.File(libro, LibroXlsx.ContentType, $"recobro-{e}-{FlotaEndpoints.Hoy(reloj):yyyyMMdd}.xlsx");
    }

    public sealed record MarcarPorFiltroRequest(string? EstadoActual, string? Q, string? EstadoDestino, string? Nota);

    private static async Task<IResult> MarcarPorFiltroAsync(MarcarPorFiltroRequest cuerpo, FlotasDb db, ServicioRecobro recobro, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cuerpo);
        var actual = string.IsNullOrEmpty(cuerpo.EstadoActual) ? EstadosRecobro.PorCobrar
            : Validacion.Elegir(cuerpo.EstadoActual, EstadosRecobro.Todos, "El estado actual no es válido.", "estadoActual");
        var filas = (await recobro.TodosAsync(ct).ConfigureAwait(false)).Where(k => k.Estado == actual && k.Referencia is not null);
        if (!string.IsNullOrWhiteSpace(cuerpo.Q))
        {
            var t = cuerpo.Q.Trim().ToUpperInvariant();
            filas = filas.Where(k => k.Placa.Contains(t, StringComparison.Ordinal) || k.Numero.Contains(t, StringComparison.OrdinalIgnoreCase)
                || (k.Referencia?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false));
        }
        var numeros = filas.Select(k => k.Numero).Take(MaximoNumeros).ToList();
        if (numeros.Count == 0)
            return Results.Ok(new { cambiados = 0 });
        return await MarcarAsync(new MarcarRequest(numeros, cuerpo.EstadoDestino, cuerpo.Nota), db, recobro, usuario, reloj, ct).ConfigureAwait(false);
    }

    private static int Orden(Nivel n) => n switch { Nivel.Alto => 0, Nivel.Medio => 1, _ => 2 };

    /// <summary>
    /// Cumplimiento por contrato vigente: lo que el locatario tiene pendiente con los vehículos que tiene hoy. El nivel del contrato es el
    /// del vehículo más riesgoso; lo por cobrar son los comparendos atribuidos al contrato sin recobro.
    /// </summary>
    private static async Task<IResult> CumplimientoAsync(CalculadoraRiesgo riesgo, ServicioRecobro recobro, TimeProvider reloj, string? q, string? nivel, int? pagina, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var filtroNivel = string.IsNullOrEmpty(nivel) ? null : Validacion.Elegir(nivel, ["alto", "medio", "bajo"], "El nivel no es válido.", "nivel");
        var activos = await riesgo.TodosAsync(hoy, null, ct).ConfigureAwait(false);
        var porCobrar = (await recobro.TodosAsync(ct).ConfigureAwait(false)).Where(k => k.Estado == EstadosRecobro.PorCobrar).GroupBy(k => k.Referencia!)
            .ToDictionary(g => g.Key, g => new { n = g.Count(), valor = g.Sum(k => k.Valor) }, StringComparer.Ordinal);

        var contratos = activos.Where(a => a.Contrato is not null).GroupBy(a => a.Contrato!, StringComparer.Ordinal).Select(g =>
        {
            var nivelContrato = g.Select(a => a.Nivel).OrderByDescending(n => n).First();
            porCobrar.TryGetValue(g.Key, out var cobro);
            return new
            {
                referencia = g.Key,
                placas = g.Select(a => a.Placa).Order(StringComparer.Ordinal).ToList(),
                nivel = RiesgoActivo.Codigo(nivelContrato),
                orden = Orden(nivelContrato),
                pendientes = g.Sum(a => a.Pendientes),
                valor = g.Sum(a => a.ValorPendiente),
                documentosVencidos = g.Sum(a => (a.Soat < hoy ? 1 : 0) + (a.Rtm < hoy ? 1 : 0)),
                impuestoMora = g.Sum(a => a.ImpuestoMora),
                siniestros12 = g.Sum(a => a.Siniestros12),
                motivos = g.SelectMany(a => a.Motivos.Where(m => m.Nivel == "alto").Select(m => $"{a.Placa}: {m.Texto}")).Take(4).ToList(),
                porCobrar = new { n = cobro?.n ?? 0, valor = cobro?.valor ?? 0m },
            };
        }).ToList();

        var t = (q ?? string.Empty).Trim().ToUpperInvariant();
        var lista = contratos
            .Where(c => filtroNivel is null || c.nivel == filtroNivel)
            .Where(c => t.Length == 0 || c.referencia.Contains(t, StringComparison.OrdinalIgnoreCase) || c.placas.Any(p => p.Contains(t, StringComparison.Ordinal)))
            .OrderBy(c => c.orden).ThenByDescending(c => c.valor + c.porCobrar.valor).ThenBy(c => c.referencia, StringComparer.Ordinal).ToList();
        return Results.Ok(new
        {
            total = lista.Count,
            porPagina = PorPagina,
            cuentas = new { alto = contratos.Count(c => c.nivel == "alto"), medio = contratos.Count(c => c.nivel == "medio"), bajo = contratos.Count(c => c.nivel == "bajo") },
            sinContrato = activos.Count(a => a.Contrato is null && !EstadosActivo.FueraDelInventario.Contains(a.Estado)),
            filas = lista.Skip((Math.Max(pagina ?? 1, 1) - 1) * PorPagina).Take(PorPagina),
        });
    }

    /// <summary>Indicadores del mes para la gerencia: exposición, recobro, siniestralidad, documentos, vehículos sin control y contratos en causal.</summary>
    private static async Task<IResult> IndicadoresAsync(FlotasDb db, CalculadoraRiesgo riesgo, ServicioRecobro recobro, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = FlotaEndpoints.Hoy(reloj);
        var todos = await riesgo.TodosAsync(hoy, null, ct).ConfigureAwait(false);
        var inventario = todos.Where(a => !EstadosActivo.FueraDelInventario.Contains(a.Estado)).ToList();
        var comparendos = (await recobro.TodosAsync(ct).ConfigureAwait(false)).Where(k => k.Referencia is not null).ToList();
        decimal DeRecobro(string e) => comparendos.Where(k => k.Estado == e).Sum(k => k.Valor);
        int ConMotivo(params string[] claves) => inventario.Count(a => a.Motivos.Any(m => claves.Contains(m.Clave, StringComparer.Ordinal)));
        var contratos = await db.Contratos.AsNoTracking().Select(c => c.Referencia).Distinct().CountAsync(ct).ConfigureAwait(false);
        var causal = todos.Where(a => a.Contrato is not null && a.Nivel == Nivel.Alto).Select(a => a.Contrato!).Distinct(StringComparer.Ordinal).Count();
        return Results.Ok(new
        {
            exposicion = new { vehiculos = inventario.Count(a => a.Pendientes > 0), valor = inventario.Sum(a => a.ValorPendiente), @base = inventario.Count },
            recobro = new { recuperado = DeRecobro(EstadosRecobro.Recuperado), cobrado = DeRecobro(EstadosRecobro.Cobrado), porCobrar = DeRecobro(EstadosRecobro.PorCobrar) },
            siniestralidad = new { siniestros = inventario.Sum(a => a.Siniestros12), @base = inventario.Count },
            documentos = new { vencidos = ConMotivo(RiesgoActivo.ClaveSoatVencido, RiesgoActivo.ClaveRtmVencida), @base = inventario.Count },
            sinControl = new { vehiculos = ConMotivo(RiesgoActivo.ClaveSinConciliar, RiesgoActivo.ClavePorAclarar), @base = inventario.Count },
            contratosEnCausal = causal,
            contratos,
        });
    }
}

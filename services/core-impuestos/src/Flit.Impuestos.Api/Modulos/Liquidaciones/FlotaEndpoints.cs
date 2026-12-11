using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>Placas de la compañía, reproceso masivo, alertas, RUNT completo y el libro gerencial.</summary>
public static class FlotaEndpoints
{
    private static readonly string[] CodigosCapSolver = ["solver_unavailable", "captcha_blocked"];
    private static readonly string[] CodigosApi = ["timeout", "http_status", "worker_lost", "source_inactive", "adapter_unavailable"];

    public static RouteGroupBuilder Map(RouteGroupBuilder api, RouteGroupBuilder liquidaciones)
    {
        liquidaciones.MapGet("/placas", PlacasAsync).RequirePermiso(Permisos.LiquidacionesVer).WithName("ListarPlacasFlota");
        EjecucionesPlaca.Map(liquidaciones);
        liquidaciones.MapPost("/reprocesos", ReprocesarAsync).RequirePermiso(Permisos.LiquidacionesCrear).CuerpoAcotado().WithName("ReprocesarPlacas");
        liquidaciones.MapPost("/placas/{placa}/liquidar", LiquidarAhoraAsync).RequirePermiso(Permisos.LiquidacionesCrear).WithName("LiquidarPlacaAhora");
        liquidaciones.MapGet("/{id:guid}/items/{itemId:guid}/runt", RuntAsync).RequirePermiso(Permisos.LiquidacionesVer).WithName("RespuestaRuntItem");
        api.MapGet("/alertas", AlertasAsync).RequirePermiso(Permisos.ConfiguracionVer).WithName("AlertasImpuestos");
        api.MapGet("/gerencial/resumen", ResumenAsync).RequirePermiso(Permisos.ConfiguracionVer).WithName("GerencialResumen");
        api.MapGet("/gerencial/vigencias", VigenciasAsync).RequirePermiso(Permisos.ConfiguracionVer).WithName("GerencialVigencias");
        return liquidaciones;
    }

    private static async Task<IResult> PlacasAsync(
        HttpContext http, string? origen, int? page, int? pageSize, UsuarioActual usuario, ServicioConfiguracion configuracion,
        AmbitoDeLaEmpresa ambito, AlmacenCredenciales almacen, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        var pagina = page is > 0 ? page.Value : 1;
        var tamano = pageSize is > 0 and <= 100 ? pageSize.Value : 20;
        await using var db = almacen.ContextoDe(empresa);
        var q = db.Set<PlacaCompania>().AsNoTracking();
        if (string.Equals(origen, "express", StringComparison.OrdinalIgnoreCase))
            q = q.Where(p => db.Set<LiquidacionItem>().Any(i => i.PlacaCompaniaId == p.Id
                && db.Set<Liquidacion>().Any(l => l.Id == i.LiquidacionId && l.Tipo == TipoLiquidacion.Individual)));
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var filas = await q.OrderBy(p => p.Placa).Skip((pagina - 1) * tamano).Take(tamano).ToListAsync(ct).ConfigureAwait(false);
        var ids = filas.Select(p => p.Id).ToList();
        var candidatas = await db.Set<LiquidacionItem>().AsNoTracking()
            .Where(i => i.PlacaCompaniaId != null && ids.Contains(i.PlacaCompaniaId.Value))
            .ToListAsync(ct).ConfigureAwait(false);
        var porPlaca = candidatas.GroupBy(i => i.PlacaCompaniaId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.ActualizadoEn).First());
        return Results.Ok(new
        {
            items = filas.Select(p =>
            {
                porPlaca.TryGetValue(p.Id, out var ultima);
                return new
                {
                    p.Id,
                    p.Placa,
                    estado = ultima is null ? null : CodigosDeEnum.Codigo(ultima.Estado),
                    capa = ultima?.CapaFallo is { } c ? CodigosDeEnum.Codigo(c) : null,
                    errorCodigo = ultima?.ErrorCodigo,
                    ejecucionId = ultima?.Id,
                    liquidacionId = ultima?.LiquidacionId,
                };
            }),
            total,
            page = pagina,
            pageSize = tamano,
        });
    }

    /// <summary>Tope de placas por petición de reproceso (B5).</summary>
    public const int TopeReproceso = 5000;

    /// <summary>
    /// «Liquidar ahora» / «Verificar pago» (B5, D12, D10.1): una individual con disparo <c>LIQUIDAR_AHORA</c>, sin regla del mismo
    /// día; la ejecución anterior queda intacta. 404 PLACA_NO_ENCONTRADA si la placa no es de la flota de la compañía.
    /// </summary>
    private static async Task<IResult> LiquidarAhoraAsync(
        string placa, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AlmacenCredenciales almacen, CrearLiquidacionIndividual crear, INombreActor nombres, CancellationToken ct)
    {
        var (empresa, referencia) = await LiquidacionesEndpoints.EmpresaDeEscrituraAsync(
            http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, ct).ConfigureAwait(false);
        var normalizada = CrearLiquidacionIndividual.NormalizarPlaca(placa);
        await using (var db = almacen.ContextoDe(empresa))
        {
            if (!await db.Set<PlacaCompania>().AnyAsync(p => p.Placa == normalizada, ct).ConfigureAwait(false))
                throw new ReglaException(EjecucionesPlaca.PlacaNoEncontrada, EjecucionesPlaca.LiteralPlacaNoEncontrada, StatusCodes.Status404NotFound);
        }

        var actor = await nombres.NombreAsync(usuario, ct).ConfigureAwait(false);
        var creada = await crear.CrearAsync(empresa, normalizada, usuario.Id, referencia, ct, actor, Disparo.LiquidarAhora).ConfigureAwait(false);
        return Results.Accepted(value: new { liquidacionId = creada.Id, itemId = creada.ItemId, placa = normalizada });
    }

    /// <summary>
    /// Reproceso unificado (B5, D12): por placa, si su última ejecución está en curso se rechaza (EN_CURSO); si es relanzable abre un
    /// intento nuevo del mismo ítem (REPROCESO); si no (EXITOSO, OMITIDA, NO_APLICA…) crea una ejecución LIQUIDAR_AHORA. Placa
    /// inválida o que no es de la compañía: rechazada con su motivo. Más de <see cref="TopeReproceso"/> placas: 400 REPROCESO_TOPE.
    /// </summary>
    private static async Task<IResult> ReprocesarAsync(
        ReprocesoMasivoDto entrada, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AlmacenCredenciales almacen, RelanzamientoItem relanzamiento, CrearLiquidacionIndividual crear, INombreActor nombres, CancellationToken ct)
    {
        var (empresa, referencia) = await LiquidacionesEndpoints.EmpresaDeEscrituraAsync(
            http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, ct).ConfigureAwait(false);
        var placas = entrada?.Placas ?? [];
        if (placas.Count > TopeReproceso)
            throw new ReglaException("REPROCESO_TOPE", "Puedes reprocesar hasta 5.000 placas por vez.", StatusCodes.Status400BadRequest);
        var actor = await nombres.NombreAsync(usuario, ct).ConfigureAwait(false);
        var aceptadas = 0;
        var rechazadas = new List<object>();
        foreach (var entradaPlaca in placas.Distinct(StringComparer.Ordinal))
        {
            if (!Placa.TryNormalizar(entradaPlaca, out var placa) || placa.Length < CrearLiquidacionIndividual.LargoMinimoPlaca)
            {
                rechazadas.Add(new { placa = entradaPlaca, motivo = "PLACA_INVALIDA" });
                continue;
            }

            var ultima = await UltimaEjecucionAsync(almacen, empresa, placa, ct).ConfigureAwait(false);
            if (ultima is null)
            {
                rechazadas.Add(new { placa, motivo = EjecucionesPlaca.PlacaNoEncontrada });
                continue;
            }

            if (ReglaMismoDia.EnCurso(ultima.Estado))
            {
                rechazadas.Add(new { placa, motivo = "EN_CURSO" });
                continue;
            }

            try
            {
                await relanzamiento.RelanzarAsync(empresa, ultima.LiquidacionId, ultima.Id, actor, referencia, ct).ConfigureAwait(false);
            }
            catch (ReglaException ex) when (string.Equals(ex.Codigo, TransicionesItem.CodigoNoRelanzable, StringComparison.Ordinal))
            {
                await crear.CrearAsync(empresa, placa, usuario.Id, referencia, ct, actor, Disparo.LiquidarAhora).ConfigureAwait(false);
            }

            aceptadas++;
        }

        return Results.Ok(new { aceptadas, rechazadas });
    }

    /// <summary>El ítem de la ejecución más reciente de la placa (por el inicio de su intento abierto).</summary>
    private static async Task<LiquidacionItem?> UltimaEjecucionAsync(AlmacenCredenciales almacen, Guid empresa, string placa, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(empresa);
        var items = await db.Set<LiquidacionItem>().AsNoTracking().Where(i => i.Placa == placa)
            .Select(i => new
            {
                Item = i,
                Inicio = db.Set<LiquidacionItemIntento>().Where(t => t.ItemId == i.Id && t.Abierto).Select(t => (DateTimeOffset?)t.IniciadoEn).FirstOrDefault(),
            })
            .ToListAsync(ct).ConfigureAwait(false);
        return items.OrderByDescending(x => x.Inicio ?? x.Item.CreadoEn ?? x.Item.ActualizadoEn).Select(x => x.Item).FirstOrDefault();
    }

    private static async Task<IResult> RuntAsync(
        Guid id, Guid itemId, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AlmacenCredenciales almacen, IProteccionImpuestos proteccion, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var item = await db.Set<LiquidacionItem>().AsNoTracking().SingleOrDefaultAsync(i => i.Id == itemId && i.LiquidacionId == id, ct).ConfigureAwait(false)
            ?? throw ErroresLiquidaciones.ItemNoEncontrado();
        if (item.ConsultaRuntId is not Guid consultaId)
            return Results.NotFound();
        var fila = await db.Set<ConsultaRuntGuardada>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == consultaId, ct).ConfigureAwait(false);
        if (fila is null)
            return Results.NotFound();
        DatosRuntGuardados? datos = null;
        try
        {
            datos = System.Text.Json.JsonSerializer.Deserialize<DatosRuntGuardados>(proteccion.DesprotegerPii(fila.DatosCifrado));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            datos = null;
        }

        return Results.Ok(new { consultaId, cuerpo = datos?.Cuerpo });
    }

    private static async Task<IResult> AlertasAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AlmacenCredenciales almacen,
        TimeProvider reloj, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        var limite = reloj.GetUtcNow().AddMinutes(-15);
        await using var db = almacen.ContextoDe(empresa);
        var enVuelo = new[] { EstadoItem.ConsultandoRunt, EstadoItem.Enviando, EstadoItem.Enviado, EstadoItem.ReintentoProgramado };
        var detenidas = await db.Set<LiquidacionItem>().AsNoTracking()
            .Where(i => enVuelo.Contains(i.Estado) && i.ActualizadoEn < limite)
            .OrderBy(i => i.ActualizadoEn).Take(50)
            .Select(i => new { i.Id, i.LiquidacionId, i.Placa, estado = i.Estado, i.ActualizadoEn }).ToListAsync(ct).ConfigureAwait(false);
        var capsolver = await FallosAsync(db, CodigosCapSolver, ct).ConfigureAwait(false);
        var api = await FallosAsync(db, CodigosApi, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            detenidas = detenidas.Select(d => new { d.Id, d.LiquidacionId, d.Placa, estado = CodigosDeEnum.Codigo(d.estado), d.ActualizadoEn }),
            capsolver,
            api,
        });
    }

    private static async Task<IResult> ResumenAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AlmacenCredenciales almacen, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        var libro = await LibroAsync(almacen, empresa, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            placas = libro.Select(v => v.Placa).Distinct().Count(),
            deuda = libro.Where(v => v.Estado == "PENDIENTE").Sum(v => v.Total ?? 0),
            pendientes = libro.Count(v => v.Estado == "PENDIENTE"),
            pazYSalvo = libro.Count(v => v.Estado == "PAZ_Y_SALVO"),
            descuentoInformado = libro.Where(v => v.Descuentos is not null).Sum(v => v.Descuentos ?? 0),
        });
    }

    private static async Task<IResult> VigenciasAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AlmacenCredenciales almacen, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        var libro = await LibroAsync(almacen, empresa, ct).ConfigureAwait(false);
        return Results.Ok(libro.Take(500));
    }

    private static async Task<List<AlertaFallo>> FallosAsync(ImpuestosDb db, IReadOnlyList<string> codigos, CancellationToken ct) =>
        await db.Set<LiquidacionItem>().AsNoTracking().Where(i => i.ErrorCodigo != null && codigos.Contains(i.ErrorCodigo))
            .OrderByDescending(i => i.ActualizadoEn).Take(50)
            .Select(i => new AlertaFallo(i.Id, i.LiquidacionId, i.Placa, i.ErrorCodigo!, i.ErrorMensaje, i.ActualizadoEn))
            .ToListAsync(ct).ConfigureAwait(false);

    /// <summary>
    /// Por placa y vigencia: si una ejecución tuvo la vigencia y una posterior exitosa ya no la trae, queda en paz y salvo.
    /// No se inventa el valor pagado. El descuento es el que informó el portal.
    /// </summary>
    private static async Task<List<VigenciaLibro>> LibroAsync(AlmacenCredenciales almacen, Guid empresa, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(empresa);
        var items = await db.Set<LiquidacionItem>().AsNoTracking()
            .Where(i => i.Estado == EstadoItem.Exitoso)
            .OrderBy(i => i.ActualizadoEn)
            .Select(i => new { i.Id, i.Placa, i.ResultadoStatus, i.ActualizadoEn, i.DepartamentoCodigo }).ToListAsync(ct).ConfigureAwait(false);
        var ids = items.Select(i => i.Id).ToList();
        var periodos = await db.Set<LiquidacionPeriodo>().AsNoTracking()
            .Where(p => ids.Contains(p.ItemId) && db.Set<LiquidacionItem>().Any(i => i.Id == p.ItemId && i.NumeroIntento == p.IntentoNumero))
            .ToListAsync(ct).ConfigureAwait(false);
        var porItem = periodos.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        var abiertas = new Dictionary<(string Placa, string Periodo), VigenciaLibro>();
        foreach (var item in items)
        {
            var vigentes = porItem.GetValueOrDefault(item.Id) ?? [];
            var claves = vigentes.Select(p => (item.Placa, p.Periodo)).ToHashSet();
            if (item.ResultadoStatus == "paz_y_salvo")
            {
                foreach (var clave in abiertas.Keys.Where(k => k.Placa == item.Placa && !claves.Contains(k)).ToList())
                {
                    var anterior = abiertas[clave];
                    abiertas[clave] = anterior with { Estado = "PAZ_Y_SALVO", Total = null };
                }
            }

            foreach (var periodo in vigentes)
            {
                abiertas[(item.Placa, periodo.Periodo)] = new VigenciaLibro(
                    item.Placa, periodo.Periodo, item.DepartamentoCodigo, "PENDIENTE", periodo.Avaluo, periodo.Impuesto,
                    periodo.Descuentos, periodo.TotalAPagar, periodo.Vencimiento);
            }
        }

        return abiertas.Values.OrderBy(v => v.Placa).ThenByDescending(v => v.Periodo).ToList();
    }
}

/// <summary>Cuerpo de <c>POST /liquidaciones/reprocesos</c> (impuestos.v1.yaml 1.4.0): las placas a reprocesar.</summary>
public sealed record ReprocesoMasivoDto(IReadOnlyList<string>? Placas);

public sealed record AlertaFallo(Guid Id, Guid LiquidacionId, string Placa, string ErrorCodigo, string? ErrorMensaje, DateTimeOffset ActualizadoEn);

public sealed record VigenciaLibro(
    string Placa, string Periodo, string? Departamento, string Estado, decimal? Avaluo, decimal? Impuesto, decimal? Descuentos,
    decimal? Total, DateOnly? Vencimiento);

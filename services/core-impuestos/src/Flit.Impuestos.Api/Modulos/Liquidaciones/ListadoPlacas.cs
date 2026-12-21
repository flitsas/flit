using System.Data.Common;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>
/// <c>GET /liquidaciones/placas</c> (HU #14959 C1; impuestos.v1.yaml <c>PaginaPlacasFlota</c>): una fila por placa de la flota con su
/// última ejecución, resuelta en SQL con <c>LATERAL</c> sobre el intento abierto más reciente de sus ítems (índices
/// <c>ix_items_placa_compania</c> y <c>ux_liquidacion_item_intentos_item_numero</c>). <c>origen=express</c> deja las placas con al
/// menos una ejecución EXPRESS o LIQUIDAR_AHORA (o una liquidación INDIVIDUAL). Filtros: estado, capa, desde/hasta (día de la última
/// ejecución en America/Bogota), prefijo de placa y departamento; <c>pageSize</c> de 1 a 100 (si no, 400 PAGINACION_INVALIDA).
/// Siempre filtra por la compañía de la lectura: el SQL no pasa por el filtro de EF. Sin datos del propietario.
/// Ajustes Kyverum (impuestos.v1.yaml 1.6.0): cada fila suma <c>situacion</c>, <c>situacionTotal</c> y <c>ultimaFallida</c>, calculadas
/// con la última ejecución EXITOSA; el filtro <c>situacion</c> y, sin él, la exclusión de las NO_APLICA (servicio público); y
/// <c>GET /liquidaciones/placas/resumen</c> con los indicadores por situación y por departamento.
/// </summary>
/// <example>
/// <code>
/// GET /api/v1/impuestos/liquidaciones/placas?origen=express&amp;orden=placa&amp;pageSize=50
/// GET /api/v1/impuestos/liquidaciones/placas?situacion=CON_DEUDA
/// GET /api/v1/impuestos/liquidaciones/placas/resumen?origen=express
/// </code>
/// </example>
internal static class ListadoPlacas
{
    public const int TamanoMaximo = 100;

    /// <summary>Situaciones de una fila (ajustes Kyverum A) y valores admitidos por el filtro <c>situacion</c> (B).</summary>
    internal static readonly string[] SituacionesFiltro = ["CON_DEUDA", "COACTIVO", "AL_DIA", "SIN_OBLIGACION", "SIN_INFORMACION", "NO_APLICA"];

    /// <summary>
    /// Una fila por placa de la compañía: la última ejecución (<c>u</c>, intento abierto más reciente de sus ítems), los contadores
    /// (<c>c</c>), la última ejecución EXITOSA (<c>x</c>, ítem vivo o intento cerrado) y la situación unificada. COACTIVO = alguna
    /// obligación del libro abierta (ABIERTA o NO_LIQUIDABLE) cuya última observación trae procesos fiscales (contrato del webhook
    /// §4.2.1); una NO_LIQUIDABLE sin procesos no lo es. Manda sobre CON_DEUDA, AL_DIA y SIN_OBLIGACION, no sobre NO_APLICA.
    /// </summary>
    private const string Clasificadas = """
        WITH base AS (
          SELECT p.id AS placa_compania_id, p.placa, u.item_id, u.iniciado_en, u.estado, u.capa_fallo, u.departamento_codigo,
                 u.departamento_nombre, c.ejecuciones, c.express, c.lote,
                 x.iniciado_en IS NOT NULL AS hay_exitosa, x.resultado_status AS exitosa_resultado, x.total_a_pagar AS exitosa_total,
                 (x.iniciado_en IS NOT NULL AND x.iniciado_en < u.iniciado_en
                   AND u.estado IN ('ERROR', 'DATOS_INCOMPLETOS', 'DEPARTAMENTO_NO_HABILITADO', 'INCIERTO_REQUIERE_DECISION',
                                    'SIN_RESULTADO_LOTE_CERRADO')) AS ultima_fallida,
                 EXISTS (SELECT 1 FROM impuestos.obligaciones_fiscales o
                          WHERE o.tenant_id = p.tenant_id AND o.placa_compania_id = p.id AND o.estado IN ('ABIERTA', 'NO_LIQUIDABLE')
                            AND o.con_proceso_fiscal) AS coactivo
            FROM impuestos.placas_compania p
            CROSS JOIN LATERAL (
              SELECT i.id AS item_id, COALESCE(t.iniciado_en, i.creado_en, i.actualizado_en) AS iniciado_en, i.estado, i.capa_fallo,
                     i.departamento_codigo, i.departamento_nombre
                FROM impuestos.liquidacion_items i
                LEFT JOIN impuestos.liquidacion_item_intentos t ON t.item_id = i.id AND t.abierto
               WHERE i.placa_compania_id = p.id AND i.tenant_id = p.tenant_id
               ORDER BY 2 DESC, i.id DESC
               LIMIT 1) u
            CROSS JOIN LATERAL (
              SELECT COALESCE(sum(i.numero_intento), 0)::int AS ejecuciones,
                     COALESCE(bool_or(l.tipo = 'INDIVIDUAL' OR EXISTS (
                       SELECT 1 FROM impuestos.liquidacion_item_intentos t
                        WHERE t.item_id = i.id AND t.disparo IN ('EXPRESS', 'LIQUIDAR_AHORA'))), false) AS express,
                     COALESCE(bool_or(l.tipo = 'MASIVA'), false) AS lote
                FROM impuestos.liquidacion_items i
                JOIN impuestos.liquidaciones l ON l.id = i.liquidacion_id
               WHERE i.placa_compania_id = p.id AND i.tenant_id = p.tenant_id) c
            LEFT JOIN LATERAL (
              SELECT e.iniciado_en, e.resultado_status, e.total_a_pagar
                FROM (
                  SELECT COALESCE(t.iniciado_en, i.creado_en, i.actualizado_en) AS iniciado_en,
                         COALESCE(i.resultado_status, t.resultado_status) AS resultado_status, i.total_a_pagar, i.numero_intento AS numero
                    FROM impuestos.liquidacion_items i
                    LEFT JOIN impuestos.liquidacion_item_intentos t ON t.item_id = i.id AND t.abierto
                   WHERE i.placa_compania_id = p.id AND i.tenant_id = p.tenant_id AND i.estado = 'EXITOSO'
                  UNION ALL
                  SELECT t.iniciado_en, t.resultado_status, t.total_a_pagar, t.numero
                    FROM impuestos.liquidacion_items i
                    JOIN impuestos.liquidacion_item_intentos t ON t.item_id = i.id AND NOT t.abierto AND t.numero <> i.numero_intento
                   WHERE i.placa_compania_id = p.id AND i.tenant_id = p.tenant_id AND t.estado = 'EXITOSO') e
               ORDER BY e.iniciado_en DESC, e.numero DESC
               LIMIT 1) x ON true
           WHERE p.tenant_id = @empresa
        ), clasificadas AS (
          SELECT base.*,
                 CASE
                   WHEN estado = 'NO_APLICA' THEN 'NO_APLICA'
                   WHEN coactivo THEN 'COACTIVO'
                   WHEN hay_exitosa AND exitosa_resultado = 'con_deuda' THEN 'CON_DEUDA'
                   WHEN hay_exitosa AND exitosa_resultado = 'paz_y_salvo' THEN 'AL_DIA'
                   WHEN hay_exitosa AND exitosa_resultado = 'sin_obligacion' THEN 'SIN_OBLIGACION'
                   WHEN hay_exitosa THEN 'SIN_INFORMACION'
                   WHEN estado = 'DEPARTAMENTO_NO_HABILITADO' THEN 'SIN_COBERTURA'
                   WHEN estado IN ('PENDIENTE', 'CONSULTANDO_RUNT', 'REINTENTO_PROGRAMADO', 'ENVIANDO', 'ENVIADO', 'INCIERTO') THEN 'EN_CURSO'
                   ELSE 'SIN_INFORMACION'
                 END AS situacion
            FROM base
           WHERE (NOT @soloExpress OR express)
        )
        """;

    private const string Listado = Clasificadas + """
        SELECT placa_compania_id, placa, item_id, iniciado_en, ejecuciones, express, lote, situacion, exitosa_total, ultima_fallida,
               count(*) OVER () AS total
          FROM clasificadas
         WHERE (@estado IS NULL OR estado = @estado)
           AND (@capa IS NULL OR capa_fallo = @capa)
           AND (@desde IS NULL OR (iniciado_en AT TIME ZONE 'America/Bogota')::date >= @desde)
           AND (@hasta IS NULL OR (iniciado_en AT TIME ZONE 'America/Bogota')::date <= @hasta)
           AND (@prefijo IS NULL OR placa LIKE @prefijo || '%')
           AND (@departamento IS NULL OR departamento_codigo = @departamento)
           AND ((@situacion IS NULL AND (situacion <> 'NO_APLICA' OR @estado = 'NO_APLICA'))
             OR (@situacion = 'CON_DEUDA' AND (situacion = 'CON_DEUDA' OR (situacion = 'COACTIVO' AND exitosa_resultado = 'con_deuda')))
             OR (@situacion = 'SIN_INFORMACION' AND situacion IN ('SIN_INFORMACION', 'SIN_COBERTURA', 'EN_CURSO'))
             OR (@situacion IN ('COACTIVO', 'AL_DIA', 'SIN_OBLIGACION', 'NO_APLICA') AND situacion = @situacion))
         ORDER BY CASE WHEN @porPlaca THEN placa END ASC, iniciado_en DESC, placa ASC
         LIMIT @limite OFFSET @salto
        """;

    /// <summary>
    /// Cifras del resumen (C) con el filtro de departamento y la lista de departamentos (sin ese filtro) en una sola sentencia:
    /// <c>clasificadas</c> se materializa una vez y la leen las dos ramas. Una fila por departamento con las cifras repetidas, o una
    /// sola fila con el departamento null si no hay ninguno.
    /// </summary>
    private static readonly string Resumen = Clasificadas.Replace("clasificadas AS (", "clasificadas AS MATERIALIZED (", StringComparison.Ordinal) + """
        , cifras AS (
          SELECT count(*) FILTER (WHERE con_deuda)::int AS placas_con_deuda,
                 COALESCE(sum(exitosa_total) FILTER (WHERE con_deuda), 0) AS total_con_deuda,
                 count(*) FILTER (WHERE con_deuda AND exitosa_total IS NULL)::int AS sin_valor,
                 count(*) FILTER (WHERE situacion = 'COACTIVO')::int AS coactivo,
                 count(*) FILTER (WHERE situacion = 'AL_DIA')::int AS al_dia,
                 count(*) FILTER (WHERE situacion = 'SIN_OBLIGACION')::int AS sin_obligacion,
                 count(*) FILTER (WHERE situacion IN ('SIN_INFORMACION', 'SIN_COBERTURA', 'EN_CURSO'))::int AS sin_informacion,
                 count(*) FILTER (WHERE situacion = 'NO_APLICA')::int AS no_aplica
            FROM (SELECT clasificadas.*,
                         situacion = 'CON_DEUDA' OR (situacion = 'COACTIVO' AND exitosa_resultado = 'con_deuda') AS con_deuda
                    FROM clasificadas
                   WHERE @departamento IS NULL OR departamento_codigo = @departamento) f
        ), departamentos AS (
          SELECT departamento_codigo, max(departamento_nombre) AS departamento_nombre, count(*)::int AS placas
            FROM clasificadas
           WHERE departamento_codigo IS NOT NULL AND situacion <> 'NO_APLICA'
           GROUP BY departamento_codigo
        )
        SELECT c.placas_con_deuda, c.total_con_deuda, c.sin_valor, c.coactivo, c.al_dia, c.sin_obligacion, c.sin_informacion, c.no_aplica,
               d.departamento_codigo, d.departamento_nombre, d.placas
          FROM cifras c
          LEFT JOIN departamentos d ON true
         ORDER BY d.placas DESC, d.departamento_codigo ASC
        """;

    public static void Map(RouteGroupBuilder liquidaciones)
    {
        ArgumentNullException.ThrowIfNull(liquidaciones);
        liquidaciones.MapGet("/placas", PlacasAsync).RequirePermiso(Permisos.LiquidacionesVer).WithName("ListarPlacasFlota");
        // Antes de cualquier /placas/{placa}: «resumen» no es una placa.
        liquidaciones.MapGet("/placas/resumen", ResumenAsync).RequirePermiso(Permisos.LiquidacionesVer).WithName("ResumenPlacasFlota");
    }

    private sealed record Fila(
        Guid PlacaCompaniaId, string Placa, Guid ItemId, DateTimeOffset IniciadoEn, int Ejecuciones, bool Express, bool Lote, string Situacion,
        decimal? SituacionTotal, bool UltimaFallida);

    private static async Task<IResult> PlacasAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AlmacenCredenciales almacen,
        AuditoriaLecturaBackoffice auditoria, IProteccionImpuestos proteccion, TimeProvider reloj, CancellationToken ct)
    {
        var query = http.Request.Query;
        var pagina = LiquidacionesEndpoints.Entero(query, "page", 1, 1, int.MaxValue);
        var tamano = LiquidacionesEndpoints.Entero(query, "pageSize", 20, 1, TamanoMaximo);
        var origen = query["origen"].ToString();
        if (origen.Length > 0 && origen is not ("todas" or "express"))
            throw ErroresLiquidaciones.Filtro("origen");
        var orden = query["orden"].ToString();
        if (orden.Length > 0 && orden is not ("fecha" or "placa"))
            throw ErroresLiquidaciones.Filtro("orden");
        var estado = LiquidacionesEndpoints.Enumerado<EstadoItem>(query, "estado");
        var capa = LiquidacionesEndpoints.Enumerado<CapaFallo>(query, "capa");
        var departamento = Departamento(query);
        var situacion = query["situacion"].ToString();
        if (situacion.Length > 0 && !SituacionesFiltro.Contains(situacion, StringComparer.Ordinal))
            throw ErroresLiquidaciones.Filtro("situacion");
        RangoDias? rango = query.ContainsKey("desde") || query.ContainsKey("hasta") ? LiquidacionesEndpoints.Rango(query, reloj) : null;
        var prefijo = LiquidacionesEndpoints.PlacaFiltro(query);

        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var (filas, total) = await LeerFilasAsync(db, empresa, new Filtros(
            origen == "express", estado is { } e ? CodigosDeEnum.Codigo(e) : null, capa is { } c ? CodigosDeEnum.Codigo(c) : null,
            rango?.Desde, rango?.Hasta, prefijo, departamento, situacion.Length > 0 ? situacion : null, orden == "placa", tamano,
            (pagina - 1) * tamano), ct)
            .ConfigureAwait(false);

        var ids = filas.Select(f => f.ItemId).ToList();
        var items = await db.Set<LiquidacionItem>().AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct).ConfigureAwait(false);
        var intentos = await db.Set<LiquidacionItemIntento>().AsNoTracking().Where(t => ids.Contains(t.ItemId) && t.Abierto)
            .Select(t => new { t.ItemId, t.Id }).ToDictionaryAsync(t => t.ItemId, t => t.Id, ct).ConfigureAwait(false);
        var conSenales = await EjecucionesPlaca.PlacasConSenalesAsync(db, proteccion, [.. filas.Select(f => f.Placa)], reloj.GetUtcNow(), ct).ConfigureAwait(false);

        return Results.Ok(new
        {
            items = filas.Select(f =>
            {
                var item = items[f.ItemId];
                return new
                {
                    placa = f.Placa,
                    origenes = Origenes(f),
                    ultimaEjecucion = f.IniciadoEn,
                    estado = CodigosDeEnum.Codigo(item.Estado),
                    marca = EjecucionesPlaca.Marca(item.Estado),
                    resultado = item.ResultadoStatus,
                    capa = item.CapaFallo is { } k ? CodigosDeEnum.Codigo(k) : null,
                    errorCodigo = usuario.EsSuperAdmin ? item.ErrorCodigo : null,
                    errorHttpStatus = usuario.EsSuperAdmin ? item.ErrorHttpStatus : null,
                    errorDetalle = usuario.EsSuperAdmin ? item.ErrorDetalle : null,
                    errorClase = item.ErrorClase is { } x ? CodigosDeEnum.Codigo(x) : null,
                    mensajeAmigable = FraseErrorPlaca.Visible(item.ErrorCodigo, item.ErrorHttpStatus, item.ErrorDetalle, item.ErrorMensaje, item.DepartamentoNombre),
                    total = item.TotalAPagar,
                    ejecuciones = f.Ejecuciones,
                    departamento = item.DepartamentoCodigo is { } d ? new { codigo = d, nombre = item.DepartamentoNombre } : null,
                    liquidacionId = item.LiquidacionId,
                    itemId = item.Id,
                    ejecucionId = intentos.TryGetValue(item.Id, out var intento) ? intento : (Guid?)null,
                    senalesActivas = conSenales.Contains(f.Placa),
                    situacion = f.Situacion,
                    situacionTotal = f.SituacionTotal,
                    ultimaFallida = f.UltimaFallida,
                };
            }).ToList(),
            total,
            page = pagina,
            pageSize = tamano,
        });
    }

    private static List<string> Origenes(Fila f)
    {
        var origenes = new List<string>(2);
        if (f.Express)
            origenes.Add("EXPRESS");
        if (f.Lote)
            origenes.Add("LOTE");
        return origenes;
    }

    /// <summary>
    /// <c>GET /liquidaciones/placas/resumen</c> (ajustes Kyverum C): placas por situación con las definiciones del filtro
    /// <c>situacion</c>, total y placas sin valor de las que tienen deuda, y placas por departamento de la última ejecución (sin
    /// NO_APLICA ni placas sin departamento; el filtro <c>departamento</c> no la afecta). Misma resolución de empresa que el listado.
    /// </summary>
    private static async Task<IResult> ResumenAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AlmacenCredenciales almacen,
        AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var query = http.Request.Query;
        var origen = query["origen"].ToString();
        if (origen.Length > 0 && origen is not ("todas" or "express"))
            throw ErroresLiquidaciones.Filtro("origen");
        var departamento = Departamento(query);

        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            CifrasResumen? cifras = null;
            var departamentos = new List<object>();
            await using (var cmd = Comando(db, Resumen, empresa, origen == "express"))
            {
                Parametro(cmd, "departamento", NpgsqlDbType.Text, departamento);
                await using var lector = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await lector.ReadAsync(ct).ConfigureAwait(false))
                {
                    cifras ??= new CifrasResumen(
                        lector.GetInt32(0), lector.GetDecimal(1), lector.GetInt32(2), lector.GetInt32(3), lector.GetInt32(4), lector.GetInt32(5),
                        lector.GetInt32(6), lector.GetInt32(7));
                    if (lector.IsDBNull(8))
                        continue;
                    var codigo = lector.GetString(8);
                    departamentos.Add(new { codigo, nombre = lector.IsDBNull(9) ? codigo : lector.GetString(9), placas = lector.GetInt32(10) });
                }
            }

            // Las cifras son un agregado sin GROUP BY: siempre hay al menos una fila.
            cifras ??= new CifrasResumen(0, 0m, 0, 0, 0, 0, 0, 0);

            return Results.Ok(new
            {
                conDeuda = new { placas = cifras.ConDeuda, total = cifras.Total, sinValor = cifras.SinValor },
                coactivo = new { placas = cifras.Coactivo },
                alDia = new { placas = cifras.AlDia },
                sinObligacion = new { placas = cifras.SinObligacion },
                sinInformacion = new { placas = cifras.SinInformacion },
                noAplica = new { placas = cifras.NoAplica },
                departamentos,
            });
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Situación de cada placa pedida: la misma clasificación del listado (última ejecución exitosa y obligaciones en proceso fiscal).</summary>
    private const string SituacionDePlacas = Clasificadas + """
        SELECT placa, situacion, COALESCE(hay_exitosa AND exitosa_resultado = 'con_deuda', false) AS con_deuda, exitosa_total,
               departamento_codigo, departamento_nombre, iniciado_en
          FROM clasificadas
         WHERE placa = ANY(@placas)
         ORDER BY placa
        """;

    /// <summary>
    /// Situación del impuesto de las placas pedidas de la empresa de <paramref name="db"/> (consumo de Flotas por gRPC, ADR-0102): solo las
    /// que la empresa tiene en Impuestos. El SQL filtra por la empresa; no pasa por el filtro de EF.
    /// </summary>
    internal static async Task<List<SituacionPlaca>> SituacionPorPlacasAsync(ImpuestosDb db, Guid empresa, IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var filas = new List<SituacionPlaca>();
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = Comando(db, SituacionDePlacas, empresa, soloExpress: false);
            var parametro = new NpgsqlParameter("placas", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = placas.ToArray() };
            cmd.Parameters.Add(parametro);
            await using var lector = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await lector.ReadAsync(ct).ConfigureAwait(false))
                filas.Add(new SituacionPlaca(
                    lector.GetString(0),
                    lector.GetString(1),
                    lector.GetBoolean(2),
                    lector.IsDBNull(3) ? null : lector.GetDecimal(3),
                    lector.IsDBNull(4) ? null : lector.GetString(4),
                    lector.IsDBNull(5) ? null : lector.GetString(5),
                    lector.IsDBNull(6) ? null : lector.GetFieldValue<DateTimeOffset>(6)));
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        return filas;
    }

    internal sealed record SituacionPlaca(
        string Placa,
        string Situacion,
        bool ConDeuda,
        decimal? TotalAPagar,
        string? DepartamentoCodigo = null,
        string? DepartamentoNombre = null,
        DateTimeOffset? ConsultadoEn = null);

    private sealed record CifrasResumen(
        int ConDeuda, decimal Total, int SinValor, int Coactivo, int AlDia, int SinObligacion, int SinInformacion, int NoAplica);

    /// <summary><c>departamento</c> de dos dígitos o null; otro valor, 400 FILTRO_INVALIDO.</summary>
    private static string? Departamento(IQueryCollection query)
    {
        var departamento = query["departamento"].ToString();
        if (departamento.Length > 0 && (departamento.Length != 2 || !departamento.All(char.IsAsciiDigit)))
            throw ErroresLiquidaciones.Filtro("departamento");
        return departamento.Length > 0 ? departamento : null;
    }

    private static DbCommand Comando(ImpuestosDb db, string sql, Guid empresa, bool soloExpress)
    {
        var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = sql;
        Parametro(cmd, "empresa", NpgsqlDbType.Uuid, empresa);
        Parametro(cmd, "soloExpress", NpgsqlDbType.Boolean, soloExpress);
        return cmd;
    }

    private sealed record Filtros(
        bool SoloExpress, string? Estado, string? Capa, DateOnly? Desde, DateOnly? Hasta, string? Prefijo, string? Departamento,
        string? Situacion, bool PorPlaca, int Limite, int Salto);

    private static async Task<(List<Fila> Filas, int Total)> LeerFilasAsync(ImpuestosDb db, Guid empresa, Filtros f, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = Comando(db, Listado, empresa, f.SoloExpress);
            Parametro(cmd, "estado", NpgsqlDbType.Text, f.Estado);
            Parametro(cmd, "capa", NpgsqlDbType.Text, f.Capa);
            Parametro(cmd, "desde", NpgsqlDbType.Date, f.Desde);
            Parametro(cmd, "hasta", NpgsqlDbType.Date, f.Hasta);
            Parametro(cmd, "prefijo", NpgsqlDbType.Text, f.Prefijo);
            Parametro(cmd, "departamento", NpgsqlDbType.Text, f.Departamento);
            Parametro(cmd, "situacion", NpgsqlDbType.Text, f.Situacion);
            Parametro(cmd, "porPlaca", NpgsqlDbType.Boolean, f.PorPlaca);
            Parametro(cmd, "limite", NpgsqlDbType.Integer, f.Limite);
            Parametro(cmd, "salto", NpgsqlDbType.Integer, f.Salto);
            var filas = new List<Fila>();
            var total = 0;
            await using (var lector = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            {
                while (await lector.ReadAsync(ct).ConfigureAwait(false))
                {
                    filas.Add(new Fila(
                        lector.GetGuid(0), lector.GetString(1), lector.GetGuid(2), lector.GetFieldValue<DateTimeOffset>(3), lector.GetInt32(4),
                        lector.GetBoolean(5), lector.GetBoolean(6), lector.GetString(7), lector.IsDBNull(8) ? null : lector.GetDecimal(8),
                        lector.GetBoolean(9)));
                    total = (int)lector.GetInt64(10);
                }
            }

            if (filas.Count == 0 && f.Salto > 0)
                total = await ContarAsync(db, empresa, f, ct).ConfigureAwait(false);
            return (filas, total);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Página vacía más allá del final: el total sale de la primera página con los mismos filtros.</summary>
    private static async Task<int> ContarAsync(ImpuestosDb db, Guid empresa, Filtros f, CancellationToken ct)
    {
        var (filas, total) = await LeerFilasAsync(db, empresa, f with { Salto = 0, Limite = 1 }, ct).ConfigureAwait(false);
        return filas.Count == 0 ? 0 : total;
    }

    private static void Parametro(DbCommand cmd, string nombre, NpgsqlDbType tipo, object? valor) =>
        cmd.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
}

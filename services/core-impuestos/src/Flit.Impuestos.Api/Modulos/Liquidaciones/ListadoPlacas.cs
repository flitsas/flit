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
/// </summary>
/// <example>
/// <code>
/// GET /api/v1/impuestos/liquidaciones/placas?origen=express&amp;orden=placa&amp;pageSize=50
/// </code>
/// </example>
internal static class ListadoPlacas
{
    public const int TamanoMaximo = 100;

    private const string Base = """
        WITH base AS (
          SELECT p.id AS placa_compania_id, p.placa, u.item_id, u.iniciado_en, u.estado, u.capa_fallo, u.departamento_codigo,
                 c.ejecuciones, c.express, c.lote
            FROM impuestos.placas_compania p
            CROSS JOIN LATERAL (
              SELECT i.id AS item_id, COALESCE(t.iniciado_en, i.creado_en, i.actualizado_en) AS iniciado_en, i.estado, i.capa_fallo,
                     i.departamento_codigo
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
           WHERE p.tenant_id = @empresa
        )
        SELECT placa_compania_id, placa, item_id, iniciado_en, ejecuciones, express, lote, count(*) OVER () AS total
          FROM base
         WHERE (NOT @soloExpress OR express)
           AND (@estado IS NULL OR estado = @estado)
           AND (@capa IS NULL OR capa_fallo = @capa)
           AND (@desde IS NULL OR (iniciado_en AT TIME ZONE 'America/Bogota')::date >= @desde)
           AND (@hasta IS NULL OR (iniciado_en AT TIME ZONE 'America/Bogota')::date <= @hasta)
           AND (@prefijo IS NULL OR placa LIKE @prefijo || '%')
           AND (@departamento IS NULL OR departamento_codigo = @departamento)
         ORDER BY CASE WHEN @porPlaca THEN placa END ASC, iniciado_en DESC, placa ASC
         LIMIT @limite OFFSET @salto
        """;

    public static void Map(RouteGroupBuilder liquidaciones)
    {
        ArgumentNullException.ThrowIfNull(liquidaciones);
        liquidaciones.MapGet("/placas", PlacasAsync).RequirePermiso(Permisos.LiquidacionesVer).WithName("ListarPlacasFlota");
    }

    private sealed record Fila(Guid PlacaCompaniaId, string Placa, Guid ItemId, DateTimeOffset IniciadoEn, int Ejecuciones, bool Express, bool Lote);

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
        var departamento = query["departamento"].ToString();
        if (departamento.Length > 0 && (departamento.Length != 2 || !departamento.All(char.IsAsciiDigit)))
            throw ErroresLiquidaciones.Filtro("departamento");
        RangoDias? rango = query.ContainsKey("desde") || query.ContainsKey("hasta") ? LiquidacionesEndpoints.Rango(query, reloj) : null;
        var prefijo = LiquidacionesEndpoints.PlacaFiltro(query);

        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var (filas, total) = await LeerFilasAsync(db, empresa, new Filtros(
            origen == "express", estado is { } e ? CodigosDeEnum.Codigo(e) : null, capa is { } c ? CodigosDeEnum.Codigo(c) : null,
            rango?.Desde, rango?.Hasta, prefijo, departamento.Length > 0 ? departamento : null, orden == "placa", tamano, (pagina - 1) * tamano), ct)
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
                    errorCodigo = item.ErrorCodigo,
                    errorClase = item.ErrorClase is { } x ? CodigosDeEnum.Codigo(x) : null,
                    mensajeAmigable = item.ErrorMensaje,
                    total = item.TotalAPagar,
                    ejecuciones = f.Ejecuciones,
                    departamento = item.DepartamentoCodigo is { } d ? new { codigo = d, nombre = item.DepartamentoNombre } : null,
                    liquidacionId = item.LiquidacionId,
                    itemId = item.Id,
                    ejecucionId = intentos.TryGetValue(item.Id, out var intento) ? intento : (Guid?)null,
                    senalesActivas = conSenales.Contains(f.Placa),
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

    private sealed record Filtros(
        bool SoloExpress, string? Estado, string? Capa, DateOnly? Desde, DateOnly? Hasta, string? Prefijo, string? Departamento,
        bool PorPlaca, int Limite, int Salto);

    private static async Task<(List<Fila> Filas, int Total)> LeerFilasAsync(ImpuestosDb db, Guid empresa, Filtros f, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = Base;
            Parametro(cmd, "empresa", NpgsqlDbType.Uuid, empresa);
            Parametro(cmd, "soloExpress", NpgsqlDbType.Boolean, f.SoloExpress);
            Parametro(cmd, "estado", NpgsqlDbType.Text, f.Estado);
            Parametro(cmd, "capa", NpgsqlDbType.Text, f.Capa);
            Parametro(cmd, "desde", NpgsqlDbType.Date, f.Desde);
            Parametro(cmd, "hasta", NpgsqlDbType.Date, f.Hasta);
            Parametro(cmd, "prefijo", NpgsqlDbType.Text, f.Prefijo);
            Parametro(cmd, "departamento", NpgsqlDbType.Text, f.Departamento);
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
                        lector.GetBoolean(5), lector.GetBoolean(6)));
                    total = (int)lector.GetInt64(7);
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

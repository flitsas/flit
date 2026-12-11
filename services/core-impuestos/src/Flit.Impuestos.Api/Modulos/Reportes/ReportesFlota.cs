using System.Data.Common;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Estadisticas;
using Flit.Impuestos.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Flit.Impuestos.Api.Modulos.Reportes;

/// <summary>
/// Reportes de flota (HU #14959 E10–E12; plan sección E): Problemas RUNT, Liquidaciones de flota, Datos faltantes, Dirección aplicada,
/// Estados de pago e Historial de reprocesos. SQL sobre la última ejecución por placa (LATERAL), los intentos y el libro mayor, con
/// <c>tenant_id = ANY(@empresas)</c> explícito (vista global del Super Admin o una compañía). Ninguno trae documento ni nombre del
/// propietario; los montos null quedan null («Sin dato»). Filtros comunes: departamento, placa y rango de fechas (solo si viene
/// <c>desde</c> o <c>hasta</c>). Cada fila es un diccionario con una propiedad por <c>columnas[].clave</c> (<c>FilaReporteFlota</c>).
/// </summary>
/// <example>
/// <code>
/// var (total, filas) = await ReportesFlota.LeerAsync(fuente.Db, alcance, definicion, filtro, conFechas, hoy, paginar: true, ct);
/// </code>
/// </example>
internal static class ReportesFlota
{
    /// <summary>Tope de filas por página de los reportes de flota (E12): más de 100 responde 400.</summary>
    public const int PageSizeMaximo = 100;

    private const string Ultima = """
        WITH ult AS (
          SELECT p.tenant_id, p.id AS placa_id, p.placa, u.*
            FROM impuestos.placas_compania p
            CROSS JOIN LATERAL (
              SELECT i.id AS item_id, i.estado, i.capa_fallo, i.error_codigo, i.error_clase, i.campo_faltante, i.departamento_codigo,
                     i.resultado_status, i.intentos_runt, l.tipo AS lote_tipo, t.disparo,
                     COALESCE(t.iniciado_en, i.creado_en, i.actualizado_en) AS ejecutada_en
                FROM impuestos.liquidacion_items i
                JOIN impuestos.liquidaciones l ON l.id = i.liquidacion_id
                LEFT JOIN impuestos.liquidacion_item_intentos t ON t.item_id = i.id AND t.abierto
               WHERE i.placa_compania_id = p.id AND i.tenant_id = p.tenant_id
               ORDER BY COALESCE(t.iniciado_en, i.creado_en, i.actualizado_en) DESC, i.id DESC
               LIMIT 1) u
           WHERE p.tenant_id = ANY(@empresas)
             AND (@placa IS NULL OR p.placa = @placa)
             AND (@departamento IS NULL OR u.departamento_codigo = @departamento))
        """;

    private const string FiltroFecha = """
        (@desde IS NULL OR (ejecutada_en AT TIME ZONE 'America/Bogota')::date >= @desde)
        AND (@hasta IS NULL OR (ejecutada_en AT TIME ZONE 'America/Bogota')::date <= @hasta)
        """;

    private static readonly Dictionary<TipoReporte, string> Consultas = new()
    {
        [TipoReporte.FlotaRunt] = Ultima + $"""
            SELECT tenant_id, placa, departamento_codigo AS departamento, error_codigo AS problema, campo_faltante AS dato_faltante,
                   intentos_runt, ejecutada_en AS ultima_ejecucion,
                   (SELECT count(*)::int FROM impuestos.liquidacion_item_intentos t JOIN impuestos.liquidacion_items i ON i.id = t.item_id
                     WHERE i.placa_compania_id = ult.placa_id AND t.capa_fallo = 'RUNT' AND t.error_codigo IS NOT DISTINCT FROM ult.error_codigo)
                   + CASE WHEN EXISTS (SELECT 1 FROM impuestos.liquidacion_item_intentos t WHERE t.item_id = ult.item_id AND t.abierto) THEN 0 ELSE 1 END
                   AS ejecuciones_con_problema,
                   count(*) OVER () AS total_filas
              FROM ult WHERE capa_fallo = 'RUNT' AND {FiltroFecha}
             ORDER BY ejecutada_en DESC, placa
             LIMIT @limite OFFSET @salto
            """,
        [TipoReporte.FlotaLiquidaciones] = Ultima + $"""
            SELECT ult.tenant_id, ult.placa,
                   CASE WHEN ult.lote_tipo = 'INDIVIDUAL' OR ult.disparo IN ('EXPRESS', 'LIQUIDAR_AHORA') THEN 'EXPRESS' ELSE 'LOTE' END AS origen,
                   ult.departamento_codigo AS departamento, ult.ejecutada_en AS ultima_ejecucion,
                   CASE WHEN ult.estado = 'EXITOSO' THEN ult.resultado_status WHEN ult.estado IN ('ERROR', 'DATOS_INCOMPLETOS') THEN 'error' ELSE NULL END AS resultado,
                   ult.capa_fallo AS capa, ult.error_codigo AS error,
                   COALESCE(o.abiertas, 0) AS vigencias_abiertas, o.total_adeudado, COALESCE(o.sin_cuantificar, false) AS deuda_sin_cuantificar,
                   o.proxima AS proxima_fecha_limite,
                   (SELECT COALESCE(sum(i.numero_intento), 0)::int FROM impuestos.liquidacion_items i WHERE i.placa_compania_id = ult.placa_id) AS ejecuciones,
                   count(*) OVER () AS total_filas
              FROM ult
              LEFT JOIN LATERAL (
                SELECT count(*) FILTER (WHERE estado = 'ABIERTA')::int AS abiertas,
                       sum(total_ultimo) FILTER (WHERE estado = 'ABIERTA') AS total_adeudado,
                       bool_or(estado = 'NO_LIQUIDABLE') AS sin_cuantificar,
                       min(vencimiento_recibo) FILTER (WHERE estado = 'ABIERTA' AND vencimiento_recibo >= @hoy) AS proxima
                  FROM impuestos.obligaciones_fiscales f WHERE f.placa_compania_id = ult.placa_id AND f.tenant_id = ult.tenant_id) o ON true
             WHERE {FiltroFecha}
             ORDER BY ult.ejecutada_en DESC, ult.placa
             LIMIT @limite OFFSET @salto
            """,
        [TipoReporte.FlotaDatosFaltantes] = Ultima + $"""
            , afectadas AS (
              SELECT * FROM ult WHERE (estado = 'DATOS_INCOMPLETOS' OR error_clase = 'CORREGIR_DATOS') AND {FiltroFecha})
            , filas AS (
              SELECT 1 AS orden, a.tenant_id, 'PLACA' AS bloque, a.placa, a.departamento_codigo AS departamento, a.campo_faltante AS dato_faltante,
                     a.capa_fallo AS capa,
                     COALESCE((SELECT min(t.iniciado_en) FROM impuestos.liquidacion_item_intentos t JOIN impuestos.liquidacion_items i ON i.id = t.item_id
                                WHERE i.placa_compania_id = a.placa_id AND t.campo_faltante IS NOT DISTINCT FROM a.campo_faltante), a.ejecutada_en) AS desde,
                     CASE WHEN a.capa_fallo = 'RUNT' THEN 'ACTUALIZAR_RUNT' ELSE 'CORREGIR_DATOS' END AS accion_sugerida,
                     NULL::boolean AS tiene_contacto, NULL::int AS placas_afectadas
                FROM afectadas a
              UNION ALL
              SELECT 2, d.tenant_id, 'DEPARTAMENTO', NULL, d.departamento_codigo, NULL, NULL, NULL, NULL,
                     EXISTS (SELECT 1 FROM impuestos.contactos_liquidacion c WHERE c.tenant_id = d.tenant_id AND c.aplica_todos)
                       OR EXISTS (SELECT 1 FROM impuestos.contactos_liquidacion_departamentos cd
                                   WHERE cd.tenant_id = d.tenant_id AND cd.departamento_codigo = d.departamento_codigo),
                     (SELECT count(*)::int FROM afectadas a WHERE a.tenant_id = d.tenant_id AND a.departamento_codigo = d.departamento_codigo)
                FROM (SELECT DISTINCT tenant_id, departamento_codigo FROM ult WHERE departamento_codigo IS NOT NULL) d)
            SELECT tenant_id, bloque, placa, departamento, dato_faltante, capa, desde, accion_sugerida, tiene_contacto, placas_afectadas,
                   count(*) OVER () AS total_filas
              FROM filas
             ORDER BY orden, departamento, placa
             LIMIT @limite OFFSET @salto
            """,
        [TipoReporte.FlotaContacto] = """
            SELECT p.tenant_id, p.placa, i.departamento_codigo AS departamento, t.iniciado_en AS fecha, t.origen_direccion AS direccion,
                   t.origen_correo AS correo, t.origen_telefono AS telefono, t.contacto_nombre AS contacto, count(*) OVER () AS total_filas
              FROM impuestos.liquidacion_item_intentos t
              JOIN impuestos.liquidacion_items i ON i.id = t.item_id
              JOIN impuestos.placas_compania p ON p.id = i.placa_compania_id
             WHERE t.tenant_id = ANY(@empresas)
               AND (t.origen_direccion IS NOT NULL OR t.origen_correo IS NOT NULL OR t.origen_telefono IS NOT NULL)
               AND (@placa IS NULL OR p.placa = @placa)
               AND (@departamento IS NULL OR i.departamento_codigo = @departamento)
               AND (@desde IS NULL OR (t.iniciado_en AT TIME ZONE 'America/Bogota')::date >= @desde)
               AND (@hasta IS NULL OR (t.iniciado_en AT TIME ZONE 'America/Bogota')::date <= @hasta)
             ORDER BY t.iniciado_en DESC, p.placa
             LIMIT @limite OFFSET @salto
            """,
        [TipoReporte.FlotaPagos] = """
            SELECT f.tenant_id, f.id AS obligacion_id, p.placa, f.vigencia, f.departamento_codigo AS departamento, f.estado,
                   CASE WHEN f.estado <> 'ABIERTA' THEN NULL
                        WHEN f.vencimiento_recibo IS NULL THEN 'SIN_FECHA_LIMITE'
                        WHEN f.vencimiento_recibo < @hoy THEN 'VENCIDA'
                        WHEN f.vencimiento_recibo - @hoy <= COALESCE(c.ventana_recibo_por_vencer_dias, 15) THEN 'POR_VENCER'
                        ELSE 'CON_RECIBO_VIGENTE' END AS situacion,
                   f.total_inicial AS liquidado_inicial, f.total_ultimo AS ultimo_total, f.descuento_ultimo AS descuento_informado,
                   f.valor_pagado AS pagado, f.pago_fuente AS fuente_pago, f.fecha_pago,
                   CASE WHEN f.pago_fuente = 'INFERIDO' THEN (f.ultima_observacion_deuda AT TIME ZONE 'America/Bogota')::date END AS fecha_pago_desde,
                   f.cierre_regla AS regla_cierre, count(*) OVER () AS total_filas
              FROM impuestos.obligaciones_fiscales f
              JOIN impuestos.placas_compania p ON p.id = f.placa_compania_id
              LEFT JOIN impuestos.configuracion_empresa c ON c.tenant_id = f.tenant_id
             WHERE f.tenant_id = ANY(@empresas)
               AND (@placa IS NULL OR p.placa = @placa)
               AND (@departamento IS NULL OR f.departamento_codigo = @departamento)
               AND (@desde IS NULL OR (f.actualizado_en AT TIME ZONE 'America/Bogota')::date >= @desde)
               AND (@hasta IS NULL OR (f.actualizado_en AT TIME ZONE 'America/Bogota')::date <= @hasta)
             ORDER BY p.placa, f.vigencia DESC
             LIMIT @limite OFFSET @salto
            """,
        [TipoReporte.FlotaReprocesos] = """
            WITH todas AS (
              SELECT p.tenant_id, p.placa, i.departamento_codigo, t.iniciado_en, t.terminado_en, t.disparo, t.iniciado_por, t.estado,
                     t.resultado_status, t.capa_fallo, t.error_codigo,
                     lag(t.estado) OVER (PARTITION BY p.id ORDER BY t.iniciado_en, t.numero) AS estado_anterior
                FROM impuestos.liquidacion_item_intentos t
                JOIN impuestos.liquidacion_items i ON i.id = t.item_id
                JOIN impuestos.placas_compania p ON p.id = i.placa_compania_id
               WHERE t.tenant_id = ANY(@empresas) AND (@placa IS NULL OR p.placa = @placa))
            SELECT tenant_id, placa, iniciado_en AS fecha, disparo, iniciado_por AS usuario, estado_anterior,
                   CASE WHEN estado = 'EXITOSO' THEN resultado_status ELSE estado END AS resultado, capa_fallo AS capa, error_codigo AS error,
                   CASE WHEN terminado_en IS NULL THEN NULL ELSE GREATEST(0, EXTRACT(EPOCH FROM terminado_en - iniciado_en))::int END AS duracion_segundos,
                   count(*) OVER () AS total_filas
              FROM todas
             WHERE disparo IN ('REPROCESO', 'LIQUIDAR_AHORA')
               AND (@departamento IS NULL OR departamento_codigo = @departamento)
               AND (@desde IS NULL OR (iniciado_en AT TIME ZONE 'America/Bogota')::date >= @desde)
               AND (@hasta IS NULL OR (iniciado_en AT TIME ZONE 'America/Bogota')::date <= @hasta)
             ORDER BY iniciado_en DESC, placa
             LIMIT @limite OFFSET @salto
            """,
    };

    public static bool Es(TipoReporte tipo) => Consultas.ContainsKey(tipo);

    /// <summary>Lee una página (o todo, con <paramref name="paginar"/> en false, para exportar) y el total con los mismos filtros.</summary>
    public static async Task<(int Total, List<Dictionary<string, object?>> Filas)> LeerAsync(
        ImpuestosDb db, AlcanceLectura alcance, DefinicionReporte definicion, FiltroReporte filtro, bool conFechas, DateOnly hoy, bool paginar,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(alcance);
        ArgumentNullException.ThrowIfNull(definicion);
        ArgumentNullException.ThrowIfNull(filtro);
        var filas = new List<Dictionary<string, object?>>();
        var total = 0;
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = Consultas[definicion.Tipo];
            Parametro(cmd, "empresas", NpgsqlDbType.Array | NpgsqlDbType.Uuid, alcance.Empresas.ToArray());
            Parametro(cmd, "placa", NpgsqlDbType.Text, filtro.Placa);
            Parametro(cmd, "departamento", NpgsqlDbType.Text, filtro.Departamento);
            Parametro(cmd, "desde", NpgsqlDbType.Date, conFechas ? filtro.Rango.Desde : null);
            Parametro(cmd, "hasta", NpgsqlDbType.Date, conFechas ? filtro.Rango.Hasta : null);
            Parametro(cmd, "hoy", NpgsqlDbType.Date, hoy);
            Parametro(cmd, "limite", NpgsqlDbType.Integer, paginar ? filtro.PageSize : int.MaxValue);
            Parametro(cmd, "salto", NpgsqlDbType.Integer, paginar ? (filtro.Page - 1) * filtro.PageSize : 0);
            await using var lector = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await lector.ReadAsync(ct).ConfigureAwait(false))
            {
                var fila = new Dictionary<string, object?>(StringComparer.Ordinal);
                Guid? tenant = null;
                for (var i = 0; i < lector.FieldCount; i++)
                {
                    var nombre = lector.GetName(i);
                    var valor = lector.IsDBNull(i) ? null : lector.GetValue(i);
                    if (nombre == "tenant_id")
                        tenant = (Guid?)valor;
                    else if (nombre == "total_filas")
                        total = Convert.ToInt32(valor, System.Globalization.CultureInfo.InvariantCulture);
                    else
                        fila[Camel(nombre)] = valor switch
                        {
                            DateTime d when d.TimeOfDay == TimeSpan.Zero && d.Kind != DateTimeKind.Utc => DateOnly.FromDateTime(d).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                            DateOnly d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                            DateTime d => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)),
                            _ => valor,
                        };
                }

                if (alcance.Global && tenant is { } t)
                    fila["empresa"] = alcance.Referencia(t);
                filas.Add(fila);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        if (filas.Count == 0 && paginar && filtro.Page > 1)
            total = (await LeerAsync(db, alcance, definicion, filtro with { Page = 1, PageSize = 1 }, conFechas, hoy, paginar: true, ct).ConfigureAwait(false)).Total;
        return (total, filas);
    }

    private static string Camel(string snake)
    {
        var partes = snake.Split('_');
        return partes[0] + string.Concat(partes.Skip(1).Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));
    }

    private static void Parametro(DbCommand cmd, string nombre, NpgsqlDbType tipo, object? valor) =>
        cmd.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });
}

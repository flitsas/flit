using System.Data.Common;
using System.Globalization;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Flit.Impuestos.Api.Modulos.Alertas;

/// <summary>Una alerta agrupada (esquema <c>PaginaAlertas.items</c>).</summary>
public sealed record AlertaDto(
    string Tipo, string? Codigo, string Texto, int Conteo, decimal? Monto, DepartamentoDto? Departamento, int? DiasMinimos, IReadOnlyList<string> Placas, string? Frase = null);

public sealed record PaginaAlertasDto(IReadOnlyList<AlertaDto> Items, int Total, int Page, int PageSize);

/// <summary>
/// Alertas operativas de la compañía (HU #14959 G4; 8a–8c): errores recientes (solo placas cuya ÚLTIMA ejecución sigue en el código,
/// dentro de la ventana de horas de la compañía, 24 por defecto), reprocesos detenidos (última ejecución en vuelo más vieja que el umbral,
/// 15 min por defecto) y recibos por vencer (obligaciones ABIERTAS con fecha límite dentro de la ventana D5; sin <c>dueDate</c> no
/// entran). Agrupadas por código o departamento, sin corte en 50 (hasta 5.000 placas por alerta).
/// </summary>
/// <example>
/// <code>
/// var alertas = await ServicioAlertas.CalcularAsync(db, empresa, ahora, ct);
/// </code>
/// </example>
public static class ServicioAlertas
{
    public const string ErrorReciente = "ERROR_RECIENTE";
    public const string ReprocesoDetenido = "REPROCESO_DETENIDO";
    public const string ReciboPorVencer = "RECIBO_POR_VENCER";
    public const string RachaFallas = "RACHA_FALLAS";
    public const int MaximoPlacas = 5000;

    private const string Ultima = """
        WITH cfg AS (
          SELECT COALESCE(max(alertas_ventana_horas), 24) AS horas, COALESCE(max(alertas_umbral_reproceso_minutos), 15) AS minutos,
                 COALESCE(max(ventana_recibo_por_vencer_dias), 15) AS dias
            FROM impuestos.configuracion_empresa WHERE tenant_id = @t),
        ult AS (
          SELECT p.placa, u.*
            FROM impuestos.placas_compania p
            CROSS JOIN LATERAL (
              SELECT i.estado, i.error_codigo, i.actualizado_en
                FROM impuestos.liquidacion_items i
                LEFT JOIN impuestos.liquidacion_item_intentos t ON t.item_id = i.id AND t.abierto
               WHERE i.placa_compania_id = p.id AND i.tenant_id = p.tenant_id
               ORDER BY COALESCE(t.iniciado_en, i.creado_en, i.actualizado_en) DESC, i.id DESC
               LIMIT 1) u
           WHERE p.tenant_id = @t)
        """;

    private const string SqlErrores = Ultima + """
        SELECT error_codigo, count(*)::int, (array_agg(placa ORDER BY placa))[1:5000], (SELECT horas FROM cfg), NULL::numeric, NULL::text, NULL::int
          FROM ult
         WHERE estado = 'ERROR' AND error_codigo IS NOT NULL AND actualizado_en >= @ahora - make_interval(hours => (SELECT horas FROM cfg))
         GROUP BY error_codigo ORDER BY count(*) DESC, error_codigo
        """;

    private const string SqlDetenidos = Ultima + """
        SELECT NULL::text, count(*)::int, (array_agg(placa ORDER BY placa))[1:5000], (SELECT minutos FROM cfg), NULL::numeric, NULL::text, NULL::int
          FROM ult
         WHERE estado IN ('CONSULTANDO_RUNT', 'ENVIANDO', 'ENVIADO', 'REINTENTO_PROGRAMADO')
           AND actualizado_en < @ahora - make_interval(mins => (SELECT minutos FROM cfg))
        HAVING count(*) > 0
        """;

    private const string SqlRecibos = """
        WITH cfg AS (SELECT COALESCE(max(ventana_recibo_por_vencer_dias), 15) AS dias FROM impuestos.configuracion_empresa WHERE tenant_id = @t)
        SELECT NULL::text, count(DISTINCT p.id)::int, (array_agg(DISTINCT p.placa))[1:5000], (SELECT dias FROM cfg), sum(f.total_ultimo),
               f.departamento_codigo, min(f.vencimiento_recibo - @hoy)::int
          FROM impuestos.obligaciones_fiscales f
          JOIN impuestos.placas_compania p ON p.id = f.placa_compania_id
         WHERE f.tenant_id = @t AND f.estado = 'ABIERTA' AND f.vencimiento_recibo IS NOT NULL
           AND f.vencimiento_recibo >= @hoy AND f.vencimiento_recibo - @hoy <= (SELECT dias FROM cfg)
         GROUP BY f.departamento_codigo ORDER BY min(f.vencimiento_recibo), f.departamento_codigo
        """;

    public static async Task<List<AlertaDto>> CalcularAsync(ImpuestosDb db, Guid empresa, DateTimeOffset ahora, CancellationToken ct, string? tipo = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        var hoy = RangoDias.DiaDe(ahora);
        var nombres = (await db.Set<FuenteApi>().AsNoTracking().Select(f => new { f.DepartamentoCodigo, f.Nombre }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(f => f.DepartamentoCodigo).ToDictionary(g => g.Key, g => g.First().Nombre, StringComparer.Ordinal);
        var alertas = new List<AlertaDto>();
        if (tipo is null or ErrorReciente)
        {
            foreach (var g in await LeerAsync(db, SqlErrores, empresa, ahora, hoy, ct).ConfigureAwait(false))
                alertas.Add(new(ErrorReciente, g.Codigo, Invariante($"{g.Conteo} placas con el error {g.Codigo} en las últimas {g.Parametro} h"), g.Conteo, null, null, null, g.Placas));
        }

        if (tipo is null or ReprocesoDetenido)
        {
            foreach (var g in await LeerAsync(db, SqlDetenidos, empresa, ahora, hoy, ct).ConfigureAwait(false))
                alertas.Add(new(ReprocesoDetenido, null, Invariante($"{g.Conteo} placas en proceso hace más de {g.Parametro} min"), g.Conteo, null, null, null, g.Placas));
        }

        if (tipo is null or ReciboPorVencer)
        {
            foreach (var g in await LeerAsync(db, SqlRecibos, empresa, ahora, hoy, ct).ConfigureAwait(false))
            {
                var depto = g.Departamento is { } d ? new DepartamentoDto(d, nombres.GetValueOrDefault(d, d), true) : null;
                alertas.Add(new(ReciboPorVencer, g.Departamento, TextoRecibos(g.Conteo, g.Monto, depto?.Nombre), g.Conteo, g.Monto, depto, g.Dias, g.Placas));
            }
        }

        if (tipo is null or RachaFallas)
        {
            var rachas = await db.Set<RachaDepartamento>().AsNoTracking()
                .Where(r => r.TenantId == empresa && r.Avisada && r.Conteo >= 5)
                .OrderBy(r => r.DepartamentoCodigo)
                .ToListAsync(ct).ConfigureAwait(false);
            foreach (var r in rachas)
            {
                var nombre = string.IsNullOrWhiteSpace(r.DepartamentoNombre) ? r.DepartamentoCodigo : r.DepartamentoNombre;
                alertas.Add(new(RachaFallas, r.DepartamentoCodigo, $"{nombre} sumó cinco fallas seguidas", r.Placas.Length, null,
                    new DepartamentoDto(r.DepartamentoCodigo, nombre, true), null, r.Placas, r.Frase));
            }
        }

        return alertas;
    }

    /// <summary>«12 placas con recibo por vencer · $14,2 M» (con « en Antioquia» si hay departamento).</summary>
    public static string TextoRecibos(int placas, decimal? monto, string? departamento) =>
        Invariante($"{placas} placas con recibo por vencer") + (departamento is null ? string.Empty : $" en {departamento}")
        + (monto is { } m ? " · " + MontoCorto(m) : string.Empty);

    /// <summary>Monto en pesos corto (es-CO): <c>$14,2 M</c> desde un millón; si no, <c>$850.000</c>.</summary>
    public static string MontoCorto(decimal monto)
    {
        // El servicio corre con globalización invariante: separadores de es-CO a mano (coma decimal, punto de miles).
        return monto >= 1_000_000m
            ? "$" + Math.Round(monto / 1_000_000m, 1).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " M"
            : "$" + Math.Round(monto, 0).ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');
    }

    private sealed record Grupo(string? Codigo, int Conteo, IReadOnlyList<string> Placas, int Parametro, decimal? Monto, string? Departamento, int? Dias);

    private static async Task<List<Grupo>> LeerAsync(ImpuestosDb db, string sql, Guid empresa, DateTimeOffset ahora, DateOnly hoy, CancellationToken ct)
    {
        var grupos = new List<Grupo>();
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = sql;
            Parametro(cmd, "t", NpgsqlDbType.Uuid, empresa);
            Parametro(cmd, "ahora", NpgsqlDbType.TimestampTz, ahora.UtcDateTime);
            Parametro(cmd, "hoy", NpgsqlDbType.Date, hoy);
            await using var l = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await l.ReadAsync(ct).ConfigureAwait(false))
            {
                grupos.Add(new Grupo(
                    l.IsDBNull(0) ? null : l.GetString(0), l.GetInt32(1), l.GetFieldValue<string[]>(2), l.GetInt32(3),
                    l.IsDBNull(4) ? null : l.GetDecimal(4), l.IsDBNull(5) ? null : l.GetString(5), l.IsDBNull(6) ? null : l.GetInt32(6)));
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        return grupos;
    }

    private static string Invariante(FormattableString texto) => texto.ToString(CultureInfo.InvariantCulture);

    private static void Parametro(DbCommand cmd, string nombre, NpgsqlDbType tipo, object valor) =>
        cmd.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor });
}

using System.Data.Common;
using System.Globalization;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Estadisticas;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Flota;
using Flit.Impuestos.Domain.Libro;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>Filtros comunes de las vistas gerenciales (F11): vigencia, departamento, servicio, energía y antigüedad.</summary>
public sealed record FiltrosGerenciales(int Anio, string? Departamento, string? Servicio, string? Energia, string? Antiguedad);

/// <summary>Una obligación del alcance con los atributos de su placa (lectura gerencial, sin PII).</summary>
internal sealed record FilaGerencial(
    Guid Id, Guid TenantId, string Placa, Guid PlacaId, int Vigencia, string? Departamento, string Estado, decimal? TotalInicial, decimal? TotalUltimo,
    decimal? Descuento, decimal? Sancion, decimal? Intereses, decimal? ValorPagado, string? Fuente, DateOnly? FechaPago, DateTimeOffset PrimeraObservacion,
    DateTimeOffset UltimaObservacionDeuda, DateTimeOffset? CierreEn, string? Regla, DateOnly? Vencimiento, int Ventana, Guid AperturaItemId, Guid? CierreItemId)
{
    public ObligacionFiscal Obligacion() => new()
    {
        Estado = Estado, TotalInicial = TotalInicial, TotalUltimo = TotalUltimo, DescuentoUltimo = Descuento, SancionUltima = Sancion,
        InteresesUltimos = Intereses, ValorPagado = ValorPagado, PagoFuente = Fuente,
    };
}

/// <summary>Una placa del alcance con sus atributos de flota.</summary>
internal sealed record PlacaGerencial(Guid Id, Guid TenantId, string? Departamento, string? Servicio, string? Energia, int? ModeloAnio, decimal? Avaluo, string Placa = "");

/// <summary>
/// Lecturas de las vistas gerenciales (HU #14959 F1, F3, F4, F5; plan D.3–D.6): SQL sobre <c>obligaciones_fiscales</c> y
/// <c>placas_compania</c> con <c>tenant_id = ANY(@empresas)</c> (vista global del Super Admin, auditada por
/// <see cref="FiltroEstadisticas"/>, o toda la compañía del admin, D11) y agregación en memoria de las filas de la vigencia. Montos
/// null no suman y se cuentan aparte (CONTRATO §9.2); sin porcentaje, tramo ni ahorro perdido (D3=c).
/// </summary>
/// <example>
/// <code>
/// var filas = await ServicioGerencial.ObligacionesAsync(db, alcance, filtros, placa: null, estado: null, ct);
/// </code>
/// </example>
internal static class ServicioGerencial
{
    public const string ExentoSinObligacion = "EXENTO_SIN_OBLIGACION";

    private const string FiltroPlaca = """
          AND (@servicio IS NULL OR p.servicio = @servicio)
          AND (@energia IS NULL OR p.energia = @energia)
          AND (@modeloDesde IS NULL OR p.modelo_anio BETWEEN @modeloDesde AND @modeloHasta)
        """;

    public static async Task<List<FilaGerencial>> ObligacionesAsync(
        ImpuestosDb db, AlcanceLectura alcance, FiltrosGerenciales f, string? placa, string? estado, CancellationToken ct)
    {
        var sql = $"""
            SELECT f.id, f.tenant_id, p.placa, p.id, f.vigencia, f.departamento_codigo, f.estado, f.total_inicial, f.total_ultimo, f.descuento_ultimo,
                   f.sancion_ultima, f.intereses_ultimos, f.valor_pagado, f.pago_fuente, f.fecha_pago, f.primera_observacion, f.ultima_observacion_deuda,
                   f.cierre_detectado_en, f.cierre_regla, f.vencimiento_recibo, COALESCE(c.ventana_recibo_por_vencer_dias, 15),
                   COALESCE((SELECT t.item_id FROM impuestos.liquidacion_item_intentos t WHERE t.id = f.primer_intento_id), f.primer_intento_id),
                   CASE WHEN f.cierre_intento_id IS NULL THEN NULL
                        ELSE COALESCE((SELECT t.item_id FROM impuestos.liquidacion_item_intentos t WHERE t.id = f.cierre_intento_id), f.cierre_intento_id) END
              FROM impuestos.obligaciones_fiscales f
              JOIN impuestos.placas_compania p ON p.id = f.placa_compania_id
              LEFT JOIN impuestos.configuracion_empresa c ON c.tenant_id = f.tenant_id
             WHERE f.tenant_id = ANY(@empresas) AND f.vigencia = @anio
               AND (@departamento IS NULL OR f.departamento_codigo = @departamento)
               AND (@placa IS NULL OR p.placa LIKE @placa || '%')
               AND (@estado IS NULL OR f.estado = @estado)
               {FiltroPlaca}
             ORDER BY p.placa, f.vigencia DESC
            """;
        return await LeerAsync(db, sql, alcance, f, placa, estado, l => new FilaGerencial(
            l.GetGuid(0), l.GetGuid(1), l.GetString(2), l.GetGuid(3), l.GetInt32(4), Texto(l, 5), l.GetString(6), Dec(l, 7), Dec(l, 8), Dec(l, 9),
            Dec(l, 10), Dec(l, 11), Dec(l, 12), Texto(l, 13), l.IsDBNull(14) ? null : l.GetFieldValue<DateOnly>(14), l.GetFieldValue<DateTimeOffset>(15),
            l.GetFieldValue<DateTimeOffset>(16), l.IsDBNull(17) ? null : l.GetFieldValue<DateTimeOffset>(17), Texto(l, 18),
            l.IsDBNull(19) ? null : l.GetFieldValue<DateOnly>(19), l.GetInt32(20), l.GetGuid(21), l.IsDBNull(22) ? null : l.GetGuid(22)), ct).ConfigureAwait(false);
    }

    public static async Task<List<PlacaGerencial>> PlacasAsync(ImpuestosDb db, AlcanceLectura alcance, FiltrosGerenciales f, CancellationToken ct)
    {
        var sql = $"""
            SELECT p.id, p.tenant_id, p.departamento_matricula, p.servicio, p.energia, p.modelo_anio, p.avaluo_ultimo, p.placa
              FROM impuestos.placas_compania p
             WHERE p.tenant_id = ANY(@empresas) AND p.activa
               AND (@departamento IS NULL OR p.departamento_matricula = @departamento)
               AND @placa IS NULL AND @estado IS NULL AND @anio IS NOT NULL
               {FiltroPlaca}
            """;
        return await LeerAsync(db, sql, alcance, f, null, null, l => new PlacaGerencial(
            l.GetGuid(0), l.GetGuid(1), Texto(l, 2), Texto(l, 3), Texto(l, 4), l.IsDBNull(5) ? null : l.GetInt32(5), Dec(l, 6), l.GetString(7)), ct).ConfigureAwait(false);
    }

    /// <summary>Σ de los presupuestos del año en el alcance; null si ninguna compañía lo definió.</summary>
    public static async Task<decimal?> PresupuestoAsync(ImpuestosDb db, AlcanceLectura alcance, int anio, CancellationToken ct)
    {
        var montos = await LeerAsync(db, "SELECT monto FROM impuestos.presupuestos_anuales WHERE tenant_id = ANY(@empresas) AND anio = @anio",
            alcance, new FiltrosGerenciales(anio, null, null, null, null), null, null, l => l.GetDecimal(0), ct).ConfigureAwait(false);
        return montos.Count == 0 ? null : montos.Sum();
    }

    public static async Task<Dictionary<string, string>> NombresDepartamentosAsync(ImpuestosDb db, CancellationToken ct) =>
        (await db.Set<FuenteApi>().AsNoTracking().Select(f => new { f.DepartamentoCodigo, f.Nombre }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(f => f.DepartamentoCodigo).ToDictionary(g => g.Key, g => g.First().Nombre, StringComparer.Ordinal);

    /// <summary>% informado o registrado, % inferido (por número de vigencias pagadas) y vigencias sin dato del monto.</summary>
    public static MezclaFuentesDto Mezcla(IReadOnlyCollection<FilaGerencial> pagadas, int sinDato)
    {
        var conFuente = pagadas.Count(p => p.Fuente is not null);
        if (conFuente == 0)
            return new MezclaFuentesDto(0m, 0m, sinDato);
        var informadas = pagadas.Count(p => FuentesPago.EsInformadaORegistrada(p.Fuente));
        var pct = Math.Round(100m * informadas / conFuente, 1);
        return new MezclaFuentesDto(pct, 100m - pct, sinDato);
    }

    public static bool EnVentana(FilaGerencial f, DateOnly hoy) =>
        f.Estado == EstadosObligacion.Abierta && f.Vencimiento is { } v && v >= hoy && v.DayNumber - hoy.DayNumber <= f.Ventana;

    private static async Task<List<T>> LeerAsync<T>(
        ImpuestosDb db, string sql, AlcanceLectura alcance, FiltrosGerenciales f, string? placa, string? estado, Func<DbDataReader, T> leer, CancellationToken ct)
    {
        var rango = AtributosVehiculo.AniosDeRango(f.Antiguedad, f.Anio);
        var filas = new List<T>();
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = sql;
            Parametro(cmd, "empresas", NpgsqlDbType.Array | NpgsqlDbType.Uuid, alcance.Empresas.ToArray());
            Parametro(cmd, "anio", NpgsqlDbType.Integer, f.Anio);
            Parametro(cmd, "departamento", NpgsqlDbType.Text, f.Departamento);
            Parametro(cmd, "servicio", NpgsqlDbType.Text, f.Servicio);
            Parametro(cmd, "energia", NpgsqlDbType.Text, f.Energia);
            Parametro(cmd, "modeloDesde", NpgsqlDbType.Integer, rango?.Desde);
            Parametro(cmd, "modeloHasta", NpgsqlDbType.Integer, rango?.Hasta);
            Parametro(cmd, "placa", NpgsqlDbType.Text, placa);
            Parametro(cmd, "estado", NpgsqlDbType.Text, estado);
            await using var lector = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await lector.ReadAsync(ct).ConfigureAwait(false))
                filas.Add(leer(lector));
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        return filas;
    }

    private static string? Texto(DbDataReader l, int i) => l.IsDBNull(i) ? null : l.GetString(i);

    private static decimal? Dec(DbDataReader l, int i) => l.IsDBNull(i) ? null : l.GetDecimal(i);

    private static void Parametro(DbCommand cmd, string nombre, NpgsqlDbType tipo, object? valor) =>
        cmd.Parameters.Add(new NpgsqlParameter(nombre, tipo) { Value = valor ?? DBNull.Value });

    internal static string Mes(DateOnly fecha) => fecha.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    internal static ReferenciaDto? Empresa(AlcanceLectura alcance, Guid tenant) => alcance.Referencia(tenant);

    internal static DepartamentoDto? Departamento(string? codigo, IReadOnlyDictionary<string, string> nombres) =>
        codigo is null ? null : new DepartamentoDto(codigo, nombres.GetValueOrDefault(codigo, codigo), true);
}

public sealed record MezclaFuentesDto(decimal PorcentajeInformadoORegistrado, decimal PorcentajeInferido, int VigenciasSinDato);

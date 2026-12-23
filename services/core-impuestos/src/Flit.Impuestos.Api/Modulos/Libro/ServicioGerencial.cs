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
public sealed record FiltrosGerenciales(int Anio, string? Departamento, string? Servicio, string? Energia, string? Antiguedad)
{
    /// <summary>true con algún filtro de flota (el presupuesto se prorratea, G-2).</summary>
    public bool ConFiltros => Departamento is not null || Servicio is not null || Energia is not null || Antiguedad is not null;
}

/// <summary>Una obligación del alcance con los atributos de su placa (lectura gerencial, sin PII).</summary>
internal sealed record FilaGerencial
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public string Placa { get; init; } = string.Empty;
    public Guid PlacaId { get; init; }
    public int Vigencia { get; init; }
    public string? Departamento { get; init; }
    public string Estado { get; init; } = EstadosObligacion.Abierta;
    public decimal? ImpuestoPleno { get; init; }
    public decimal? TotalInicial { get; init; }
    public decimal? TotalUltimo { get; init; }
    public decimal? Descuento { get; init; }
    public decimal? Sancion { get; init; }
    public decimal? Intereses { get; init; }
    public decimal? ValorPagado { get; init; }
    public string? Fuente { get; init; }
    public DateOnly? FechaPago { get; init; }
    public DateTimeOffset PrimeraObservacion { get; init; }
    public DateTimeOffset UltimaObservacionDeuda { get; init; }
    public DateTimeOffset? CierreEn { get; init; }
    public string? Regla { get; init; }
    public DateOnly? Vencimiento { get; init; }
    public int Ventana { get; init; } = ConfiguracionEmpresa.VentanaPorDefecto;
    public Guid AperturaItemId { get; init; }
    public Guid? CierreItemId { get; init; }
    public string? Servicio { get; init; }
    public string? Energia { get; init; }
    public int? ModeloAnio { get; init; }
    public decimal? Avaluo { get; init; }

    /// <summary>Sanción + intereses; null si falta alguno (null no es 0).</summary>
    public decimal? Mora => Sancion is { } s && Intereses is { } i ? s + i : null;

    /// <summary>Instante de la última observación que tocó la obligación (fecha de corte).</summary>
    public DateTimeOffset Corte => CierreEn is { } c && c > UltimaObservacionDeuda ? c : UltimaObservacionDeuda;

    public ObligacionFiscal Obligacion() => new()
    {
        Estado = Estado, TotalInicial = TotalInicial, TotalUltimo = TotalUltimo, DescuentoUltimo = Descuento, SancionUltima = Sancion,
        InteresesUltimos = Intereses, ValorPagado = ValorPagado, PagoFuente = Fuente, ImpuestoPleno = ImpuestoPleno,
    };
}

/// <summary>Una placa activa del alcance con sus atributos de flota y la última ejecución exitosa proyectada al libro.</summary>
internal sealed record PlacaGerencial
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public string Placa { get; init; } = string.Empty;
    public string? Departamento { get; init; }
    public string? Servicio { get; init; }
    public string? Energia { get; init; }
    public string? Clase { get; init; }
    public int? ModeloAnio { get; init; }
    public DateOnly? FechaMatricula { get; init; }
    public decimal? Avaluo { get; init; }

    /// <summary><c>libro_observado_en</c>: la última ejecución exitosa (succeeded o partial con resultado) proyectada al libro; null si nunca.</summary>
    public DateTimeOffset? ObservadoEn { get; init; }

    public bool Liquidada => ObservadoEn is not null;
}

/// <summary>Presupuestos del año por compañía y placas activas (sin filtros) de cada compañía del alcance, para el prorrateo de G-2.</summary>
internal sealed record PresupuestosGerenciales(IReadOnlyDictionary<Guid, decimal> PorEmpresa, IReadOnlyDictionary<Guid, int> PlacasActivas);

/// <summary>
/// Lecturas de las vistas gerenciales (HU #14959 F1, F3, F4, F5; plan D.3–D.6 y plan de revisión 2026-12-11): SQL sobre
/// <c>obligaciones_fiscales</c> y <c>placas_compania</c> con <c>tenant_id = ANY(@empresas)</c> (vista global del Super Admin, auditada
/// por <see cref="FiltroEstadisticas"/>, o toda la compañía del admin, D11) y agregación en memoria de las filas de la vigencia. Montos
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
                        ELSE COALESCE((SELECT t.item_id FROM impuestos.liquidacion_item_intentos t WHERE t.id = f.cierre_intento_id), f.cierre_intento_id) END,
                   f.impuesto_pleno, p.servicio, p.energia, p.modelo_anio, COALESCE(p.avaluo_ultimo, f.avaluo)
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
        return await LeerAsync(db, sql, alcance, f, placa, estado, l => new FilaGerencial
        {
            Id = l.GetGuid(0), TenantId = l.GetGuid(1), Placa = l.GetString(2), PlacaId = l.GetGuid(3), Vigencia = l.GetInt32(4), Departamento = Texto(l, 5),
            Estado = l.GetString(6), TotalInicial = Dec(l, 7), TotalUltimo = Dec(l, 8), Descuento = Dec(l, 9), Sancion = Dec(l, 10), Intereses = Dec(l, 11),
            ValorPagado = Dec(l, 12), Fuente = Texto(l, 13), FechaPago = l.IsDBNull(14) ? null : l.GetFieldValue<DateOnly>(14),
            PrimeraObservacion = l.GetFieldValue<DateTimeOffset>(15), UltimaObservacionDeuda = l.GetFieldValue<DateTimeOffset>(16),
            CierreEn = l.IsDBNull(17) ? null : l.GetFieldValue<DateTimeOffset>(17), Regla = Texto(l, 18),
            Vencimiento = l.IsDBNull(19) ? null : l.GetFieldValue<DateOnly>(19), Ventana = l.GetInt32(20), AperturaItemId = l.GetGuid(21),
            CierreItemId = l.IsDBNull(22) ? null : l.GetGuid(22), ImpuestoPleno = Dec(l, 23), Servicio = Texto(l, 24), Energia = Texto(l, 25),
            ModeloAnio = l.IsDBNull(26) ? null : l.GetInt32(26), Avaluo = Dec(l, 27),
        }, ct).ConfigureAwait(false);
    }

    public static async Task<List<PlacaGerencial>> PlacasAsync(ImpuestosDb db, AlcanceLectura alcance, FiltrosGerenciales f, CancellationToken ct)
    {
        var sql = $"""
            SELECT p.id, p.tenant_id, p.departamento_matricula, p.servicio, p.energia, p.modelo_anio, p.avaluo_ultimo, p.placa, p.clase,
                   p.fecha_matricula, p.libro_observado_en
              FROM impuestos.placas_compania p
             WHERE p.tenant_id = ANY(@empresas) AND p.activa
               AND (@departamento IS NULL OR p.departamento_matricula = @departamento)
               AND @placa IS NULL AND @estado IS NULL AND @anio IS NOT NULL
               {FiltroPlaca}
            """;
        return await LeerAsync(db, sql, alcance, f, null, null, l => new PlacaGerencial
        {
            Id = l.GetGuid(0), TenantId = l.GetGuid(1), Departamento = Texto(l, 2), Servicio = Texto(l, 3), Energia = Texto(l, 4),
            ModeloAnio = l.IsDBNull(5) ? null : l.GetInt32(5), Avaluo = Dec(l, 6), Placa = l.GetString(7), Clase = Texto(l, 8),
            FechaMatricula = l.IsDBNull(9) ? null : l.GetFieldValue<DateOnly>(9), ObservadoEn = l.IsDBNull(10) ? null : l.GetFieldValue<DateTimeOffset>(10),
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Presupuestos del año por compañía y placas activas sin filtros de cada compañía del alcance (G-2).</summary>
    public static async Task<PresupuestosGerenciales> PresupuestosAsync(ImpuestosDb db, AlcanceLectura alcance, int anio, CancellationToken ct)
    {
        var sinFiltros = new FiltrosGerenciales(anio, null, null, null, null);
        var montos = await LeerAsync(db, "SELECT tenant_id, monto FROM impuestos.presupuestos_anuales WHERE tenant_id = ANY(@empresas) AND anio = @anio",
            alcance, sinFiltros, null, null, l => (Empresa: l.GetGuid(0), Monto: l.GetDecimal(1)), ct).ConfigureAwait(false);
        var placas = await LeerAsync(db,
            "SELECT tenant_id, count(*)::int FROM impuestos.placas_compania WHERE tenant_id = ANY(@empresas) AND activa AND @anio IS NOT NULL GROUP BY tenant_id",
            alcance, sinFiltros, null, null, l => (Empresa: l.GetGuid(0), Placas: l.GetInt32(1)), ct).ConfigureAwait(false);
        return new PresupuestosGerenciales(montos.ToDictionary(m => m.Empresa, m => m.Monto), placas.ToDictionary(p => p.Empresa, p => p.Placas));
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

    /// <summary>ABIERTA con fecha límite dentro de la ventana de su compañía (D5; C22).</summary>
    public static bool EnVentana(FilaGerencial f, DateOnly hoy) =>
        f.Estado == EstadosObligacion.Abierta && f.Vencimiento is { } v && v >= hoy && v.DayNumber - hoy.DayNumber <= f.Ventana;

    /// <summary>La última observación incluida: la mayor entre las obligaciones y la última ejecución exitosa de las placas; null sin ninguna.</summary>
    public static DateTimeOffset? FechaCorte(IEnumerable<FilaGerencial> filas, IEnumerable<PlacaGerencial> placas)
    {
        DateTimeOffset? corte = null;
        foreach (var t in filas.Select(f => (DateTimeOffset?)f.Corte).Concat(placas.Select(p => p.ObservadoEn)))
        {
            if (t is { } v && (corte is null || v > corte))
                corte = v;
        }

        return corte;
    }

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

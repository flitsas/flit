using System.Text.Json;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Consultas;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Consultas;

/// <summary>
/// Regla del mismo día del impuesto departamental (HU #14959, B8; plan de corrección de flota 2c, D10 y D10.1). El envío automático
/// de una celda de impuesto se omite solo si la ÚLTIMA consulta de impuesto de hoy de esa placa, de la MISMA compañía, quedó en paz y
/// salvo o sin obligación (<c>tiene_deuda=false</c>; N/A <see cref="MotivoNa.YaLiquidadaHoy"/>) o sigue en curso (N/A
/// <see cref="MotivoNa.EnCursoHoy"/>, D10.3). Si quedó con deuda o en error, se vuelve a consultar el portal.
/// <para>
/// «Hoy» es el día calendario en <c>America/Bogota</c> (<see cref="RangoDelDia"/>): se usa la zona del sistema y, si el host no la
/// tiene (Windows sin ICU con <c>InvariantGlobalization</c>), su desfase fijo UTC−5, que es el mismo porque Colombia no tiene horario
/// de verano. Una consulta es una celda de impuesto de otro vehículo con la misma placa: EN_CURSO, ERROR o COMPLETADO de origen API,
/// por su <c>actualizado_en</c>. Las N/A (incluida la propia omisión) y el llenado manual no son consultas. La búsqueda filtra por la
/// empresa de la celda de forma EXPLÍCITA, además del filtro global del contexto: el publicador también corre en el worker, fuera de
/// una petición. El reproceso, «Verificar pago» y el express no pasan por aquí (<see cref="Bus.PublicadorCeldas"/>).
/// </para>
/// </summary>
/// <example>
/// <code>
/// if (await ReglaMismoDiaImpuesto.MotivoOmisionAsync(db, celda, reloj.GetUtcNow(), ct) is { } motivo)
///     await publicador.CerrarAsync(celda, ResultadoCelda.Na(motivo), [], null, ct);
/// </code>
/// </example>
internal static class ReglaMismoDiaImpuesto
{
    /// <summary>Zona del día calendario de la regla.</summary>
    public const string ZonaColombia = "America/Bogota";

    private static readonly TimeZoneInfo? Zona = TimeZoneInfo.TryFindSystemTimeZoneById(ZonaColombia, out var zona) ? zona : null;

    /// <summary>Inicio (00:00 en Bogotá) y fin (00:00 del día siguiente) del día de <paramref name="ahora"/>, en UTC.</summary>
    public static (DateTimeOffset InicioUtc, DateTimeOffset FinUtc) RangoDelDia(DateTimeOffset ahora)
    {
        var local = Zona is null ? ahora.ToOffset(VigenciaDelDia.OffsetColombia) : TimeZoneInfo.ConvertTime(ahora, Zona);
        var inicio = new DateTimeOffset(local.Year, local.Month, local.Day, 0, 0, 0, local.Offset);
        return (inicio.ToUniversalTime(), inicio.AddDays(1).ToUniversalTime());
    }

    /// <summary>
    /// Motivo N/A con el que se omite hoy el envío automático de <paramref name="celda"/> (<see cref="MotivoNa.EnCursoHoy"/> o
    /// <see cref="MotivoNa.YaLiquidadaHoy"/>); null si se envía (ver la clase).
    /// </summary>
    public static async Task<MotivoNa?> MotivoOmisionAsync(DiagnosticoDb db, CeldaConsulta celda, DateTimeOffset ahora, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(celda);
        var empresa = celda.TenantId;
        var placa = await db.Set<VehiculoDiagnostico>().AsNoTracking()
            .Where(v => v.TenantId == empresa && v.Id == celda.VehiculoId)
            .Select(v => v.Placa).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(placa))
            return null;

        var (inicio, fin) = RangoDelDia(ahora);
        var ultima = await (
                from c in db.Set<CeldaConsulta>().AsNoTracking()
                join v in db.Set<VehiculoDiagnostico>().AsNoTracking() on c.VehiculoId equals v.Id
                where c.TenantId == empresa && v.TenantId == empresa && v.Placa == placa
                    && c.Fuente == Fuente.ImpuestoDepartamental && c.Id != celda.Id
                    && (c.Estado == EstadoCelda.EnCurso || c.Estado == EstadoCelda.Error
                        || (c.Estado == EstadoCelda.Completado && c.Origen == OrigenCelda.Api))
                    && c.ActualizadoEn >= inicio && c.ActualizadoEn < fin
                orderby c.ActualizadoEn descending, c.Id descending
                select new { c.Estado, c.Payload })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);

        if (ultima is null)
            return null;
        if (ultima.Estado == EstadoCelda.EnCurso)
            return MotivoNa.EnCursoHoy;
        return ultima.Estado == EstadoCelda.Completado && TieneDeuda(ultima.Payload) == false ? MotivoNa.YaLiquidadaHoy : null;
    }

    /// <summary>
    /// <c>tiene_deuda</c> del payload normalizado del impuesto (<see cref="Fuentes.ResultadoImpuesto"/>); null si no hay payload o no
    /// trae el campo como booleano.
    /// </summary>
    public static bool? TieneDeuda(string? payload) => Leer(payload, "tiene_deuda") is { ValueKind: JsonValueKind.True or JsonValueKind.False } v
        ? v.GetBoolean()
        : null;

    /// <summary><c>monto_total</c> del payload normalizado del impuesto; null si no hay payload o el servicio no informó valor.</summary>
    public static long? MontoTotal(string? payload) =>
        Leer(payload, "monto_total") is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var monto) ? monto : null;

    private static JsonElement? Leer(string? payload, string campo)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return null;
        try
        {
            using var documento = JsonDocument.Parse(payload);
            return documento.RootElement.ValueKind == JsonValueKind.Object && documento.RootElement.TryGetProperty(campo, out var valor)
                ? valor.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

using Flit.Impuestos.Tests.Api;
using Npgsql;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 — lectura y escritura SQL directas sobre la base efímera de la prueba (5433), para verificar columnas, triggers y
/// backfills sin pasar por el modelo de EF.
/// </summary>
/// <example>
/// <code>
/// var filas = await SqlFlota.FilasAsync(api, "SELECT numero, abierto FROM impuestos.liquidacion_item_intentos WHERE item_id = @i", ct, ("i", item));
/// </code>
/// </example>
internal static class SqlFlota
{
    public static async Task<List<Dictionary<string, object?>>> FilasAsync(
        ApiDePrueba api, string sql, CancellationToken ct, params (string Nombre, object Valor)[] parametros)
    {
        ArgumentNullException.ThrowIfNull(api);
        await using var conexion = new NpgsqlConnection(api.BaseDeDatos);
        await conexion.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conexion);
        foreach (var (nombre, valor) in parametros)
            cmd.Parameters.AddWithValue(nombre, valor);
        await using var lector = await cmd.ExecuteReaderAsync(ct);
        var filas = new List<Dictionary<string, object?>>();
        while (await lector.ReadAsync(ct))
        {
            var fila = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < lector.FieldCount; i++)
                fila[lector.GetName(i)] = lector.IsDBNull(i) ? null : lector.GetValue(i);
            filas.Add(fila);
        }

        return filas;
    }

    /// <summary>Ejecuta <paramref name="sql"/> en una transacción propia y devuelve las filas afectadas.</summary>
    public static async Task<int> EjecutarAsync(ApiDePrueba api, string sql, CancellationToken ct, params (string Nombre, object Valor)[] parametros)
    {
        ArgumentNullException.ThrowIfNull(api);
        await using var conexion = new NpgsqlConnection(api.BaseDeDatos);
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conexion, tx);
        foreach (var (nombre, valor) in parametros)
            cmd.Parameters.AddWithValue(nombre, valor);
        var n = await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return n;
    }
}

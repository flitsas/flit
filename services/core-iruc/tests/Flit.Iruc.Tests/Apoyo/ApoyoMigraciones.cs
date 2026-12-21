using Flit.Iruc.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Flit.Iruc.Tests.Apoyo;

/// <summary>Ayudas para probar migraciones: ir a una migración concreta (arriba o abajo) y consultar el esquema real.</summary>
internal static class ApoyoMigraciones
{
    public static Task IrAAsync(IrucDb db, string? migracion, CancellationToken ct) =>
        db.GetService<IMigrator>().MigrateAsync(migracion, ct);

    public static async Task EjecutarAsync(string conexion, string sql, CancellationToken ct)
    {
        await using var cn = new NpgsqlConnection(conexion);
        await cn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, cn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<T?> EscalarAsync<T>(string conexion, string sql, CancellationToken ct)
    {
        await using var cn = new NpgsqlConnection(conexion);
        await cn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, cn);
        var valor = await cmd.ExecuteScalarAsync(ct);
        return valor is null or DBNull ? default : (T)Convert.ChangeType(valor, typeof(T));
    }

    public static async Task<bool> ExisteColumnaAsync(string conexion, string tabla, string columna, CancellationToken ct) =>
        await EscalarAsync<long>(conexion,
            $"SELECT count(*) FROM information_schema.columns WHERE table_schema='iruc' AND table_name='{tabla}' AND column_name='{columna}'", ct) == 1;

    public static async Task<bool> ExisteTablaAsync(string conexion, string tabla, CancellationToken ct) =>
        await EscalarAsync<long>(conexion,
            $"SELECT count(*) FROM information_schema.tables WHERE table_schema='iruc' AND table_name='{tabla}'", ct) == 1;

    public static async Task<bool> ExisteIndiceAsync(string conexion, string indice, CancellationToken ct) =>
        await EscalarAsync<long>(conexion,
            $"SELECT count(*) FROM pg_indexes WHERE schemaname='iruc' AND indexname='{indice}'", ct) == 1;
}

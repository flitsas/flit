using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// Organismo propio de una prueba del tarifario (HU #15316) con acceso directo a la base; al cerrar borra
/// solo lo suyo. Uso: <c>await using var ot = await OrganismoDePrueba.CrearAsync(factory, 2083, ct);</c>
/// </summary>
internal sealed class OrganismoDePrueba : IAsyncDisposable
{
    private readonly NpgsqlConnection _db;

    private OrganismoDePrueba(NpgsqlConnection db, short anio)
    {
        _db = db;
        Anio = anio;
        var sufijo = Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
        Codigo = "C" + sufijo;
        Nombre = "Organismo prueba 15316 " + sufijo;
    }

    public Guid Id { get; } = Guid.NewGuid();

    public short Anio { get; }

    public string Codigo { get; }

    public string Nombre { get; }

    public string Base => RutaDe(Anio);

    public string Cobros => Base + "/additional-charges";

    public string Titulo => $"Tarifas Organismo sintetico {Anio} (código {Codigo})";

    public string RutaDe(int anio) => $"/api/v1/admin/transit-offices/{Id}/tariffs/{anio}";

    public static async Task<OrganismoDePrueba> CrearAsync(WebApplicationFactory<Program> factory, short anio, CancellationToken ct)
    {
        string cadena;
        using (var scope = factory.Services.CreateScope())
            cadena = scope.ServiceProvider.GetRequiredService<FlitDbContext>().Database.GetConnectionString()!;
        var ot = new OrganismoDePrueba(new NpgsqlConnection(cadena), anio);
        await ot._db.OpenAsync(ct);
        await ot.SqlAsync("INSERT INTO admin.company_tariff_years (year) VALUES (@p0) ON CONFLICT (year) DO NOTHING", ct, anio);
        await ot.SqlAsync(
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code, city_name, department_name)
            VALUES (@p0, @p1, @p2, '99', '999', 'Municipio de prueba', 'Departamento de prueba')
            """,
            ct, ot.Id, ot.Codigo, ot.Nombre);
        return ot;
    }

    public async Task<int> SqlAsync(string sql, CancellationToken ct, params object[] args)
    {
        await using var command = Comando(sql, args);
        return await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<T?> EscalarAsync<T>(string sql, CancellationToken ct, params object[] args)
    {
        await using var command = Comando(sql, args);
        var valor = await command.ExecuteScalarAsync(ct);
        return valor is null or DBNull ? default : (T)valor;
    }

    /// <summary>Filas de este organismo en una tabla de <c>admin</c>, con la condición dada.</summary>
    public Task<long> ContarAsync(string tabla, string condicion, CancellationToken ct) =>
        EscalarAsync<long>($"SELECT COUNT(*) FROM admin.{tabla} WHERE transit_office_id = @p0 AND {condicion}", ct, Id);

    /// <summary>Todo lo guardado del organismo, para comprobar que una petición rechazada no cambió nada vigente.</summary>
    public async Task<string> VigenteAsync(CancellationToken ct) =>
        (await EscalarAsync<string>(
            """
            SELECT concat_ws('|',
                (SELECT string_agg(r::text, ';' ORDER BY id) FROM admin.transit_office_tariff_rows r WHERE transit_office_id = @p0 AND is_current),
                (SELECT string_agg(c::text, ';' ORDER BY id) FROM admin.transit_office_additional_charges c WHERE transit_office_id = @p0),
                (SELECT string_agg(s::text, ';') FROM admin.transit_office_year_settings s WHERE transit_office_id = @p0))
            """,
            ct, Id))!;

    public async Task<HttpResponseMessage> SubirAsync(HttpClient client, byte[] xlsx, CancellationToken ct, int? anio = null)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "tarifas.xlsx");
        return await client.PostAsync(RutaDe(anio ?? Anio) + "/imports/preview", content, ct);
    }

    public async Task<JsonElement> PrevisualizarAsync(HttpClient client, byte[] xlsx, CancellationToken ct) =>
        await JsonAsync(await SubirAsync(client, xlsx, ct), HttpStatusCode.OK, ct);

    public async Task<JsonElement> ConfirmarAsync(HttpClient client, JsonElement preview, CancellationToken ct) =>
        await JsonAsync(
            await client.PostAsync($"{Base}/imports/{preview.GetProperty("importId").GetGuid()}/confirm", null, ct),
            HttpStatusCode.OK, ct);

    public async Task<JsonElement> CargarAsync(HttpClient client, byte[] xlsx, CancellationToken ct) =>
        await ConfirmarAsync(client, await PrevisualizarAsync(client, xlsx, ct), ct);

    public async Task<JsonElement> CrearCobroAsync(HttpClient client, object cobro, CancellationToken ct) =>
        await JsonAsync(await client.PostAsJsonAsync(Cobros, cobro, ct), HttpStatusCode.Created, ct);

    public async Task<List<JsonElement>> CobrosVigentesAsync(HttpClient client, CancellationToken ct) =>
        (await JsonAsync(await client.GetAsync(Cobros, ct), HttpStatusCode.OK, ct)).GetProperty("items").EnumerateArray().ToList();

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode status, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(status, body);
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    /// <summary>Cuerpo de un cobro válido con cambios encima.</summary>
    public static Dictionary<string, object?> Cobro(params (string Campo, object? Valor)[] cambios)
    {
        var cobro = new Dictionary<string, object?>
        {
            ["concept"] = "Derechos municipales",
            ["applies"] = "SI",
            ["proceduresText"] = "Traspasos",
            ["vehicleTariffClassId"] = null,
            ["valueType"] = "FIJO",
            ["amountCop"] = 58_600,
            ["rate"] = null,
            ["observation"] = "Se paga aparte",
        };
        foreach (var (campo, valor) in cambios)
            cobro[campo] = valor;
        return cobro;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var tabla in new[]
                 {
                     "transit_office_additional_charges", "transit_office_tariff_rows", "transit_office_tariff_imports",
                     "transit_office_year_settings",
                 })
            await SqlAsync($"DELETE FROM admin.{tabla} WHERE transit_office_id = @p0", default, Id);
        await SqlAsync("DELETE FROM catalogs.transit_offices WHERE id = @p0", default, Id);
        await _db.DisposeAsync();
    }

    private NpgsqlCommand Comando(string sql, object[] args)
    {
        var command = new NpgsqlCommand(sql, _db);
        for (var i = 0; i < args.Length; i++)
            command.Parameters.AddWithValue("p" + i, args[i]);
        return command;
    }
}

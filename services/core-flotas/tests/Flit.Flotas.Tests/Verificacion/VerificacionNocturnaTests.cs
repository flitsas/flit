using System.Net.Http.Json;
using System.Text.Json;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Flit.Flotas.Tests.Verificacion;

/// <summary>Corrida nocturna de la verificación en el RUNT (F5, ADR-0059): apagada por defecto, una vez al día, por empresa y con el mismo resultado que la manual.</summary>
public sealed class VerificacionNocturnaTests
{
    private const string Flota = Program.Prefijo + "/flota";
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar];

    private sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = ahora;

        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    private static async Task<ApiDePrueba> ApiAsync()
    {
        var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
        {
            var motivo = api.Omitir;
            await api.DisposeAsync();
            Assert.Skip(motivo);
        }

        return api;
    }

    private static TrabajadorVerificacionNocturna Trabajador(ApiDePrueba api, RelojFijo reloj) =>
        new(api.App.Services, reloj, NullLogger<TrabajadorVerificacionNocturna>.Instance);

    private static async Task SqlAsync(ApiDePrueba api, string sql, CancellationToken ct)
    {
        await using var c = new NpgsqlConnection(api.BaseDeDatos);
        await c.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<JsonElement> Vehiculos(HttpClient c, CancellationToken ct) =>
        (await c.GetFromJsonAsync<JsonElement>(Flota + "/vehiculos", ct)).GetProperty("filas");

    [Fact]
    public async Task Nace_apagada_y_corre_una_sola_vez_por_dia_en_cada_empresa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var a = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        using var b = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await a.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123, DEF456" }, ct);
        await b.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "GHI789" }, ct);
        api.Runt.Poner("ABC123", new DocumentosRunt("ok", new DateOnly(2027, 5, 1), new DateOnly(2027, 6, 1)));
        api.Runt.Poner("GHI789", new DocumentosRunt("sin_datos", null, null));
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero)); // 03:00 en Bogotá
        var trabajador = Trabajador(api, reloj);

        (await trabajador.EjecutarSiTocaAsync(ct)).Should().BeNull("nace apagada: no consulta nada");
        api.Runt.Consultas.Should().Be(0);

        await SqlAsync(api, "UPDATE flotas.verificacion_programada SET habilitada = true, pausa_segundos = 0, lote = 1", ct);
        var primera = await trabajador.EjecutarSiTocaAsync(ct);
        var segunda = await trabajador.EjecutarSiTocaAsync(ct);

        primera.Should().Be(new ResumenNocturno(Empresas: 2, Placas: 3, Ok: 1, SinDatos: 1, Errores: 1), "DEF456 no tiene respuesta del RUNT: error, se reintenta mañana");
        segunda.Should().BeNull("hoy ya corrió");
        api.Runt.Consultas.Should().Be(3);
        var deA = (await Vehiculos(a, ct)).EnumerateArray().ToDictionary(x => x.GetProperty("placa").GetString()!);
        deA["ABC123"].GetProperty("soatVence").GetString().Should().Be("2027-05-01");
        deA["ABC123"].GetProperty("documentosOrigen").GetString().Should().Be("plataforma");
        deA["DEF456"].GetProperty("documentosAt").ValueKind.Should().Be(JsonValueKind.Null);

        reloj.Ahora = reloj.Ahora.AddDays(1);
        (await trabajador.EjecutarSiTocaAsync(ct)).Should().NotBeNull("al día siguiente corre otra vez");
    }

    [Fact]
    public async Task Espera_la_hora_configurada_y_no_gasta_el_dia_si_el_RUNT_no_esta_conectado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiAsync();
        using var a = api.Cliente(api.Token(Guid.NewGuid(), Todo));
        await a.PostAsJsonAsync(Flota + "/vehiculos", new { placas = "ABC123" }, ct);
        api.Runt.Poner("ABC123", new DocumentosRunt("ok", new DateOnly(2027, 5, 1), null));
        await SqlAsync(api, "UPDATE flotas.verificacion_programada SET habilitada = true, hora_bogota = 4, pausa_segundos = 0", ct);
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero)); // 03:00: aún no
        var trabajador = Trabajador(api, reloj);

        (await trabajador.EjecutarSiTocaAsync(ct)).Should().BeNull("todavía no es la hora");
        reloj.Ahora = reloj.Ahora.AddHours(2); // 05:00
        api.Runt.Disponible = false;
        (await trabajador.EjecutarSiTocaAsync(ct)).Should().BeNull("sin RUNT no corre");
        api.Runt.Disponible = true;
        var corrida = await trabajador.EjecutarSiTocaAsync(ct);

        corrida.Should().Be(new ResumenNocturno(1, 1, 1, 0, 0), "el día no se gastó mientras el RUNT estaba desconectado");
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Liquidaciones;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E8) — registro e importación de pagos (D1): un pago a mano deja la obligación PAGADA con fuente MANUAL; la vista previa
/// de la importación separa válidas y rechazadas con motivo; anular agrega una fila y restaura el estado anterior; sin
/// <c>impuestos.gerencial.pagos.registrar</c>, 403.
/// </summary>
/// <example>
/// <code>
/// using var r = await cliente.PostAsJsonAsync($"/api/v1/impuestos/gerencial/obligaciones/{id}/pagos", new { fecha = "2026-04-15", monto = 900000 }, ct);
/// </code>
/// </example>
public sealed class PagosObligacionTests
{
    private const string Base = "/api/v1/impuestos/gerencial";
    private static readonly string?[] Encabezado = ["placa", "vigencia", "fecha", "monto", "referencia"];
    private static readonly string[] Registrar = [Permisos.GerencialVer, Permisos.GerencialPagosRegistrar];

    [Fact]
    public async Task E8_pago_manual_deja_la_obligacion_pagada_con_fuente_manual()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var o = await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct);

        using var r = await Cliente(api, flota.Empresa, Registrar)
            .PostAsJsonAsync($"{Base}/obligaciones/{o.Id}/pagos", new { fecha = "2026-04-15", monto = 900_000m, referencia = "PSE-1" }, ct);

        r.StatusCode.Should().Be(HttpStatusCode.Created);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("origen").GetString().Should().Be("MANUAL");
        var despues = await EntornoLibro.LeerAsync(flota, o.Id, ct);
        despues.Estado.Should().Be(EstadosObligacion.Pagada);
        despues.PagoFuente.Should().Be(FuentesPago.Manual);
        despues.ValorPagado.Should().Be(900_000m);
        despues.FechaPago.Should().Be(new DateOnly(2026, 4, 15));
        despues.CierreRegla.Should().Be(ReglasCierre.PagoManual);
    }

    [Fact]
    public async Task E8_importacion_con_filas_invalidas_muestra_la_vista_previa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var placas = new[] { "AAA101", "AAA102", "AAA103", "AAA104", "AAA105", "AAA106", "AAA107", "AAA108" };
        var flota = await EntornoFlota.CrearAsync(api, ct, placas);
        for (var i = 0; i < placas.Length; i++)
            await EntornoLibro.ObligacionAsync(flota, i, 2026, ct);
        var filas = new List<string?[]> { Encabezado };
        filas.AddRange(placas.Select(p => new[] { p, "2026", "2026-04-15", "900000", "PSE" }));
        filas.Add(["ZZZ901", "2026", "2026-04-15", "900000", null]);
        filas.Add(["ZZZ902", "2026", "15/04/2026", "900000", null]);

        using var r = await Cliente(api, flota.Empresa, Registrar)
            .PostAsync($"{Base}/pagos/importacion/analizar", EntornoMasiva.Archivo(EntornoMasiva.Xlsx(filas), "pagos.xlsx"), ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("validas").GetArrayLength().Should().Be(8);
        var rechazadas = json.RootElement.GetProperty("rechazadas").EnumerateArray().ToList();
        rechazadas.Should().HaveCount(2).And.OnlyContain(x => x.GetProperty("motivo").GetString() == "PLACA_INEXISTENTE");
        json.RootElement.GetProperty("registradas").GetInt32().Should().Be(0);

        using var confirmar = await Cliente(api, flota.Empresa, Registrar)
            .PostAsync($"{Base}/pagos/importacion", EntornoMasiva.Archivo(EntornoMasiva.Xlsx(filas), "pagos.xlsx"), ct);
        using var hecho = JsonDocument.Parse(await confirmar.Content.ReadAsStringAsync(ct));
        hecho.RootElement.GetProperty("registradas").GetInt32().Should().Be(8);
    }

    [Fact]
    public async Task E8_anular_agrega_una_fila_y_restaura_el_estado_anterior()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var o = await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct);
        var cliente = Cliente(api, flota.Empresa, Registrar);
        using var pago = await cliente.PostAsJsonAsync($"{Base}/obligaciones/{o.Id}/pagos", new { fecha = "2026-04-15", monto = 900_000m }, ct);
        var pagoId = JsonDocument.Parse(await pago.Content.ReadAsStringAsync(ct)).RootElement.GetProperty("id").GetGuid();

        using var r = await cliente.PostAsync($"{Base}/pagos/{pagoId}/anular", null, ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("origen").GetString().Should().Be("ANULACION");
        json.RootElement.GetProperty("anulaId").GetGuid().Should().Be(pagoId);
        var despues = await EntornoLibro.LeerAsync(flota, o.Id, ct);
        despues.Estado.Should().Be(EstadosObligacion.Abierta);
        despues.ValorPagado.Should().BeNull();
        despues.PagoFuente.Should().BeNull();
        (await cliente.PostAsync($"{Base}/pagos/{pagoId}/anular", null, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task E8_sin_permiso_responde_403()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        using var r = await Cliente(api, Guid.NewGuid(), [Permisos.GerencialVer])
            .PostAsJsonAsync($"{Base}/obligaciones/{Guid.NewGuid()}/pagos", new { fecha = "2026-04-15", monto = 900_000m }, ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static HttpClient Cliente(Api.ApiDePrueba api, Guid empresa, string[] permisos) =>
        api.Cliente(api.Token(empresa: empresa, permisos: permisos, roles: ["admin_impuestos"]));
}

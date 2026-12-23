using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Liquidaciones;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E8) — registro e importación de pagos (D1): un pago a mano deja la obligación PAGADA con fuente MANUAL; la vista previa
/// de la importación separa válidas y rechazadas con motivo; anular agrega una fila y restaura el estado anterior; sin
/// <c>impuestos.gerencial.pagos.registrar</c>, 403. D21: el historial de pagos de una obligación (GET) va del más reciente al más antiguo,
/// incluye las anulaciones y marca el pago anulado; exige <c>impuestos.gerencial.ver</c> y no ve obligaciones de otra compañía.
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
    public async Task C9_importacion_duplicada_no_suma_doble()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "DUP101");
        var o = await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct);
        var fila = new string?[] { "DUP101", "2026", "2026-04-15", "900000", "PSE-1" };
        var filas = new List<string?[]> { Encabezado, fila, fila };

        using var primera = await Cliente(api, flota.Empresa, Registrar)
            .PostAsync($"{Base}/pagos/importacion", EntornoMasiva.Archivo(EntornoMasiva.Xlsx(filas), "pagos.xlsx"), ct);
        using var segunda = await Cliente(api, flota.Empresa, Registrar)
            .PostAsync($"{Base}/pagos/importacion", EntornoMasiva.Archivo(EntornoMasiva.Xlsx(filas), "pagos.xlsx"), ct);

        using var j1 = JsonDocument.Parse(await primera.Content.ReadAsStringAsync(ct));
        j1.RootElement.GetProperty("registradas").GetInt32().Should().Be(1);
        j1.RootElement.GetProperty("rechazadas").EnumerateArray().Single().GetProperty("motivo").GetString().Should().Be("PAGO_DUPLICADO");
        using var j2 = JsonDocument.Parse(await segunda.Content.ReadAsStringAsync(ct));
        j2.RootElement.GetProperty("registradas").GetInt32().Should().Be(0);
        j2.RootElement.GetProperty("rechazadas").GetArrayLength().Should().Be(2);
        (await EntornoLibro.LeerAsync(flota, o.Id, ct)).ValorPagado.Should().Be(900_000m);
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
        var pagoId = JsonElement.Parse(await pago.Content.ReadAsStringAsync(ct)).GetProperty("id").GetGuid();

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

    [Fact]
    public async Task D21_historial_de_pagos_descendente_con_la_anulacion_y_el_pago_anulado_marcado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var o = await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct);
        var cliente = Cliente(api, flota.Empresa, Registrar);
        using var primero = await cliente.PostAsJsonAsync($"{Base}/obligaciones/{o.Id}/pagos", new { fecha = "2026-04-15", monto = 500_000m, referencia = "PSE-1" }, ct);
        using var creado = JsonDocument.Parse(await primero.Content.ReadAsStringAsync(ct));
        creado.RootElement.GetProperty("anulado").GetBoolean().Should().BeFalse();
        var idPrimero = creado.RootElement.GetProperty("id").GetGuid();
        using var segundo = await cliente.PostAsJsonAsync($"{Base}/obligaciones/{o.Id}/pagos", new { fecha = "2026-04-20", monto = 400_000m }, ct);
        var idSegundo = JsonElement.Parse(await segundo.Content.ReadAsStringAsync(ct)).GetProperty("id").GetGuid();
        using var anular = await cliente.PostAsync($"{Base}/pagos/{idPrimero}/anular", null, ct);
        var idAnulacion = JsonElement.Parse(await anular.Content.ReadAsStringAsync(ct)).GetProperty("id").GetGuid();

        using var r = await Cliente(api, flota.Empresa, [Permisos.GerencialVer]).GetAsync($"{Base}/obligaciones/{o.Id}/pagos", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        var filas = json.RootElement.EnumerateArray().ToList();
        filas.Select(f => f.GetProperty("id").GetGuid()).Should().Equal(idAnulacion, idSegundo, idPrimero);
        filas.Select(f => f.GetProperty("origen").GetString()).Should().Equal("ANULACION", "MANUAL", "MANUAL");
        filas.Select(f => f.GetProperty("anulado").GetBoolean()).Should().Equal(false, false, true);
        filas[0].GetProperty("anulaId").GetGuid().Should().Be(idPrimero);
        filas[1].GetProperty("anulaId").ValueKind.Should().Be(JsonValueKind.Null);
        filas[2].GetProperty("referencia").GetString().Should().Be("PSE-1");
        filas.Should().OnlyContain(f => f.GetProperty("obligacionId").GetGuid() == o.Id);
    }

    [Fact]
    public async Task D21_historial_de_una_obligacion_de_otra_compania_responde_404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var o = await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct);
        using var pago = await Cliente(api, flota.Empresa, Registrar)
            .PostAsJsonAsync($"{Base}/obligaciones/{o.Id}/pagos", new { fecha = "2026-04-15", monto = 900_000m }, ct);
        pago.StatusCode.Should().Be(HttpStatusCode.Created);

        using var r = await Cliente(api, Guid.NewGuid(), [Permisos.GerencialVer]).GetAsync($"{Base}/obligaciones/{o.Id}/pagos", ct);

        await LiquidacionIndividualEndpointsTests.EsperarError(r, HttpStatusCode.NotFound, "OBLIGACION_NO_ENCONTRADA", "La vigencia no existe en el libro.");
    }

    [Fact]
    public async Task D21_historial_sin_gerencial_ver_responde_403()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        using var r = await Cliente(api, Guid.NewGuid(), [Permisos.GerencialPagosRegistrar]).GetAsync($"{Base}/obligaciones/{Guid.NewGuid()}/pagos", ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static HttpClient Cliente(Api.ApiDePrueba api, Guid empresa, string[] permisos) =>
        api.Cliente(api.Token(empresa: empresa, permisos: permisos, roles: ["admin_impuestos"]));
}

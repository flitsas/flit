using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (B3, B11) — <c>GET /liquidaciones/placas/{placa}/ejecuciones</c>: orden <c>iniciadoEn DESC</c>, páginas de 20, null
/// no es 0, 404 PLACA_NO_ENCONTRADA para una placa de otra compañía, y las señales de la placa (vencida, recibo por vencer, sin
/// fecha límite, deuda que cambió, indeterminada, cobro coactivo y cambio de propietario) con <c>hoy</c> en America/Bogota y sin
/// datos del propietario en la respuesta.
/// </summary>
/// <example>
/// <code>
/// await SembrarAsync(api, empresa, "ABC123", new Ejecucion(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero)), ct);
/// var json = await EjecucionesAsync(api, empresa, "ABC123", ct);
/// </code>
/// </example>
public sealed class EjecucionesPlacaTests
{
    private static readonly string[] Lector = [Permisos.LiquidacionesVer];
    private static readonly DateTimeOffset Hoy = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    internal sealed record Vigencia(
        int Periodo, decimal? Total, DateOnly? FechaLimite = null, decimal? Avaluo = 1_000_000m, decimal? Impuesto = 0m, bool NoLiquidable = false);

    internal sealed record Ejecucion(
        DateTimeOffset Iniciado,
        EstadoItem Estado = EstadoItem.Exitoso,
        string? Resultado = "con_deuda",
        decimal? Total = 884_000m,
        Vigencia[]? Vigencias = null,
        string Warnings = "[]",
        string? Propietario = "1020304050",
        DateTimeOffset? Terminado = null,
        string Departamento = "05",
        string? Consulta = null);

    // ------------------------------------------------------------------ B3

    [Fact]
    public async Task B3_la_ejecucion_mas_reciente_por_inicio_viene_primero()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await SembrarAsync(api, empresa, "ABC123", ct,
            new Ejecucion(Dia(1), Terminado: Dia(6)),
            new Ejecucion(Dia(5), Terminado: Dia(5)));

        using var json = await EjecucionesAsync(api, empresa, "ABC123", ct);

        var items = json.RootElement.GetProperty("items").EnumerateArray().ToList();
        items.Should().HaveCount(2);
        items[0].GetProperty("iniciadoEn").GetDateTimeOffset().Should().Be(Dia(5));
        items[1].GetProperty("iniciadoEn").GetDateTimeOffset().Should().Be(Dia(1));
        items[0].GetProperty("marca").GetString().Should().Be("EXITOSA");
        items[0].GetProperty("disparo").GetString().Should().Be("EXPRESS");
        items[0].GetProperty("liquidacion").GetProperty("tipo").GetString().Should().Be("INDIVIDUAL");
        json.RootElement.GetProperty("placa").GetString().Should().Be("ABC123");
    }

    [Fact]
    public async Task B3_pagina_de_a_20_y_un_concepto_sin_dato_viaja_como_null()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var ejecuciones = Enumerable.Range(0, 25)
            .Select(n => new Ejecucion(Hoy.AddHours(-n - 1), Vigencias: [new Vigencia(2026, 500m, new DateOnly(2027, 3, 1), Avaluo: null, Impuesto: 0m)]))
            .ToArray();
        await SembrarAsync(api, empresa, "ABC123", ct, ejecuciones);

        using var primera = await EjecucionesAsync(api, empresa, "ABC123", ct);
        using var segunda = await EjecucionesAsync(api, empresa, "ABC123", ct, "?page=2");

        primera.RootElement.GetProperty("items").GetArrayLength().Should().Be(20);
        primera.RootElement.GetProperty("total").GetInt32().Should().Be(25);
        primera.RootElement.GetProperty("pageSize").GetInt32().Should().Be(20);
        segunda.RootElement.GetProperty("items").GetArrayLength().Should().Be(5);
        var vigencia = primera.RootElement.GetProperty("items")[0].GetProperty("vigencias")[0];
        vigencia.GetProperty("avaluo").ValueKind.Should().Be(JsonValueKind.Null, "sin dato del portal: null, no 0");
        vigencia.GetProperty("impuesto").GetDecimal().Should().Be(0m, "un 0 del portal es 0");
        vigencia.GetProperty("periodo").GetInt32().Should().Be(2026);
    }

    [Fact]
    public async Task B3_la_placa_de_otra_compania_responde_404_sin_datos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var duena = Guid.NewGuid();
        await SembrarAsync(api, duena, "ZZZ999", ct, new Ejecucion(Dia(5)));

        using var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Lector))
            .GetAsync("/api/v1/impuestos/liquidaciones/placas/ZZZ999/ejecuciones", ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var texto = await r.Content.ReadAsStringAsync(ct);
        texto.Should().Contain("PLACA_NO_ENCONTRADA").And.NotContain("884");
    }

    // ------------------------------------------------------------------ B11

    [Fact]
    public async Task B11_vencida_y_recibo_por_vencer_con_la_ventana_de_la_compania()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await SembrarAsync(api, empresa, "ABC123", ct, new Ejecucion(Dia(9), Vigencias:
        [
            new Vigencia(2025, 400_000m, new DateOnly(2026, 11, 30)),
            new Vigencia(2026, 484_000m, new DateOnly(2026, 12, 20)),
        ]));

        using var json = await EjecucionesAsync(api, empresa, "ABC123", ct);

        var vigencias = json.RootElement.GetProperty("items")[0].GetProperty("vigencias");
        Senales(vigencias, 2025).Should().Equal("VENCIDA");
        Senales(vigencias, 2026).Should().Equal("RECIBO_POR_VENCER");
        Senal(vigencias, 2026, "RECIBO_POR_VENCER").GetProperty("dias").GetInt32().Should().Be(10);
        var resumen = json.RootElement.GetProperty("resumen");
        resumen.GetProperty("vigenciasVencidas").GetInt32().Should().Be(1);
        resumen.GetProperty("recibosPorVencer")[0].GetProperty("periodo").GetInt32().Should().Be(2026);
        resumen.GetProperty("recibosPorVencer")[0].GetProperty("dias").GetInt32().Should().Be(10);
        resumen.GetProperty("puedeVerificarPago").GetBoolean().Should().BeTrue("la última quedó con deuda");
    }

    [Fact]
    public async Task B11_sin_fecha_limite_del_portal_no_hay_vencida_ni_por_vencer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await SembrarAsync(api, empresa, "MET123", ct, new Ejecucion(Dia(9), Departamento: "50", Vigencias: [new Vigencia(2025, 400_000m)]));

        using var json = await EjecucionesAsync(api, empresa, "MET123", ct);

        var vigencias = json.RootElement.GetProperty("items")[0].GetProperty("vigencias");
        Senales(vigencias, 2025).Should().Equal("SIN_FECHA_LIMITE");
        Senal(vigencias, 2025, "SIN_FECHA_LIMITE").GetProperty("texto").GetString().Should().Be("El portal no informa fecha límite");
    }

    [Fact]
    public async Task B11_deuda_que_cambio_solo_si_ambos_totales_tienen_dato()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var limite = new DateOnly(2027, 3, 1);
        await SembrarAsync(api, empresa, "ABC123", ct,
            new Ejecucion(Dia(1), Vigencias: [new Vigencia(2026, 884_000m, limite), new Vigencia(2025, null, limite)]),
            new Ejecucion(Dia(5), Vigencias: [new Vigencia(2026, 910_000m, limite), new Vigencia(2025, 300_000m, limite)]));

        using var json = await EjecucionesAsync(api, empresa, "ABC123", ct);

        var actual = json.RootElement.GetProperty("items")[0].GetProperty("vigencias");
        Senales(actual, 2026).Should().Contain("DEUDA_CAMBIO");
        Senales(actual, 2025).Should().NotContain("DEUDA_CAMBIO", "el total anterior era null");
    }

    [Fact]
    public async Task B11_indeterminada_cuando_una_vigencia_vieja_desaparece()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var limite = new DateOnly(2027, 3, 1);
        await SembrarAsync(api, empresa, "ABC123", ct,
            new Ejecucion(Dia(1), Vigencias: [new Vigencia(2019, 100_000m, limite), new Vigencia(2026, 884_000m, limite)]),
            new Ejecucion(Dia(5), Vigencias: [new Vigencia(2026, 884_000m, limite)]));

        using var json = await EjecucionesAsync(api, empresa, "ABC123", ct);

        var anterior = json.RootElement.GetProperty("items")[1].GetProperty("vigencias");
        Senal(anterior, 2019, "INDETERMINADA").GetProperty("texto").GetString().Should().Be("Indeterminada: prescripción probable");
        Senales(anterior, 2026).Should().NotContain("INDETERMINADA");
    }

    [Fact]
    public async Task B11_cobro_coactivo_por_period_not_liquidable_y_receipt_other_holder()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var limite = new DateOnly(2027, 3, 1);
        await SembrarAsync(api, empresa, "ABC123", ct, new Ejecucion(Dia(5),
            Vigencias: [new Vigencia(2024, null, limite)],
            Warnings: """[{"code":"period_not_liquidable","field":null,"period":2024}]"""));
        await SembrarAsync(api, empresa, "VAL123", ct, new Ejecucion(Dia(5), Departamento: "76",
            Vigencias: [new Vigencia(2023, 300_000m, limite)],
            Warnings: """[{"code":"receipt_other_holder","field":null,"period":2023}]"""));

        using var json = await EjecucionesAsync(api, empresa, "ABC123", ct);
        using var valle = await EjecucionesAsync(api, empresa, "VAL123", ct);

        Senal(json.RootElement.GetProperty("items")[0].GetProperty("vigencias"), 2024, "COACTIVO_O_EMBARGO").GetProperty("texto").GetString()
            .Should().Be("Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago");
        json.RootElement.GetProperty("resumen").GetProperty("deudaSinCuantificar").GetBoolean().Should().BeTrue();
        var ejecucionValle = valle.RootElement.GetProperty("items")[0];
        Senal(ejecucionValle.GetProperty("vigencias"), 2023, "COACTIVO_O_EMBARGO").GetProperty("texto").GetString()
            .Should().Be("Cobro coactivo a nombre de un propietario anterior");
        ejecucionValle.GetProperty("senales").GetProperty("cambioPropietario").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task B11_cambio_de_propietario_sin_datos_del_propietario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await SembrarAsync(api, empresa, "ABC123", ct,
            new Ejecucion(Dia(1), Propietario: "1020304050"),
            new Ejecucion(Dia(5), Propietario: "9988776655"));

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Lector))
            .GetAsync("/api/v1/impuestos/liquidaciones/placas/ABC123/ejecuciones", ct);
        var texto = await r.Content.ReadAsStringAsync(ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        using var json = JsonDocument.Parse(texto);
        json.RootElement.GetProperty("items")[0].GetProperty("senales").GetProperty("cambioPropietario").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("items")[1].GetProperty("senales").GetProperty("cambioPropietario").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("resumen").GetProperty("cambioPropietario").GetBoolean().Should().BeTrue();
        texto.Should().NotContain("1020304050").And.NotContain("9988776655").And.NotContain("PROPIETARIO");
    }

    // ------------------------------------------------------------------ D (motivo del portal)

    [Fact]
    public async Task D_vigencia_no_liquidable_trae_el_motivo_del_portal_y_las_demas_null()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var limite = new DateOnly(2027, 3, 1);
        const string consulta = """
            {"id":"c-1","status":"succeeded","result":{"status":"con_deuda","warnings":[
              {"code":"period_not_liquidable","field":null,"period":2024,"message":"La vigencia 2024 se encuentra en proceso fiscal"},
              {"code":"receipt_other_holder","field":null,"period":2025,"message":"Otro texto que no es de vigencia no liquidable"}]}}
            """;
        await SembrarAsync(api, empresa, "ABC123", ct, new Ejecucion(Dia(5), Consulta: consulta, Warnings:
            """[{"code":"period_not_liquidable","field":null,"period":2024},{"code":"receipt_other_holder","field":null,"period":2025}]""",
            Vigencias: [new Vigencia(2024, null, limite, NoLiquidable: true), new Vigencia(2025, 300_000m, limite)]));
        await SembrarAsync(api, empresa, "SIN123", ct, new Ejecucion(Dia(5),
            Vigencias: [new Vigencia(2024, null, limite, NoLiquidable: true)]));

        using var json = await EjecucionesAsync(api, empresa, "ABC123", ct);
        using var sinMensaje = await EjecucionesAsync(api, empresa, "SIN123", ct);

        var vigencias = json.RootElement.GetProperty("items")[0].GetProperty("vigencias");
        Vigencia_(vigencias, 2024).GetProperty("motivoNoLiquidable").GetString().Should().Be("La vigencia 2024 se encuentra en proceso fiscal");
        Vigencia_(vigencias, 2025).GetProperty("motivoNoLiquidable").ValueKind.Should().Be(JsonValueKind.Null, "la vigencia sí es liquidable");
        Vigencia_(sinMensaje.RootElement.GetProperty("items")[0].GetProperty("vigencias"), 2024).GetProperty("motivoNoLiquidable").ValueKind
            .Should().Be(JsonValueKind.Null, "sin resultado guardado no se inventa texto");
    }

    // ------------------------------------------------------------------ procesos fiscales (contrato del webhook §4.2.1)

    [Fact]
    public async Task Vigencia_con_procesos_fiscales_los_publica_y_activa_coactivo_por_fiscal_processes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var limite = new DateOnly(2027, 3, 1);
        const string consulta = """
            {"id":"c-1","status":"succeeded","result":{"status":"con_deuda","warnings":[],"pendingPeriods":[
              {"period":2024,"totalToPay":300000,"fiscalProcesses":[
                {"code":null,"description":"Cobro Coactivo - Auto de Apertura (Cobro Coactivo)","status":"EN PROCESO","resolutionNumber":"2024001234567"},
                {"code":null,"description":"Mandamiento de pago","status":"CERRADO","resolutionNumber":null}]},
              {"period":2025,"totalToPay":884000,"fiscalProcesses":[]}]}}
            """;
        await SembrarAsync(api, empresa, "VAL123", ct, new Ejecucion(Dia(5), Consulta: consulta, Departamento: "76",
            Vigencias: [new Vigencia(2024, 300_000m, limite), new Vigencia(2025, 884_000m, limite)]));
        await SembrarAsync(api, empresa, "SIN123", ct, new Ejecucion(Dia(5), Vigencias: [new Vigencia(2025, 884_000m, limite)]));

        using var json = await EjecucionesAsync(api, empresa, "VAL123", ct);
        using var sinResultado = await EjecucionesAsync(api, empresa, "SIN123", ct);

        var vigencias = json.RootElement.GetProperty("items")[0].GetProperty("vigencias");
        var procesos = Vigencia_(vigencias, 2024).GetProperty("procesosFiscales").EnumerateArray().ToList();
        procesos.Should().HaveCount(2, "Valle manda la historia completa, también los cerrados");
        procesos[0].GetProperty("codigo").ValueKind.Should().Be(JsonValueKind.Null);
        procesos[0].GetProperty("descripcion").GetString().Should().Be("Cobro Coactivo - Auto de Apertura (Cobro Coactivo)");
        procesos[0].GetProperty("estado").GetString().Should().Be("EN PROCESO");
        procesos[0].GetProperty("resolucion").GetString().Should().Be("2024001234567", "las resoluciones no se redactan");
        procesos[1].GetProperty("estado").GetString().Should().Be("CERRADO");
        Senal(vigencias, 2024, "COACTIVO_O_EMBARGO").GetProperty("texto").GetString().Should().Be("Proceso fiscal o de cobro coactivo");
        Vigencia_(vigencias, 2025).GetProperty("procesosFiscales").GetArrayLength().Should().Be(0);
        Senales(vigencias, 2025).Should().NotContain("COACTIVO_O_EMBARGO");
        Vigencia_(sinResultado.RootElement.GetProperty("items")[0].GetProperty("vigencias"), 2025).GetProperty("procesosFiscales")
            .ValueKind.Should().Be(JsonValueKind.Array, "siempre un arreglo, también sin resultado guardado");
    }

    // ------------------------------------------------------------------ ayudas

    private static JsonElement Vigencia_(JsonElement vigencias, int periodo) =>
        vigencias.EnumerateArray().Single(v => v.GetProperty("periodo").GetInt32() == periodo);

    private static DateTimeOffset Dia(int dia) => new(2026, 12, dia, 14, 0, 0, TimeSpan.Zero);

    private static List<string> Senales(JsonElement vigencias, int periodo) =>
        [.. vigencias.EnumerateArray().Single(v => v.GetProperty("periodo").GetInt32() == periodo)
            .GetProperty("senales").EnumerateArray().Select(s => s.GetProperty("tipo").GetString()!)];

    private static JsonElement Senal(JsonElement vigencias, int periodo, string tipo) =>
        vigencias.EnumerateArray().Single(v => v.GetProperty("periodo").GetInt32() == periodo)
            .GetProperty("senales").EnumerateArray().Single(s => s.GetProperty("tipo").GetString() == tipo);

    internal static async Task<JsonDocument> EjecucionesAsync(ApiDePrueba api, Guid empresa, string placa, CancellationToken ct, string consulta = "")
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Lector))
            .GetAsync($"/api/v1/impuestos/liquidaciones/placas/{placa}/ejecuciones{consulta}", ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        return JsonDocument.Parse(texto);
    }

    /// <summary>Una liquidación INDIVIDUAL con su ítem y su intento abierto por ejecución, todas de la misma placa de la flota.</summary>
    internal static async Task SembrarAsync(ApiDePrueba api, Guid empresa, string placa, CancellationToken ct, params Ejecucion[] ejecuciones)
    {
        var proteccion = api.App.Services.GetRequiredService<IProteccionImpuestos>();
        await using var db = api.Contexto(empresa);
        var flota = await db.Set<PlacaCompania>().SingleOrDefaultAsync(p => p.Placa == placa, ct);
        if (flota is null)
        {
            flota = new PlacaCompania { TenantId = empresa, Placa = placa, CreadaEn = ejecuciones[0].Iniciado };
            db.Add(flota);
        }

        foreach (var e in ejecuciones)
        {
            var lote = new Liquidacion
            {
                TenantId = empresa,
                Tipo = TipoLiquidacion.Individual,
                Estado = EstadoLote.CompletadoConNovedades,
                CreadaPor = Guid.NewGuid(),
                CreadaPorNombre = "Operador Prueba",
                CreadaEn = e.Iniciado,
            };
            var item = new LiquidacionItem
            {
                TenantId = empresa,
                LiquidacionId = lote.Id,
                Placa = placa,
                PlacaCompaniaId = flota.Id,
                Estado = e.Estado,
                ResultadoStatus = e.Resultado,
                TotalAPagar = e.Total,
                DepartamentoCodigo = e.Departamento,
                DepartamentoNombre = "DEPARTAMENTO " + e.Departamento,
                DocumentoTipo = "CC",
                DocumentoNumeroCifrado = e.Propietario is null ? null : proteccion.ProtegerPii(e.Propietario),
                PropietarioNombreCifrado = proteccion.ProtegerPii("PROPIETARIO PRUEBA"),
                ActualizadoEn = e.Terminado ?? e.Iniciado,
                CreadoEn = e.Iniciado,
            };
            var intento = LiquidacionItemIntento.Abrir(item, Disparo.Express, e.Iniciado, "Operador Prueba");
            intento.Estado = e.Estado;
            intento.ResultadoStatus = e.Resultado;
            intento.TotalAPagar = e.Total;
            intento.Warnings = e.Warnings;
            intento.ConsultadoEn = e.Iniciado;
            intento.TerminadoEn = e.Terminado ?? e.Iniciado;
            intento.PropietarioCifrado = item.DocumentoNumeroCifrado;
            if (e.Consulta is not null)
            {
                item.ResultadoCifrado = proteccion.ProtegerResultado(e.Consulta);
                intento.ResultadoCifrado = item.ResultadoCifrado;
            }

            db.AddRange(lote, item, intento);
            foreach (var v in e.Vigencias ?? [])
            {
                db.Add(new LiquidacionPeriodo
                {
                    ItemId = item.Id,
                    TenantId = empresa,
                    IntentoNumero = 1,
                    Periodo = v.Periodo.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Avaluo = v.Avaluo,
                    Impuesto = v.Impuesto,
                    TotalAPagar = v.Total,
                    Vencimiento = v.FechaLimite,
                    NoLiquidable = v.NoLiquidable,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }
}

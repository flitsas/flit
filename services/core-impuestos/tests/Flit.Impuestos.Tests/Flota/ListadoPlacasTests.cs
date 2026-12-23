using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using E = Flit.Impuestos.Tests.Flota.EjecucionesPlacaTests;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (C1) — <c>GET /liquidaciones/placas</c> en SQL: una fila por placa con su última ejecución (express y lote), origen
/// express, filtros, <c>pageSize</c> hasta 100 (400 PAGINACION_INVALIDA) y aislamiento entre compañías.
/// </summary>
/// <example>
/// <code>
/// var flota = await EntornoFlota.CrearAsync(api, ct, "AAA001", "AAA002");
/// using var json = await PlacasAsync(api, flota.Empresa, ct, "?origen=express");
/// </code>
/// </example>
public sealed class ListadoPlacasTests
{
    private static readonly string[] Lector = [Permisos.LiquidacionesVer];
    private static readonly DateTimeOffset Hoy = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task C1_una_fila_por_placa_con_su_ultima_ejecucion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var lote = Enumerable.Range(1, 18).Select(n => $"LOT{n:000}").ToArray();
        var flota = await EntornoFlota.CrearAsync(api, ct, lote);
        await E.SembrarAsync(api, flota.Empresa, "ABC123", ct, new E.Ejecucion(Hoy.AddDays(-2)), new E.Ejecucion(Hoy.AddDays(-1), Total: 10m));
        await E.SembrarAsync(api, flota.Empresa, "XYZ789", ct, new E.Ejecucion(Hoy.AddDays(-1)));

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?pageSize=100");

        var filas = json.RootElement.GetProperty("items").EnumerateArray().ToList();
        json.RootElement.GetProperty("total").GetInt32().Should().Be(20);
        filas.Should().HaveCount(20);
        filas.Select(f => f.GetProperty("placa").GetString()).Should().OnlyHaveUniqueItems();
        var abc = filas.Single(f => f.GetProperty("placa").GetString() == "ABC123");
        abc.GetProperty("total").GetDecimal().Should().Be(10m, "trae la última ejecución, no la primera");
        abc.GetProperty("ejecuciones").GetInt32().Should().Be(2);
        abc.GetProperty("origenes").EnumerateArray().Select(o => o.GetString()).Should().Equal("EXPRESS");
        abc.GetProperty("ejecucionId").GetGuid().Should().NotBeEmpty();
        abc.GetProperty("itemId").GetGuid().Should().NotBeEmpty();
        abc.GetProperty("marca").GetString().Should().Be("EXITOSA");
        var deLote = filas.Single(f => f.GetProperty("placa").GetString() == "LOT001");
        deLote.GetProperty("origenes").EnumerateArray().Select(o => o.GetString()).Should().Equal("LOTE");
        deLote.GetProperty("liquidacionId").GetGuid().Should().Be(flota.LoteId);
    }

    [Fact]
    public async Task C1_origen_express_deja_solo_las_placas_con_ejecucion_express()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        await E.SembrarAsync(api, flota.Empresa, "XYZ789", ct, new E.Ejecucion(Hoy.AddDays(-1)));

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?origen=express");

        json.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("XYZ789");
        json.RootElement.GetProperty("total").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task C1_una_placa_de_lote_y_express_es_una_fila_con_los_dos_origenes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        await E.SembrarAsync(api, flota.Empresa, "ABC123", ct, new E.Ejecucion(DateTimeOffset.UtcNow.AddDays(30), Estado: EstadoItem.Error, Resultado: null, Total: null));

        using var json = await PlacasAsync(api, flota.Empresa, ct);

        var fila = json.RootElement.GetProperty("items").EnumerateArray().Single();
        fila.GetProperty("origenes").EnumerateArray().Select(o => o.GetString()).Should().BeEquivalentTo(["EXPRESS", "LOTE"]);
        fila.GetProperty("estado").GetString().Should().Be("ERROR", "la última ejecución es la express");
        fila.GetProperty("ejecuciones").GetInt32().Should().Be(3, "el ítem del lote va en su intento 2 y la express en el 1");
    }

    [Fact]
    public async Task C1_filtra_por_estado_y_prefijo_de_placa_y_ordena_por_placa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "KKK002", "KKK001", "MMM001");
        await E.SembrarAsync(api, flota.Empresa, "KKK003", ct, new E.Ejecucion(Hoy.AddDays(-1), Estado: EstadoItem.Error, Resultado: null));

        using var porPrefijo = await PlacasAsync(api, flota.Empresa, ct, "?placa=kkk&orden=placa");
        using var conError = await PlacasAsync(api, flota.Empresa, ct, "?estado=ERROR");

        porPrefijo.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("KKK001", "KKK002", "KKK003");
        conError.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("KKK003");
    }

    [Fact]
    public async Task C1_page_size_mayor_que_100_responde_400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        using var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Lector))
            .GetAsync("/api/v1/impuestos/liquidaciones/placas?pageSize=500", ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("PAGINACION_INVALIDA");
    }

    [Fact]
    public async Task C1_no_trae_placas_de_otra_compania()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var propia = await EntornoFlota.CrearAsync(api, ct, "PRO001");
        var ajena = await EntornoFlota.CrearAsync(api, ct, "AJE001");
        await E.SembrarAsync(api, ajena.Empresa, "AJE002", ct, new E.Ejecucion(Hoy.AddDays(-1)));

        using var json = await PlacasAsync(api, propia.Empresa, ct, "?pageSize=100");

        json.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("PRO001");
        await using var db = ajena.Contexto();
        (await db.Set<PlacaCompania>().CountAsync(ct)).Should().Be(2, "la ajena sí tiene sus placas");
    }

    // ------------------------------------------------------------------ situación (Kyverum A y B)

    [Fact]
    public async Task Situacion_por_placa_con_la_ultima_exitosa_y_ultima_fallida()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EscenarioSituacionesAsync(api, ct);

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?pageSize=100");

        var filas = json.RootElement.GetProperty("items").EnumerateArray().ToDictionary(f => f.GetProperty("placa").GetString()!);
        filas.Keys.Should().BeEquivalentTo(["LOT001", "DEU001", "DEU002", "PAZ001", "SIN001", "COB001", "CUR001", "ERR001", "COA001"],
            "sin filtro se excluyen las NO_APLICA (servicio público)");
        json.RootElement.GetProperty("total").GetInt32().Should().Be(9);
        Situacion(filas["DEU001"]).Should().Be("CON_DEUDA");
        filas["DEU001"].GetProperty("situacionTotal").GetDecimal().Should().Be(500m, "el total es el de la última exitosa");
        filas["DEU001"].GetProperty("ultimaFallida").GetBoolean().Should().BeTrue("la más reciente es posterior y falló");
        filas["DEU001"].GetProperty("estado").GetString().Should().Be("ERROR", "estado sigue siendo el de la última ejecución");
        filas["DEU001"].GetProperty("total").ValueKind.Should().Be(JsonValueKind.Null, "total sigue siendo el de la última ejecución");
        Situacion(filas["DEU002"]).Should().Be("CON_DEUDA");
        filas["DEU002"].GetProperty("situacionTotal").ValueKind.Should().Be(JsonValueKind.Null, "con deuda sin valor del portal");
        filas["DEU002"].GetProperty("ultimaFallida").GetBoolean().Should().BeFalse();
        Situacion(filas["PAZ001"]).Should().Be("AL_DIA");
        Situacion(filas["SIN001"]).Should().Be("SIN_OBLIGACION");
        Situacion(filas["COB001"]).Should().Be("SIN_COBERTURA");
        filas["COB001"].GetProperty("ultimaFallida").GetBoolean().Should().BeFalse("no hay exitosa");
        filas["COB001"].GetProperty("situacionTotal").ValueKind.Should().Be(JsonValueKind.Null);
        Situacion(filas["CUR001"]).Should().Be("EN_CURSO");
        Situacion(filas["ERR001"]).Should().Be("SIN_INFORMACION");
        Situacion(filas["COA001"]).Should().Be("COACTIVO", "una obligación NO_LIQUIDABLE con proceso fiscal manda sobre CON_DEUDA");
        filas["COA001"].GetProperty("situacionTotal").GetDecimal().Should().Be(100m);
        Situacion(filas["LOT001"]).Should().Be("CON_DEUDA");
    }

    [Theory]
    [InlineData("NO_APLICA", "PUB001")]
    [InlineData("CON_DEUDA", "COA001,DEU001,DEU002,LOT001")]
    [InlineData("COACTIVO", "COA001")]
    [InlineData("AL_DIA", "PAZ001")]
    [InlineData("SIN_OBLIGACION", "SIN001")]
    [InlineData("SIN_INFORMACION", "COB001,CUR001,ERR001")]
    public async Task Filtro_situacion_deja_solo_las_placas_de_esa_situacion(string situacion, string esperadas)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EscenarioSituacionesAsync(api, ct);

        using var json = await PlacasAsync(api, flota.Empresa, ct, $"?situacion={situacion}&orden=placa&pageSize=100");

        json.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal(esperadas.Split(','));
        json.RootElement.GetProperty("total").GetInt32().Should().Be(esperadas.Split(',').Length);
    }

    [Fact]
    public async Task Filtro_situacion_se_combina_con_los_demas_y_un_valor_invalido_responde_400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EscenarioSituacionesAsync(api, ct);

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?situacion=CON_DEUDA&origen=express&placa=DEU&orden=placa");
        using var r = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: Lector))
            .GetAsync("/api/v1/impuestos/liquidaciones/placas?situacion=EN_CURSO", ct);

        json.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString()).Should().Equal("DEU001", "DEU002");
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest, "EN_CURSO es una situación de la fila, no un valor del filtro");
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("FILTRO_INVALIDO");
    }

    [Fact]
    public async Task Sin_situacion_el_filtro_estado_NO_APLICA_lista_las_NO_APLICA()
    {
        // Revisión M-5: la exclusión por defecto de las NO_APLICA no anula el filtro de estado.
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EscenarioSituacionesAsync(api, ct);

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?estado=NO_APLICA");

        json.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString()).Should().Equal("PUB001");
        json.RootElement.GetProperty("total").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Filtro_situacion_COACTIVO_no_suma_placas_ni_obligaciones_de_otra_compania()
    {
        // Revisión M-6: otra compañía con las mismas placas y obligaciones coactivas no cambia la situación de las propias.
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EscenarioSituacionesAsync(api, ct);
        await AjenaConCoactivoAsync(api, ct);

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?situacion=COACTIVO&pageSize=100");

        var filas = json.RootElement.GetProperty("items").EnumerateArray().ToList();
        filas.Select(f => f.GetProperty("placa").GetString()).Should().Equal(["COA001"], "DEU001 es coactivo solo en la otra compañía");
        filas[0].GetProperty("situacionTotal").GetDecimal().Should().Be(100m, "el total de la propia, no el de la ajena");
        json.RootElement.GetProperty("total").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task COACTIVO_se_define_por_procesos_fiscales_de_una_obligacion_abierta_y_no_por_NO_LIQUIDABLE()
    {
        // Contrato del webhook §4.2.1: COACTIVO = alguna obligación ABIERTA o NO_LIQUIDABLE cuya última observación trae procesos
        // fiscales. Una NO_LIQUIDABLE sin procesos queda CON_DEUDA; una liquidada con procesos sí es COACTIVO; una cerrada no.
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EscenarioProcesosFiscalesAsync(api, ct);

        using var todas = await PlacasAsync(api, flota.Empresa, ct, "?pageSize=100");
        using var coactivo = await PlacasAsync(api, flota.Empresa, ct, "?situacion=COACTIVO&orden=placa");
        using var conDeuda = await PlacasAsync(api, flota.Empresa, ct, "?situacion=CON_DEUDA&orden=placa&placa=P");

        var filas = todas.RootElement.GetProperty("items").EnumerateArray().ToDictionary(f => f.GetProperty("placa").GetString()!);
        Situacion(filas["PNL001"]).Should().Be("CON_DEUDA", "NO_LIQUIDABLE sin procesos fiscales ya no es cobro coactivo");
        Situacion(filas["PNL002"]).Should().Be("CON_DEUDA");
        filas["PNL001"].GetProperty("situacionTotal").ValueKind.Should().Be(JsonValueKind.Null);
        Situacion(filas["PFA001"]).Should().Be("COACTIVO", "una vigencia liquidada (ABIERTA) con procesos fiscales sí lo es");
        filas["PFA001"].GetProperty("situacionTotal").GetDecimal().Should().Be(300m);
        Situacion(filas["PFN001"]).Should().Be("COACTIVO");
        Situacion(filas["PFC001"]).Should().Be("AL_DIA", "una obligación ya cerrada con procesos no cuenta");
        coactivo.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString()).Should().Equal("PFA001", "PFN001");
        conDeuda.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("PFA001", "PFN001", "PNL001", "PNL002");
    }

    private static string? Situacion(JsonElement fila) => fila.GetProperty("situacion").GetString();

    /// <summary>
    /// Flota de procesos fiscales: LOT001 (lote, con deuda), PNL001 (con deuda sin valor y una obligación NO_LIQUIDABLE sin procesos),
    /// PNL002 (con deuda 50 y una NO_LIQUIDABLE sin procesos),
    /// PFA001 (con deuda 300 y una obligación ABIERTA con procesos), PFN001 (con deuda sin valor y una NO_LIQUIDABLE con procesos) y
    /// PFC001 (paz y salvo y una obligación PAGADA que tuvo procesos).
    /// </summary>
    internal static async Task<EntornoFlota> EscenarioProcesosFiscalesAsync(ApiDePrueba api, CancellationToken ct)
    {
        var flota = await EntornoFlota.CrearAsync(api, ct, "LOT001");
        await E.SembrarAsync(api, flota.Empresa, "PNL001", ct, new E.Ejecucion(Hoy.AddDays(-2), Total: null));
        await E.SembrarAsync(api, flota.Empresa, "PNL002", ct, new E.Ejecucion(Hoy.AddDays(-2), Total: 50m));
        await E.SembrarAsync(api, flota.Empresa, "PFA001", ct, new E.Ejecucion(Hoy.AddDays(-2), Total: 300m));
        await E.SembrarAsync(api, flota.Empresa, "PFN001", ct, new E.Ejecucion(Hoy.AddDays(-2), Total: null));
        await E.SembrarAsync(api, flota.Empresa, "PFC001", ct, new E.Ejecucion(Hoy.AddDays(-2), Resultado: "paz_y_salvo", Total: 0m));
        await using var db = flota.Contexto();
        var placas = await db.Set<PlacaCompania>().ToDictionaryAsync(p => p.Placa, p => p.Id, ct);
        db.Add(Obligacion(flota.Empresa, placas["PNL001"], conProceso: false));
        db.Add(Obligacion(flota.Empresa, placas["PNL002"], conProceso: false));
        db.Add(Obligacion(flota.Empresa, placas["PFA001"], EstadosObligacion.Abierta));
        db.Add(Obligacion(flota.Empresa, placas["PFN001"]));
        db.Add(Obligacion(flota.Empresa, placas["PFC001"], EstadosObligacion.Pagada));
        await db.SaveChangesAsync(ct);
        return flota;
    }

    /// <summary>
    /// Otra compañía con DEU001 y COA001 (las mismas placas del escenario) y AJE001, ejecuciones con deuda y una obligación
    /// NO_LIQUIDABLE con procesos fiscales por placa: nada de eso debe verse en la compañía del escenario.
    /// </summary>
    internal static async Task<EntornoFlota> AjenaConCoactivoAsync(ApiDePrueba api, CancellationToken ct)
    {
        var ajena = await EntornoFlota.CrearAsync(api, ct, "DEU001", "COA001", "AJE001");
        await E.SembrarAsync(api, ajena.Empresa, "COA001", ct, new E.Ejecucion(Hoy.AddDays(-1), Total: 7_000m));
        await E.SembrarAsync(api, ajena.Empresa, "AJE001", ct, new E.Ejecucion(Hoy.AddDays(-1), Total: 9_000m));
        await using var db = ajena.Contexto();
        foreach (var placa in await db.Set<PlacaCompania>().ToListAsync(ct))
            db.Add(Obligacion(ajena.Empresa, placa.Id));
        await db.SaveChangesAsync(ct);
        return ajena;
    }

    /// <summary>Obligación 2024 de la placa; por defecto NO_LIQUIDABLE con procesos fiscales (cobro coactivo).</summary>
    private static ObligacionFiscal Obligacion(Guid empresa, Guid placaCompaniaId, string estado = EstadosObligacion.NoLiquidable, bool conProceso = true)
    {
        var ahora = DateTimeOffset.UtcNow;
        return new ObligacionFiscal
        {
            TenantId = empresa,
            PlacaCompaniaId = placaCompaniaId,
            Vigencia = 2024,
            DepartamentoCodigo = "05",
            Estado = estado,
            ConProcesoFiscal = conProceso,
            PrimerIntentoId = Guid.NewGuid(),
            PrimeraObservacion = ahora,
            UltimoIntentoDeudaId = Guid.NewGuid(),
            UltimaObservacionDeuda = ahora,
            ActualizadoEn = ahora,
        };
    }

    /// <summary>
    /// Flota con una placa por situación: LOT001 (lote, con deuda, sin departamento), DEU001 (exitosa con deuda y luego ERROR),
    /// DEU002 (con deuda sin valor), PAZ001, SIN001, COB001 (departamento 25 no habilitado), CUR001 (ENVIADO), ERR001, COA001
    /// (con deuda y una obligación NO_LIQUIDABLE con procesos fiscales) y PUB001 (NO_APLICA).
    /// </summary>
    internal static async Task<EntornoFlota> EscenarioSituacionesAsync(ApiDePrueba api, CancellationToken ct)
    {
        var flota = await EntornoFlota.CrearAsync(api, ct, "LOT001");
        await E.SembrarAsync(api, flota.Empresa, "DEU001", ct,
            new E.Ejecucion(Hoy.AddDays(-3), Total: 500m),
            new E.Ejecucion(Hoy.AddDays(-1), Estado: EstadoItem.Error, Resultado: null, Total: null));
        await E.SembrarAsync(api, flota.Empresa, "DEU002", ct, new E.Ejecucion(Hoy.AddDays(-2), Total: null));
        await E.SembrarAsync(api, flota.Empresa, "PAZ001", ct, new E.Ejecucion(Hoy.AddDays(-2), Resultado: "paz_y_salvo", Total: 0m));
        await E.SembrarAsync(api, flota.Empresa, "SIN001", ct, new E.Ejecucion(Hoy.AddDays(-2), Resultado: "sin_obligacion", Total: null));
        await E.SembrarAsync(api, flota.Empresa, "COB001", ct,
            new E.Ejecucion(Hoy.AddDays(-2), Estado: EstadoItem.DepartamentoNoHabilitado, Resultado: null, Total: null, Departamento: "25"));
        await E.SembrarAsync(api, flota.Empresa, "CUR001", ct, new E.Ejecucion(Hoy.AddDays(-2), Estado: EstadoItem.Enviado, Resultado: null, Total: null));
        await E.SembrarAsync(api, flota.Empresa, "ERR001", ct, new E.Ejecucion(Hoy.AddDays(-2), Estado: EstadoItem.Error, Resultado: null, Total: null));
        await E.SembrarAsync(api, flota.Empresa, "COA001", ct, new E.Ejecucion(Hoy.AddDays(-2), Total: 100m));
        await E.SembrarAsync(api, flota.Empresa, "PUB001", ct, new E.Ejecucion(Hoy.AddDays(-2), Estado: EstadoItem.NoAplica, Resultado: null, Total: null));
        await using var db = flota.Contexto();
        var coa = await db.Set<PlacaCompania>().SingleAsync(p => p.Placa == "COA001", ct);
        db.Add(Obligacion(flota.Empresa, coa.Id));
        await db.SaveChangesAsync(ct);
        return flota;
    }

    internal static async Task<JsonDocument> PlacasAsync(ApiDePrueba api, Guid empresa, CancellationToken ct, string consulta = "")
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Lector))
            .GetAsync($"/api/v1/impuestos/liquidaciones/placas{consulta}", ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        return JsonDocument.Parse(texto);
    }
}

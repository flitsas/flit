using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E10, E11, E12) — reportes de flota en <c>/reportes/{tipo}</c>: Problemas RUNT y Datos faltantes; Liquidaciones de
/// flota y Dirección aplicada; Estados de pago e Historial de reprocesos. Vista global del Super Admin con la columna Compañía,
/// aislamiento entre compañías, situación por fecha límite y ventana, fuente del pago, tope de 100 por página y 403 sin permiso.
/// </summary>
/// <example>
/// <code>
/// using var json = await LeerAsync(api, flota.Empresa, "flota-runt", ct);
/// </code>
/// </example>
public sealed class ReportesFlotaTests
{
    private const string Ruta = "/api/v1/impuestos/reportes/";
    private static readonly string[] Ver = [Permisos.ReportesVer];

    [Fact]
    public async Task E10_problemas_runt_solo_de_la_ultima_ejecucion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "RNT001", "RNT002", "RNT003", "RNT004");
        for (var i = 0; i < 4; i++)
            await FalloRuntAsync(api, flota.Items[i].Id, "vehicleModel", ct);
        await ItemPosteriorAsync(flota, 3, "EXITOSO", ct);

        using var json = await LeerAsync(api, flota.Empresa, "flota-runt", ct);

        var filas = Filas(json);
        filas.Select(f => f.GetProperty("placa").GetString()).Should().BeEquivalentTo(["RNT001", "RNT002", "RNT003"]);
        filas.Should().OnlyContain(f => f.GetProperty("problema").GetString() == "runt_datos_incompletos"
            && f.GetProperty("datoFaltante").GetString() == "vehicleModel" && f.GetProperty("intentosRunt").GetInt32() == 2);
        Columnas(json).Should().NotContain(["propietarioNombre", "documentoNumero", "empresa"]);
    }

    [Fact]
    public async Task E10_datos_faltantes_por_departamento_y_vista_global()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "DFX001");
        await FalloRuntAsync(api, flota.Items[0].Id, "documentNumber", ct);

        using var json = await LeerAsync(api, flota.Empresa, "flota-datos-faltantes", ct);
        var filas = Filas(json);
        filas.Should().Contain(f => f.GetProperty("bloque").GetString() == "PLACA" && f.GetProperty("placa").GetString() == "DFX001");
        var depto = filas.Single(f => f.GetProperty("bloque").GetString() == "DEPARTAMENTO" && f.GetProperty("departamento").GetString() == "05");
        depto.GetProperty("tieneContacto").GetBoolean().Should().BeFalse();
        depto.GetProperty("placasAfectadas").GetInt32().Should().Be(1);

        using var sa = await JsonAsync(api, api.Token(superAdmin: true, tipoEmpresa: "FLIT"), "flota-runt?placa=DFX001", ct);
        Columnas(sa).Should().StartWith("empresa");
        Filas(sa).Should().ContainSingle().Which.GetProperty("empresa").GetProperty("id").GetGuid().Should().Be(flota.Empresa);
    }

    [Fact]
    public async Task E10_sin_permiso_responde_403()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        using var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: [Permisos.LiquidacionesVer])).GetAsync(Ruta + "flota-runt", ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task E11_liquidaciones_de_flota_con_vigencias_y_deuda_sin_cuantificar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "LQF001");
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        await EntornoLibro.ObligacionAsync(flota, 0, 2025, ct, o => o.VencimientoRecibo = hoy.AddDays(20));
        await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct, o => o.VencimientoRecibo = hoy.AddDays(5));
        await EntornoLibro.ObligacionAsync(flota, 0, 2024, ct, o => { o.Estado = EstadosObligacion.NoLiquidable; o.TotalUltimo = null; });

        using var json = await LeerAsync(api, flota.Empresa, "flota-liquidaciones", ct);

        var fila = Filas(json).Single();
        fila.GetProperty("vigenciasAbiertas").GetInt32().Should().Be(2);
        fila.GetProperty("deudaSinCuantificar").GetBoolean().Should().BeTrue();
        fila.GetProperty("proximaFechaLimite").GetString().Should().Be(hoy.AddDays(5).ToString("yyyy-MM-dd"));
        fila.GetProperty("totalAdeudado").GetDecimal().Should().Be(1_768_000m);
    }

    [Fact]
    public async Task E11_direccion_aplicada_sin_valores_y_aislamiento()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EntornoFlota.CrearAsync(api, ct, "DIR001");
        var b = await EntornoFlota.CrearAsync(api, ct, "DIR002");
        foreach (var f in new[] { a, b })
        {
            await SqlFlota.EjecutarAsync(api, """
                SELECT set_config('impuestos.reescribir_intentos', 'on', true);
                UPDATE impuestos.liquidacion_item_intentos SET origen_direccion = 'CONFIGURACION', origen_correo = 'RUNT', origen_telefono = 'NINGUNO',
                  contacto_nombre = 'Sede Antioquia', iniciado_en = now() WHERE tenant_id = @t;
                """, ct, ("t", f.Empresa));
        }

        using var json = await LeerAsync(api, a.Empresa, "flota-contacto", ct);

        var filas = Filas(json);
        filas.Should().ContainSingle().Which.GetProperty("placa").GetString().Should().Be("DIR001");
        var fila = filas[0];
        fila.GetProperty("direccion").GetString().Should().Be("CONFIGURACION");
        fila.GetProperty("correo").GetString().Should().Be("RUNT");
        fila.GetProperty("telefono").GetString().Should().Be("NINGUNO");
        fila.GetProperty("contacto").GetString().Should().Be("Sede Antioquia");
    }

    [Fact]
    public async Task E12_situacion_por_fecha_limite_y_fuente_del_pago()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "PAG001", "PAG002", "PAG003");
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));
        await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct, o => o.VencimientoRecibo = hoy.AddDays(10));
        await EntornoLibro.ObligacionAsync(flota, 1, 2026, ct, o => { o.VencimientoRecibo = null; o.DepartamentoCodigo = "63"; o.DescuentoUltimo = null; });
        await EntornoLibro.ObligacionAsync(flota, 2, 2025, ct, o => { o.Estado = EstadosObligacion.Pagada; o.PagoFuente = FuentesPago.Inferido; o.ValorPagado = 884_000m; });
        await EntornoLibro.ObligacionAsync(flota, 2, 2024, ct, o => { o.Estado = EstadosObligacion.Pagada; o.PagoFuente = FuentesPago.Portal; o.ValorPagado = 800_000m; });
        await EntornoLibro.ObligacionAsync(flota, 2, 2023, ct, o => { o.Estado = EstadosObligacion.Pagada; o.PagoFuente = FuentesPago.Manual; o.ValorPagado = 700_000m; });

        using var json = await LeerAsync(api, flota.Empresa, "flota-pagos", ct);

        var filas = Filas(json);
        filas.Should().HaveCount(5).And.OnlyContain(f => f.GetProperty("obligacionId").ValueKind == JsonValueKind.String);
        filas.Single(f => f.GetProperty("placa").GetString() == "PAG001").GetProperty("situacion").GetString().Should().Be("POR_VENCER");
        var quindio = filas.Single(f => f.GetProperty("placa").GetString() == "PAG002");
        quindio.GetProperty("situacion").GetString().Should().Be("SIN_FECHA_LIMITE");
        quindio.GetProperty("descuentoInformado").ValueKind.Should().Be(JsonValueKind.Null, "sin dato, nunca 0");
        filas.Where(f => f.GetProperty("estado").GetString() == "PAGADA").Select(f => f.GetProperty("fuentePago").GetString())
            .Should().BeEquivalentTo(["INFERIDO", "PORTAL", "MANUAL"]);
    }

    [Fact]
    public async Task E12_historial_de_reprocesos_y_tope_de_pagina()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "RPR001");
        var item = flota.Items[0].Id;
        await SqlFlota.EjecutarAsync(api, """
            SELECT set_config('impuestos.reescribir_intentos', 'on', true);
            UPDATE impuestos.liquidacion_item_intentos SET iniciado_en = now() - interval '4 hours' WHERE item_id = @i AND numero = 1;
            INSERT INTO impuestos.liquidacion_item_intentos (id, item_id, tenant_id, numero, estado, registrado_en, disparo, iniciado_en, terminado_en, abierto, iniciado_por, resultado_status, warnings)
            VALUES (gen_random_uuid(), @i, @t, 2, 'ERROR', now(), 'REPROCESO', now() - interval '3 hours', now() - interval '3 hours', false, 'Ana Operadora', NULL, '[]'),
                   (gen_random_uuid(), @i, @t, 3, 'EXITOSO', now(), 'REPROCESO', now() - interval '2 hours', now() - interval '2 hours', false, 'Ana Operadora', 'con_deuda', '[]'),
                   (gen_random_uuid(), @i, @t, 4, 'EXITOSO', now(), 'LIQUIDAR_AHORA', now() - interval '1 hours', now() - interval '1 hours', true, 'Luis Gestor', 'paz_y_salvo', '[]');
            """, ct, ("i", item), ("t", flota.Empresa));

        using var json = await LeerAsync(api, flota.Empresa, "flota-reprocesos", ct);

        var filas = Filas(json);
        filas.Should().HaveCount(3);
        filas.Select(f => f.GetProperty("disparo").GetString()).Should().BeEquivalentTo(["REPROCESO", "REPROCESO", "LIQUIDAR_AHORA"]);
        filas.Should().OnlyContain(f => f.GetProperty("usuario").GetString()!.Length > 0 && f.GetProperty("estadoAnterior").ValueKind == JsonValueKind.String);
        filas.Single(f => f.GetProperty("disparo").GetString() == "LIQUIDAR_AHORA").GetProperty("resultado").GetString().Should().Be("paz_y_salvo");

        using var r = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: Ver)).GetAsync(Ruta + "flota-pagos?pageSize=101", ct);
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    internal static async Task FalloRuntAsync(Api.ApiDePrueba api, Guid item, string campo, CancellationToken ct) =>
        await SqlFlota.EjecutarAsync(api, """
            UPDATE impuestos.liquidacion_items SET estado = 'DATOS_INCOMPLETOS', capa_fallo = 'RUNT', error_codigo = 'runt_datos_incompletos',
              error_clase = 'CORREGIR_DATOS', campo_faltante = @c, intentos_runt = 2, departamento_codigo = '05', resultado_status = NULL, total_a_pagar = NULL WHERE id = @i
            """, ct, ("i", item), ("c", campo));

    /// <summary>Una ejecución posterior de la placa (otro lote) en el estado dado.</summary>
    private static async Task ItemPosteriorAsync(EntornoFlota flota, int placa, string estado, CancellationToken ct)
    {
        var lote = await flota.LoteAsync(TipoLiquidacion.Individual, ct);
        await SqlFlota.EjecutarAsync(flota.Api, """
            INSERT INTO impuestos.liquidacion_items (id, liquidacion_id, tenant_id, placa, placa_compania_id, estado, actualizado_en, creado_en, numero_intento, warnings, resultado_status)
            VALUES (gen_random_uuid(), @l, @t, @p, @pc, @e, now() + interval '1 minute', now() + interval '1 minute', 1, '{}', 'paz_y_salvo')
            """, ct, ("l", lote), ("t", flota.Empresa), ("p", flota.Items[placa].Placa), ("pc", flota.Items[placa].PlacaCompaniaId!.Value), ("e", (object)estado));
    }

    internal static Task<JsonDocument> LeerAsync(Api.ApiDePrueba api, Guid empresa, string tipo, CancellationToken ct) =>
        JsonAsync(api, api.Token(empresa: empresa, permisos: Ver), tipo, ct);

    private static async Task<JsonDocument> JsonAsync(Api.ApiDePrueba api, string token, string tipo, CancellationToken ct)
    {
        using var r = await api.Cliente(token).GetAsync(Ruta + tipo, ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        return JsonDocument.Parse(cuerpo);
    }

    internal static List<JsonElement> Filas(JsonDocument json) => [.. json.RootElement.GetProperty("items").EnumerateArray()];

    private static List<string> Columnas(JsonDocument json) =>
        [.. json.RootElement.GetProperty("columnas").EnumerateArray().Select(c => c.GetProperty("clave").GetString()!)];
}

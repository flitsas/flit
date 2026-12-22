using System.Text.Json;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>Saldo y «alcanza N días» en habilitaciones, recargas recientes y envíos programados fallidos (Inicio del administrador de FLIT).</summary>
public sealed class UltimaTandaInicioTests : BaseEnvios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web);

    private static string Json(object? v) => JsonSerializer.Serialize(v, OpcionesJson);

    private static Alcance AdminA => new(false, Semilla.ClienteA, "admin-a") { EsAdminCompania = true };

    private static int Comandos(RegistroCapturado log) => log.Lineas.Count(l => l.Contains("Executed DbCommand", StringComparison.Ordinal));

    // ---------- 1. Saldo y alcanza días ----------

    [Fact]
    public async Task Habilitaciones_TraenSaldoEnPesosYLosDiasQueAlcanza_PorHabilitacion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10, precio: 900m);
        await HabilitarAsync(Semilla.ClienteB, cupo: 10, precio: 900m, nombre: "Cliente Dos SAS");
        await ConsultarAsync(Semilla.ClienteA, "A-1");
        await ConsultarAsync(Semilla.ClienteA, "A-2");
        await using var db = NuevoContexto();

        var lista = await Habilitaciones(db).ListarAsync(null, false, 1, 50, Ct);

        var a = lista.Single(v => v.TenantId == Semilla.ClienteA);
        // 8 cupos × 900 = 7.200; gasto de 28 días = 1.800 → 64,28 por día → alcanza 112 días.
        (a.Saldo, a.AlcanzaDias).Should().Be((7200m, 112));
        var b = lista.Single(v => v.TenantId == Semilla.ClienteB);
        (b.Saldo, b.AlcanzaDias).Should().Be((9000m, null), "sin consumo no hay ritmo");
    }

    [Fact]
    public async Task Habilitaciones_AlcanzaDiasSeRedondeaHaciaAbajo_YTieneTopeDe9999_YElClienteNoLoRecibe()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 1_000_000, precio: 900m);
        await HabilitarAsync(Semilla.ClienteB, cupo: 7, precio: 900m, nombre: "Cliente Dos SAS");
        await ConsultarAsync(Semilla.ClienteA, "A-1");
        await ConsultarAsync(Semilla.ClienteB, "B-1");
        await ConsultarAsync(Semilla.ClienteB, "B-2");
        await ConsultarAsync(Semilla.ClienteB, "B-3");
        await using var db = NuevoContexto();

        var lista = await Habilitaciones(db).ListarAsync(null, false, 1, 50, Ct);
        var cliente = await Habilitaciones(db).ListarAsync(Semilla.ClienteB, true, 1, 50, Ct);

        lista.Single(v => v.TenantId == Semilla.ClienteA).AlcanzaDias.Should().Be(9999);
        // B: restan 4 cupos = 3.600; gasto 2.700 → 3600 × 28 / 2700 = 37,33 → 37.
        lista.Single(v => v.TenantId == Semilla.ClienteB).AlcanzaDias.Should().Be(37);
        cliente.Should().ContainSingle().Which.Should().Match<HabilitacionVista>(v => v.Saldo == null && v.AlcanzaDias == null);
    }

    [Fact]
    public async Task Habilitaciones_SeMantieneElTopeDe50PorPagina_YElGastoSeLeeEnUnaConsulta()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10);
        var log = new RegistroCapturado();
        await using var db = NuevoContexto(log.ComoFabrica());

        var lista = await new HabilitacionesHandler(
            new CatalogoRepositorio(db), new HabilitacionesRepositorio(db), new PreciosPactadosRepositorio(db), Contador, Reloj,
            Semilla.Log<HabilitacionesHandler>()).ListarAsync(null, false, 1, 500, Ct);

        lista.Should().HaveCount(1);
        log.Lineas.Count(l => l.Contains("usage_records", StringComparison.Ordinal) && l.Contains("Executed DbCommand", StringComparison.Ordinal)).Should().Be(1);
    }

    // ---------- 2. Recargas recientes ----------

    private async Task SembrarRecargasAsync()
    {
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10, nombre: "Cliente Uno SAS");
        await HabilitarAsync(Semilla.ClienteB, cupo: 10, nombre: "Cliente Dos SAS");
        await using var db = NuevoContexto();
        // Nov 30 23:00 en Colombia (mes anterior), Dic 1 01:00 y Dic 2 04:00 en Colombia.
        foreach (var (tenant, instante) in new[]
        {
            (Semilla.ClienteA, new DateTimeOffset(2026, 12, 1, 4, 0, 0, TimeSpan.Zero)),
            (Semilla.ClienteA, new DateTimeOffset(2026, 12, 1, 6, 0, 0, TimeSpan.Zero)),
            (Semilla.ClienteB, new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)),
        })
        {
            var h = await db.Habilitaciones.FirstAsync(x => x.TenantId == tenant, Ct);
            db.Recargas.Add(h.Recargar(4500m, "admin-secreto", instante));
        }

        await db.SaveChangesAsync(Ct);
    }

    private async Task<ResultadoOperacion<ReporteRecargasRecientes>> RecientesAsync(Alcance quien, Guid? tenant = null, DateTimeOffset? desde = null, DateTimeOffset? hasta = null)
    {
        await using var db = NuevoContexto();
        return await new RecargasRecientesHandler(new HabilitacionesRepositorio(db), Reloj).ListarAsync(quien, tenant, desde, hasta, Ct);
    }

    [Fact]
    public async Task RecargasRecientes_ListaDeMasNuevaAMasVieja_ConElTotalDelMesEnHoraDeColombia_SinUsuarios()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarRecargasAsync();

        var r = await RecientesAsync(SuperAdmin());

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var v = r.Valor!;
        (v.Total, v.Truncado).Should().Be((3, false));
        v.Recargas.Select(x => x.Cliente).Should().Equal("Cliente Dos SAS", "Cliente Uno SAS", "Cliente Uno SAS");
        v.Recargas[0].Should().Be(new RecargaReciente(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero), Semilla.ClienteB, "Cliente Dos SAS", "Consulta IRUC-CONSULTA", 4500m, 5));
        // La del 30/11 a las 23:00 de Colombia es de noviembre: el mes (diciembre) suma las otras dos.
        (v.TotalMes, v.CantidadMes).Should().Be((9000m, 2));
        Json(v).Should().NotContain("admin-secreto").And.NotContain("@").And.NotContain("recargadoPor");
    }

    [Fact]
    public async Task RecargasRecientes_CompaniaVacia_SeTrataComoTodas()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarRecargasAsync();

        var todas = (await RecientesAsync(SuperAdmin())).Valor!;
        var vacia = (await RecientesAsync(SuperAdmin(), Guid.Empty)).Valor!;

        vacia.Total.Should().Be(todas.Total).And.BeGreaterThan(0);
    }

    [Fact]
    public async Task RecargasRecientes_FiltraPorCompania_RespetaElRango_Vacio_YTopeDe20()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarRecargasAsync();

        var soloA = (await RecientesAsync(SuperAdmin(), Semilla.ClienteA)).Valor!;
        var vacio = (await RecientesAsync(SuperAdmin(), null, Semilla.T0.AddDays(-20), Semilla.T0.AddDays(-10))).Valor!;
        var invertido = await RecientesAsync(SuperAdmin(), null, Semilla.T0, Semilla.T0.AddDays(-1));
        var largo = await RecientesAsync(SuperAdmin(), null, Semilla.T0.AddDays(-400), Semilla.T0);
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, """
            INSERT INTO iruc.recharges (id, enablement_id, tenant_id, service_id, paid_amount, unit_price, quota, previous_balance, new_balance, recharged_by, recharged_at)
            SELECT gen_random_uuid(), enablement_id, tenant_id, service_id, paid_amount, unit_price, quota, previous_balance, new_balance, recharged_by, recharged_at
            FROM iruc.recharges CROSS JOIN generate_series(1, 9) g WHERE tenant_id = '11111111-1111-4111-8111-111111111111'
            """, Ct);
        var lleno = (await RecientesAsync(SuperAdmin())).Valor!;

        soloA.Recargas.Should().HaveCount(2).And.OnlyContain(x => x.TenantId == Semilla.ClienteA);
        (vacio.Total, vacio.Recargas.Count, vacio.Truncado).Should().Be((0, 0, false));
        (vacio.TotalMes, vacio.CantidadMes).Should().Be((9000m, 2), "el total del mes no depende del rango pedido");
        invertido.Estado.Should().Be(EstadoOperacion.Invalido);
        largo.Estado.Should().Be(EstadoOperacion.Invalido);
        (lleno.Total, lleno.Recargas.Count, lleno.Truncado).Should().Be((21, 20, true));
    }

    [Fact]
    public async Task RecargasRecientes_SoloElSuperAdmin()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarRecargasAsync();

        var admin = await RecientesAsync(AdminA);
        var comun = await RecientesAsync(Cliente(Semilla.ClienteA));

        admin.Estado.Should().Be(EstadoOperacion.Prohibido);
        admin.Valor.Should().BeNull();
        comun.Estado.Should().Be(EstadoOperacion.Prohibido);
    }

    // ---------- 3. Envíos programados fallidos ----------

    private async Task<ResultadoOperacion<ReporteProgramacionesFallidas>> FallidasAsync(
        Alcance quien, DateTimeOffset? desde = null, DateTimeOffset? hasta = null, RegistroCapturado? log = null)
    {
        await using var db = NuevoContexto(log?.ComoFabrica());
        return await new ReportesHandler(new ConsumosRepositorio(db), Reloj).ProgramacionesFallidasAsync(quien, desde, hasta, Ct);
    }

    private async Task<Guid> ProgramarAsync(Alcance quien, string nombre)
    {
        var id = await GuardarConsultaAsync(quien, nombre);
        (await ProgramandoAsync(h => h.GuardarAsync(quien, id.ToString(), Semanal("gerencia@cliente.test"), Ct))).Errores.Should().BeEmpty();
        return id;
    }

    private Task EnvioAsync(Guid consulta, int estado, string instanteUtc) => ApoyoMigraciones.EjecutarAsync(ConexionBase, $"""
        INSERT INTO iruc.envios_consulta (id, tenant_id, programacion_id, programada_para, estado, intentos)
        SELECT gen_random_uuid(), p.tenant_id, p.id, '{instanteUtc}'::timestamptz, {estado}, 1 FROM iruc.programaciones_consulta p WHERE p.consulta_id = '{consulta}'
        """, Ct);

    private static readonly DateTimeOffset Desde = new(2026, 11, 25, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Hasta = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ProgramacionesFallidas_SoloSiElUltimoEnvioTerminadoDelRangoFallo_SinCorreos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        var seRecupero = await ProgramarAsync(Ana, "Se recuperó");
        var fallo = await ProgramarAsync(Ana, "Falló");
        var conPendiente = await ProgramarAsync(Cliente(Semilla.ClienteB, "carla"), "Falló y reintenta");
        var omitida = await ProgramarAsync(Ana, "Omitida");
        var antigua = await ProgramarAsync(Ana, "Falló antes del rango");
        await EnvioAsync(seRecupero, 3, "2026-11-30 13:00+00"); await EnvioAsync(seRecupero, 2, "2026-12-01 13:00+00");
        await EnvioAsync(fallo, 2, "2026-11-30 13:00+00"); await EnvioAsync(fallo, 3, "2026-12-01 13:00+00");
        await EnvioAsync(conPendiente, 3, "2026-12-02 13:00+00"); await EnvioAsync(conPendiente, 1, "2026-12-03 13:00+00");
        await EnvioAsync(omitida, 4, "2026-12-02 13:00+00");
        await EnvioAsync(antigua, 3, "2026-11-01 13:00+00");

        var r = await FallidasAsync(SuperAdmin(), Desde, Hasta);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Total.Should().Be(2);
        r.Valor.Programaciones.Select(p => (p.Nombre, p.Cliente, p.Estado)).Should().Equal(
            ("Falló y reintenta", "Cliente Dos SAS", "Fallido"), ("Falló", "Cliente Uno SAS", "Fallido"));
        r.Valor.Programaciones[0].ConsultaId.Should().Be(conPendiente);
        r.Valor.Programaciones[0].Fecha.Should().Be(new DateTimeOffset(2026, 12, 2, 13, 0, 0, TimeSpan.Zero));
        Json(r.Valor).Should().NotContain("@").And.NotContain("gerencia").And.NotContain("para");
    }

    [Fact]
    public async Task ProgramacionesFallidas_Permisos_Rango_Vacio_UnaSolaConsulta_YTopeDe50()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        var vacio = await FallidasAsync(SuperAdmin(), Desde, Hasta);
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, $$"""
            WITH c AS (INSERT INTO iruc.consultas_guardadas (id, tenant_id, propietario, nombre, filtros, columnas, creada)
                       SELECT gen_random_uuid(), '{{Semilla.ClienteA}}', 'x', 'Q' || g, '{}'::jsonb, '[]'::jsonb, now() FROM generate_series(1, 55) g RETURNING id),
                 p AS (INSERT INTO iruc.programaciones_consulta (id, tenant_id, consulta_id, periodicidad, dias_semana, hora, para, cc, asunto, activa, alcance_global, alcance_tenant_id)
                       SELECT gen_random_uuid(), '{{Semilla.ClienteA}}', id, 'semanal', ARRAY[1], '08:00', ARRAY['x@y.test'], ARRAY[]::text[], 'a', true, false, '{{Semilla.ClienteA}}' FROM c RETURNING id)
            INSERT INTO iruc.envios_consulta (id, tenant_id, programacion_id, programada_para, estado, intentos)
            SELECT gen_random_uuid(), '{{Semilla.ClienteA}}', id, '2026-12-01 13:00+00', 3, 5 FROM p
            """, Ct);
        var log = new RegistroCapturado();

        var lleno = await FallidasAsync(SuperAdmin(), Desde, Hasta, log);
        var admin = await FallidasAsync(AdminA, Desde, Hasta);
        var comun = await FallidasAsync(Cliente(Semilla.ClienteA), Desde, Hasta);
        var invertido = await FallidasAsync(SuperAdmin(), Hasta, Desde);
        var largo = await FallidasAsync(SuperAdmin(), Desde.AddDays(-400), Hasta);

        (vacio.Valor!.Total, vacio.Valor.Programaciones.Count).Should().Be((0, 0));
        (lleno.Valor!.Total, lleno.Valor.Programaciones.Count).Should().Be((55, 50));
        Comandos(log).Should().Be(1);
        admin.Estado.Should().Be(EstadoOperacion.Prohibido);
        admin.Valor.Should().BeNull();
        comun.Estado.Should().Be(EstadoOperacion.Prohibido);
        invertido.Estado.Should().Be(EstadoOperacion.Invalido);
        largo.Estado.Should().Be(EstadoOperacion.Invalido);
    }
}

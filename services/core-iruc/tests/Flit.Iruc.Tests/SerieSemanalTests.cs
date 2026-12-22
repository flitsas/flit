using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>Serie semanal de consumo del Inicio: corte de semana en hora de Colombia, semanas parciales, costo cero y permisos.</summary>
public sealed class SerieSemanalTests : BaseConsulta
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Alcance AdminA => new(false, Semilla.ClienteA, "admin-a") { EsAdminCompania = true };

    private ReportesHandler Reportes(IrucDb db) => new(new ConsumosRepositorio(db), Reloj);

    private Task InsertarAsync(Guid tenant, int estado, decimal cobrado, decimal costo, string instanteUtc) =>
        ApoyoMigraciones.EjecutarAsync(ConexionBase, $"""
            INSERT INTO iruc.usage_records (id, tenant_id, service_id, enablement_id, cycle, user_id, user_name, origin, status, charged_amount, unit_cost, occurred_at)
            SELECT gen_random_uuid(), tenant_id, service_id, enablement_id, cycle, 'serie', '', 'web', {estado}, {cobrado.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {costo.ToString(System.Globalization.CultureInfo.InvariantCulture)}, '{instanteUtc}'::timestamptz
            FROM iruc.usage_records WHERE tenant_id = '{tenant}' AND user_id = 'plantilla' LIMIT 1
            """, Ct);

    /// <summary>
    /// Compañía A: domingo 6/12 23:30 Colombia (7/12 04:30Z, UTC ya sería lunes) exitosa 900 sin costo; lunes 7/12 00:30 Colombia exitosa 900/500;
    /// 2/12 exitosa 900/500; 3/12 fallida. Compañía B: 3/12 exitosa 1000/500.
    /// </summary>
    private async Task SembrarAsync()
    {
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 50);
        await HabilitarAsync(Semilla.ClienteB, cupo: 50, nombre: "Cliente Dos SAS");
        await ConsultarAsync(Semilla.ClienteA, "A", usuario: "plantilla");
        await ConsultarAsync(Semilla.ClienteB, "B", usuario: "plantilla");
        await InsertarAsync(Semilla.ClienteA, 1, 900m, 0m, "2026-12-07 04:30:00+00");
        await InsertarAsync(Semilla.ClienteA, 1, 900m, 500m, "2026-12-07 05:30:00+00");
        await InsertarAsync(Semilla.ClienteA, 1, 900m, 500m, "2026-12-02 15:00:00+00");
        await InsertarAsync(Semilla.ClienteA, 2, 0m, 0m, "2026-12-03 15:00:00+00");
        await InsertarAsync(Semilla.ClienteB, 1, 1000m, 500m, "2026-12-03 15:00:00+00");
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, "DELETE FROM iruc.usage_records WHERE user_id = 'plantilla'", Ct);
    }

    private static readonly DateTimeOffset Desde = new(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(-5));
    private static readonly DateTimeOffset Hasta = new(2026, 12, 8, 22, 0, 0, TimeSpan.FromHours(-5));

    [Fact]
    public async Task Serie_CortaLaSemanaEnLunesDeColombia_MarcaLasParciales_YCostoCeroCuenta()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var r = await Reportes(db).SerieSemanalAsync(SuperAdmin(), Semilla.ClienteA, Desde, Hasta, Ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        var v = r.Valor!;
        v.Global.Should().BeFalse();
        v.Semanas.Should().HaveCount(2);
        // El domingo 23:30 de Colombia sigue en la semana que empezó el 30/11, aunque en UTC ya fuera lunes.
        v.Semanas[0].Should().Be(new SemanaConsumo(new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6), true, 3, 2, 1, 1800m, 500m, 1300m));
        v.Semanas[1].Should().Be(new SemanaConsumo(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 13), true, 1, 1, 0, 900m, 500m, 400m));
        v.Totales.Should().Be(new TotalesSerie(4, 3, 1, 2700m, 1000m, 1700m));
    }

    [Fact]
    public async Task Serie_RellenaConCerosLasSemanasSinConsultas_YUnaSemanaCompletaNoEsParcial()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();
        var desde = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.FromHours(-5));
        var hasta = new DateTimeOffset(2026, 12, 20, 23, 59, 59, TimeSpan.FromHours(-5));

        var v = (await Reportes(db).SerieSemanalAsync(SuperAdmin(), Semilla.ClienteA, desde, hasta, Ct)).Valor!;

        v.Semanas.Select(s => (s.Semana, s.Parcial, s.Consultas)).Should().Equal(
            (new DateOnly(2026, 11, 30), false, 3), (new DateOnly(2026, 12, 7), false, 1), (new DateOnly(2026, 12, 14), false, 0));
        v.Semanas[2].Should().Be(new SemanaConsumo(new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 20), false, 0, 0, 0, 0m, 0m, 0m));
    }

    [Fact]
    public async Task Serie_ElAdminSoloVeSuCompania_SinCostoNiMargen_YElSuperAdminSinCompaniaVeTodas()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var admin = (await Reportes(db).SerieSemanalAsync(AdminA, null, Desde, Hasta, Ct)).Valor!;
        var todas = (await Reportes(db).SerieSemanalAsync(SuperAdmin(), null, Desde, Hasta, Ct)).Valor!;

        admin.Semanas.Sum(s => s.Consultas).Should().Be(4);
        admin.Semanas.Should().OnlyContain(s => s.Costo == null && s.Margen == null);
        (admin.Totales.Ingreso, admin.Totales.Costo, admin.Totales.Margen).Should().Be((2700m, null, null));
        todas.Global.Should().BeTrue();
        todas.Semanas[0].Should().Match<SemanaConsumo>(s => s.Consultas == 4 && s.Ingreso == 2800m && s.Costo == 1000m);
    }

    [Fact]
    public async Task Serie_UsuarioSinDinero_OtraCompaniaYRangosInvalidos_NoDanDatos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        var comun = await Reportes(db).SerieSemanalAsync(Cliente(Semilla.ClienteA), null, Desde, Hasta, Ct);
        var ajena = await Reportes(db).SerieSemanalAsync(AdminA, Semilla.ClienteB, Desde, Hasta, Ct);
        var sinCompania = await Reportes(db).SerieSemanalAsync(new Alcance(false, null, "u") { EsAdminCompania = true }, null, Desde, Hasta, Ct);
        var invertido = await Reportes(db).SerieSemanalAsync(AdminA, null, Hasta, Desde, Ct);
        var largo = await Reportes(db).SerieSemanalAsync(AdminA, null, Desde, Desde.AddDays(367), Ct);

        comun.Estado.Should().Be(EstadoOperacion.Prohibido);
        comun.Valor.Should().BeNull();
        comun.Errores["rol"].Single().Should().Contain("administrador");
        ajena.Estado.Should().Be(EstadoOperacion.Prohibido);
        sinCompania.Estado.Should().Be(EstadoOperacion.Prohibido);
        invertido.Estado.Should().Be(EstadoOperacion.Invalido);
        largo.Estado.Should().Be(EstadoOperacion.Invalido);
    }

    [Fact]
    public async Task Serie_SeLeeEnUnaSolaConsultaSql_YNoTrae_DatosPersonales()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        var log = new RegistroCapturado();
        await using var db = NuevoContexto(log.ComoFabrica());

        var r = await Reportes(db).SerieSemanalAsync(AdminA, null, Desde, Hasta, Ct);

        log.Lineas.Count(l => l.Contains("Executed DbCommand", StringComparison.Ordinal)).Should().Be(1);
        System.Text.Json.JsonSerializer.Serialize(r.Valor).Should().NotContain("serie").And.NotContain("Cliente Uno").And.NotContain(Semilla.ClienteA.ToString());
    }
}

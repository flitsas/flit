using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #14845 — precio pactado por cliente, contra Postgres real: si el cliente tiene precio pactado se usa; si no, el base
/// (o el del plan). Cada cambio del pactado queda auditado.
/// </summary>
public sealed class PreciosPactadosTests : BaseEfimera
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private const string Servicio = "CONSULTA-PACTO";
    private static readonly Guid ClienteA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid ClienteB = Guid.Parse("22222222-2222-4222-8222-222222222222");

    private sealed class RelojManual(DateTimeOffset inicio) : TimeProvider
    {
        private DateTimeOffset _ahora = inicio;

        public void Avanzar(TimeSpan t) => _ahora += t;

        public override DateTimeOffset GetUtcNow() => _ahora;
    }

    private static PreciosPactadosHandler Pactos(IrucDb db, TimeProvider reloj) =>
        new(new CatalogoRepositorio(db), new PreciosRepositorio(db), new PreciosPactadosRepositorio(db), reloj);

    private static PreciosHandler Precios(IrucDb db, TimeProvider reloj) =>
        new(new CatalogoRepositorio(db), new PreciosRepositorio(db), reloj);

    private async Task SembrarAsync(decimal? precioBase = 1000m, bool conPlan = false)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();
        var repo = new CatalogoRepositorio(db);
        var proveedor = Proveedor.Crear("Proveedor pactos", "https://api.proveedor.test", TipoAutenticacion.Ninguna, null, "sistema", T0);
        await repo.AgregarProveedorAsync(proveedor, ct);
        await repo.AgregarServicioAsync(ServicioCatalogo.Crear(Servicio, "Consulta pactada", "Consultas", proveedor.Id, "sistema", T0), ct);
        if (precioBase is { } v)
            await Precios(db, new RelojManual(T0)).FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = v }, "sistema", ct);
        if (conPlan)
            await Precios(db, new RelojManual(T0)).CrearPlanAsync(Servicio, new CrearPlanSolicitud { Codigo = "PACK", Nombre = "Paquete", Cupos = 100, Precio = 80000m }, "sistema", ct);
    }

    [Fact]
    public async Task ClienteConPrecioPactado_SeUsaEnLugarDelBase()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        var reloj = new RelojManual(T0);

        await using (var db = NuevoContexto())
            (await Pactos(db, reloj).PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 750m }, "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        await using var lectura = NuevoContexto();
        var r = await Pactos(lectura, reloj).ResolverAsync(Servicio, ClienteA, null, ct);
        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor.Should().Be(new PrecioResuelto(750m, "COP", OrigenPrecio.Pactado, null));
    }

    [Fact]
    public async Task ClienteSinPrecioPactado_SeUsaElBase_AunqueOtroClienteTengaPacto()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        var reloj = new RelojManual(T0);
        await using (var db = NuevoContexto())
            await Pactos(db, reloj).PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 750m }, "admin-1", ct);

        await using var lectura = NuevoContexto();
        var r = await Pactos(lectura, reloj).ResolverAsync(Servicio, ClienteB, null, ct);

        r.Valor.Should().Be(new PrecioResuelto(1000m, "COP", OrigenPrecio.Base, null));
    }

    [Fact]
    public async Task SiCambiaElBase_ElClienteConPactoSigueConSuPrecio_YElOtroVeElNuevo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        var reloj = new RelojManual(T0);
        await using (var db = NuevoContexto())
        {
            await Pactos(db, reloj).PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 750m }, "admin-1", ct);
            await Precios(db, reloj).FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 1200m }, "admin-1", ct);
        }

        await using var lectura = NuevoContexto();
        (await Pactos(lectura, reloj).ResolverAsync(Servicio, ClienteA, null, ct)).Valor!.Valor.Should().Be(750m);
        (await Pactos(lectura, reloj).ResolverAsync(Servicio, ClienteB, null, ct)).Valor!.Valor.Should().Be(1200m);
    }

    [Fact]
    public async Task PactoPorPlan_SoloAplicaAEsePlan_YSinPactoSeUsaElPrecioDelPlan()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync(conPlan: true);
        var reloj = new RelojManual(T0);
        await using (var db = NuevoContexto())
            await Pactos(db, reloj).PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 60000m, Plan = "pack" }, "admin-1", ct);

        await using var lectura = NuevoContexto();
        var h = Pactos(lectura, reloj);
        (await h.ResolverAsync(Servicio, ClienteA, "PACK", ct)).Valor.Should().Be(new PrecioResuelto(60000m, "COP", OrigenPrecio.Pactado, "PACK"));
        (await h.ResolverAsync(Servicio, ClienteB, "PACK", ct)).Valor.Should().Be(new PrecioResuelto(80000m, "COP", OrigenPrecio.Plan, "PACK"));
        (await h.ResolverAsync(Servicio, ClienteA, null, ct)).Valor.Should().Be(new PrecioResuelto(1000m, "COP", OrigenPrecio.Base, null), "el pacto del plan no cambia el precio base del cliente");
    }

    [Fact]
    public async Task CambioDelPactado_QuedaConUsuarioFechaYValorAnterior_YRetirarlo_DevuelveAlBase()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        var reloj = new RelojManual(T0);
        await using (var db = NuevoContexto())
            await Pactos(db, reloj).PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 750m }, "admin-1", ct);
        reloj.Avanzar(TimeSpan.FromHours(1));
        await using (var db = NuevoContexto())
            await Pactos(db, reloj).PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 700m }, "admin-2", ct);
        reloj.Avanzar(TimeSpan.FromHours(1));
        await using (var db = NuevoContexto())
            (await Pactos(db, reloj).RetirarAsync(Servicio, ClienteA, null, "admin-3", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        await using var lectura = NuevoContexto();
        var h = Pactos(lectura, reloj);
        var historial = (await h.HistorialAsync(Servicio, ClienteA, 1, 10, ct)).Valor!;
        historial.Should().Equal(
            new CambioPrecioPactadoVista(null, 700m, null, "admin-3", T0.AddHours(2)),
            new CambioPrecioPactadoVista(null, 750m, 700m, "admin-2", T0.AddHours(1)),
            new CambioPrecioPactadoVista(null, null, 750m, "admin-1", T0));
        (await h.ResolverAsync(Servicio, ClienteA, null, ct)).Valor!.Origen.Should().Be(OrigenPrecio.Base);
    }

    [Fact]
    public async Task RetirarSinPacto_EsNoEncontrado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync();
        await using var db = NuevoContexto();

        (await Pactos(db, TimeProvider.System).RetirarAsync(Servicio, ClienteA, null, "admin-1", TestContext.Current.CancellationToken)).Estado
            .Should().Be(EstadoOperacion.NoEncontrado);
    }

    [Fact]
    public async Task SinPrecioBaseNiPacto_NoHayPrecio()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarAsync(precioBase: null);
        await using var db = NuevoContexto();

        var r = await Pactos(db, TimeProvider.System).ResolverAsync(Servicio, ClienteA, null, TestContext.Current.CancellationToken);

        r.Estado.Should().Be(EstadoOperacion.NoEncontrado);
        r.Errores.Should().ContainKey("precioBase");
    }

    [Fact]
    public async Task DatosInvalidos_SeRechazan()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        await using var db = NuevoContexto();
        var h = Pactos(db, TimeProvider.System);

        (await h.PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = -5m }, "a", ct)).Errores.Should().ContainKey("valor");
        (await h.PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud(), "a", ct)).Errores.Should().ContainKey("valor");
        (await h.PactarAsync(Servicio, Guid.Empty, new PactarPrecioSolicitud { Valor = 5m }, "a", ct)).Errores.Should().ContainKey("cliente");
        (await h.PactarAsync("NO-EXISTE", ClienteA, new PactarPrecioSolicitud { Valor = 5m }, "a", ct)).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        (await h.PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 5m, Plan = "NO-PLAN" }, "a", ct)).Errores.Should().ContainKey("plan");
        (await db.PreciosPactados.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task LaBaseImpideDosPactosParaElMismoClienteServicioYPlan_AunConPlanNulo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        Guid servicioId;
        await using (var db = NuevoContexto())
            servicioId = (await db.Servicios.AsNoTracking().SingleAsync(ct)).Id;

        await using (var db = NuevoContexto())
        {
            db.PreciosPactados.Add(PrecioPactado.Crear(ClienteA, servicioId, null, 1m, "a", T0));
            await db.SaveChangesAsync(ct);
        }

        await using var otro = NuevoContexto();
        otro.PreciosPactados.Add(PrecioPactado.Crear(ClienteA, servicioId, null, 2m, "a", T0));
        var act = () => otro.SaveChangesAsync(ct);

        await act.Should().ThrowAsync<DbUpdateException>("plan_id nulo no debe saltarse la unicidad");
    }

    [Fact]
    public async Task EnPrecios_ElHistorialDelCatalogoNoMezclaLosPactos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        await using (var db = NuevoContexto())
            await Pactos(db, TimeProvider.System).PactarAsync(Servicio, ClienteA, new PactarPrecioSolicitud { Valor = 750m }, "admin-1", ct);

        await using var lectura = NuevoContexto();
        var catalogo = (await Precios(lectura, TimeProvider.System).HistorialAsync(Servicio, 1, 10, ct)).Valor!;

        catalogo.Should().ContainSingle("solo la fijación del precio base; el pacto va en su propio historial");
    }
}

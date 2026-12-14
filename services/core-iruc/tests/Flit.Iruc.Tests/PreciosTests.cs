using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #14844 — precio base, planes e historial con auditoría, contra Postgres real. Cada cambio guarda usuario, fecha y valor
/// anterior; un precio editado no altera los cupos ya comprados.
/// </summary>
public sealed class PreciosTests : BaseEfimera
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private const string Servicio = "CONSULTA-PRECIO";

    private sealed class RelojManual(DateTimeOffset inicio) : TimeProvider
    {
        private DateTimeOffset _ahora = inicio;

        public void Avanzar(TimeSpan t) => _ahora += t;

        public override DateTimeOffset GetUtcNow() => _ahora;
    }

    private static PreciosHandler Handler(IrucDb db, TimeProvider reloj) =>
        new(new CatalogoRepositorio(db), new PreciosRepositorio(db), reloj);

    private async Task SembrarServicioAsync()
    {
        await using var db = NuevoContexto();
        var repo = new CatalogoRepositorio(db);
        var proveedor = Proveedor.Crear("Proveedor precios", "https://api.proveedor.test", TipoAutenticacion.Ninguna, null, "sistema", T0);
        await repo.AgregarProveedorAsync(proveedor, TestContext.Current.CancellationToken);
        await repo.AgregarServicioAsync(ServicioCatalogo.Crear(Servicio, "Consulta con precio", "Consultas", proveedor.Id, "sistema", T0), TestContext.Current.CancellationToken);
    }

    private async Task<IReadOnlyList<HistorialPrecio>> HistorialAsync()
    {
        await using var db = NuevoContexto();
        return await db.HistorialPrecios.AsNoTracking().OrderBy(h => h.CambiadoEn).ThenBy(h => h.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CambioDePrecioBase_QuedaConUsuarioFechaYValorAnterior()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        var reloj = new RelojManual(T0);

        await using (var db = NuevoContexto())
            (await Handler(db, reloj).FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 1500m }, "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);
        reloj.Avanzar(TimeSpan.FromHours(2));
        await using (var db = NuevoContexto())
            (await Handler(db, reloj).FijarPrecioBaseAsync(Servicio.ToLowerInvariant(), new FijarPrecioSolicitud { Valor = 1800.50m }, "admin-2", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        var historial = await HistorialAsync();
        historial.Should().HaveCount(2);
        historial[0].Should().Match<HistorialPrecio>(h => h.ValorAnterior == null && h.ValorNuevo == 1500m && h.CambiadoPor == "admin-1" && h.CambiadoEn == T0 && h.PlanId == null);
        historial[1].Should().Match<HistorialPrecio>(h => h.ValorAnterior == 1500m && h.ValorNuevo == 1800.50m && h.CambiadoPor == "admin-2" && h.CambiadoEn == T0.AddHours(2));

        await using var lectura = NuevoContexto();
        (await lectura.PreciosBase.AsNoTracking().SingleAsync(ct)).Should().Match<PrecioBase>(p => p.Valor == 1800.50m && p.ActualizadoPor == "admin-2");
    }

    [Fact]
    public async Task MismoValor_NoGeneraUnCambioNiHistorial()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        var reloj = new RelojManual(T0);
        foreach (var _ in new[] { 1, 2 })
        {
            await using var db = NuevoContexto();
            await Handler(db, reloj).FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 900m }, "admin-1", ct);
        }

        (await HistorialAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task PlanNuevoYCambioDeSuPrecio_QuedanEnElHistorial_ConElCodigoDelPlan()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        var reloj = new RelojManual(T0);

        await using (var db = NuevoContexto())
        {
            var creado = await Handler(db, reloj).CrearPlanAsync(Servicio, new CrearPlanSolicitud { Codigo = "pack-100", Nombre = "Paquete 100", Cupos = 100, Precio = 80000m }, "admin-1", ct);
            creado.Estado.Should().Be(EstadoOperacion.Ok);
            creado.Valor!.Codigo.Should().Be("PACK-100");
        }

        reloj.Avanzar(TimeSpan.FromDays(1));
        await using (var db = NuevoContexto())
            (await Handler(db, reloj).CambiarPrecioPlanAsync(Servicio, "pack-100", new FijarPrecioSolicitud { Valor = 90000m }, "admin-2", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        await using var lectura = NuevoContexto();
        var vista = await Handler(lectura, reloj).HistorialAsync(Servicio, 1, 10, ct);
        vista.Valor.Should().HaveCount(2);
        vista.Valor![0].Should().Be(new CambioPrecioVista(vista.Valor[0].Id, "PACK-100", 80000m, 90000m, "admin-2", T0.AddDays(1)), "el más reciente primero");
        vista.Valor[1].Should().Match<CambioPrecioVista>(c => c.ValorAnterior == null && c.ValorNuevo == 80000m && c.CambiadoPor == "admin-1");
    }

    [Fact]
    public async Task PrecioEditado_NoAlteraLosCuposYaComprados()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        var reloj = new RelojManual(T0);
        var cliente = Guid.NewGuid();
        await using (var db = NuevoContexto())
        {
            var h = Handler(db, reloj);
            await h.FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 1000m }, "admin-1", ct);
            await h.CrearPlanAsync(Servicio, new CrearPlanSolicitud { Codigo = "PACK", Nombre = "Paquete", Cupos = 50, Precio = 40000m }, "admin-1", ct);
        }

        Guid compraId;
        await using (var db = NuevoContexto())
        {
            var plan = await new PreciosRepositorio(db).ObtenerPlanAsync((await db.Servicios.SingleAsync(ct)).Id, "PACK", ct);
            var compra = CompraCupos.Registrar(cliente, plan!, plan!.Precio, "admin-1", T0);
            compraId = compra.Id;
            await new PreciosRepositorio(db).AgregarCompraAsync(compra, ct);
        }

        // Después de la compra se edita el precio del plan y el base.
        await using (var db = NuevoContexto())
        {
            var h = Handler(db, reloj);
            (await h.CambiarPrecioPlanAsync(Servicio, "PACK", new FijarPrecioSolicitud { Valor = 99000m }, "admin-2", ct)).Estado.Should().Be(EstadoOperacion.Ok);
            (await h.FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 2500m }, "admin-2", ct)).Estado.Should().Be(EstadoOperacion.Ok);
        }

        await using var lectura = NuevoContexto();
        var comprada = await new PreciosRepositorio(lectura).ObtenerCompraAsync(compraId, ct);
        comprada.Should().NotBeNull();
        comprada!.Cupos.Should().Be(50, "los cupos comprados no cambian");
        comprada.PrecioPagado.Should().Be(40000m, "lo pagado es el precio de ese momento");
        comprada.TenantId.Should().Be(cliente);
        (await lectura.Planes.AsNoTracking().SingleAsync(ct)).Precio.Should().Be(99000m, "el plan sí tiene el precio nuevo");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10.123)]
    [InlineData(10000000000000)]
    public async Task ValorInvalido_NoSeGuarda(double valor)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();

        await using (var db = NuevoContexto())
        {
            var r = await Handler(db, TimeProvider.System).FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = (decimal)valor }, "admin-1", ct);
            r.Estado.Should().Be(EstadoOperacion.Invalido);
            r.Errores.Should().ContainKey("valor");
        }

        (await HistorialAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task SinValor_YServicioInexistente_YPlanInexistente_SeInforman()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        await using var db = NuevoContexto();
        var h = Handler(db, TimeProvider.System);

        (await h.FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud(), "a", ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await h.FijarPrecioBaseAsync("NO-EXISTE", new FijarPrecioSolicitud { Valor = 1 }, "a", ct)).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        (await h.CambiarPrecioPlanAsync(Servicio, "NO-PLAN", new FijarPrecioSolicitud { Valor = 1 }, "a", ct)).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        (await h.CrearPlanAsync(Servicio, new CrearPlanSolicitud { Codigo = "PX", Nombre = "n", Cupos = 0, Precio = 1 }, "a", ct)).Errores.Should().ContainKey("cupos");
        (await h.CrearPlanAsync(Servicio, new CrearPlanSolicitud { Codigo = "OK-1", Nombre = "n", Cupos = 5 }, "a", ct)).Errores.Should().ContainKey("precio");
    }

    [Fact]
    public async Task PlanConCodigoRepetido_EsConflicto_YNoDejaHistorialHuerfano()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        var solicitud = new CrearPlanSolicitud { Codigo = "PACK", Nombre = "Paquete", Cupos = 10, Precio = 1000m };
        await using (var db = NuevoContexto())
            await Handler(db, TimeProvider.System).CrearPlanAsync(Servicio, solicitud, "admin-1", ct);

        await using (var db = NuevoContexto())
        {
            var r = await Handler(db, TimeProvider.System).CrearPlanAsync(Servicio, solicitud, "admin-1", ct);
            r.Estado.Should().Be(EstadoOperacion.Conflicto);
            r.Errores.Should().ContainKey("codigo");
        }

        (await HistorialAsync()).Should().ContainSingle("solo el del primer plan");
    }

    [Fact]
    public async Task DosEdicionesSimultaneas_LaSegundaEsConflicto_YNoPisaLaPrimera()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        await using (var db = NuevoContexto())
            await Handler(db, TimeProvider.System).FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 100m }, "admin-0", ct);

        await using var a = NuevoContexto();
        await using var b = NuevoContexto();
        var ha = Handler(a, TimeProvider.System);
        var hb = Handler(b, TimeProvider.System);
        // Ambos leen el precio de 100 antes de que cualquiera guarde.
        var servicioId = (await a.Servicios.AsNoTracking().SingleAsync(ct)).Id;
        await new PreciosRepositorio(a).ObtenerPrecioBaseAsync(servicioId, ct);
        await new PreciosRepositorio(b).ObtenerPrecioBaseAsync(servicioId, ct);

        (await ha.FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 200m }, "admin-a", ct)).Estado.Should().Be(EstadoOperacion.Ok);
        var segunda = await hb.FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = 300m }, "admin-b", ct);

        segunda.Estado.Should().Be(EstadoOperacion.Conflicto);
        var historial = await HistorialAsync();
        historial.Should().HaveCount(2, "la edición perdida no deja historial");
        historial.Select(h => h.ValorNuevo).Should().BeEquivalentTo([100m, 200m]);
    }

    [Fact]
    public async Task ConsultarPrecios_DevuelveBaseYPlanes_YElHistorialPagina()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        var reloj = new RelojManual(T0);
        await using (var db = NuevoContexto())
        {
            var h = Handler(db, reloj);
            foreach (var v in new[] { 100m, 200m, 300m })
            {
                reloj.Avanzar(TimeSpan.FromMinutes(1));
                await h.FijarPrecioBaseAsync(Servicio, new FijarPrecioSolicitud { Valor = v }, "admin-1", ct);
            }

            await h.CrearPlanAsync(Servicio, new CrearPlanSolicitud { Codigo = "PB", Nombre = "B", Cupos = 2, Precio = 5m }, "admin-1", ct);
            await h.CrearPlanAsync(Servicio, new CrearPlanSolicitud { Codigo = "PA", Nombre = "A", Cupos = 1, Precio = 3m }, "admin-1", ct);
        }

        await using var lectura = NuevoContexto();
        var h2 = Handler(lectura, reloj);
        var precios = (await h2.ConsultarAsync(Servicio, ct)).Valor!;
        precios.Base.Valor.Should().Be(300m);
        precios.Planes.Select(p => p.Codigo).Should().Equal("PA", "PB");

        var pagina1 = (await h2.HistorialAsync(Servicio, 1, 2, ct)).Valor!;
        var pagina3 = (await h2.HistorialAsync(Servicio, 3, 2, ct)).Valor!;
        pagina1.Should().HaveCount(2);
        pagina3.Should().ContainSingle();
        pagina3[0].ValorNuevo.Should().Be(100m, "la última página trae lo más antiguo");
    }
}

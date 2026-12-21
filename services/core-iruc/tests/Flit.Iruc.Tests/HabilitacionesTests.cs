using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HUs #14847 (habilitar con cupo, precio, periodo y estado), #14849 (recarga con saldo a favor) y #14850 (estado calculado),
/// contra Postgres real. El contador de core-consultas se reemplaza por uno en memoria con la misma semántica.
/// </summary>
public sealed class HabilitacionesTests : BaseEfimera
{
    private readonly RelojDePrueba _reloj = new(Semilla.T0);
    private readonly ContadorEnMemoria _contador = new();

    private HabilitacionesHandler Handler(IrucDb db) =>
        new(new CatalogoRepositorio(db), new HabilitacionesRepositorio(db), new PreciosPactadosRepositorio(db), _contador, Semilla.AlmacenSinUso(), _reloj, Semilla.Log<HabilitacionesHandler>());

    private static HabilitarSolicitud Solicitud(long? cupo = 100, decimal? precio = 900m, Guid? cliente = null) => new()
    {
        TenantId = cliente ?? Semilla.ClienteA, NombreCliente = "Cliente Uno SAS", Servicio = Semilla.Servicio, Precio = precio, Cupo = cupo,
        Inicio = new DateOnly(2026, 12, 1), Fin = new DateOnly(2027, 12, 1),
    };

    private async Task SembrarAsync()
    {
        await using var db = NuevoContexto();
        await Semilla.ServicioAsync(db);
    }

    [Fact]
    public async Task HabilitacionSinCupo_NoSeGuarda()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();

        await using var db = NuevoContexto();
        var r = await Handler(db).HabilitarAsync(Solicitud(cupo: null), "admin-1", ct);
        var r0 = await Handler(db).HabilitarAsync(Solicitud(cupo: 0), "admin-1", ct);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores.Should().ContainKey("cupo");
        r0.Estado.Should().Be(EstadoOperacion.Invalido);
        await using var lectura = NuevoContexto();
        (await lectura.Habilitaciones.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task PrimeraHabilitacion_FijaElPrecioPactadoDelCliente()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        await using (var db = NuevoContexto())
            (await Handler(db).HabilitarAsync(Solicitud(precio: 900m), "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        await using var lectura = NuevoContexto();
        (await lectura.PreciosPactados.SingleAsync(p => p.TenantId == Semilla.ClienteA, ct)).Valor.Should().Be(900m);
    }

    [Fact]
    public async Task ConPrecioPactadoExistente_LaHabilitacionNoLoCambia_YCobraSuPrecio()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        Guid servicioId;
        await using (var db = NuevoContexto())
        {
            servicioId = (await db.Servicios.SingleAsync(x => x.Codigo == Semilla.Servicio, ct)).Id;
            db.PreciosPactados.Add(PrecioPactado.Crear(Semilla.ClienteA, servicioId, null, 750m, "admin-0", Semilla.T0));
            await db.SaveChangesAsync(ct);
        }
        await using (var db = NuevoContexto())
            (await Handler(db).HabilitarAsync(Solicitud(precio: 900m), "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        await using var lectura = NuevoContexto();
        (await lectura.PreciosPactados.SingleAsync(p => p.TenantId == Semilla.ClienteA, ct)).Valor.Should().Be(750m);
        (await lectura.Habilitaciones.SingleAsync(h => h.TenantId == Semilla.ClienteA, ct)).PrecioUnitario.Should().Be(900m);
    }

    [Fact]
    public async Task HabilitacionCompletaYActiva_ElClienteVeElServicio_ConSuCupo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        await using (var db = NuevoContexto())
        {
            var r = await Handler(db).HabilitarAsync(Solicitud(), "admin-1", ct);
            r.Estado.Should().Be(EstadoOperacion.Ok);
            r.Valor!.CupoSincronizado.Should().BeTrue();
        }

        await using var lectura = NuevoContexto();
        var vistos = await Handler(lectura).ListarAsync(Semilla.ClienteA, soloConsultables: true, 1, 50, ct);

        var v = vistos.Should().ContainSingle().Subject;
        v.Servicio.Should().Be(Semilla.Servicio);
        v.CupoTotal.Should().Be(100);
        v.Precio.Should().Be(900m);
        v.Estado.Should().Be("Activa");
        (await Handler(lectura).ListarAsync(Semilla.ClienteB, true, 1, 50, ct)).Should().BeEmpty("otra compañía no ve el servicio");
        (await _contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, ct)).Total.Should().Be(100);
    }

    [Fact]
    public async Task ServicioPausado_NoApareceParaElCliente_PeroSiParaElAdmin()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        Guid id;
        await using (var db = NuevoContexto())
            id = (await Handler(db).HabilitarAsync(Solicitud(), "admin-1", ct)).Valor!.Id;
        await using (var db = NuevoContexto())
            (await Handler(db).CambiarEstadoAsync(id, new CambiarEstadoSolicitud { Estado = "Pausada" }, "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        await using var lectura = NuevoContexto();
        (await Handler(lectura).ListarAsync(Semilla.ClienteA, true, 1, 50, ct)).Should().BeEmpty();
        (await Handler(lectura).ListarAsync(Semilla.ClienteA, false, 1, 50, ct)).Should().ContainSingle().Which.Estado.Should().Be("Pausada");
    }

    [Fact]
    public async Task HabilitarDosVeces_ElMismoServicioAlMismoCliente_EsConflicto_YPrecioInvalidoSeRechaza()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        await using var db = NuevoContexto();
        (await Handler(db).HabilitarAsync(Solicitud(), "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        (await Handler(db).HabilitarAsync(Solicitud(), "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Conflicto);
        (await Handler(db).HabilitarAsync(Solicitud(precio: 0m, cliente: Semilla.ClienteB), "admin-1", ct)).Errores.Should().ContainKey("precio");
        (await Handler(db).HabilitarAsync(Solicitud(precio: null, cliente: Semilla.ClienteB), "admin-1", ct)).Errores.Should().ContainKey("precio");
    }

    [Fact]
    public async Task ContadorCaido_LaHabilitacionSeGuarda_YQuedaMarcadaSinSincronizar()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        _contador.Caido = true;

        await using var db = NuevoContexto();
        var r = await Handler(db).HabilitarAsync(Solicitud(), "admin-1", ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.CupoSincronizado.Should().BeFalse();
    }

    private async Task<Guid> HabilitarAsync(decimal precio, long cupo)
    {
        await using var db = NuevoContexto();
        return (await Handler(db).HabilitarAsync(Solicitud(cupo: cupo, precio: precio), "admin-1", TestContext.Current.CancellationToken)).Valor!.Id;
    }

    [Fact]
    public async Task Recarga_MilloneYPrecio900_Suma1111Consultas_YQuedaSaldoDe100()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        var id = await HabilitarAsync(900m, 10);

        await using var db = NuevoContexto();
        var r = await Handler(db).RecargarAsync(id, new RecargarSolicitud { Valor = 1_000_000m, Destinatarios = ["contacto@cliente.test"] }, "admin-1", ct);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.CuposSumados.Should().Be(1111);
        r.Valor.SaldoAFavor.Should().Be(100m);
        r.Valor.CupoTotal.Should().Be(1121);
        (await _contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, ct)).Total.Should().Be(1121);
        await using var lectura = NuevoContexto();
        var h = await lectura.Habilitaciones.SingleAsync(ct);
        h.SaldoAFavor.Should().Be(100m);
        h.Ciclo.Should().Be(2);
        (await lectura.Recargas.SingleAsync(ct)).Should().Match<Recarga>(x => x.Cupos == 1111 && x.ValorPagado == 1_000_000m && x.RecargadoPor == "admin-1");
    }

    [Fact]
    public async Task Recarga_ElSaldoAFavorPrevioSeSumaAlSiguientePago()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        var id = await HabilitarAsync(900m, 10);
        await using (var db = NuevoContexto())
            await Handler(db).RecargarAsync(id, new RecargarSolicitud { Valor = 1_000_000m, Destinatarios = ["contacto@cliente.test"] }, "admin-1", ct);

        await using var db2 = NuevoContexto();
        var r = await Handler(db2).RecargarAsync(id, new RecargarSolicitud { Valor = 900m, Destinatarios = ["contacto@cliente.test"] }, "admin-1", ct);

        r.Valor!.CuposSumados.Should().Be(1, "900 de pago + 100 de saldo = 1000 → 1 consulta");
        r.Valor.SaldoAFavor.Should().Be(100m);
    }

    [Fact]
    public async Task Recarga_ConValorMenorAlPrecioPactado_SeRechaza_YNoCambiaNada()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        var id = await HabilitarAsync(900m, 10);

        await using var db = NuevoContexto();
        var r = await Handler(db).RecargarAsync(id, new RecargarSolicitud { Valor = 899.99m, Destinatarios = ["contacto@cliente.test"] }, "admin-1", ct);
        var sinValor = await Handler(db).RecargarAsync(id, new RecargarSolicitud(), "admin-1", ct);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores.Should().ContainKey("valor");
        sinValor.Estado.Should().Be(EstadoOperacion.Invalido);
        await using var lectura = NuevoContexto();
        (await lectura.Recargas.CountAsync(ct)).Should().Be(0);
        (await lectura.Habilitaciones.SingleAsync(ct)).CupoTotal.Should().Be(10);
    }

    [Fact]
    public async Task Recarga_DeUnaHabilitacionInexistente_NoSeEncuentra()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await using var db = NuevoContexto();
        var r = await Handler(db).RecargarAsync(Guid.NewGuid(), new RecargarSolicitud { Valor = 5000m, Destinatarios = ["contacto@cliente.test"] }, "admin-1", TestContext.Current.CancellationToken);
        r.Estado.Should().Be(EstadoOperacion.NoEncontrado);
    }

    [Theory]
    [InlineData(0, "Activa")]
    [InlineData(79, "Activa")]
    [InlineData(80, "PorAgotarse")]
    [InlineData(99, "PorAgotarse")]
    [InlineData(100, "Agotada")]
    public async Task EstadoCalculado_SegunElConsumoDelCupo(long consumido, string esperado)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarAsync();
        await HabilitarAsync(900m, 100);
        _contador.Consumir(Semilla.ClienteA, Semilla.Servicio, consumido);

        await using var db = NuevoContexto();
        var v = (await Handler(db).ListarAsync(Semilla.ClienteA, true, 1, 50, ct)).Single();

        v.Estado.Should().Be(esperado);
        v.Consumido.Should().Be(consumido);
        v.Restante.Should().Be(100 - consumido);
    }

    [Fact]
    public void EstadoCalculado_PausadaYVencidaMandanSobreElConsumo_YSinCupoTotalEsAgotada()
    {
        EstadoDeCupo.Calcular(pausada: true, vigente: true, 100, 100).Should().Be(EstadoCalculado.Pausada);
        EstadoDeCupo.Calcular(pausada: false, vigente: false, 100, 10).Should().Be(EstadoCalculado.Vencida);
        EstadoDeCupo.Calcular(pausada: false, vigente: true, 0, 0).Should().Be(EstadoCalculado.Agotada);
        EstadoDeCupo.Porcentaje(3, 1).Should().Be(33);
    }
}

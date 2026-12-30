using Flit.Tramites.Application.UseCases.Cotizacion;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15305 (SF-14, EF-6) — topes de cotizar, por trámite, usuario, empresa y proceso. Uso de ejemplo:
/// <c>using var cupo = limitador.Tomar(new("tramite:{id}", "tramite:{id}", 10, usuario, empresa));</c>
/// </summary>
public sealed class CotizacionLimitadorTests
{
    private const string EnCurso = "cotizacion_en_curso";
    private const string Limite = "limite_cotizaciones";

    private readonly RelojDeCotizacion _reloj = new(CotizacionDobles.Ahora);
    private readonly CotizacionLimitador _limitador;

    public CotizacionLimitadorTests() => _limitador = new CotizacionLimitador(new CotizacionLimites(), _reloj);

    private static CotizacionPedidoCupo Pedido(string clave, Guid? usuario = null, Guid? empresa = null) =>
        new(clave, clave, 10, usuario ?? Guid.NewGuid(), empresa ?? Guid.NewGuid());

    [Fact]
    public void UnaEnCursoPorClave_YSeLiberaUnaSolaVez()
    {
        var primera = _limitador.Tomar(Pedido("tramite:a"));

        primera.Error.Should().BeNull();
        _limitador.Tomar(Pedido("tramite:a")).Error.Should().Be(EnCurso);
        _limitador.Tomar(Pedido("tramite:a")).ReintentarEnSegundos.Should().BeNull();
        using var otra = _limitador.Tomar(Pedido("tramite:b"));
        otra.Error.Should().BeNull();

        primera.Dispose();
        using var segunda = _limitador.Tomar(Pedido("tramite:a"));
        segunda.Error.Should().BeNull();
        primera.Dispose();
        _limitador.Tomar(Pedido("tramite:a")).Error.Should().Be(EnCurso, "liberar dos veces la primera no suelta la segunda");
    }

    [Fact]
    public void DiezPorHora_YLaOnceDiceCuantoEsperar()
    {
        for (var i = 0; i < 10; i++)
        {
            _limitador.Tomar(Pedido("tramite:a")).Dispose();
            _reloj.Ahora += TimeSpan.FromMinutes(1);
        }

        var once = _limitador.Tomar(Pedido("tramite:a"));
        once.Error.Should().Be(Limite);
        once.ReintentarEnSegundos.Should().Be(50 * 60, "la primera fue hace 10 minutos");
        _limitador.Tomar(Pedido("tramite:b")).Error.Should().BeNull();

        _reloj.Ahora += TimeSpan.FromMinutes(50);
        using var tras = _limitador.Tomar(Pedido("tramite:a"));
        tras.Error.Should().BeNull("lo rechazado no gasta cupo");
    }

    [Fact]
    public void Usuario_DiezPorMinuto_EnTodosSusTramitesYSimulaciones()
    {
        var usuario = Guid.NewGuid();
        for (var i = 0; i < 10; i++)
            _limitador.Tomar(Pedido(i % 2 == 0 ? $"tramite:{i}" : $"sim:{i}", usuario)).Dispose();

        var once = _limitador.Tomar(Pedido("tramite:z", usuario));
        once.Error.Should().Be(Limite);
        once.ReintentarEnSegundos.Should().Be(60);
        _limitador.Tomar(Pedido("tramite:z")).Error.Should().BeNull("es otro usuario");

        _reloj.Ahora += TimeSpan.FromSeconds(60);
        using var tras = _limitador.Tomar(Pedido("tramite:y", usuario));
        tras.Error.Should().BeNull();
    }

    [Fact]
    public void EnCurso_DosPorUsuario_DiezPorEmpresa_VeintePorProceso()
    {
        var usuario = Guid.NewGuid();
        var uno = _limitador.Tomar(Pedido("u1", usuario));
        _limitador.Tomar(Pedido("u2", usuario)).Error.Should().BeNull();
        var tercera = _limitador.Tomar(Pedido("u3", usuario));
        tercera.Error.Should().Be(Limite);
        tercera.ReintentarEnSegundos.Should().BeInRange(1, 60);
        uno.Dispose();
        _limitador.Tomar(Pedido("u3", usuario)).Error.Should().BeNull();

        var empresa = Guid.NewGuid();
        for (var i = 0; i < 10; i++)
            _limitador.Tomar(Pedido($"e{i}", empresa: empresa)).Error.Should().BeNull();
        _limitador.Tomar(Pedido("e10", empresa: empresa)).Error.Should().Be(Limite);

        for (var i = 0; i < 8; i++)
            _limitador.Tomar(Pedido($"p{i}")).Error.Should().BeNull();
        _limitador.Tomar(Pedido("p8")).Error.Should().Be(Limite, "ya hay 20 en el proceso");
    }

    [Fact]
    public async Task CincuentaALaVezDelMismoTramite_SoloUnaPasa()
    {
        var pedidos = Enumerable.Range(0, 50)
            .Select(_ => Task.Run(() => _limitador.Tomar(Pedido("tramite:a")).Error, TestContext.Current.CancellationToken));

        (await Task.WhenAll(pedidos)).Count(e => e is null).Should().Be(1);
    }

    [Fact]
    public void ElPedido_NoMuestraSusClaves() =>
        Pedido("sim:usuario:ABC123").ToString().Should().NotContain("ABC123");

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Limites_DebenSerPositivos(int invalido)
    {
        new CotizacionLimites().Validos.Should().BeTrue();
        new CotizacionLimites { EnCursoPorEmpresa = invalido }.Validos.Should().BeFalse();
        new CotizacionLimites { PorTramiteHora = invalido }.Validos.Should().BeFalse();
    }
}

internal sealed class RelojDeCotizacion(DateTimeOffset ahora) : TimeProvider
{
    public DateTimeOffset Ahora { get; set; } = ahora;

    public override DateTimeOffset GetUtcNow() => Ahora;
}

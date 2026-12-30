using System.Collections.Concurrent;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Microsoft.Extensions.DependencyInjection;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// El limitador cuenta en memoria mientras viva el host. Con un host por clase, cada prueba estrena el suyo, creado por
/// el mismo registro del API. Uso: <see cref="Registrar"/> al armar el host y <see cref="Reiniciar"/> antes de cada prueba.
/// </summary>
internal sealed class LimitadoresPorPrueba
{
    private readonly ConcurrentBag<Reiniciable> _limitadores = [];

    public void Registrar(IServiceCollection servicios)
    {
        var delApi = servicios.Single(d => d.ServiceType == typeof(ICotizacionLimitador)).ImplementationFactory!;
        servicios.AddSingleton<ICotizacionLimitador>(sp =>
        {
            var limitador = new Reiniciable(() => (ICotizacionLimitador)delApi(sp));
            _limitadores.Add(limitador);
            return limitador;
        });
    }

    public void Reiniciar()
    {
        foreach (var limitador in _limitadores)
            limitador.Reiniciar();
    }

    private sealed class Reiniciable(Func<ICotizacionLimitador> crear) : ICotizacionLimitador
    {
        private ICotizacionLimitador _actual = crear();

        public void Reiniciar() => _actual = crear();

        public CotizacionCupo Tomar(CotizacionPedidoCupo pedido) => _actual.Tomar(pedido);
    }
}

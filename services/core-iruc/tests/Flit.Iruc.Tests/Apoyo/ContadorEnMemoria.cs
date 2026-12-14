using Flit.Iruc.Api.Habilitaciones;

namespace Flit.Iruc.Tests.Apoyo;

/// <summary>
/// Contador de cupos en memoria con la misma semántica que el de core-consultas (reserva solo si consumido &lt; total, devolución
/// sin bajar de cero, total fijado de forma idempotente). La atomicidad real contra Postgres se prueba en core-consultas
/// (<c>ContadorCuposTests</c>); aquí sirve para probar los casos de uso de core-iruc.
/// </summary>
public sealed class ContadorEnMemoria : IContadorCupos
{
    private readonly object _candado = new();
    private readonly Dictionary<(Guid, string), (long Total, long Consumido)> _cupos = [];

    /// <summary>Simula que core-consultas no responde.</summary>
    public bool Caido { get; set; }

    public int Reservas { get; private set; }

    public int Devoluciones { get; private set; }

    public Task<CupoContador> FijarTotalAsync(Guid tenantId, string servicio, long total, CancellationToken ct)
    {
        lock (_candado)
        {
            Verificar();
            var actual = _cupos.GetValueOrDefault((tenantId, servicio));
            _cupos[(tenantId, servicio)] = (total, actual.Consumido);
            return Task.FromResult(Leer(tenantId, servicio));
        }
    }

    public Task<(bool Reservado, CupoContador Estado)> ReservarAsync(Guid tenantId, string servicio, CancellationToken ct)
    {
        lock (_candado)
        {
            Verificar();
            var ok = _cupos.TryGetValue((tenantId, servicio), out var c) && c.Consumido < c.Total;
            if (ok)
            {
                _cupos[(tenantId, servicio)] = (c.Total, c.Consumido + 1);
                Reservas++;
            }

            return Task.FromResult((ok, Leer(tenantId, servicio)));
        }
    }

    public Task<CupoContador> DevolverAsync(Guid tenantId, string servicio, CancellationToken ct)
    {
        lock (_candado)
        {
            Verificar();
            if (_cupos.TryGetValue((tenantId, servicio), out var c) && c.Consumido > 0)
            {
                _cupos[(tenantId, servicio)] = (c.Total, c.Consumido - 1);
                Devoluciones++;
            }

            return Task.FromResult(Leer(tenantId, servicio));
        }
    }

    public Task<CupoContador> ObtenerAsync(Guid tenantId, string servicio, CancellationToken ct)
    {
        lock (_candado)
        {
            Verificar();
            return Task.FromResult(Leer(tenantId, servicio));
        }
    }

    /// <summary>Deja el consumido en un valor, para probar estados sin hacer miles de consultas.</summary>
    public void Consumir(Guid tenantId, string servicio, long consumido)
    {
        lock (_candado)
        {
            var c = _cupos.GetValueOrDefault((tenantId, servicio));
            _cupos[(tenantId, servicio)] = (c.Total, consumido);
        }
    }

    private CupoContador Leer(Guid tenantId, string servicio) =>
        _cupos.TryGetValue((tenantId, servicio), out var c) ? new CupoContador(true, c.Total, c.Consumido) : new CupoContador(false, 0, 0);

    private void Verificar()
    {
        if (Caido)
            throw new ContadorNoDisponibleException("Contador caído (prueba).");
    }
}

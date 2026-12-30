namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>Freno de uso y costo de las cotizaciones y simulaciones (SF-14). En memoria: por réplica.</summary>
public interface ICotizacionLimitador
{
    /// <summary>Toma cupo o dice por qué no. No espera. Se libera al disponerlo; lo rechazado no gasta cupo.</summary>
    CotizacionCupo Tomar(CotizacionPedidoCupo pedido);
}

/// <param name="ClaveEnCurso">
/// Una a la vez por clave. Puede llevar una placa (<c>sim:{sub}:{placa}</c>): solo vive en memoria y se borra al liberar (SG-5).
/// </param>
/// <param name="ClavePorHora">Clave de la ventana de una hora. Sin placa: dura toda la ventana.</param>
/// <param name="TopePorHora">Máximo de <paramref name="ClavePorHora"/> en una hora.</param>
/// <param name="Usuario">Sus topes se comparten entre cotizar y simular.</param>
/// <param name="Empresa">Empresa del trámite o la elegida en la simulación.</param>
public sealed record CotizacionPedidoCupo(string ClaveEnCurso, string ClavePorHora, int TopePorHora, Guid Usuario, Guid Empresa)
{
    public override string ToString() => nameof(CotizacionPedidoCupo);
}

public sealed class CotizacionCupo : IDisposable
{
    private Action? _liberar;

    private CotizacionCupo(string? error, int? reintentarEnSegundos, Action? liberar) =>
        (Error, ReintentarEnSegundos, _liberar) = (error, reintentarEnSegundos, liberar);

    /// <summary>De <see cref="CotizacionErrores"/>; null si hay cupo.</summary>
    public string? Error { get; }

    /// <summary>Solo con <see cref="CotizacionErrores.LimiteCotizaciones"/>.</summary>
    public int? ReintentarEnSegundos { get; }

    public static CotizacionCupo Concedido(Action liberar) => new(null, null, liberar);

    public static CotizacionCupo EnCurso() => new(CotizacionErrores.CotizacionEnCurso, null, null);

    public static CotizacionCupo Limite(int reintentarEnSegundos) => new(CotizacionErrores.LimiteCotizaciones, reintentarEnSegundos, null);

    public void Dispose() => Interlocked.Exchange(ref _liberar, null)?.Invoke();
}

/// <summary>
/// Un solo candado: comprobar y tomar es atómico. Lo rechazado no se cuenta, así que insistir no alarga la espera.
/// </summary>
public sealed class CotizacionLimitador(CotizacionLimites limites, TimeProvider reloj) : ICotizacionLimitador
{
    private const int EsperaPorEnCurso = 5;
    private static readonly TimeSpan Hora = TimeSpan.FromHours(1);
    private static readonly TimeSpan Minuto = TimeSpan.FromMinutes(1);

    private readonly Lock _candado = new();
    private readonly HashSet<string> _enCurso = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, int> _enCursoPorUsuario = [];
    private readonly Dictionary<Guid, int> _enCursoPorEmpresa = [];
    private readonly Dictionary<string, Queue<DateTimeOffset>> _porHora = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Queue<DateTimeOffset>> _porMinuto = [];
    private DateTimeOffset _proximaPurga;

    public CotizacionCupo Tomar(CotizacionPedidoCupo pedido)
    {
        ArgumentNullException.ThrowIfNull(pedido);

        lock (_candado)
        {
            var ahora = reloj.GetUtcNow();
            PurgarSiToca(ahora);

            if (_enCurso.Contains(pedido.ClaveEnCurso))
                return CotizacionCupo.EnCurso();
            if ((Espera(_porHora, pedido.ClavePorHora, Hora, pedido.TopePorHora, ahora)
                ?? Espera(_porMinuto, pedido.Usuario, Minuto, limites.PorUsuarioMinuto, ahora)) is { } espera)
                return CotizacionCupo.Limite(espera);
            if (_enCurso.Count >= limites.EnCursoPorProceso
                || _enCursoPorUsuario.GetValueOrDefault(pedido.Usuario) >= limites.EnCursoPorUsuario
                || _enCursoPorEmpresa.GetValueOrDefault(pedido.Empresa) >= limites.EnCursoPorEmpresa)
                return CotizacionCupo.Limite(EsperaPorEnCurso);

            Marcar(_porHora, pedido.ClavePorHora, ahora);
            Marcar(_porMinuto, pedido.Usuario, ahora);
            _enCurso.Add(pedido.ClaveEnCurso);
            Sumar(_enCursoPorUsuario, pedido.Usuario, 1);
            Sumar(_enCursoPorEmpresa, pedido.Empresa, 1);
            return CotizacionCupo.Concedido(() => Liberar(pedido));
        }
    }

    private void Liberar(CotizacionPedidoCupo pedido)
    {
        lock (_candado)
        {
            _enCurso.Remove(pedido.ClaveEnCurso);
            Sumar(_enCursoPorUsuario, pedido.Usuario, -1);
            Sumar(_enCursoPorEmpresa, pedido.Empresa, -1);
        }
    }

    /// <summary>Segundos hasta que haya cupo en la ventana; null si ya lo hay.</summary>
    private static int? Espera<TClave>(
        Dictionary<TClave, Queue<DateTimeOffset>> ventanas, TClave clave, TimeSpan ventana, int tope, DateTimeOffset ahora)
        where TClave : notnull
    {
        if (!ventanas.TryGetValue(clave, out var marcas))
            return null;

        QuitarVencidas(marcas, ventana, ahora);
        return marcas.Count < tope
            ? null
            : Math.Max(1, (int)Math.Ceiling((marcas.ElementAt(marcas.Count - tope) + ventana - ahora).TotalSeconds));
    }

    /// <summary>Sin esto, cada trámite y usuario distinto quedaría en memoria hasta reiniciar.</summary>
    private void PurgarSiToca(DateTimeOffset ahora)
    {
        if (ahora < _proximaPurga)
            return;

        _proximaPurga = ahora + Minuto;
        Purgar(_porHora, Hora, ahora);
        Purgar(_porMinuto, Minuto, ahora);
    }

    private static void Purgar<TClave>(Dictionary<TClave, Queue<DateTimeOffset>> ventanas, TimeSpan ventana, DateTimeOffset ahora)
        where TClave : notnull
    {
        foreach (var (clave, marcas) in ventanas)
        {
            QuitarVencidas(marcas, ventana, ahora);
            if (marcas.Count == 0)
                ventanas.Remove(clave);
        }
    }

    private static void QuitarVencidas(Queue<DateTimeOffset> marcas, TimeSpan ventana, DateTimeOffset ahora)
    {
        while (marcas.TryPeek(out var primera) && primera + ventana <= ahora)
            marcas.Dequeue();
    }

    private static void Marcar<TClave>(Dictionary<TClave, Queue<DateTimeOffset>> ventanas, TClave clave, DateTimeOffset ahora)
        where TClave : notnull
    {
        if (!ventanas.TryGetValue(clave, out var marcas))
            ventanas[clave] = marcas = new Queue<DateTimeOffset>();
        marcas.Enqueue(ahora);
    }

    private static void Sumar(Dictionary<Guid, int> cuentas, Guid clave, int cambio)
    {
        var cuenta = cuentas.GetValueOrDefault(clave) + cambio;
        if (cuenta == 0)
            cuentas.Remove(clave);
        else
            cuentas[clave] = cuenta;
    }
}

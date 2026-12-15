using System.Collections.Concurrent;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;

/// <summary>Cupo de una apertura en curso; se libera al disponerlo (cuando termina de enviarse el archivo).</summary>
public interface IAperturaLease : IDisposable;

/// <summary>
/// Épica #14676 (ruta «ver archivo») — tope de aperturas simultáneas: un total por proceso y un máximo por persona. Descifrar a
/// disco cuesta CPU y espacio temporal; sin tope, unas pocas pestañas abusivas agotarían el servicio. Es en memoria (por réplica).
/// No usa <c>AddRateLimiter</c>: ese middleware corre antes de autenticar y partiría por IP, no por persona (mismo criterio que
/// <c>BulkInvitationDryRunLimiter</c>), y aquí el cupo debe durar HASTA que termine de enviarse el archivo, no solo el pedido.
/// </summary>
public interface IAperturasArchivoGate
{
    /// <summary>El cupo, o <c>null</c> si la persona ya tiene su máximo o el servicio está lleno (responder 429).</summary>
    Task<IAperturaLease?> TryAcquireAsync(Guid usuario, CancellationToken ct = default);
}

/// <param name="MaxGlobal">Aperturas a la vez por proceso (por defecto 4). Config: <c>CargaDocumentos:Aperturas:MaxGlobal</c>.</param>
/// <param name="MaxPorUsuario">Aperturas a la vez por persona (por defecto 2). Config: <c>CargaDocumentos:Aperturas:MaxPorUsuario</c>.</param>
/// <param name="EsperaGlobal">Cuánto espera un cupo global antes de rechazar (por defecto 2 s).</param>
public sealed class AperturasArchivoGate(int maxGlobal = 4, int maxPorUsuario = 2, TimeSpan? esperaGlobal = null) : IAperturasArchivoGate, IDisposable
{
    private readonly SemaphoreSlim _global = new(Math.Max(1, maxGlobal), Math.Max(1, maxGlobal));
    private readonly int _porUsuario = Math.Max(1, maxPorUsuario);
    private readonly TimeSpan _espera = esperaGlobal ?? TimeSpan.FromSeconds(2);
    private readonly ConcurrentDictionary<Guid, int> _usuarios = new();

    /// <summary>Singleton del contenedor: el semáforo se libera al cerrar el proceso.</summary>
    public void Dispose() => _global.Dispose();

    public async Task<IAperturaLease?> TryAcquireAsync(Guid usuario, CancellationToken ct = default)
    {
        // Primero el cupo de la persona (sin esperar): así un usuario abusivo no ocupa la cola global de los demás.
        if (!ReservarUsuario(usuario))
            return null;
        if (!await _global.WaitAsync(_espera, ct).ConfigureAwait(false))
        {
            LiberarUsuario(usuario);
            return null;
        }

        return new Lease(this, usuario);
    }

    private bool ReservarUsuario(Guid usuario)
    {
        while (true)
        {
            var actual = _usuarios.GetOrAdd(usuario, 0);
            if (actual >= _porUsuario)
                return false;
            if (_usuarios.TryUpdate(usuario, actual + 1, actual))
                return true;
        }
    }

    private void LiberarUsuario(Guid usuario)
    {
        while (true)
        {
            if (!_usuarios.TryGetValue(usuario, out var actual))
                return;
            var siguiente = actual - 1;
            if (siguiente <= 0 ? _usuarios.TryRemove(new KeyValuePair<Guid, int>(usuario, actual)) : _usuarios.TryUpdate(usuario, siguiente, actual))
                return;
        }
    }

    private sealed class Lease(AperturasArchivoGate gate, Guid usuario) : IAperturaLease
    {
        private int _liberado;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _liberado, 1) != 0)
                return;
            gate.LiberarUsuario(usuario);
            gate._global.Release();
        }
    }
}

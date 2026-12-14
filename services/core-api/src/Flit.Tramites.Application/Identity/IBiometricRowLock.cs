namespace Flit.Tramites.Application.Identity;

/// <summary>
/// Bug #15020 — serializa las operaciones que cambian el proveedor de una validación de identidad (activar el flujo manual y
/// recuperar la aprobación de Kyverum): la tabla no tiene versión de fila y las dos operaciones se pisaban. La implementación
/// abre una transacción (con la estrategia de ejecución del contexto), toma el bloqueo de la fila (<c>SELECT … FOR UPDATE</c>) y
/// ejecuta <paramref name="action"/> dentro; quien la llama DEBE volver a leer la validación dentro de la acción (el contexto
/// se limpia al entrar). Sin implementación registrada (pruebas unitarias) los casos de uso ejecutan la acción tal cual.
/// </summary>
public interface IBiometricRowLock
{
    Task<T> RunLockedAsync<T>(Guid validationId, Func<CancellationToken, Task<T>> action, CancellationToken ct = default);
}

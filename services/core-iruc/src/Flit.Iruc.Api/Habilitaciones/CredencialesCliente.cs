using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>Credencial del cliente ante un proveedor. Clase con <see cref="ToString"/> propio: un record imprimiría la credencial.</summary>
public sealed class FijarCredencialClienteSolicitud
{
    public string? Credencial { get; init; }

    public override string ToString() => "FijarCredencialClienteSolicitud(***)";
}

/// <summary>Qué hay para usar al consultar: la credencial del cliente, o ninguna.</summary>
public enum EstadoCredencialCliente
{
    /// <summary>El proveedor no se autentica: no hace falta credencial.</summary>
    NoAplica,
    Disponible,

    /// <summary>El cliente no tiene credencial propia para este proveedor: la consulta no sale.</summary>
    Faltante,
}

public sealed record CredencialResuelta(EstadoCredencialCliente Estado, CredencialSecreta? Credencial);

/// <summary>
/// Credencial por cliente ante el proveedor (HU #14865). Cada consulta usa la credencial del cliente que la hace y solo esa: el
/// cifrado la ata a (cliente, proveedor), así que ni copiada a la fila de otro cliente se abre. Nunca se devuelve ni se registra.
/// </summary>
public sealed class CredencialesClienteHandler(ICatalogoRepositorio catalogo, IGuardaCredencialProveedor guardador)
{

    public async Task<ResultadoOperacion<bool>> FijarAsync(Guid tenantId, Guid proveedorId, FijarCredencialClienteSolicitud solicitud, string usuario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        if (tenantId == Guid.Empty)
            return ResultadoOperacion<bool>.Falla(EstadoOperacion.Invalido, "cliente", "El cliente es obligatorio.");
        var proveedor = await catalogo.ObtenerProveedorAsync(proveedorId, ct).ConfigureAwait(false);
        if (proveedor is null)
            return ResultadoOperacion<bool>.Falla(EstadoOperacion.NoEncontrado, "proveedor", "El proveedor no existe.");
        if (proveedor.TipoAutenticacion == TipoAutenticacion.Ninguna)
            return ResultadoOperacion<bool>.Falla(EstadoOperacion.Invalido, "credencial", "Este proveedor no usa autenticación: no lleva credencial por cliente.");
        if (ReglasCredencial.Motivo(proveedor.TipoAutenticacion, solicitud.Credencial) is { } motivo)
            return ResultadoOperacion<bool>.Falla(EstadoOperacion.Invalido, "credencial", motivo);

        // La credencial la guarda core-consultas, cifrada y atada a (empresa, proveedor). IRUC no la conserva.
        var (guardada, mensaje) = await guardador.GuardarAsync(tenantId, proveedorId, solicitud.Credencial!, ct).ConfigureAwait(false);
        if (!guardada)
            return ResultadoOperacion<bool>.Falla(EstadoOperacion.Invalido, "credencial", mensaje);

        return ResultadoOperacion<bool>.Ok(true);
    }
}

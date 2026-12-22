using Flit.Consultas.Grpc.V1;
using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Consulta al proveedor a través de core-consultas (ADR-0065, opción B): core-consultas guarda la credencial de cada empresa
/// y hace la llamada. Aquí solo viajan la URL, la autenticación, los parámetros y el dato; nunca la credencial.
/// La URL y el método HTTP son del servicio; los parámetros viajan en la dirección o en el cuerpo según su ubicación.
/// </summary>
public sealed class ConsultaExternaGrpc(ConsultaExternaService.ConsultaExternaServiceClient cliente) : IProveedorConsulta, IGuardaCredencialProveedor
{
    /// <summary>Scope que exige core-consultas para <c>ConsultaExternaService</c>.</summary>
    public const string Scope = "platform.consultas";

    public async Task<(bool Guardada, string Mensaje)> GuardarAsync(Guid tenantId, Guid proveedorId, string credencial, CancellationToken ct)
    {
        var r = await cliente.GuardarCredencialProveedorAsync(
            new GuardarCredencialProveedorRequest { TenantId = tenantId.ToString(), ProveedorId = proveedorId.ToString(), Credencial = credencial },
            cancellationToken: ct);
        return (r.Guardada, r.Mensaje);
    }

    public Task<RespuestaProveedor> ConsultarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, CancellationToken ct) =>
        ProbarAsync(proveedor, servicio, tenantId, usuario, dato, null, ct);

    public async Task<RespuestaProveedor> ProbarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, string? credencialPrueba, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(proveedor);
        ArgumentNullException.ThrowIfNull(servicio);

        var peticion = new ConsultarProveedorRequest
        {
            TenantId = tenantId.ToString(),
            Usuario = usuario,
            ProveedorId = proveedor.Id.ToString(),
            // La URL y el método son del servicio (un proveedor puede tener varios endpoints). Servicios anteriores: URL base del proveedor.
            UrlBase = string.IsNullOrWhiteSpace(servicio.Url) ? proveedor.UrlBase : servicio.Url,
            TipoAutenticacion = proveedor.TipoAutenticacion.ToString(),
            Metodo = servicio.Metodo ?? "GET",
            Dato = dato,
            CredencialPrueba = credencialPrueba ?? string.Empty,
        };
        peticion.Parametros.AddRange(servicio.Parametros.Select(p => new Parametro
        {
            Nombre = p.Nombre,
            Valor = p.Origen == ParametroServicio.OrigenUsuario ? dato : p.ValorFijo,
            Ubicacion = p.Ubicacion,
        }));

        var respuesta = await cliente.ConsultarProveedorAsync(peticion, cancellationToken: ct);
        return new RespuestaProveedor(
            respuesta.Exitosa,
            respuesta.Exitosa ? respuesta.Cuerpo : null,
            respuesta.EstadoHttp == 0 ? null : respuesta.EstadoHttp,
            respuesta.Mensaje);
    }
}

/// <summary>Sin core-consultas configurado no se consulta a ningún proveedor: la consulta falla cerrada y no gasta cupo.</summary>
internal sealed class ConsultaExternaNoConfigurada : IProveedorConsulta, IGuardaCredencialProveedor
{
    public Task<(bool Guardada, string Mensaje)> GuardarAsync(Guid tenantId, Guid proveedorId, string credencial, CancellationToken ct) =>
        Task.FromResult((false, "Las consultas externas no están disponibles en este momento."));

    public Task<RespuestaProveedor> ConsultarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, CancellationToken ct) =>
        Task.FromResult(new RespuestaProveedor(false, null, null, "Las consultas externas no están disponibles en este momento."));
}

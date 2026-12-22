using Flit.Consultas.Grpc.V1;
using Grpc.Core;

namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>
/// <c>flit.consultas.v1.ConsultaExternaService</c> (Épica #14780, opción B). Scope <c>platform.consultas</c>; el tenant llega en el
/// request y se valida aquí. Las credenciales se guardan cifradas y nunca salen por este servicio.
/// </summary>
internal sealed class ConsultaExternaGrpcService(
    ConsultaExternaHandler handler, ICifradorCredencialesExternas cifrador, IConsultaExternaRepositorio repositorio, TimeProvider reloj)
    : ConsultaExternaService.ConsultaExternaServiceBase
{
    public const string Scope = "platform.consultas";

    private const int LargoMaximoDato = 100;
    private const int LargoMaximoCredencial = 2000;
    private const int LargoMaximoCuerpo = 1024 * 1024;

    public override async Task<ConsultarProveedorResponse> ConsultarProveedor(ConsultarProveedorRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = LeerTenant(request.TenantId);
        var proveedor = LeerGuid(request.ProveedorId, "El proveedor no es válido.");
        if (!Uri.TryCreate(request.UrlBase, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            throw Invalido("La URL del proveedor debe ser https.");
        if (!Enum.TryParse<TipoAutenticacionExterna>(request.TipoAutenticacion, ignoreCase: true, out var tipo) || !Enum.IsDefined(tipo))
            throw Invalido("El tipo de autenticación no es válido.");
        var metodo = request.Metodo.Trim().ToUpperInvariant();
        if (metodo is not ("GET" or "POST"))
            throw Invalido("El método debe ser GET o POST.");
        if (string.IsNullOrWhiteSpace(request.Usuario))
            throw Invalido("Falta el usuario que consulta.");
        var dato = request.Dato.Trim();
        if (dato.Length == 0 || dato.Length > LargoMaximoDato || dato.Any(char.IsControl))
            throw Invalido($"El dato a consultar es obligatorio (máximo {LargoMaximoDato} caracteres).");

        // Credencial de prueba (opcional): mismas reglas que al guardarla. Vacía = se usa la guardada.
        var credencialPrueba = request.CredencialPrueba.Length == 0 ? null : ValidarCredencial(request.CredencialPrueba);

        var parametros = new List<ParametroEnvio>();
        foreach (var p in request.Parametros)
        {
            var nombre = p.Nombre.Trim();
            if (nombre.Length == 0)
                throw Invalido("Cada parámetro necesita su nombre.");
            if (p.Ubicacion is not ("url" or "cuerpo"))
                throw Invalido("La ubicación de un parámetro debe ser url o cuerpo.");
            parametros.Add(new ParametroEnvio(nombre, p.Valor, EnUrl: p.Ubicacion == "url"));
        }

        var respuesta = await handler.EjecutarAsync(new SolicitudConsultaExterna
        {
            TenantId = tenant,
            Usuario = request.Usuario.Trim(),
            ProveedorId = proveedor,
            UrlBase = url,
            Tipo = tipo,
            Metodo = metodo,
            Parametros = parametros,
            Dato = dato,
            CredencialPrueba = credencialPrueba,
        }, context.CancellationToken).ConfigureAwait(false);

        return new ConsultarProveedorResponse
        {
            Exitosa = respuesta.Exitosa,
            EstadoHttp = respuesta.EstadoHttp,
            Cuerpo = respuesta.Cuerpo.Length > LargoMaximoCuerpo ? string.Empty : respuesta.Cuerpo,
            Mensaje = respuesta.Mensaje,
        };
    }

    public override async Task<GuardarCredencialProveedorResponse> GuardarCredencialProveedor(GuardarCredencialProveedorRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Tenant vacío = credencial del proveedor (la configura FLIT). Con tenant, es la de esa empresa.
        var tenant = string.IsNullOrWhiteSpace(request.TenantId) || request.TenantId == Guid.Empty.ToString()
            ? ConsultaExternaHandler.CredencialDelProveedor
            : LeerTenant(request.TenantId);
        var proveedor = LeerGuid(request.ProveedorId, "El proveedor no es válido.");
        var credencial = ValidarCredencial(request.Credencial);

        var cifrada = cifrador.Cifrar(credencial, tenant, proveedor);
        await repositorio.GuardarCredencialAsync(tenant, proveedor, cifrada, "iruc", reloj.GetUtcNow(), context.CancellationToken).ConfigureAwait(false);
        return new GuardarCredencialProveedorResponse { Guardada = true, Mensaje = "Credencial guardada." };
    }

    private static string ValidarCredencial(string credencial)
    {
        if (string.IsNullOrWhiteSpace(credencial) || credencial.Length > LargoMaximoCredencial || credencial.Any(char.IsControl))
            throw Invalido($"La credencial es obligatoria (máximo {LargoMaximoCredencial} caracteres, sin caracteres de control).");
        return credencial;
    }

    private static Guid LeerTenant(string valor) => LeerGuid(valor, "La empresa no es válida.");

    private static Guid LeerGuid(string valor, string mensaje)
    {
        if (!Guid.TryParse(valor, out var id) || id == Guid.Empty)
            throw Invalido(mensaje);
        return id;
    }

    private static RpcException Invalido(string mensaje) => new(new Status(StatusCode.InvalidArgument, mensaje));
}

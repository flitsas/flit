using Flit.Consultas.Api.Grpc;
using Flit.Consultas.Grpc.V1;
using Grpc.Core;

namespace Flit.Consultas.Api.Comparendos;

/// <summary>
/// <c>flit.consultas.v1.FuentesComparendosService</c> (HU #13520): las fuentes de Gestión de Comparendos. Quien llama
/// elige canal y proveedor; aquí se valida, se ejecuta y se mide el consumo (fuente «comparendos»). Separado de
/// <c>ConsultarMultas</c> a propósito (decisión del 2026-10-13).
/// </summary>
internal sealed class FuentesComparendosGrpcService(IEnumerable<IProveedorComparendos> proveedores, IEnumerable<IProveedorResoluciones> proveedoresResoluciones, ProveedorContratosRenting contratos, ConsumoRecorder consumo)
    : FuentesComparendosService.FuentesComparendosServiceBase
{
    public override Task<ListarProveedoresComparendosResponse> ListarProveedoresComparendos(ListarProveedoresComparendosRequest request, ServerCallContext context)
    {
        var r = new ListarProveedoresComparendosResponse();
        foreach (var p in proveedores)
        {
            var item = new ProveedorComparendos { Clave = p.Clave, Nombre = p.Nombre, Conectado = p.NoConectado is null };
            item.Canales.AddRange(p.Canales);
            if (p.NoConectado is { } motivo)
                item.Motivo = motivo;
            r.Proveedores.Add(item);
        }

        return Task.FromResult(r);
    }

    public override Task<ConsultarComparendosResponse> ConsultarComparendos(ConsultarComparendosRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Canal == CanalComparendos.Unspecified)
            throw Invalido("Indica el canal.");
        if (Fuente.PorPlaca(request.Canal) ? string.IsNullOrWhiteSpace(request.Placa) : string.IsNullOrWhiteSpace(request.NumeroDocumento))
            throw Invalido(Fuente.PorPlaca(request.Canal) ? "Se necesita la placa." : "Se necesita el número de documento.");
        var proveedor = proveedores.FirstOrDefault(p => p.Clave == request.Proveedor)
            ?? throw new RpcException(new Status(StatusCode.FailedPrecondition, $"Proveedor desconocido: «{request.Proveedor}»."));
        if (!proveedor.Canales.Contains(request.Canal))
            throw new RpcException(new Status(StatusCode.FailedPrecondition, $"{proveedor.Nombre} no atiende el canal {request.Canal}."));
        if (proveedor.NoConectado is { } motivo)
            throw new RpcException(new Status(StatusCode.FailedPrecondition, motivo));

        return consumo.MedirAsync(context, "comparendos", () => proveedor.ConsultarAsync(request, context.CancellationToken), r =>
            (r.Proveedor, r.Parciales.Any(p => p.Resultado == ResultadoFuente.Error) ? "error"
                : r.Parciales.All(p => p.Resultado == ResultadoFuente.ExitosaVacia) ? "vacia" : "con_datos", false));
    }

    public override Task<ConsultarResolucionesResponse> ConsultarResoluciones(ConsultarResolucionesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.NumeroDocumento))
            throw Invalido("Se necesita el número de documento.");
        if (string.IsNullOrWhiteSpace(request.TipoDocumento))
            throw Invalido("Se necesita el tipo de documento.");
        var proveedor = proveedoresResoluciones.FirstOrDefault(p => string.Equals(p.ClaveResoluciones, request.Proveedor, StringComparison.OrdinalIgnoreCase))
            ?? throw new RpcException(new Status(StatusCode.FailedPrecondition, $"Proveedor desconocido: «{request.Proveedor}»."));
        if (proveedor.NoConectado is { } motivo)
            throw new RpcException(new Status(StatusCode.FailedPrecondition, motivo));

        return consumo.MedirAsync(context, "comparendos", () => proveedor.ConsultarResolucionesAsync(request, context.CancellationToken), r =>
            (r.Proveedor, r.HasError ? "error" : r.Resoluciones.Count == 0 ? "vacia" : "con_datos", false));
    }

    public override Task<ConsultarContratoConductorResponse> ConsultarContratoConductor(ConsultarContratoConductorRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Proveedor != ProveedorContratosRenting.ClaveProveedor)
            throw new RpcException(new Status(StatusCode.FailedPrecondition, $"Proveedor de contratos desconocido: «{request.Proveedor}»."));
        if (string.IsNullOrWhiteSpace(request.Placa))
            throw Invalido("Se necesita la placa.");
        if (!DateOnly.TryParseExact(request.Fecha, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var fecha))
            throw Invalido("Se necesita la fecha (AAAA-MM-DD).");
        // GDC punto 19: la hora (HH:mm) es opcional; sin ella se consulta al mediodía, como antes.
        TimeOnly? hora = null;
        if (request.HasHora)
        {
            if (!TimeOnly.TryParseExact(request.Hora, "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var h))
                throw Invalido("La hora va como HH:mm (24 horas).");
            hora = h;
        }

        if (contratos.NoConectado is { } motivo)
            throw new RpcException(new Status(StatusCode.FailedPrecondition, motivo));

        return consumo.MedirAsync(context, "contratos", () => contratos.ConsultarAsync(request.Placa, fecha, context.CancellationToken, hora), r =>
            (r.Proveedor, r.Resultado switch
            {
                ResultadoContratoConductor.Encontrado => "con_datos",
                ResultadoContratoConductor.NoEncontrado => "vacia",
                _ => "error",
            }, false));
    }

    /// <summary>HU #13843: solo el inicio de sesión con la API de contratos; nunca consulta una placa.</summary>
    public override Task<ProbarContratoConductorResponse> ProbarContratoConductor(ProbarContratoConductorRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (request.Proveedor != ProveedorContratosRenting.ClaveProveedor)
            throw new RpcException(new Status(StatusCode.FailedPrecondition, $"Proveedor de contratos desconocido: «{request.Proveedor}»."));
        return contratos.ProbarAsync(context.CancellationToken);
    }

    private static RpcException Invalido(string mensaje) => new(new Status(StatusCode.InvalidArgument, mensaje));
}

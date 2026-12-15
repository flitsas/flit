using Flit.Consultas.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;

namespace Flit.Consultas.Api.Cupos;

/// <summary>
/// <c>flit.consultas.v1.CuposConsultaService</c> (Épica #14780, HU #14848). Encendido por defecto para que una compañía
/// habilitada pueda consultar. Se apaga con <c>Consultas:Cupos:Habilitado=false</c>. Solo lo puede llamar core-iruc.
/// </summary>
internal sealed class CuposGrpcService(ContadorCupos contador) : CuposConsultaService.CuposConsultaServiceBase
{
    public const string Scope = "platform.consultas.admin";
    internal const string ClienteAutorizado = "svc-iruc";

    public override async Task<FijarTotalResponse> FijarTotal(FijarTotalRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        Autorizar(context);
        if (request.Total < 0)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "El total no puede ser negativo."));
        var (tenant, servicio) = Leer(request.TenantId, request.Servicio);
        return new FijarTotalResponse { Estado = AProto(await contador.FijarTotalAsync(tenant, servicio, request.Total, context.CancellationToken).ConfigureAwait(false)) };
    }

    public override async Task<ReservarResponse> Reservar(ReservarRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        Autorizar(context);
        var (tenant, servicio) = Leer(request.TenantId, request.Servicio);
        var (reservado, estado) = await contador.ReservarAsync(tenant, servicio, context.CancellationToken).ConfigureAwait(false);
        return new ReservarResponse { Reservado = reservado, Estado = AProto(estado) };
    }

    public override async Task<DevolverResponse> Devolver(DevolverRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        Autorizar(context);
        var (tenant, servicio) = Leer(request.TenantId, request.Servicio);
        return new DevolverResponse { Estado = AProto(await contador.DevolverAsync(tenant, servicio, context.CancellationToken).ConfigureAwait(false)) };
    }

    public override async Task<ObtenerResponse> Obtener(ObtenerRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        Autorizar(context);
        var (tenant, servicio) = Leer(request.TenantId, request.Servicio);
        return new ObtenerResponse { Estado = AProto(await contador.ObtenerAsync(tenant, servicio, context.CancellationToken).ConfigureAwait(false)) };
    }

    private static void Autorizar(ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!string.Equals(PlatformServiceCaller.From(context).ClientId, ClienteAutorizado, StringComparison.Ordinal))
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Solo core-iruc puede usar el contador de cupos."));
    }

    private static (Guid Tenant, string Servicio) Leer(string tenantId, string servicio)
    {
        if (!Guid.TryParse(tenantId, out var tenant) || tenant == Guid.Empty)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "La empresa no es válida."));
        var codigo = servicio?.Trim() ?? string.Empty;
        if (codigo.Length is 0 or > 50)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "El servicio es obligatorio (máximo 50 caracteres)."));
        return (tenant, codigo);
    }

    private static EstadoCupo AProto(EstadoDeCupo e) => new() { Existe = e.Existe, Total = e.Total, Consumido = e.Consumido };
}

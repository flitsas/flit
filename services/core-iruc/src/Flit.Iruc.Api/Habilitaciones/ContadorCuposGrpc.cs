using Flit.Consultas.Grpc.V1;
using Grpc.Core;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Cliente gRPC del contador atómico de core-consultas (HU #14848). Cualquier falla del canal se vuelve
/// <see cref="ContadorNoDisponibleException"/>: sin contador no se reserva cupo y la consulta no sale (falla cerrado).
/// </summary>
internal sealed class ContadorCuposGrpc(CuposConsultaService.CuposConsultaServiceClient cliente) : IContadorCupos
{
    public const string Scope = "platform.consultas.admin";
    public const string ClaveAddress = "Iruc:Consultas:Address";

    public Task<CupoContador> FijarTotalAsync(Guid tenantId, string servicio, long total, CancellationToken ct) =>
        Llamar(async () => A((await cliente.FijarTotalAsync(new FijarTotalRequest { TenantId = tenantId.ToString(), Servicio = servicio, Total = total }, cancellationToken: ct).ConfigureAwait(false)).Estado));

    public Task<(bool Reservado, CupoContador Estado)> ReservarAsync(Guid tenantId, string servicio, CancellationToken ct) =>
        Llamar(async () =>
        {
            var r = await cliente.ReservarAsync(new ReservarRequest { TenantId = tenantId.ToString(), Servicio = servicio }, cancellationToken: ct).ConfigureAwait(false);
            return (r.Reservado, A(r.Estado));
        });

    public Task<CupoContador> DevolverAsync(Guid tenantId, string servicio, CancellationToken ct) =>
        Llamar(async () => A((await cliente.DevolverAsync(new DevolverRequest { TenantId = tenantId.ToString(), Servicio = servicio }, cancellationToken: ct).ConfigureAwait(false)).Estado));

    public Task<CupoContador> ObtenerAsync(Guid tenantId, string servicio, CancellationToken ct) =>
        Llamar(async () => A((await cliente.ObtenerAsync(new ObtenerRequest { TenantId = tenantId.ToString(), Servicio = servicio }, cancellationToken: ct).ConfigureAwait(false)).Estado));

    private static CupoContador A(EstadoCupo e) => new(e.Existe, e.Total, e.Consumido);

    private static async Task<T> Llamar<T>(Func<Task<T>> llamada)
    {
        try
        {
            return await llamada().ConfigureAwait(false);
        }
        catch (RpcException ex)
        {
            // Solo el código: el mensaje del servidor no se propaga.
            throw new ContadorNoDisponibleException($"El contador de cupos respondió {ex.StatusCode}.", ex);
        }
    }
}

/// <summary>Sin dirección configurada del contador: nada se reserva (falla cerrado).</summary>
internal sealed class ContadorCuposNoConfigurado : IContadorCupos
{
    private static ContadorNoDisponibleException Falla() =>
        new($"El contador de cupos no está configurado ({ContadorCuposGrpc.ClaveAddress}).");

    public Task<CupoContador> FijarTotalAsync(Guid tenantId, string servicio, long total, CancellationToken ct) => throw Falla();

    public Task<(bool Reservado, CupoContador Estado)> ReservarAsync(Guid tenantId, string servicio, CancellationToken ct) => throw Falla();

    public Task<CupoContador> DevolverAsync(Guid tenantId, string servicio, CancellationToken ct) => throw Falla();

    public Task<CupoContador> ObtenerAsync(Guid tenantId, string servicio, CancellationToken ct) => throw Falla();
}

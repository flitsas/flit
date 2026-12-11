using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Plataforma;

namespace Flit.Diagnostico.Api.Modulos.Consultas;

/// <summary>
/// Consultas de impuesto del vehículo y «Verificar pago» (HU #14959, B9; <see cref="ConsultasImpuesto"/>):
/// <list type="bullet">
/// <item><c>GET /diagnosticos/{id}/vehiculos/{vid}/impuesto/consultas</c> con <c>diagnostico.diagnosticos.ver</c>: 200
/// <c>{ items: [{ id, fecha, estado, tiene_deuda, monto_total }] }</c>, sin caché.</item>
/// <item><c>POST /diagnosticos/{id}/vehiculos/{vid}/impuesto/verificar-pago</c> con <c>diagnostico.consultas.reprocesar</c>, sin
/// cuerpo (lo que venga se ignora): 202 <c>{ id, estado }</c>; 409 <c>CONSULTA_EN_CURSO</c> si la anterior sigue en vuelo.</item>
/// </list>
/// Las dos responden 404 si el lote no se ve, el vehículo no es del lote o no tiene celda de impuesto.
/// </summary>
internal static class EndpointsImpuesto
{
    public const string RutaConsultas = DiagnosticosEndpoints.Ruta + "/{id:guid}/vehiculos/{vid:guid}/impuesto/consultas";
    public const string RutaVerificarPago = DiagnosticosEndpoints.Ruta + "/{id:guid}/vehiculos/{vid:guid}/impuesto/verificar-pago";

    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet(RutaConsultas, Listar).RequirePermiso(Permisos.DiagnosticosVer).SinCacheEnRespuesta().WithName("ListarConsultasImpuesto");
        api.MapPost(RutaVerificarPago, VerificarPago).RequirePermiso(Permisos.ConsultasReprocesar).WithName("VerificarPagoImpuesto");
    }

    public static IServiceCollection AddConsultasImpuesto(this IServiceCollection services)
    {
        services.AddScoped<ConsultasImpuesto>();
        return services;
    }

    private static async Task<IResult> Listar(Guid id, Guid vid, ConsultasImpuesto consultas, CancellationToken ct) =>
        Results.Ok(await consultas.ListarAsync(id, vid, ct).ConfigureAwait(false));

    private static async Task<IResult> VerificarPago(Guid id, Guid vid, ConsultasImpuesto consultas, CancellationToken ct) =>
        Results.Accepted(value: await consultas.VerificarPagoAsync(id, vid, ct).ConfigureAwait(false));
}

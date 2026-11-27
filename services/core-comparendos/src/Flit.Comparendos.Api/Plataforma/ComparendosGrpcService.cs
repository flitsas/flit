using System.Globalization;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;

namespace Flit.Comparendos.Api.Plataforma;

/// <summary>
/// <c>flit.comparendos.v1.ComparendosService</c> (HU #14761, ADR-0094): lo que Comparendos le responde a otros servicios por
/// la red interna. Fachada delgada sobre <see cref="ServicioMetricasPorNit"/>. Quién llama y por qué empresa lo valida el
/// interceptor del SDK (token de servicio con audiencia <c>comparendos</c> y scope <see cref="Scope"/>; la empresa en
/// <c>x-flit-tenant-id</c>). <c>ObtenerResumenEmpresa</c> sigue sin implementar (UNIMPLEMENTED).
/// </summary>
internal sealed class ComparendosGrpcService(ServicioMetricasPorNit metricas) : ComparendosService.ComparendosServiceBase
{
    public const string Scope = "platform.comparendos.metricas";

    public override async Task<ListarMetricasPorNitResponse> ListarMetricasPorNit(ListarMetricasPorNitRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        var respuesta = new ListarMetricasPorNitResponse();
        foreach (var m in await metricas.ListarAsync(empresa, context.CancellationToken).ConfigureAwait(false))
        {
            respuesta.Nits.Add(new MetricasNit
            {
                NitId = m.NitId.ToString(),
                TipoDocumento = m.TipoDocumento.ToString(),
                Nit = m.Nit,
                RazonSocial = m.RazonSocial ?? string.Empty,
                ValorComparendos = Decimal(m.ValorComparendos),
                CantidadComparendos = m.CantidadComparendos,
                ValorResoluciones = Decimal(m.ValorResoluciones),
                CantidadResoluciones = m.CantidadResoluciones,
            });
        }

        return respuesta;
    }

    private static string Decimal(decimal valor) => valor.ToString("F2", CultureInfo.InvariantCulture);
}

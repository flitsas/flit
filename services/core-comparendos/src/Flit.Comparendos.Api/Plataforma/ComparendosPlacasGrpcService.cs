using System.Globalization;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;

namespace Flit.Comparendos.Api.Plataforma;

/// <summary>
/// <c>flit.comparendos.v1.ComparendosPlacasService</c> (ADR-0102, F5): comparendos por placa para Flotas. Fachada delgada sobre
/// <see cref="ServicioComparendosPorPlacas"/>. Quién llama y por qué empresa lo valida el interceptor del SDK (token de servicio con audiencia
/// <c>comparendos</c> y scope <see cref="Scope"/>; la empresa en <c>x-flit-tenant-id</c>). Los logs no llevan placas.
/// </summary>
internal sealed class ComparendosPlacasGrpcService(ServicioComparendosPorPlacas servicio) : ComparendosPlacasService.ComparendosPlacasServiceBase
{
    public const string Scope = "platform.comparendos.placas";

    public override async Task<ListarComparendosPorPlacasResponse> ListarComparendosPorPlacas(ListarComparendosPorPlacasRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var placas = request.Placas.Select(p => (p ?? string.Empty).Trim().ToUpperInvariant()).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (placas.Count is 0 or > ServicioComparendosPorPlacas.MaximoPlacas || placas.Any(p => p.Length > 10))
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"placas debe traer de 1 a {ServicioComparendosPorPlacas.MaximoPlacas} placas válidas."));
        var empresa = PlatformServiceCaller.From(context).TenantId;
        var respuesta = new ListarComparendosPorPlacasResponse();
        foreach (var c in await servicio.ListarAsync(empresa, placas, context.CancellationToken).ConfigureAwait(false))
            respuesta.Comparendos.Add(Mapear(c));

        return respuesta;
    }

    public override async Task<ObtenerDetalleComparendoEnVivoResponse> ObtenerDetalleComparendoEnVivo(ObtenerDetalleComparendoEnVivoRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var numero = (request.Numero ?? string.Empty).Trim();
        var placa = (request.Placa ?? string.Empty).Trim().ToUpperInvariant();
        if (numero.Length == 0 || placa.Length == 0)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "numero y placa son obligatorios."));
        var empresa = PlatformServiceCaller.From(context).TenantId;
        var d = await servicio.ObtenerDetalleEnVivoAsync(empresa, numero, placa, context.CancellationToken).ConfigureAwait(false);
        if (d is null) return new ObtenerDetalleComparendoEnVivoResponse { Encontrado = false };
        return new ObtenerDetalleComparendoEnVivoResponse
        {
            Encontrado = true,
            Comparendo = Mapear(d.Comparendo),
            TipoDocumentoInfractor = d.TipoDocumentoInfractor ?? string.Empty,
            NumeroDocumentoInfractor = d.NumeroDocumentoInfractor ?? string.Empty,
            NombreInfractor = d.NombreInfractor ?? string.Empty,
            DireccionInfraccion = d.DireccionInfraccion ?? string.Empty,
        };
    }

    private static ComparendoPlaca Mapear(FilaComparendoPlaca c) => new()
    {
        Numero = c.Numero,
        Placa = c.Placa,
        FechaImposicion = c.FechaImposicion?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
        CodigoInfraccion = c.CodigoInfraccion ?? string.Empty,
        DescripcionInfraccion = c.DescripcionInfraccion ?? string.Empty,
        EstadoJuridico = c.EstadoFuente ?? string.Empty,
        Valor = c.Valor.ToString("F2", CultureInfo.InvariantCulture),
        Pendiente = c.Pendiente,
        OrganismoTransito = c.OrganismoTransito ?? string.Empty,
        ModalidadCobro = c.ModalidadCobro,
        SaldoCero = c.SaldoCero,
        ConsultadoEn = c.ConsultadoEn?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
        Fotodeteccion = c.Fotodeteccion,
        FechaNotificacion = c.FechaNotificacion?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
        DireccionInfraccion = c.DireccionInfraccion ?? string.Empty,
    };
}

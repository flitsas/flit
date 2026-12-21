using System.Globalization;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;

namespace Flit.Impuestos.Api.Grpc;

/// <summary>
/// <c>flit.impuestos.v1.ImpuestosPlacasService</c> (ADR-0102, F5): la situación del impuesto vehicular de las placas de una empresa, para Flotas.
/// Reutiliza la clasificación del listado de la flota (<see cref="ListadoPlacas"/>). La empresa sale de la metadata <c>x-flit-tenant-id</c> ya
/// validada por el interceptor del SDK (scope <see cref="Scope"/>, audiencia <c>impuestos</c>) y se abre un contexto con esa empresa fijada. Sin datos
/// del propietario; los logs no llevan placas.
/// </summary>
internal sealed class ImpuestosPlacasGrpcService(AlmacenCredenciales almacen) : ImpuestosPlacasService.ImpuestosPlacasServiceBase
{
    public const string Scope = "platform.impuestos.placas";
    public const int MaximoPlacas = 500;

    public override async Task<ListarSituacionPorPlacasResponse> ListarSituacionPorPlacas(ListarSituacionPorPlacasRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var placas = request.Placas.Select(p => (p ?? string.Empty).Trim().ToUpperInvariant()).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (placas.Count is 0 or > MaximoPlacas || placas.Any(p => p.Length > 10))
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"placas debe traer de 1 a {MaximoPlacas} placas válidas."));
        var empresa = PlatformServiceCaller.From(context).TenantId;
        await using var db = almacen.ContextoDe(empresa);
        var respuesta = new ListarSituacionPorPlacasResponse();
        foreach (var f in await ListadoPlacas.SituacionPorPlacasAsync(db, empresa, placas, context.CancellationToken).ConfigureAwait(false))
        {
            respuesta.Placas.Add(new SituacionImpuestoPlaca
            {
                Placa = f.Placa,
                Situacion = f.Situacion,
                ConDeuda = f.ConDeuda,
                TotalAPagar = f.TotalAPagar?.ToString("F2", CultureInfo.InvariantCulture) ?? string.Empty,
                DepartamentoCodigo = f.DepartamentoCodigo ?? string.Empty,
                DepartamentoNombre = f.DepartamentoNombre ?? string.Empty,
                ConsultadoEn = f.ConsultadoEn?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            });
        }

        return respuesta;
    }
}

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
internal sealed class ComparendosGrpcService(ServicioMetricasPorNit metricas, ServicioListadosPorNit listados) : ComparendosService.ComparendosServiceBase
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

    public override async Task<ListarComparendosPorNitResponse> ListarComparendosPorNit(ListarComparendosPorNitRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var nitId = Identificador(request.NitId);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        var p = await listados.ComparendosAsync(empresa, nitId, request.Pagina, request.Tamano, context.CancellationToken, Filtro(request.Q, request.Desde, request.Hasta, request.Estados, request.Oficinas)).ConfigureAwait(false)
            ?? throw NoEncontrado();
        var respuesta = new ListarComparendosPorNitResponse { Nit = Cabecera(p.NitId, p.TipoDocumento, p.Nit, p.RazonSocial), Total = p.Total, Pagina = p.Pagina, Tamano = p.Tamano, OpcionesFiltro = Opciones(p.Opciones), ValorTotal = Decimal(p.ValorTotal) };
        respuesta.Comparendos.AddRange(p.Items.Select(c => new ComparendoNit
        {
            Id = c.Id.ToString(),
            Numero = c.Numero,
            FechaImposicion = Fecha(c.FechaImposicion),
            Placa = c.Placa ?? string.Empty,
            CodigoInfraccion = c.CodigoInfraccion ?? string.Empty,
            DescripcionInfraccion = c.DescripcionInfraccion ?? string.Empty,
            OrganismoTransito = c.OrganismoTransito ?? string.Empty,
            EstadoJuridico = c.EstadoJuridico ?? string.Empty,
            Valor = Decimal(c.Valor),
        }));
        return respuesta;
    }

    public override async Task<ListarResolucionesPorNitResponse> ListarResolucionesPorNit(ListarResolucionesPorNitRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var nitId = Identificador(request.NitId);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        var p = await listados.ResolucionesAsync(empresa, nitId, request.Pagina, request.Tamano, context.CancellationToken, Filtro(request.Q, request.Desde, request.Hasta, request.Estados, request.Oficinas)).ConfigureAwait(false)
            ?? throw NoEncontrado();
        var respuesta = new ListarResolucionesPorNitResponse { Nit = Cabecera(p.NitId, p.TipoDocumento, p.Nit, p.RazonSocial), Total = p.Total, Pagina = p.Pagina, Tamano = p.Tamano, OpcionesFiltro = Opciones(p.Opciones), ValorTotal = Decimal(p.ValorTotal) };
        respuesta.Resoluciones.AddRange(p.Items.Select(r => new ResolucionNit
        {
            Id = r.Id.ToString(),
            Numero = r.Numero,
            Fecha = Fecha(r.Fecha),
            Tipo = r.Tipo ?? string.Empty,
            NumeroComparendo = r.NumeroComparendo ?? string.Empty,
            Secretaria = r.Secretaria ?? string.Empty,
            EstadoFuente = r.EstadoFuente ?? string.Empty,
            Valor = r.Valor is { } v ? Decimal(v) : string.Empty,
        }));
        return respuesta;
    }

    private static FiltroListadoNit Filtro(string q, string desde, string hasta, IEnumerable<string> estados, IEnumerable<string> oficinas)
    {
        var (filtro, error) = FiltroListadoNit.Interpretar(q, desde, hasta, estados, oficinas);
        return filtro ?? throw new RpcException(new Status(StatusCode.InvalidArgument, error ?? "Filtro inválido."));
    }

    private static OpcionesFiltroNit Opciones(OpcionesFiltro o)
    {
        var r = new OpcionesFiltroNit();
        r.Estados.AddRange(o.Estados);
        r.Oficinas.AddRange(o.Oficinas);
        return r;
    }

    private static Guid Identificador(string texto) =>
        Guid.TryParse(texto, out var id) ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, "nit_id debe ser un uuid."));

    // Inexistente, dado de baja o de otra empresa se responden igual: no se revela si el id existe en otra empresa.
    private static RpcException NoEncontrado() => new(new Status(StatusCode.NotFound, "El NIT no existe."));

    private static MetricasNitCabecera Cabecera(Guid id, Flit.Comparendos.Domain.Modelo.TipoDocumento tipo, string nit, string? razonSocial) =>
        new() { NitId = id.ToString(), TipoDocumento = tipo.ToString(), Nit = nit, RazonSocial = razonSocial ?? string.Empty };

    private static string Fecha(DateOnly? fecha) => fecha?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Decimal(decimal valor) => valor.ToString("F2", CultureInfo.InvariantCulture);
}

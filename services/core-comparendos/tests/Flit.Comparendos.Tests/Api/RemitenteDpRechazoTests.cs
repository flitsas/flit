using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Notificaciones.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// Épica #14915 (GIA) — si Notificaciones rechaza la cuenta de envío o el «responder a» (lo marca con <c>x-flit-rechazo:
/// remitente</c>), el DP queda CONFIGURACION_INCOMPLETA: fallido sin reintento. Otros InvalidArgument/PermissionDenied (token,
/// empresa) no se confunden con eso (JULES).
/// </summary>
public sealed class RemitenteDpRechazoTests
{
    private static readonly CorreoParaEnviar Dp = new("comparendos.dp_ot", CanalCorreo.FlitSmtp, "ot@movilidad.test", "OT", "DP", "<p>DP</p>", [], [], null,
        RemitenteClave: "tramitesvehiculos", ResponderA: "tramitesvehiculos@flitsas.com");

    [Theory]
    [InlineData(StatusCode.InvalidArgument)]
    [InlineData(StatusCode.PermissionDenied)]
    public async Task RechazoDeLaCuenta_QuedaConfiguracionIncompleta_SinReintento(StatusCode codigo)
    {
        var envio = new EnvioPorNotificaciones(new NotificacionesService.NotificacionesServiceClient(
            new InvokerQueFalla(codigo, "La cuenta de envío pedida no existe en este ambiente.", conMarca: true)));

        var r = await envio.EnviarAsync(Guid.NewGuid(), Dp, TestContext.Current.CancellationToken);

        r.Resultado.Should().Be("CONFIGURACION_INCOMPLETA");
        r.Transitorio.Should().BeFalse("reintentar no arregla la configuración");
        r.Mensaje.Should().Be("La cuenta de envío pedida no existe en este ambiente.");
    }

    [Fact]
    public async Task UnPermissionDeniedSinLaMarca_NoSeTomaComoErrorDelRemitente()
    {
        var envio = new EnvioPorNotificaciones(new NotificacionesService.NotificacionesServiceClient(
            new InvokerQueFalla(StatusCode.PermissionDenied, "Falta el scope.", conMarca: false)));

        var llamada = () => envio.EnviarAsync(Guid.NewGuid(), Dp, TestContext.Current.CancellationToken);

        // Sigue como antes: lo atrapa el despachador y lo trata como proveedor no disponible (se reintenta).
        (await llamada.Should().ThrowAsync<RpcException>()).Which.StatusCode.Should().Be(StatusCode.PermissionDenied);
    }

    private sealed class InvokerQueFalla(StatusCode codigo, string detalle, bool conMarca) : CallInvoker
    {
        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
        {
            var trailers = conMarca ? new Metadata { { "x-flit-rechazo", "remitente" } } : new Metadata();
            var status = new Status(codigo, detalle);
            return new AsyncUnaryCall<TResponse>(Task.FromException<TResponse>(new RpcException(status, trailers)), Task.FromResult(new Metadata()),
                () => status, () => trailers, () => { });
        }

        public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
            throw new NotSupportedException();

        public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
            throw new NotSupportedException();

        public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) =>
            throw new NotSupportedException();

        public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) =>
            throw new NotSupportedException();
    }
}

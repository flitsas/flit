using Flit.Consultas.Grpc.V1;

namespace Flit.Consultas.Api.Comparendos;

/// <summary>Una placa o una sola variante del NIT. El ciclo de ingesta ya consulta y reúne ambas variantes del NIT.</summary>
internal sealed record SolicitudEstadoCuentaFcm(CanalComparendos Canal, string Clave);

internal sealed record ResultadoConexionFcm(string? Cuerpo, TipoErrorFuente TipoError = TipoErrorFuente.Unspecified, int? HttpStatus = null);

internal interface IConexionEstadoCuentaFcm
{
    string? MotivoNoDisponible { get; }
    Task<ResultadoConexionFcm> ConsultarAsync(SolicitudEstadoCuentaFcm solicitud, CancellationToken ct);
}

internal sealed class ConexionEstadoCuentaFcmNoDisponible : IConexionEstadoCuentaFcm
{
    public const string Motivo = "La fuente no está conectada en este ambiente.";

    public string MotivoNoDisponible => Motivo;

    public Task<ResultadoConexionFcm> ConsultarAsync(SolicitudEstadoCuentaFcm solicitud, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new ResultadoConexionFcm(null, TipoErrorFuente.EstadoNoOk));
    }
}

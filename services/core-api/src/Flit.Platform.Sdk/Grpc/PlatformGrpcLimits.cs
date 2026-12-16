namespace Flit.Platform.Sdk.Grpc;

/// <summary>
/// Tope de mensaje gRPC del SDK (cliente y servidor). El valor por defecto de gRPC (~4 MB) no alcanza
/// para certificados Kyverum grandes que viajan en <c>DescargarCertificado</c> (p. ej. PDF ~8 MB en
/// FT1-0001237): el servidor descarga bien desde Verify, pero la respuesta gRPC a core-api se corta y el
/// FUR omite el adjunto sin bloquear. 20 MB alinea con el tope de adjuntos de trámites.
/// </summary>
public static class PlatformGrpcLimits
{
    /// <summary>Máximo de bytes por mensaje (envío y recepción) en el canal gRPC de plataforma.</summary>
    public const int MaxMessageBytes = 20 * 1024 * 1024;
}

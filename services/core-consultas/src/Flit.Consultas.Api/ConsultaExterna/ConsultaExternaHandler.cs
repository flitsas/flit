using System.Diagnostics;
using System.Security.Cryptography;
using Flit.Consultas.Api.Persistence;

namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>Solicitud ya validada de una consulta externa. Clase con <see cref="ToString"/> propio: no imprime la credencial ni el dato.</summary>
public sealed class SolicitudConsultaExterna
{
    public required Guid TenantId { get; init; }
    public required string Usuario { get; init; }
    public required Guid ProveedorId { get; init; }
    public required Uri UrlBase { get; init; }
    public required TipoAutenticacionExterna Tipo { get; init; }
    public required string Metodo { get; init; }
    public required IReadOnlyList<ParametroEnvio> Parametros { get; init; }
    public required string Dato { get; init; }
    /// <summary>Credencial de una prueba de servicio: se usa solo en esta llamada, nunca se guarda ni se registra.</summary>
    public string? CredencialPrueba { get; init; }

    public override string ToString() => $"SolicitudConsultaExterna({ProveedorId:N})";
}

/// <summary>Resultado de la consulta. <see cref="Mensaje"/> es un texto fijo: nunca trae la credencial ni el cuerpo como mensaje.</summary>
public sealed record RespuestaConsultaExterna(bool Exitosa, int EstadoHttp, string Cuerpo, string Mensaje);

/// <summary>
/// Consulta externa (Épica #14780, opción B): abre la credencial de (empresa, proveedor), arma la petición con los parámetros
/// configurados, la envía y mide el resultado. Sin credencial no sale nada y no se mide. Solo se registra la medición (empresa,
/// proveedor, resultado, latencia): ni el dato consultado ni la respuesta se guardan.
/// </summary>
public sealed class ConsultaExternaHandler(
    IConsultaExternaRepositorio repositorio, ICifradorCredencialesExternas cifrador, IEnvioProveedorExterno envio, TimeProvider reloj)
{
    /// <summary>Tenant «vacío» de una credencial que es del proveedor (la configura FLIT y sirve a todas las empresas habilitadas).</summary>
    public static readonly Guid CredencialDelProveedor = Guid.Empty;

    public const string MensajeSinCredencial = "Su compañía no tiene credencial configurada para este proveedor. Contacte a FLIT.";
    public const string MensajeParametros = "Revise los parámetros configurados para este servicio.";

    public async Task<RespuestaConsultaExterna> EjecutarAsync(SolicitudConsultaExterna s, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(s);

        var credencial = s.Tipo == TipoAutenticacionExterna.Ninguna ? null : s.CredencialPrueba;
        if (s.Tipo != TipoAutenticacionExterna.Ninguna && credencial is null)
        {
            // Primero la credencial propia de la empresa; si no tiene, la del proveedor (la configura FLIT, tenant vacío).
            var tenantCredencial = s.TenantId;
            var cifrada = await repositorio.ObtenerCredencialAsync(tenantCredencial, s.ProveedorId, ct).ConfigureAwait(false);
            if (cifrada is null)
            {
                tenantCredencial = CredencialDelProveedor;
                cifrada = await repositorio.ObtenerCredencialAsync(tenantCredencial, s.ProveedorId, ct).ConfigureAwait(false);
            }
            if (cifrada is null)
                return new RespuestaConsultaExterna(false, 0, string.Empty, MensajeSinCredencial);
            try
            {
                credencial = cifrador.Descifrar(cifrada, tenantCredencial, s.ProveedorId);
            }
            catch (CryptographicException)
            {
                return new RespuestaConsultaExterna(false, 0, string.Empty, "No se pudo abrir la credencial de este proveedor. Contacte a FLIT.");
            }
        }

        HttpRequestMessage peticion;
        try
        {
            peticion = ArmadoPeticion.Construir(s.UrlBase, s.Metodo, s.Parametros, s.Tipo, credencial);
        }
        catch (ArgumentException)
        {
            return new RespuestaConsultaExterna(false, 0, string.Empty, MensajeParametros);
        }

        var inicio = reloj.GetTimestamp();
        RespuestaEnvioExterno respuesta;
        using (peticion)
        {
            respuesta = await envio.EnviarAsync(peticion, ct).ConfigureAwait(false);
        }
        var latencia = (int)Math.Min(int.MaxValue, reloj.GetElapsedTime(inicio).TotalMilliseconds);

        await repositorio.RegistrarConsumoAsync(new ConsumoConsulta
        {
            Id = Guid.CreateVersion7(),
            TenantId = s.TenantId,
            Producto = "iruc",
            Fuente = "consulta_externa",
            Proveedor = s.ProveedorId.ToString("D"),
            Resultado = respuesta.Exitosa ? "ok" : "error",
            DesdeCache = false,
            LatenciaMs = latencia,
            OcurridoEn = reloj.GetUtcNow(),
        }, ct).ConfigureAwait(false);

        return respuesta.Exitosa
            ? new RespuestaConsultaExterna(true, respuesta.EstadoHttp ?? 0, respuesta.Cuerpo, "Consulta realizada.")
            : new RespuestaConsultaExterna(false, respuesta.EstadoHttp ?? 0, string.Empty, "El proveedor no respondió correctamente.");
    }
}

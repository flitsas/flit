using Flit.Consultas.Grpc.V1;
using Flit.Diagnostico.Api.Modulos.Consultas.Fuentes;
using Flit.Diagnostico.Domain.Consultas;
using Grpc.Core;

namespace Flit.Diagnostico.Api.Modulos.Consultas.Mapeos;

/// <summary>
/// Parte de respuesta del impuesto departamental (ADR-0075; antes en <c>FuenteImpuestoReal</c>, HU #13862, F09-C5, F09-C6):
/// normaliza <c>ConsultarImpuestoVehicular</c> con <see cref="ResultadoImpuesto.Normalizar"/> y el departamento consultado; el
/// proveedor solo va al servicio del intento (R-20). Errores: <c>UNIMPLEMENTED</c> (core-consultas sin C3) es
/// <c>NO_CONECTADO</c>, definitivo. Un chequeo <c>impuesto_*</c> conocido se traduce a su código; <c>impuesto_rechazo</c> (400/422
/// síncrono) es <c>ESTADO_NO_OK</c> e <c>impuesto_solicitud_invalida</c> (la fuente aceptó y luego rechazó los parámetros) pasa tal
/// cual como <c>SOLICITUD_INVALIDA</c> (tipo propio desde la revisión 2026-12-09); ambos definitivos y sin reintento. <c>impuesto_fuente_inactiva</c>, <c>impuesto_no_confirmado_tiempo</c> e
/// <c>impuesto_captcha_bloqueado</c> pasan tal cual y son transitorios (se reintentan); <c>impuesto_propietario_no_coincide</c> e
/// <c>impuesto_portal_rechazo</c> pasan tal cual y son definitivos (ajuste 2026-12-09). Épica 15107:
/// <c>impuesto_portal_fallo</c>, <c>impuesto_portal_cambio</c>, <c>impuesto_portal_tiempo</c>, <c>impuesto_portal_acceso</c> e
/// <c>impuesto_placa_no_inscrita</c> son definitivos y usan la frase clara de Impuestos; el status y el texto del portal no salen
/// de la celda. <see cref="ClaveDepartamentoNoSoportado"/> no es un error: la API no tiene fuente para
/// el departamento y <see cref="EjecutorCeldaImpuesto"/> cierra la celda en N/A <c>DEPARTAMENTO_NO_SOPORTADO</c> antes de mapear
/// (<see cref="DepartamentoNoSoportado"/>). El resto de chequeos en ERROR sigue por <see cref="TraductorErroresConsultas"/>
/// (<c>HTTP_5XX</c>). <c>dato_parcial</c> no arma resultado.
/// </summary>
/// <example>
/// <code>
/// var r = MapeoImpuesto.Mapear(respuesta, "05"); // RespuestaFuente&lt;ResultadoImpuesto&gt;
/// </code>
/// </example>
public static class MapeoImpuesto
{
    /// <summary>Código de fuente en el mensaje de <c>NO_CONECTADO</c>.</summary>
    public const string CodigoFuente = "IMPUESTO_DEPARTAMENTAL";

    /// <summary>Clave del chequeo en ERROR con que core-consultas avisa que la API no tiene fuente para el departamento.</summary>
    public const string ClaveDepartamentoNoSoportado = "impuesto_departamento_no_soportado";

    /// <summary>
    /// Verdadero si el primer chequeo en ERROR de la respuesta es <see cref="ClaveDepartamentoNoSoportado"/>: la celda no es un
    /// error sino N/A <c>DEPARTAMENTO_NO_SOPORTADO</c>, definitiva y sin reintento.
    /// </summary>
    public static bool DepartamentoNoSoportado(ConsultarImpuestoVehicularResponse? respuesta) =>
        respuesta?.Resultado?.Chequeos.FirstOrDefault(c => c.Estado == EstadoChequeo.Error)?.Clave == ClaveDepartamentoNoSoportado;

    public static RespuestaFuente<ResultadoImpuesto> Mapear(ConsultarImpuestoVehicularResponse respuesta, string departamentoCodigo)
    {
        ArgumentNullException.ThrowIfNull(respuesta);
        var resultado = respuesta.Resultado;
        var servicio = TraductorErroresConsultas.Servicio(resultado?.Proveedor);
        if (ErrorDeChequeo(resultado) is { } deClave)
            return RespuestaFuente<ResultadoImpuesto>.Fallo(deClave, servicio);
        if (TraductorErroresConsultas.Traducir(resultado) is { } error)
            return RespuestaFuente<ResultadoImpuesto>.Fallo(error, servicio);

        return RespuestaFuente<ResultadoImpuesto>.Exito(ResultadoImpuesto.Normalizar(respuesta, departamentoCodigo), servicio, null);
    }

    /// <summary>
    /// La clave <c>impuesto_*</c> del chequeo en ERROR, si es un código conocido. El mensaje es fijo y no copia texto del proveedor.
    /// <c>dato_parcial</c> no cambia el error: el resultado no se arma y el monto no va al payload.
    /// </summary>
    private static ErrorConsulta? ErrorDeChequeo(ResultadoConsulta? resultado)
    {
        var caido = resultado?.Chequeos.FirstOrDefault(c => c.Estado == EstadoChequeo.Error);
        if (caido is null || !caido.Clave.StartsWith("impuesto_", StringComparison.Ordinal))
            return null;

        var codigo = caido.Clave["impuesto_".Length..].ToUpperInvariant() switch
        {
            "LIMITE" => "LIMITE_PROVEEDOR",
            "RECHAZO" => "ESTADO_NO_OK",
            "CAIDA" => "HTTP_5XX",
            var otro => otro,
        };
        var motivo = string.IsNullOrWhiteSpace(caido.Mensaje) ? "El impuesto no quedó confirmado." : caido.Mensaje.Trim();
        return ClasificadorErrores.EsConocido(codigo)
            ? new ErrorConsulta(codigo, motivo)
            : null;
    }

    public static RespuestaFuente<ResultadoImpuesto> Error(StatusCode codigo) =>
        RespuestaFuente<ResultadoImpuesto>.Fallo(
            codigo == StatusCode.Unimplemented ? ErroresFuentePersona.NoConectada(CodigoFuente) : TraductorErroresConsultas.Traducir(codigo));
}

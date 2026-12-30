using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;

/// <summary>
/// Los textos del PDF de seguimiento: los MISMOS que la pantalla de Comparendos (<c>frontend-comparendos/lib/etiquetas.ts</c>:
/// <c>EVENTO_TIMELINE</c>, <c>nombreActor</c>, <c>textoParaGestora</c>, <c>CANAL</c>, <c>ESTADO_SOLICITUD</c>,
/// <c>ESTADO_PROCESO</c>) y la prueba de deriva exige que no se separen. Para los dos tipos de evento que el front aún no
/// etiqueta se define un texto en español claro.
/// </summary>
public static class EtiquetasSeguimiento
{
    public static readonly IReadOnlyDictionary<string, string> Evento = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Ingreso"] = "Ingreso",
        ["FuenteAdicional"] = "Otra fuente",
        ["DatosActualizados"] = "Datos actualizados",
        ["CambioFuentePrincipal"] = "Cambio de fuente",
        ["PlazosCalculados"] = "Plazos",
        ["InactivadoDesaparicion"] = "Desapareció de la fuente",
        ["Reactivado"] = "Reactivado",
        ["ReaparecioInactivoOperador"] = "Reapareció",
        ["InactivadoOperador"] = "Inactivado",
        ["ContraventorConsultado"] = "Consulta de conductor",
        ["ContraventorAsignado"] = "Conductor asignado",
        ["ContraventorReemplazado"] = "Conductor reemplazado",
        ["DocumentoConductorCargado"] = "Documento del conductor",
        ["DocumentoAsociadoOcr"] = "Documento escaneado asociado",
        ["AvisoEnviado"] = "Aviso enviado",
        ["EvidenciaEnviada"] = "Correo con el documento registrado para envío",
        ["EvidenciaOmitida"] = "Documento asociado sin correo al conductor",
        ["DpFavorablePorConfirmar"] = "DP favorable por confirmar",
        ["DpConfirmado"] = "DP favorable confirmado",
        ["DpRevertidoReaparicion"] = "DP vuelve a esperar respuesta: el comparendo reapareció",
        ["DpRevertidoPago"] = "DP vuelve a esperar respuesta: se registró un pago",
        ["DpRevertidoTraslado"] = "DP vuelve a esperar respuesta: se aceptó el cambio de contraventor",
        ["DpRespuestaAnulada"] = "Respuesta del organismo anulada",
        ["DpConfirmacionAnulada"] = "Confirmación del favorable anulada",
        ["CorreoOrganismoAsociado"] = "Respuesta del organismo recibida por correo",
        ["ComunicacionEstado"] = "Estado del correo",
        ["PortalAbierto"] = "Portal abierto",
        ["CambioContraventorSolicitado"] = "Cambio solicitado",
        ["CambioContraventorRechazado"] = "Cambio rechazado",
        ["CambioContraventorAceptado"] = "Cambio aceptado",
        ["DpEnviado"] = "DP enviado",
        ["DpEnvioFallido"] = "DP no enviado",
        ["DpBloqueadoSinRl"] = "DP bloqueado",
        ["DpRespuestaRegistrada"] = "Respuesta del OT",
        ["DpFavorableAutomatico"] = "DP favorable",
        ["PagoRegistrado"] = "Pago",
        ["CobroCoactivoDetectado"] = "Cobro coactivo",
        ["NotaManual"] = "Observación",
        // Sin etiqueta en el front todavía: texto en español claro (el título nunca es el nombre técnico del tipo).
        ["DpAutomaticoOmitido"] = "DP automático omitido",
        ["DpEnviandoSinReaccion"] = "DP sin confirmación de envío",
        // Frente 7: la pantalla (S4) lo etiqueta con EVENTO_TIMELINE; mientras tanto el PDF no dice «Movimiento».
        ["ResolucionSancionatoria"] = "Resolución sancionatoria",
        // DP 2.0: cartas e insistencias (el mismo texto que la pantalla).
        ["DpPorRadicar"] = "Carta lista para radicar en el portal",
        ["DpRadicado"] = "Carta radicada ante el organismo",
        ["DpInsistenciaEnviada"] = "Insistencia enviada",
        ["DpInsistenciaFallida"] = "Insistencia no enviada",
        ["DpDescartado"] = "Carta descartada",
    };

    /// <summary>Los tipos de evento que la pantalla etiqueta: todos los de <c>EVENTO_TIMELINE</c> (el Frente 4 sumó los dos de DP que faltaban).</summary>
    public static readonly IReadOnlySet<string> EnLaPantalla = Evento.Keys.ToHashSet(StringComparer.Ordinal);

    public static string TituloDeEvento(string tipo) => Evento.TryGetValue(tipo, out var t) ? t : "Movimiento";

    public static readonly IReadOnlyDictionary<string, string> Canal = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SimitNit"] = "SIMIT por NIT",
        ["SimitPlaca"] = "SIMIT por placa",
        ["MunicipalNit"] = "Municipal por NIT",
        ["MunicipalPlaca"] = "Municipal por placa",
    };

    public static readonly IReadOnlyDictionary<string, string> EstadoSolicitud = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Solicitado"] = "Solicitado",
        ["RechazadoOt"] = "Rechazado OT",
        ["AceptadoOt"] = "Aceptado OT",
        ["EnvioFallido"] = "Envío fallido",
    };

    public static readonly IReadOnlyDictionary<string, string> EstadoProceso = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SinProcesar"] = "Sin procesar",
        ["DerechoPeticion"] = "Derecho de petición",
        ["RespuestaFavorable"] = "Respuesta OT: favorable",
        ["RespuestaPorConfirmar"] = "Respuesta OT: favorable por confirmar",
        ["RespuestaDesfavorable"] = "Respuesta OT: desfavorable",
        ["RespuestaSinFondo"] = "Respuesta OT: sin fondo",
        ["NoEncontrado"] = "No encontrado en fuente",
        ["Inactivado"] = "Inactivado",
    };

    /// <summary>
    /// De dónde vino la asignación del conductor. La pantalla dice «Automático», «Manual» y «Migrado de V1»; en el PDF «manual»
    /// y «migrado» son palabras vedadas: se dice quién lo hizo y «Histórico».
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> OrigenConductor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Api"] = "Automático",
        ["Manual"] = "Asignado por un usuario",
        ["MigracionV1"] = "Histórico",
    };

    /// <summary>
    /// Los campos que una fuente puede cambiar (<c>Reconciliador</c>) en español claro. La pantalla imprime el nombre de la columna
    /// («es fotomulta»); el PDF no. Un campo nuevo sin etiqueta sale con sus palabras separadas y la primera en mayúscula.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> CampoDeCambio = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["numero"] = "Número del comparendo",
        ["placa"] = "Placa",
        ["codigo_infraccion"] = "Código de infracción",
        ["descripcion_infraccion"] = "Descripción de la infracción",
        ["direccion_infraccion"] = "Dirección de la infracción",
        ["es_fotomulta"] = "Es fotomulta",
        ["estado_fuente"] = "Estado en la fuente",
        ["fecha_imposicion"] = "Fecha de imposición",
        ["hora_imposicion"] = "Hora de imposición",
        ["fecha_notificacion"] = "Fecha de notificación",
        ["foto_evidencia_url"] = "Foto de evidencia",
        ["nombre_infractor"] = "Nombre del infractor",
        ["numero_documento_infractor"] = "Documento del infractor",
        ["tipo_documento_infractor"] = "Tipo de documento del infractor",
        ["secretaria_texto"] = "Secretaría",
        ["servicio_vehiculo"] = "Servicio del vehículo",
        ["tipo_vehiculo"] = "Tipo de vehículo",
        ["valor_capital"] = "Valor capital",
        ["valor_adicional"] = "Intereses y otros cargos",
        ["valor_total"] = "Valor total",
    };

    public static string EtiquetaDeCampo(string campo)
    {
        if (CampoDeCambio.TryGetValue(campo, out var e))
            return e;
        var palabras = campo.Replace('_', ' ').Trim();
        return palabras.Length == 0 ? "Dato" : char.ToUpperInvariant(palabras[0]) + palabras[1..];
    }

    /// <summary>Color del punto de cada tarjeta por actor, como en la pantalla.</summary>
    public static string ColorDeActor(string actorTipo) => actorTipo switch
    {
        nameof(ActorTipo.Usuario) => "#557eff",
        nameof(ActorTipo.Sistema) => "#546b7d",
        nameof(ActorTipo.Scheduler) => "#8b6000",
        nameof(ActorTipo.ApiExterna) => "#00dbd5",
        nameof(ActorTipo.Conductor) => "#bd3a00",
        _ => "#546b7d",
    };

    /// <summary>Nombre del autor como lo lee la gestora (<c>nombreActor</c>): los nombres técnicos antiguos se traducen.</summary>
    public static string NombreActor(string? nombre) => nombre switch
    {
        null or "" => "",
        "Scheduler" => "Automático",
        "API de contratos" => "Consulta automática",
        _ => nombre,
    };

    /// <summary>Réplica de <c>textoParaGestora</c> (etiquetas.ts): textos guardados antes de que dejaran de nombrar la tecnología.</summary>
    public static string TextoParaGestora(string? texto)
    {
        if (string.IsNullOrEmpty(texto))
            return "";
        if (System.Text.RegularExpressions.Regex.IsMatch(texto, @"^La consulta a la API de contratos falló:[\s\S]*$"))
            return "No se pudo consultar el conductor: se reintenta más tarde o se asigna a mano.";
        return texto
            .Replace("la consulta a la API de contratos", "la consulta automática del conductor", StringComparison.Ordinal)
            .Replace("La API de contratos", "La consulta automática", StringComparison.Ordinal)
            .Replace("la API de contratos", "la consulta automática", StringComparison.Ordinal)
            .Replace("Conductor asignado (API)", "Conductor asignado (automático)", StringComparison.Ordinal)
            .Replace("enviado por el scheduler", "enviado automáticamente", StringComparison.Ordinal);
    }
}

namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>Conceptos de <c>procedure_instance_quote_lines.concept</c> (CHECK del DDL 229).</summary>
public static class CotizacionConceptos
{
    public const string Organismo = "organism";
    public const string Retencion = "retention";
    public const string ServicioFlit = "flit_service";
    public const string Soat = "soat";
    public const string Comparendos = "fines";
}

public static class CotizacionGrupos
{
    /// <summary>«Costo del trámite».</summary>
    public const string CostoTramite = "procedure_cost";

    /// <summary>«Para poder hacer el trámite».</summary>
    public const string HabilitarTramite = "enable_procedure";
}

/// <summary>Solo <see cref="Calculado"/> suma en el total.</summary>
public static class CotizacionEstados
{
    public const string Calculado = "calculated";

    /// <summary>Se muestra «No disponible».</summary>
    public const string NoDisponible = "unavailable";

    public const string NoAplica = "not_applicable";
}

/// <summary>Motivos estables de un rubro no calculado. La interfaz los traduce a texto.</summary>
public static class CotizacionMotivos
{
    public const string ClaseRuntAusente = "clase_runt_ausente";
    public const string ClaseSinMapeo = "clase_sin_mapeo";
    public const string OrganismoNoIdentificado = "organismo_no_identificado";
    public const string AnioSinTarifario = "anio_sin_tarifario";
    public const string TarifaOrganismoNoEncontrada = "tarifa_organismo_no_encontrada";
    public const string NoEsTraspaso = "no_es_traspaso";
    public const string SinVendedor = "sin_vendedor";
    public const string VendedorJuridico = "vendedor_juridico";
    public const string AvaluoNoDisponible = "avaluo_no_disponible";
    public const string VentaNoRegistrada = "venta_no_registrada";
    public const string ConsultaSimulada = "consulta_simulada";
    public const string ServicioFlitSinTarifa = "servicio_flit_sin_tarifa";
    public const string SoatVigente = "soat_vigente";
    public const string SoatSinVigencia = "soat_sin_vigencia";
    public const string CilindrajeNoDisponible = "cilindraje_no_disponible";
    public const string CilindrajeSinTramo = "cilindraje_sin_tramo";
    public const string SoatSinTarifa = "soat_sin_tarifa";
    public const string ComparendosInhabilitados = "comparendos_inhabilitados";
    public const string SinPlaca = "sin_placa";
    public const string ComparendosConsultaFallida = "comparendos_consulta_fallida";
    public const string ComparendoSinValor = "comparendo_sin_valor";
    public const string SinComparendos = "sin_comparendos";
}

/// <summary>Valores de <c>finesSources[].kind</c> y de <c>procedure_instance_quote_fines.source_kind</c>.</summary>
public static class CotizacionFuentesComparendos
{
    public const string Vehiculo = "vehicle";
    public const string Comprador = "buyer";
    public const string Vendedor = "seller";

    public const string Respondio = "answered";
    public const string Fallo = "failed";
    public const string NoAplica = "not_applicable";
}

/// <summary>
/// Textos fijos de los rubros. Se copian a <c>audit.audit_logs</c>: nunca se arman con datos del trámite ni con
/// mensajes de un proveedor (SF-10).
/// </summary>
public static class CotizacionTextos
{
    public const string RubroOrganismo = "Organismo de tránsito";
    public const string RubroRetencion = "Retención en la fuente";
    public const string RubroServicioFlit = "Servicio FLIT";
    public const string RubroSoat = "Renovación del SOAT";
    public const string RubroComparendos = "Comparendos";

    public const string FuenteOrganismo = "Tarifario del organismo";
    public const string FuenteRetencion = "Fasecolda y valor de venta";
    public const string FuenteServicioFlit = "Servicio FLIT";
    public const string FuenteSoat = "Tabla SOAT";
    public const string FuenteComparendos = "Consulta de comparendos";

    public const string AvisoConsultaDePrueba = "Consulta de prueba";
    public const string AvisoTarifaPorRevisar = "La suma de los conceptos no coincide con el total del tarifario";
}

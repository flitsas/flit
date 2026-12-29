namespace Flit.Tramites.Domain.Tramites.Estados;

/// <summary>
/// Códigos de error del módulo de estados (N 03). Contrato compartido entre el servicio de
/// ciclo de vida, los endpoints y el frontend. Los endpoints los exponen como
/// <c>ProblemDetails.title</c> con el mensaje en español en <c>detail</c> (ADR-0022).
/// </summary>
public static class TramiteEstadoErrores
{
    /// <summary>RF02 — la transición solicitada no existe en la máquina de estados (422).</summary>
    public const string TransicionNoPermitida = "transicion_no_permitida";

    /// <summary>RF04 — el trámite está en estado final (aprobado/anulado): ni transiciones ni edición (422).</summary>
    public const string EstadoFinal = "estado_final";

    /// <summary>
    /// ADR-0059 — el destino es un estado de la ruta de placa (<c>preasignacion</c>/<c>asignado</c>) y el
    /// tipo de trámite NO pide placa (<c>gate_profile.requiresPlateRequest = false</c>) (422).
    /// </summary>
    public const string TransicionRequierePlaca = "transicion_requiere_placa";

    /// <summary>
    /// ADR-0059 — el tipo pide placa y el trámite no la tiene: no puede radicarse directo a
    /// <c>entregado</c>, la Ruta Larga entra por <c>preasignacion</c>. Quipux está exento (ADR-0051) (422).
    /// </summary>
    public const string TransicionRequierePreasignacion = "transicion_requiere_preasignacion";

    /// <summary>
    /// ADR-0059 — la presencia de placa no cuadra con el destino: se intentó radicar a
    /// <c>preasignacion</c> teniendo placa, o pasar a <c>asignado</c> sin ella (422).
    /// </summary>
    public const string TransicionPlacaIncoherente = "transicion_placa_incoherente";

    /// <summary>ADR-0059 — la arista de placa (asignar, liberar, rechazar en preasignación) es exclusiva del OT (422).</summary>
    public const string TransicionSoloOt = "transicion_solo_ot";

    /// <summary>ADR-0059 — la arista (radicar sin placa, enviar al OT) es exclusiva del gestor (422).</summary>
    public const string TransicionSoloGestor = "transicion_solo_gestor";

    /// <summary>RF03 — gate Borrador→Preparado: la validación de identidad no está aprobada/vigente (422).</summary>
    public const string IdentidadNoAprobada = "identidad_no_aprobada";

    /// <summary>
    /// Bug #13194 (P4, D2) — gate de firma: una o más partes que deben firmar no tienen identidad
    /// aprobada y vigente (baúl de firmas habilitado y vigente del RL en PJ, o validación de identidad
    /// del mismo tenant). Corre en TODA transición del gestor/sistema hacia <c>preparado</c>,
    /// <c>preasignacion</c> o <c>entregado</c>, sin relajación por OT (409). El detalle nombra las partes.
    /// </summary>
    public const string FirmaPendiente = "firma_pendiente";

    /// <summary>Bug #15279 — «Enviar al OT» con la identidad de alguna parte vencida (409).</summary>
    public const string IdentidadVencida = "identidad_vencida";

    /// <summary>RF03 — gate Borrador→Preparado: faltan documentos obligatorios del checklist (422).</summary>
    public const string DocumentosIncompletos = "documentos_incompletos";

    /// <summary>
    /// HU #12775 AC3 — gate Borrador→Preparado: una parte persona jurídica sin firma precargada ni
    /// escritura vigente no cargó su certificado de Cámara de Comercio (422).
    /// </summary>
    public const string CamaraComercioPendiente = "camara_comercio_pendiente";

    /// <summary>El estado destino no es un estado de negocio conocido (422).</summary>
    public const string EstadoDesconocido = "estado_desconocido";

    /// <summary>Anular o rechazar exige motivo (RF05) (422).</summary>
    public const string MotivoRequerido = "motivo_requerido";

    /// <summary>RNF01 — conflicto de concurrencia optimista (row_version): reintentar (409, sin efectos parciales).</summary>
    public const string ConflictoConcurrencia = "conflicto_concurrencia";

    /// <summary>La instancia no existe o no pertenece al tenant (404).</summary>
    public const string NoEncontrado = "not_found";

    /// <summary>Gate de entrega — el tipo de trámite no está publicado (422).</summary>
    public const string TipoNoPublicado = "not_published";

    /// <summary>
    /// Gate de entrega (R09) — el organismo de tránsito elegido no está habilitado para la
    /// empresa: sin ese grant el trámite entregado no llega a la bandeja del OT (422).
    /// </summary>
    public const string OrganismoNoHabilitado = "organismo_no_habilitado";

    /// <summary>Gate de entrega — una regla OT activa bloquea la entrega (422).</summary>
    public const string ReglaOtBloquea = "ot_rule_blocked";

    /// <summary>
    /// R10 (HU #10597) — gate Borrador→Preparado del traspaso: el vehículo tiene gravámenes (prenda)
    /// y no se ha registrado una decisión de prenda vigente (409).
    /// </summary>
    public const string PrendaDecisionRequerida = "prenda_decision_requerida";

    /// <summary>
    /// R10 (HU #10597) — la decisión de prenda registrada exige un documento de soporte que no se ha
    /// adjuntado (409).
    /// </summary>
    public const string PrendaDocumentoRequerido = "prenda_documento_requerido";

    /// <summary>
    /// CF-06 (HU #10881) — el override compañía+OT exige el documento de prenda y no está adjunto
    /// (409). Código PROPIO, distinto de <see cref="PrendaDocumentoRequerido"/>, desde 2026-08-12:
    /// ambos caminos compartían código y el wizard pintaba el copy del gate del traspaso ("la decisión
    /// de prenda seleccionada requiere…") para un bloqueo cuyo origen es una regla del organismo, no
    /// la decisión del gestor. El backend ya distinguía los dos casos en el <c>detail</c>; el listado
    /// de blockers del wizard no, porque solo transporta el código. Separarlos permite que el mensaje
    /// diga de dónde viene, sin romper la coincidencia wizard/submit: ambos emiten ESTE código para
    /// este camino.
    /// </summary>
    public const string PrendaDocumentoRequeridoOt = "prenda_documento_requerido_ot";

    /// <summary>
    /// HU #11591 — la decisión de prenda vigente CONSTITUYE gravamen (<c>solicitar</c>/<c>registrar</c>,
    /// ver <see cref="Flit.Tramites.Domain.Tramites.ValueObjects.PrendaDecision.ImplicaGravamen"/>) y no
    /// tiene diligenciado el acreedor (<c>AcreedorNombre</c> y/o <c>AcreedorDocumento</c>): el FUR no
    /// puede salir con el gravamen sin beneficiario identificado (409).
    /// </summary>
    public const string PrendaAcreedorRequerido = "prenda_acreedor_requerido";

    /// <summary>
    /// El trámite de LEVANTAMIENTO de prenda no tiene diligenciada la entidad ante la que se levantó
    /// el gravamen (409). Es lo que el párrafo 23 del FUR declara en este trámite: sin ella el
    /// recuadro sale mudo mientras la casilla 12 afirma que hubo levantamiento. No aplica a traspaso
    /// ni a matrícula, donde <c>levantar</c> es una decisión entre varias y conserva su literal.
    /// </summary>
    public const string PrendaEntidadLevantamientoRequerida = "prenda_entidad_levantamiento_requerida";

    /// <summary>
    /// El trámite declara un organismo de DESTINO —el traslado de cuenta— y no está diligenciado, o
    /// el elegido no está habilitado para la compañía (409). Sin él el FUR no puede decir a dónde va
    /// la cuenta, que es el objeto entero del trámite.
    /// </summary>
    public const string OrganismoDestinoRequerido = "organismo_destino_requerido";

    /// <summary>
    /// HU #11051 — el gestor pidió generar o regenerar documentación de un trámite en estado final
    /// (aprobado/anulado), cuya documentación ya es definitiva (409). No aplica a la regeneración
    /// interna del sistema (aprobación del OT, asignación de placa, identidad validada).
    /// </summary>
    public const string GeneracionBloqueadaEstadoFinal = "generacion_bloqueada_estado_final";

    /// <summary>
    /// ADR-0036 §D9 (HU #10916) — al aprobar un trámite que exige mandato hay VARIOS mandatarios y
    /// ninguno cotejó con el usuario que aprueba: se debe elegir uno explícitamente (409, subsanable
    /// reintentando la transición con <c>mandateSignerId</c>).
    /// </summary>
    public const string MandatarioRequerido = "mandatario_requerido";

    /// <summary>
    /// HU #13144 (ADR-0066) — gate de radicación: el organismo y la compañía no resuelven ningún mandatario
    /// activo y vigente (o todos se descartaron por vigencia o estado) y la validación está en modo
    /// <c>block</c> (409). Subsanable: el organismo o la compañía registran un mandatario.
    /// </summary>
    public const string MandatarioNoConfigurado = "mandatario_no_configurado";

    /// <summary>
    /// HU #13144 (ADR-0066) — gate de radicación: hay mandatarios pero ninguno tiene firma válida (falta firma
    /// en el baúl o validación biométrica vigente) y la validación está en modo <c>block</c> (409).
    /// </summary>
    public const string MandatarioFirmaInvalida = "mandatario_firma_invalida";

    /// <summary>
    /// ICT (servicio v1 <c>pauseDraftProcess</c> / bandera <c>starts_procedure_in_paused</c>) — el
    /// trámite está PAUSADO (<c>procedure_instances.is_paused=true</c>): no avanza (radicación /
    /// preparación bloqueadas), replicando el <c>ForbiddenError</c> de v1. Es reversible (reanudar con
    /// <c>pauseProcess=false</c>). La anulación NO se bloquea. Solo aplica a trámites pausados (default
    /// false) ⇒ cero impacto en trámites de plataforma (409).
    /// </summary>
    public const string TramitePausado = "tramite_pausado";

    /// <summary>
    /// HU #12159 — cambio de estado ADMINISTRATIVO (fuera de <see cref="TramiteStateMachine"/>): la
    /// única regla dura de este endpoint es que <c>aprobado</c> nunca participa, ni como origen ni
    /// como destino. La aprobación exige el flujo formal (gates de entrega, resolución de mandatario,
    /// efectos en cascada) que este endpoint deliberadamente NO reproduce (422).
    /// </summary>
    public const string AdminAprobadoExcluido = "admin_aprobado_excluido";

    /// <summary>
    /// HU #12160 — anulación ADMINISTRATIVA: el trámite está en <c>aprobado</c> y no puede anularse
    /// (422). Código ESTABLE definido por el AC de la HU (formato distinto al resto de este catálogo
    /// a propósito: es el contrato literal acordado con frontend/QA para esta acción).
    /// </summary>
    public const string CannotAnnulApproved = "CANNOT_ANNUL_APPROVED";

    /// <summary>
    /// HU #12160 — anulación ADMINISTRATIVA: el trámite está en <c>revocado</c> y no puede anularse
    /// (422). El estado <c>revocado</c> TODAVÍA NO EXISTE como miembro de <see cref="TramiteEstado"/>
    /// (lo agrega la Feature hermana #12156, HU #12165); ver <c>AdminAnularHandler</c> (capa
    /// Application) para la comparación por string mientras tanto. Código ESTABLE definido por el AC
    /// de la HU (mismo criterio de formato que <see cref="CannotAnnulApproved"/>).
    /// </summary>
    public const string CannotAnnulRevoked = "CANNOT_ANNUL_REVOKED";

    /// <summary>
    /// Bug #12376, defecto 2 — anulación ADMINISTRATIVA: el trámite YA está en <c>anulado</c> y no puede
    /// volver a anularse (422). Sin este guard, "Anular" era idempotente por accidente y permitía
    /// re-seleccionar un trámite ya anulado desde el listado (mismo criterio de formato que
    /// <see cref="CannotAnnulApproved"/>/<see cref="CannotAnnulRevoked"/>).
    /// </summary>
    public const string CannotAnnulAlready = "CANNOT_ANNUL_ALREADY";

    /// <summary>
    /// HU #12161 — reenvío ADMINISTRATIVO de la validación de identidad de un trámite: el trámite está en
    /// <c>aprobado</c>, <c>anulado</c> o "revocado" (string, HU #12165 aún no existe como enum — ver
    /// <c>AdminReenviarValidacionIdentidadHandler</c>, capa Application) y la identidad ya no es
    /// accionable, sin importar el estado de la validación en sí (422).
    /// </summary>
    public const string IdentidadReenvioNoDisponible = "identidad_reenvio_no_disponible";
}

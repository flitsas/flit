using Flit.Queries.Domain.Documentos;

namespace Flit.Admin.Domain.OtClientProcedures;

/// <summary>Resumen de trámite de cliente visible para OT admin (HU #10217).</summary>
public sealed record OtClientProcedure
{
    public Guid Id { get; init; }

    public Guid ClientTenantId { get; init; }

    public Guid ProcedureTypeId { get; init; }

    public string ProcedureTypeName { get; init; } = string.Empty;

    public string ClientTenantName { get; init; } = string.Empty;

    public string ReferenceNumber { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    /// <summary>
    /// Familia del tipo de trámite (<c>MATRICULAS</c> | <c>TRASPASO</c> | <c>OTROS</c>). La necesita
    /// el modal de rechazo para ofrecer solo las causales del proceso correcto: «manifiesto de
    /// aduana» no aplica a un traspaso ni «escritura del vendedor» a una matrícula inicial.
    /// <para>Se llamaba <c>ModalidadEntrada</c> y su documentación prometía los dos literales del
    /// vocabulario que ADR-0050 eliminó; el dato que transporta es <c>procedure_types.family</c>
    /// desde que se retiró la columna.</para>
    /// </summary>
    public string Familia { get; init; } = string.Empty;

    /// <summary>HU #12165/#12167 (Feature #12156) — base de la ventana de 1 hora para corregir la placa.</summary>
    public DateTimeOffset? PlateAssignedAt { get; init; }

    /// <summary>HU #12167 — no nulo si ya se usó la única corrección permitida dentro de la ventana.</summary>
    public DateTimeOffset? PlateUpdatedAt { get; init; }

    /// <summary>
    /// HU #10804 (Feature #10587) — estado del SOAT del vehículo (field_value <c>soat_estado</c>) en la
    /// ruta de placa: <c>null</c>/<c>unknown</c>/<c>vencido</c> = sin evidencia; <c>vigente</c> = registrado.
    /// Informativo para el OT (ADR-0059): la decisión solo existe en <c>entregado</c>, y llegar ahí desde
    /// <c>asignado</c> ya pasó por el gate SOAT del gestor.
    /// </summary>
    public string? SoatEstado { get; init; }

    /// <summary>
    /// HU #10805 (Feature #10587) — dígito de preferencia de placa (field_value
    /// <c>plate_preferred_last_digit</c>, un carácter 0-9) indicado por el gestor al radicar sin placa.
    /// Es SOLO una guía para el OT al asignar: puede elegir una placa que termine en este dígito o
    /// cualquier otra. <c>null</c> si el gestor no indicó preferencia.
    /// </summary>
    public string? PlatePreferredLastDigit { get; init; }

    /// <summary>HU #14743 — el gestor decidió explícitamente el dígito (incluye «sin preferencia»):
    /// field_value <c>plate_preferred_last_digit_declared</c> = 'true'.</summary>
    public bool PlatePreferredLastDigitDeclared { get; init; }

    /// <summary>HU #14743 — Ruta Corta: la placa vino de la consulta al RUNT (field_value <c>plate</c> con
    /// <c>source</c> = 'consultation'), aunque el trámite ya tenga placa.</summary>
    public bool PlacaRutaCorta { get; init; }

    /// <summary>Check opcional del gestor al «Enviar al OT» (visible en el dashboard OT en <c>entregado</c>).</summary>
    public bool SoatPagado { get; init; }

    /// <summary>Check opcional del gestor al «Enviar al OT» (visible en el dashboard OT en <c>entregado</c>).</summary>
    public bool ImpuestoDepartamentalPagado { get; init; }

    public Guid? TransitOfficeId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? SubmittedAt { get; init; }

    /// <summary>HU #10536 — trámite marcado como prioritario: se ordena con primacía en la bandeja del OT.</summary>
    public bool Prioritario { get; init; }

    /// <summary>Detalle (GET by id): actores del trámite. Vacío en listados.</summary>
    public IReadOnlyList<OtClientProcedureActor> Actors { get; init; } = [];

    /// <summary>
    /// HU #14156 — historial de transiciones de estado (línea de tiempo OT). Solo en GET by id;
    /// vacío en listados y en respuestas de acciones que no recargan el detalle completo.
    /// </summary>
    public IReadOnlyList<OtClientProcedureStatusHistory> StatusHistory { get; init; } = [];

    /// <summary>
    /// HU #14173 — modificaciones de datos campo a campo (eventos <c>dato_modificado</c>), más
    /// reciente primero. Solo en GET by id; vacío en listados. Colección ADITIVA: no se mezcla con
    /// <see cref="StatusHistory"/> para no pintarlas como cambios de estado vacíos. Incluye filas
    /// escritas en borrador. El tiempo es UTC; no se convierte a hora Colombia.
    /// </summary>
    public IReadOnlyList<OtClientProcedureModificacion> Modificaciones { get; init; } = [];

    /// <summary>Placa denormalizada (también en listado de bandeja).</summary>
    public string? Placa { get; init; }

    /// <summary>VIN denormalizado (también en listado de bandeja).</summary>
    public string? Vin { get; init; }

    /// <summary>Nombre del propietario/vendedor (actor vendedor); null en matrícula inicial.</summary>
    public string? VendedorNombre { get; init; }

    /// <summary>Nombre del comprador.</summary>
    public string? CompradorNombre { get; init; }

    /// <summary>Nombre visible del gestor que radicó (created_by_user → DisplayName).</summary>
    public string? GestorNombre { get; init; }

    /// <summary>Detalle (GET by id): marca.</summary>
    public string? Marca { get; init; }

    /// <summary>Detalle (GET by id): línea.</summary>
    public string? Linea { get; init; }

    /// <summary>Detalle (GET by id): modelo.</summary>
    public string? Modelo { get; init; }

    /// <summary>Detalle (GET by id): color EFECTIVO (el nuevo si hay transformación declarada).</summary>
    public string? Color { get; init; }

    /// <summary>Detalle (GET by id): clase.</summary>
    public string? Clase { get; init; }

    /// <summary>
    /// HU8 (Caso C 2026-11-09) — grupo de placa de <see cref="Clase"/> (lista y detalle). <c>null</c> si la
    /// clase es vacía, «SIN CLASE» o desconocida. Lo resuelve Infrastructure con el catálogo de clasificación.
    /// </summary>
    public Flit.Admin.Domain.PlatePreassign.PlateClassGroup? GrupoPlaca { get; init; }

    /// <summary>Detalle (GET by id): servicio.</summary>
    public string? Servicio { get; init; }

    /// <summary>Detalle (GET by id): combustible EFECTIVO. Ver <see cref="Color"/>.</summary>
    public string? Combustible { get; init; }

    /// <summary>Detalle (GET by id): carrocería EFECTIVA. Ver <see cref="Color"/>.</summary>
    public string? Carroceria { get; init; }

    /// <summary>Detalle (GET by id): cilindraje.</summary>
    public string? Cilindraje { get; init; }

    /// <summary>Detalle (GET by id): capacidad de pasajeros.</summary>
    public string? Capacidad { get; init; }

    /// <summary>Detalle (GET by id): número de ejes.</summary>
    public string? Ejes { get; init; }

    /// <summary>Detalle (GET by id): estado del vehículo según el RUNT.</summary>
    public string? EstadoVehiculo { get; init; }

    /// <summary>Detalle (GET by id): número de motor.</summary>
    public string? NumeroMotor { get; init; }

    /// <summary>Detalle (GET by id): número de chasis.</summary>
    public string? NumeroChasis { get; init; }

    /// <summary>Detalle (GET by id): número de serie.</summary>
    public string? NumeroSerie { get; init; }

    /// <summary>
    /// HU #11929 — snapshot del RUNT de los tres atributos transformables. El OT necesita las DOS
    /// caras: sin el valor del RUNT, un color nuevo declarado por el gestor se lee como si fuera el
    /// dato oficial del vehículo. <c>null</c> cuando el trámite es anterior a la captura del snapshot.
    /// </summary>
    public OtClientProcedureVehicleSnapshot? RuntSnapshot { get; init; }

    /// <summary>
    /// HU #11929 — banderas <c>cambio_*</c> con las que el gestor DECLARA la transformación. Son
    /// independientes del diff RUNT↔efectivo: un trámite puede declarar el cambio antes de capturar
    /// el valor nuevo, y un tipo de trámite de la familia OTROS transforma por definición.
    /// </summary>
    public OtClientProcedureTransformationFlags TransformacionesDeclaradas { get; init; } = new();

    /// <summary>Detalle (GET by id): datos comerciales del trámite; <c>null</c> si no se capturaron.</summary>
    public OtClientProcedureCommercial? Comercial { get; init; }

    /// <summary>Detalle (GET by id): decisión de prenda del trámite; <c>null</c> si no hay decisión.</summary>
    public OtClientProcedurePrenda? Prenda { get; init; }

    /// <summary>
    /// Feature #12565 — sub-estado ACTIVO ('solicitada' | 'en_revision') de la solicitud de revocatoria
    /// del gestor; <c>null</c> si nunca se solicitó o ya se decidió (aprobada/rechazada). Alimenta el
    /// indicativo "Revocatoria en curso" de la bandeja OT — no reemplaza "Decidir revocatoria".
    /// </summary>
    public string? RevocationRequestStatus { get; init; }

    /// <summary>
    /// HU #15120 — estado de la única solicitud de devolución del trámite
    /// (<c>pendiente</c>, <c>aprobada</c> o <c>rechazada</c>). Null si nunca se pidió.
    /// </summary>
    public string? DevolucionEstadoStatus { get; init; }

    /// <summary>
    /// Feature #12565 — decisión ('aprobada' | 'rechazada') del intento de revocatoria MÁS RECIENTE,
    /// para el detalle del trámite (no la bandeja): sin esto, tras decidir, el trámite no dejaba rastro
    /// de qué se decidió ni por qué. <c>null</c> si nunca se decidió una (nunca se solicitó, o la
    /// solicitud sigue activa — ese caso lo cubre <see cref="RevocationRequestStatus"/>).
    /// </summary>
    public string? RevocationDecisionStatus { get; init; }
    public DateTimeOffset? RevocationDecisionAt { get; init; }
    /// <summary>Motivo con el que el gestor pidió la revocatoria (HU #12572, AC1).</summary>
    public string? RevocationRequestReason { get; init; }
    /// <summary>Motivo de la decisión del OT: obligatorio al rechazar, opcional al aprobar (HU #12577).</summary>
    public string? RevocationDecisionReason { get; init; }

    /// <summary>
    /// HU #14945 — motivo del rechazo: <c>Reason</c> de la última fila del historial con
    /// <c>to_status = 'rechazado'</c>. Solo con el estado actual <c>rechazado</c>; <c>null</c> si no
    /// está rechazado o si el rechazo se registró sin motivo (no se inventa texto).
    /// </summary>
    public string? MotivoRechazo { get; init; }

    /// <summary>
    /// Épica #14676 — el trámite admite carga de documentos por subsanación: misma regla que la carga masiva
    /// (<c>CargaDocumentosElegibilidad</c> → <c>TramiteEstado.PermiteEdicionDatos</c>): borrador, rechazado con
    /// subsanación activa o el legado <c>subsanacion</c>. Un rechazo definitivo u otro estado da <c>false</c>.
    /// </summary>
    public bool SubsanacionActiva { get; init; }

    /// <summary>
    /// HU #12791 (Épica #12760) — vigencia + sello del consolidado del wizard (adjunto <c>consolidado</c>).
    /// Lo proyectan la bandeja (listado) y el detalle en la MISMA consulta de la fila; <c>null</c> en las
    /// respuestas de las acciones (aprobar/rechazar/revocar), que no lo recalculan.
    /// </summary>
    public ConsolidadoVigenciaDto? ConsolidadoWizard { get; init; }

    /// <summary>HU #12791 — ídem para el consolidado maestro del OT (adjunto <c>consolidado_maestro</c>).</summary>
    public ConsolidadoVigenciaDto? ConsolidadoMaestro { get; init; }

    /// <summary>
    /// HU #12791 (ampliación para #12787 AC2) — instante UTC de la ÚLTIMA radicación exitosa del trámite
    /// ante Quipux (<c>quipux_submissions.registered_at</c> con valor; una submission <c>fallido</c> nunca
    /// radicó). <c>null</c> si no se ha radicado. Permite a la vista read-only del OT rotular la
    /// «versión radicada» del maestro. Proyectado en la misma consulta de la fila.
    /// </summary>
    public DateTimeOffset? QuipuxRadicadoEn { get; init; }

    /// <summary>
    /// HU #12791 — adjunto <c>consolidado_maestro</c> que se envió en esa radicación
    /// (<c>quipux_submissions.attachment_id</c>). <c>null</c> si no se ha radicado.
    /// </summary>
    public Guid? QuipuxMaestroAttachmentId { get; init; }
}

/// <summary>
/// Valores con los que el vehículo figura en el RUNT para los atributos que un trámite puede
/// transformar. Se contrastan contra los efectivos del <see cref="OtClientProcedure"/>.
/// </summary>
public sealed class OtClientProcedureVehicleSnapshot
{
    public string? Color { get; init; }
    public string? Combustible { get; init; }
    public string? Carroceria { get; init; }
}

/// <summary>Banderas <c>cambio_color</c> / <c>cambio_combustible</c> / <c>cambio_carroceria</c>.</summary>
public sealed class OtClientProcedureTransformationFlags
{
    public bool Color { get; init; }
    public bool Combustible { get; init; }
    public bool Carroceria { get; init; }
}

/// <summary>Datos comerciales del trámite tal como los ve el OT (solo lectura).</summary>
public sealed class OtClientProcedureCommercial
{
    public decimal? ValorVenta { get; init; }
    public string? Causal { get; init; }
    public decimal? TasaImpuesto { get; init; }
    public decimal? Derechos { get; init; }
    public string? MetodoPago { get; init; }
}

/// <summary>Decisión de prenda del trámite tal como la ve el OT (solo lectura).</summary>
public sealed class OtClientProcedurePrenda
{
    public string Decision { get; init; } = string.Empty;
    public string Estado { get; init; } = string.Empty;
    public string? AcreedorNombre { get; init; }
    public string? AcreedorDocumento { get; init; }
    public string? LevantamientoEntidad { get; init; }
}

/// <summary>
/// HU #14173 — modificación de un campo del trámite visible para el OT, con el actor resuelto.
/// El tiempo (<see cref="ChangedAt"/>) es UTC; no se convierte a hora Colombia.
/// </summary>
public sealed class OtClientProcedureModificacion
{
    public string Etiqueta { get; init; } = string.Empty;
    public string Campo { get; init; } = string.Empty;
    public string Anterior { get; init; } = string.Empty;
    public string Nuevo { get; init; } = string.Empty;
    public DateTimeOffset ChangedAt { get; init; }
    /// <summary>Nombre del usuario que realizó el cambio; null si fue proceso automático o no existe.</summary>
    public string? ActorNombre { get; init; }
    /// <summary>Razón social de la compañía del actor; null si no resoluble.</summary>
    public string? ActorCompania { get; init; }
    /// <summary>Bug #14604 — solo en «documento actualizado por el administrador»: adjuntos nuevo y anterior.</summary>
    public OtDocumentoActualizado? Documento { get; init; }
    /// <summary>Bug #14820 — motivo del paso de estado; solo las filas «Estado» lo traen.</summary>
    public string? Motivo { get; init; }
    /// <summary>Bug #14820 — correo de quien hizo el paso de estado; solo las filas «Estado».</summary>
    public string? ActorEmail { get; init; }
    /// <summary>HU #15253 — «Super Admin» en los cambios de documento hechos con ese rol.</summary>
    public string? ActorRol { get; init; }
}

/// <summary>Bug #14604 — documento que el administrador actualizó, para abrir el nuevo y el anterior desde la línea de tiempo.</summary>
public sealed class OtDocumentoActualizado
{
    public string Tipo { get; init; } = string.Empty;
    /// <summary>HU #15252 — null sin rol Super Admin cuando ese archivo ya no es el vigente.</summary>
    public Guid? AttachmentId { get; init; }
    public string Filename { get; init; } = string.Empty;
    public Guid? AnteriorAttachmentId { get; init; }
    public string? AnteriorFilename { get; init; }
    /// <summary>HU #15252 — solo Super Admin: <see cref="AttachmentId"/> se abre por los endpoints de versiones.</summary>
    public bool EsVersion { get; init; }
    public bool AnteriorEsVersion { get; init; }
}

/// <summary>Actor visible para el OT en el detalle del trámite de cliente.</summary>
public sealed class OtClientProcedureActor
{
    public string ActorType { get; init; } = string.Empty;
    public string DocumentType { get; init; } = string.Empty;
    public string DocumentNumber { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? PersonType { get; init; }
}

/// <summary>
/// HU #14156 — una transición de <c>procedure_instance_status_history</c> proyectada al detalle OT,
/// alineada al contrato del Gestor (<c>ProcedureInstanceStatusHistoryDto</c> / bug #12526): sin inventar
/// actor cuando la transición fue automática o el usuario ya no existe.
/// </summary>
public sealed class OtClientProcedureStatusHistory
{
    public string? FromStatus { get; init; }
    public string ToStatus { get; init; } = string.Empty;
    public DateTimeOffset ChangedAt { get; init; }
    public string? Reason { get; init; }
    /// <summary>Observación de subsanación recortada (motivo + items); null si no aplica.</summary>
    public string? Metadata { get; init; }
    public string? ChangedByName { get; init; }
    public string? ChangedByEmail { get; init; }
    public string? ChangedByCompania { get; init; }
}

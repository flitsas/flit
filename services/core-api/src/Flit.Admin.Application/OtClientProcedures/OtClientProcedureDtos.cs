using Flit.Admin.Domain.OtClientProcedures;
using Flit.Queries.Domain.Documentos;

namespace Flit.Admin.Application.OtClientProcedures;

public sealed class OtClientProcedureResponse
{
    public Guid Id { get; init; }

    public Guid ClientTenantId { get; init; }

    public Guid ProcedureTypeId { get; init; }

    public string ProcedureTypeName { get; init; } = string.Empty;

    public string ClientTenantName { get; init; } = string.Empty;

    public string ReferenceNumber { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    /// <summary>Familia del tipo (MATRICULAS | TRASPASO | OTROS): determina qué causales de rechazo aplican.</summary>
    public string Familia { get; init; } = string.Empty;

    /// <summary>HU #12165/#12167 (Feature #12156) — base de la ventana de 1 hora para corregir la placa.</summary>
    public DateTimeOffset? PlateAssignedAt { get; init; }

    /// <summary>HU #12167 — no nulo si ya se usó la única corrección permitida dentro de la ventana.</summary>
    public DateTimeOffset? PlateUpdatedAt { get; init; }

    /// <summary>HU #10804 (Feature #10587) — estado del SOAT (soat_estado): null | unknown | vencido | vigente.
    /// Informativo (ADR-0059): las acciones del OT las gobierna <see cref="Status"/>.</summary>
    public string? SoatEstado { get; init; }

    /// <summary>HU #10805 (Feature #10587) — dígito de preferencia de placa (0-9). Guía para el OT
    /// al asignar; no obliga (puede asignar una placa que termine en otro dígito).</summary>
    public string? PlatePreferredLastDigit { get; init; }

    /// <summary>HU #14743 — el gestor decidió explícitamente el dígito (incluye «sin preferencia»).</summary>
    public bool PlatePreferredLastDigitDeclared { get; init; }

    /// <summary>HU #14743 — Ruta Corta: la placa vino del RUNT (source 'consultation'), aunque ya tenga placa.</summary>
    public bool PlacaRutaCorta { get; init; }

    /// <summary>Check opcional del gestor al «Enviar al OT»; badge en el dashboard OT en <c>entregado</c>.</summary>
    public bool SoatPagado { get; init; }

    /// <summary>Check opcional del gestor al «Enviar al OT»; badge en el dashboard OT en <c>entregado</c>.</summary>
    public bool ImpuestoDepartamentalPagado { get; init; }

    public Guid? TransitOfficeId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? SubmittedAt { get; init; }

    /// <summary>HU #10536 — trámite prioritario: se ordena con primacía en la bandeja del OT.</summary>
    public bool Prioritario { get; init; }

    /// <summary>Detalle: actores (GET by id). Vacío en listados.</summary>
    public IReadOnlyList<OtClientProcedureActorResponse> Actors { get; init; } = [];

    /// <summary>HU #14156 — historial de estados (GET by id). Arreglo vacío si no hay filas; vacío en listados.</summary>
    public IReadOnlyList<OtClientProcedureStatusHistoryResponse> StatusHistory { get; init; } = [];

    /// <summary>
    /// HU #14173 — modificaciones de datos campo a campo (dato_modificado), más reciente primero.
    /// GET by id únicamente; arreglo vacío en listados. Colección ADITIVA: no se mezcla con StatusHistory.
    /// </summary>
    public IReadOnlyList<OtClientProcedureModificacionResponse> Modificaciones { get; init; } = [];

    public string? Placa { get; init; }
    public string? Vin { get; init; }
    /// <summary>Propietario/vendedor (null en matrícula inicial).</summary>
    public string? VendedorNombre { get; init; }
    public string? CompradorNombre { get; init; }
    /// <summary>Gestor que radicó el trámite.</summary>
    public string? GestorNombre { get; init; }
    public string? Marca { get; init; }
    public string? Linea { get; init; }
    public string? Modelo { get; init; }
    /// <summary>Color EFECTIVO: el nuevo si el trámite declara un cambio. Contrastar con <see cref="RuntSnapshot"/>.</summary>
    public string? Color { get; init; }
    public string? Clase { get; init; }

    /// <summary>
    /// HU8 (Caso C 2026-11-09) — grupo de placa de <see cref="Clase"/>: <c>CARRO</c> | <c>MOTO</c> | <c>MOTOCARRO</c> |
    /// <c>REMOLQUE</c> | <c>MAQUINARIA</c> | <c>null</c> (clase vacía, «SIN CLASE» o desconocida ⇒ formatos actuales).
    /// </summary>
    public string? GrupoPlaca { get; init; }
    public string? Servicio { get; init; }
    /// <summary>Combustible EFECTIVO. Ver <see cref="Color"/>.</summary>
    public string? Combustible { get; init; }
    /// <summary>Carrocería EFECTIVA. Ver <see cref="Color"/>.</summary>
    public string? Carroceria { get; init; }
    public string? Cilindraje { get; init; }
    public string? Capacidad { get; init; }
    public string? Ejes { get; init; }
    public string? EstadoVehiculo { get; init; }
    public string? NumeroMotor { get; init; }
    public string? NumeroChasis { get; init; }
    public string? NumeroSerie { get; init; }

    /// <summary>HU #11929 — valores del RUNT para los atributos transformables; null si el trámite no los capturó.</summary>
    public OtClientProcedureVehicleSnapshotResponse? RuntSnapshot { get; init; }

    /// <summary>HU #11929 — banderas cambio_color / cambio_combustible / cambio_carroceria.</summary>
    public OtClientProcedureTransformationFlagsResponse TransformacionesDeclaradas { get; init; } = new();

    /// <summary>HU #11929 — datos comerciales; null si el trámite no los tiene.</summary>
    public OtClientProcedureCommercialResponse? Comercial { get; init; }

    /// <summary>HU #11929 — decisión de prenda; null si el trámite no tiene decisión registrada.</summary>
    public OtClientProcedurePrendaResponse? Prenda { get; init; }

    /// <summary>Feature #12565 — sub-estado ACTIVO ('solicitada' | 'en_revision') de la solicitud de
    /// revocatoria; null si nunca se solicitó o ya se decidió. Indicativo de la bandeja OT.</summary>
    public string? RevocationRequestStatus { get; init; }

    /// <summary>HU #15120 — <c>pendiente</c>, <c>aprobada</c> o <c>rechazada</c>; null si no hay solicitud.</summary>
    public string? DevolucionEstadoStatus { get; init; }

    /// <summary>Feature #12565 — decisión ('aprobada' | 'rechazada') del intento más reciente, para el
    /// detalle del trámite. Null si nunca se decidió una (o la solicitud sigue activa).</summary>
    public string? RevocationDecisionStatus { get; init; }
    public DateTimeOffset? RevocationDecisionAt { get; init; }
    public string? RevocationRequestReason { get; init; }
    public string? RevocationDecisionReason { get; init; }

    /// <summary>HU #14945 — motivo completo del rechazo (JSON <c>motivoRechazo</c>). Solo con estado actual
    /// <c>rechazado</c>; null si no está rechazado o se rechazó sin motivo. Lista y detalle.</summary>
    public string? MotivoRechazo { get; init; }

    /// <summary>Épica #14676 — JSON <c>subsanacionActiva</c>: el trámite admite carga de documentos (misma regla que la carga masiva).</summary>
    public bool SubsanacionActiva { get; init; }

    /// <summary>HU #12791 — vigencia + sello del consolidado del wizard (<c>consolidadoWizard</c>). Aditivo; null en respuestas de acciones.</summary>
    public ConsolidadoVigenciaDto? ConsolidadoWizard { get; init; }

    /// <summary>HU #12791 — vigencia + sello del consolidado maestro del OT (<c>consolidadoMaestro</c>). Aditivo; null en respuestas de acciones.</summary>
    public ConsolidadoVigenciaDto? ConsolidadoMaestro { get; init; }

    /// <summary>HU #12791 (para #12787 AC2) — última radicación exitosa ante Quipux (ISO UTC); null si no se radicó.</summary>
    public DateTimeOffset? QuipuxRadicadoEn { get; init; }

    /// <summary>HU #12791 — adjunto <c>consolidado_maestro</c> enviado en esa radicación; null si no se radicó.</summary>
    public Guid? QuipuxMaestroAttachmentId { get; init; }
}

public sealed class OtClientProcedureVehicleSnapshotResponse
{
    public string? Color { get; init; }
    public string? Combustible { get; init; }
    public string? Carroceria { get; init; }
}

public sealed class OtClientProcedureTransformationFlagsResponse
{
    public bool Color { get; init; }
    public bool Combustible { get; init; }
    public bool Carroceria { get; init; }
}

public sealed class OtClientProcedureCommercialResponse
{
    public decimal? ValorVenta { get; init; }
    public string? Causal { get; init; }
    public decimal? TasaImpuesto { get; init; }
    public decimal? Derechos { get; init; }
    public string? MetodoPago { get; init; }
}

public sealed class OtClientProcedurePrendaResponse
{
    public string Decision { get; init; } = string.Empty;
    public string Estado { get; init; } = string.Empty;
    public string? AcreedorNombre { get; init; }
    public string? AcreedorDocumento { get; init; }
    public string? LevantamientoEntidad { get; init; }
}

public sealed class OtClientProcedureActorResponse
{
    public string ActorType { get; init; } = string.Empty;
    public string DocumentType { get; init; } = string.Empty;
    public string DocumentNumber { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? PersonType { get; init; }
}

/// <summary>HU #14156 — entrada de línea de tiempo en el detalle OT (paridad con StatusHistory del Gestor).</summary>
public sealed class OtClientProcedureStatusHistoryResponse
{
    public string? FromStatus { get; init; }
    public string ToStatus { get; init; } = string.Empty;
    public DateTimeOffset ChangedAt { get; init; }
    public string? Reason { get; init; }
    public string? Metadata { get; init; }
    public string? ChangedByName { get; init; }
    public string? ChangedByEmail { get; init; }
    public string? ChangedByCompania { get; init; }
}

/// <summary>
/// HU #14173 — modificación de un campo del trámite en el detalle OT. <see cref="ChangedAt"/>
/// es UTC; el frontend lo formatea en la zona horaria del usuario.
/// </summary>
public sealed class OtClientProcedureModificacionResponse
{
    public string Etiqueta { get; init; } = string.Empty;
    public string Campo { get; init; } = string.Empty;
    public string Anterior { get; init; } = string.Empty;
    public string Nuevo { get; init; } = string.Empty;
    public DateTimeOffset ChangedAt { get; init; }
    public string? ActorNombre { get; init; }
    public string? ActorCompania { get; init; }
    /// <summary>Bug #14604 — adjuntos nuevo y anterior de «documento actualizado por el administrador».</summary>
    public OtDocumentoActualizado? Documento { get; init; }
    /// <summary>Bug #14820 — motivo del paso de estado; null en el resto de modificaciones.</summary>
    public string? Motivo { get; init; }
    /// <summary>Bug #14820 — correo de quien hizo el paso de estado; null en el resto.</summary>
    public string? ActorEmail { get; init; }
    /// <summary>HU #15253 — «Super Admin» en los cambios de documento hechos con ese rol.</summary>
    public string? ActorRol { get; init; }
}

public sealed class RejectOtClientProcedureRequest
{
    /// <summary>
    /// Observación general del rechazo, en texto libre y obligatoria. NO la sustituyen las
    /// causales: la causal dice QUÉ falló (dato agregable del reporte) y la observación dice CÓMO
    /// corregirlo — qué documento exactamente, qué dato no cuadra, qué se espera del gestor. Es el
    /// contexto que necesita quien va a subsanar, y por eso se pide aunque se marquen varias causales.
    /// </summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>
    /// Causales del catálogo marcadas por el revisor. Varias son válidas y esperadas: un expediente
    /// puede llegar con improntas borrosas, sin impronta y sin pago de impuestos a la vez, y el
    /// gestor necesita saberlo todo. Se validan contra el catálogo activo de la modalidad del
    /// trámite; una causal ajena o inactiva devuelve 422 en vez de descartarse en silencio (el
    /// revisor creería haberla registrado).
    /// </summary>
    public IReadOnlyList<Guid>? RejectionReasonIds { get; init; }

    /// <summary>
    /// HU #10871 (AC1) — checklist de ítems subsanables (opcional). Con al menos un ítem, el trámite
    /// pasa a <c>subsanacion</c> (observación) en vez de <c>rechazado</c> (rechazo definitivo, el
    /// comportamiento previo a esta HU cuando no se envían ítems).
    /// </summary>
    public IReadOnlyList<OtProcedureObservationItem>? Items { get; init; }
}

/// <summary>
/// Body OPCIONAL de POST .../client-procedures/{id}/approve (ADR-0036 §D9, HU #10916). El aprobador
/// solo lo envía para elegir el mandatario cuando hay varios y ninguno cotejó (subsana el 409
/// <c>mandatario_requerido</c>). Sin body, o con <c>MandateSignerId</c> nulo, la aprobación resuelve el
/// firmante automáticamente (uno solo o cotejo por usuario).
/// </summary>
public sealed class ApproveOtClientProcedureRequest
{
    public Guid? MandateSignerId { get; init; }
}

internal static class OtClientProcedureMapper
{
    public static OtClientProcedureResponse ToResponse(Domain.OtClientProcedures.OtClientProcedure procedure) =>
        new()
        {
            Id = procedure.Id,
            ClientTenantId = procedure.ClientTenantId,
            ProcedureTypeId = procedure.ProcedureTypeId,
            ProcedureTypeName = procedure.ProcedureTypeName,
            ClientTenantName = procedure.ClientTenantName,
            ReferenceNumber = procedure.ReferenceNumber,
            Status = procedure.Status,
            Familia = procedure.Familia,
            PlateAssignedAt = procedure.PlateAssignedAt,
            PlateUpdatedAt = procedure.PlateUpdatedAt,
            SoatEstado = procedure.SoatEstado,
            PlatePreferredLastDigit = procedure.PlatePreferredLastDigit,
            PlatePreferredLastDigitDeclared = procedure.PlatePreferredLastDigitDeclared,
            PlacaRutaCorta = procedure.PlacaRutaCorta,
            SoatPagado = procedure.SoatPagado,
            ImpuestoDepartamentalPagado = procedure.ImpuestoDepartamentalPagado,
            TransitOfficeId = procedure.TransitOfficeId,
            CreatedAt = procedure.CreatedAt,
            SubmittedAt = procedure.SubmittedAt,
            Prioritario = procedure.Prioritario,
            Actors = procedure.Actors.Select(a => new OtClientProcedureActorResponse
            {
                ActorType = a.ActorType,
                DocumentType = a.DocumentType,
                DocumentNumber = a.DocumentNumber,
                FullName = a.FullName,
                Email = a.Email,
                Phone = a.Phone,
                PersonType = a.PersonType,
            }).ToList(),
            StatusHistory = procedure.StatusHistory.Select(h => new OtClientProcedureStatusHistoryResponse
            {
                FromStatus = h.FromStatus,
                ToStatus = h.ToStatus,
                ChangedAt = h.ChangedAt,
                Reason = h.Reason,
                Metadata = h.Metadata,
                ChangedByName = h.ChangedByName,
                ChangedByEmail = h.ChangedByEmail,
                ChangedByCompania = h.ChangedByCompania,
            }).ToList(),
            Modificaciones = procedure.Modificaciones.Select(m => new OtClientProcedureModificacionResponse
            {
                Etiqueta = m.Etiqueta,
                Campo = m.Campo,
                Anterior = m.Anterior,
                Nuevo = m.Nuevo,
                ChangedAt = m.ChangedAt,
                ActorNombre = m.ActorNombre,
                ActorCompania = m.ActorCompania,
                Documento = m.Documento,
                Motivo = m.Motivo,
                ActorEmail = m.ActorEmail,
                ActorRol = m.ActorRol,
            }).ToList(),
            Placa = procedure.Placa,
            Vin = procedure.Vin,
            VendedorNombre = procedure.VendedorNombre,
            CompradorNombre = procedure.CompradorNombre,
            GestorNombre = procedure.GestorNombre,
            Marca = procedure.Marca,
            Linea = procedure.Linea,
            Modelo = procedure.Modelo,
            Color = procedure.Color,
            Clase = procedure.Clase,
            GrupoPlaca = Domain.PlatePreassign.PlateRangeRules.ToContractValue(procedure.GrupoPlaca),
            Servicio = procedure.Servicio,
            Combustible = procedure.Combustible,
            Carroceria = procedure.Carroceria,
            Cilindraje = procedure.Cilindraje,
            Capacidad = procedure.Capacidad,
            Ejes = procedure.Ejes,
            EstadoVehiculo = procedure.EstadoVehiculo,
            NumeroMotor = procedure.NumeroMotor,
            NumeroChasis = procedure.NumeroChasis,
            NumeroSerie = procedure.NumeroSerie,
            RuntSnapshot = procedure.RuntSnapshot is null
                ? null
                : new OtClientProcedureVehicleSnapshotResponse
                {
                    Color = procedure.RuntSnapshot.Color,
                    Combustible = procedure.RuntSnapshot.Combustible,
                    Carroceria = procedure.RuntSnapshot.Carroceria,
                },
            TransformacionesDeclaradas = new OtClientProcedureTransformationFlagsResponse
            {
                Color = procedure.TransformacionesDeclaradas.Color,
                Combustible = procedure.TransformacionesDeclaradas.Combustible,
                Carroceria = procedure.TransformacionesDeclaradas.Carroceria,
            },
            Comercial = procedure.Comercial is null
                ? null
                : new OtClientProcedureCommercialResponse
                {
                    ValorVenta = procedure.Comercial.ValorVenta,
                    Causal = procedure.Comercial.Causal,
                    TasaImpuesto = procedure.Comercial.TasaImpuesto,
                    Derechos = procedure.Comercial.Derechos,
                    MetodoPago = procedure.Comercial.MetodoPago,
                },
            Prenda = procedure.Prenda is null
                ? null
                : new OtClientProcedurePrendaResponse
                {
                    Decision = procedure.Prenda.Decision,
                    Estado = procedure.Prenda.Estado,
                    AcreedorNombre = procedure.Prenda.AcreedorNombre,
                    AcreedorDocumento = procedure.Prenda.AcreedorDocumento,
                    LevantamientoEntidad = procedure.Prenda.LevantamientoEntidad,
                },
            RevocationRequestStatus = procedure.RevocationRequestStatus,
            DevolucionEstadoStatus = procedure.DevolucionEstadoStatus,
            RevocationDecisionStatus = procedure.RevocationDecisionStatus,
            RevocationDecisionAt = procedure.RevocationDecisionAt,
            RevocationRequestReason = procedure.RevocationRequestReason,
            RevocationDecisionReason = procedure.RevocationDecisionReason,
            MotivoRechazo = procedure.MotivoRechazo,
            SubsanacionActiva = procedure.SubsanacionActiva,
            ConsolidadoWizard = procedure.ConsolidadoWizard,
            ConsolidadoMaestro = procedure.ConsolidadoMaestro,
            QuipuxRadicadoEn = procedure.QuipuxRadicadoEn,
            QuipuxMaestroAttachmentId = procedure.QuipuxMaestroAttachmentId,
        };
}

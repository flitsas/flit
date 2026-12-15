using Flit.Admin.Domain.Common;
using Flit.Queries.Domain;

namespace Flit.Admin.Domain.OtClientProcedures;

/// <summary>
/// Acceso cross-tenant a trámites de clientes con grant vigente hacia el OT (HU #10217).
/// </summary>
public interface IOtClientProcedureRepository
{
    Task<PagedResult<OtClientProcedure>> ListAsync(
        Guid otTenantId,
        OtClientProcedureFilter filter,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Épica #13216 (HU #13390) — referencias de TODOS los trámites de la bandeja del OT que cumplen
    /// <paramref name="filter"/>, en el orden de la bandeja y sin paginar: la selección «Seleccionar todos»
    /// del lote de consolidados. Mismo universo que <see cref="ListAsync"/> (organismo, recibido y vivo; el
    /// grant no lo gobierna, HU #12350).
    /// <list type="bullet">
    ///   <item>Modo filtro: <paramref name="filter"/> con los criterios de la bandeja (se ignoran
    ///   <c>Page</c> y <c>PageSize</c>).</item>
    ///   <item>Modo ids: <paramref name="filter"/> <c>null</c> y <paramref name="ids"/> = las casillas
    ///   marcadas; se devuelven solo las que están en la bandeja, con el orden por defecto.</item>
    /// </list>
    /// <para>Lista vacía cuando el tenant no resuelve ningún organismo de tránsito.</para>
    /// <para>Code review épica #13216 (Obs2): <paramref name="limite"/> corta la lectura en SQL (<c>LIMIT</c>, después
    /// del orden de la bandeja) para que el tope M1 no obligue a cargar toda la selección; <c>null</c> = sin límite.
    /// Con <paramref name="filter"/> e <paramref name="ids"/> a la vez se aplican los dos (intersección).</para>
    /// </summary>
    Task<IReadOnlyList<OtClientProcedureRef>> ListAccessibleRefsAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        IReadOnlyCollection<Guid>? ids,
        Guid? transitOfficeIdOverride = null,
        int? limite = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Code review épica #13216 (Obs2) — cuántas referencias devolvería <see cref="ListAccessibleRefsAsync"/> sin
    /// límite: mismo universo, mismos filtros y mismos <paramref name="ids"/>, contados en SQL. 0 cuando el tenant no
    /// resuelve ningún organismo de tránsito.
    /// </summary>
    Task<int> CountAccessibleRefsAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        IReadOnlyCollection<Guid>? ids,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    Task<OtClientProcedure?> GetByIdAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Diagnóstico de la bandeja (HU #10540 / R09): cuenta los trámites <c>entregado</c> dirigidos
    /// al organismo del OT (o el <paramref name="transitOfficeIdOverride"/> del SuperAdmin),
    /// separando los que tienen grant vigente con la empresa cliente de los que no. Devuelve
    /// <c>null</c> cuando el tenant no resuelve ningún organismo de tránsito.
    /// </summary>
    Task<OtBandejaHealth?> GetDeliveryHealthAsync(
        Guid otTenantId,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Contadores de la cabecera de la bandeja (ver <see cref="OtBandejaCounters"/>): cuánto trabajo
    /// hay de cada clase en el organismo. Cuenta en SQL sobre el universo accesible —el mismo
    /// alcance de <see cref="ListAsync"/>, con grant vigente— y no sobre una página, porque la
    /// bandeja está paginada y contar la página respondería otra pregunta.
    /// <para>Devuelve <c>null</c> cuando el tenant no resuelve ningún organismo de tránsito.</para>
    /// </summary>
    /// <summary>
    /// El catálogo de campos filtrables de la bandeja (HU #12217), con las opciones que dependen del
    /// organismo ya resueltas: las empresas que le entregan de verdad y los tipos que de verdad ha
    /// recibido.
    ///
    /// <para>Se resuelven aquí y no en el catálogo estático porque ofrecer una empresa con la que
    /// este organismo nunca ha tramitado es ofrecer un filtro que solo puede devolver cero, y un
    /// filtro que devuelve cero se lee como que el dato no existe.</para>
    ///
    /// <para><c>null</c> cuando quien pregunta no tiene organismo resoluble, igual que el resto de
    /// la superficie OT.</para>
    /// </summary>
    Task<IReadOnlyList<QueryFieldDto>?> GetBandejaFilterFieldsAsync(
        Guid otTenantId,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Contadores de la cabecera sobre el universo de la bandeja. Epic #12686 — con
    /// <paramref name="filter"/>, sobre los mismos filtros que la tabla salvo estado y revocatoria;
    /// <c>null</c> cuenta todo lo recibido, como antes.
    /// </summary>
    Task<OtBandejaCounters?> GetBandejaCountersAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Total por familia (código en mayúsculas) para las pestañas de la bandeja: MISMO universo, alcance y
    /// predicado que <see cref="GetBandejaCountersAsync"/> (organismo, clientes del OT y restricción por
    /// usuario), con el estado y la revocatoria de <paramref name="filter"/> sí aplicados e IGNORANDO
    /// <see cref="OtClientProcedureFilter.Familia"/>. Una sola consulta agrupada; solo trae las familias que
    /// tienen filas. <c>null</c> cuando el tenant no resuelve ningún organismo de tránsito.
    /// </summary>
    Task<IReadOnlyDictionary<string, int>?> GetBandejaFamilyCountsAsync(
        Guid otTenantId,
        OtClientProcedureFilter? filter,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Variante con override de organismo para SuperAdmin (mismo contrato que
    /// <see cref="ListAsync"/>): si <paramref name="transitOfficeIdOverride"/> viene, el acceso
    /// se resuelve contra esa oficina del catálogo en lugar del perfil OT del tenant.
    /// </summary>
    Task<OtClientProcedure?> GetByIdAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        Guid? transitOfficeIdOverride,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ejecuta <paramref name="action"/> dentro del scope RLS del tenant CLIENTE
    /// (<c>app.current_tenant_id</c> en la transacción), igual que approve/reject. Permite
    /// componer, desde el API, casos de uso del módulo Trámites (consolidado, adjuntos LT)
    /// sobre el trámite de un cliente cuyo acceso ya fue validado con <see cref="GetByIdAsync(Guid,Guid,Guid?,CancellationToken)"/>.
    /// </summary>
    Task<T> ExecuteInClientTenantScopeAsync<T>(
        Guid clientTenantId,
        Func<Task<T>> action,
        CancellationToken cancellationToken = default);

    Task<OtClientProcedure?> ApproveAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        Guid? approvedBy,
        string source,
        Guid? mandateSignerId = null,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rechazo definitivo. <paramref name="rejectionReasonIds"/> son causales del catálogo global ya
    /// validadas por el handler; se persisten colgando del evento de rechazo (la fila de
    /// <c>procedure_instance_status_history</c>) para que el reporte de motivos pueda agregarlas.
    /// </summary>
    Task<OtClientProcedure?> RejectAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string reason,
        Guid? rejectedBy,
        string source,
        Guid? transitOfficeIdOverride = null,
        IReadOnlyList<Guid>? rejectionReasonIds = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Observación subsanable del OT: transiciona a <c>rechazado</c> con checklist HÍBRIDO
    /// (motivo + ítems) en metadata. El operador activa la edición con POST /subsanar.
    /// </summary>
    Task<OtClientProcedure?> ObserveAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string reason,
        IReadOnlyList<OtProcedureObservationItem> items,
        Guid? observedBy,
        string source,
        Guid? transitOfficeIdOverride = null,
        IReadOnlyList<Guid>? rejectionReasonIds = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// HU #10654 / #10800 → ADR-0059 — el OT asigna una placa a un trámite en <c>preasignacion</c>:
    /// reserva la placa y la escribe en el trámite, que transiciona a <c>asignado</c>
    /// (historial + publicación). Desde HU #12849 (Feature #12846, Épica #12751) SIEMPRE reserva
    /// FUERA DE RANGO (registra la placa como rango ad-hoc de 1 placa): <paramref name="outOfRange"/>
    /// se conserva en la firma solo por compatibilidad y el método lo IGNORA — la consola de rangos se
    /// retiró y ningún rango configurado antes decide ya la asignación. Si no se puede, el resultado
    /// trae la causa concreta en <see cref="PlateAssignmentFailure"/> — en particular distingue la
    /// placa YA asignada, que es el error habitual en operación y antes llegaba al usuario como un
    /// mensaje genérico.
    /// </summary>
    Task<PlateAssignmentOutcome> AssignPlateAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string plate,
        Guid? changedBy,
        string source,
        bool outOfRange = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// ADR-0059 (HU #12598) — «Liberar placa»: el OT devuelve un trámite <c>asignado</c> a
    /// <c>preasignacion</c> para asignar otra placa. Libera la reserva del inventario
    /// (preasignada→revocada); la placa se conserva en <c>field_values</c> (HU #12077). <c>null</c> si
    /// el trámite no es accesible o no está en <c>asignado</c>.
    /// </summary>
    Task<OtClientProcedure?> ReleasePlateAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string reason,
        Guid? changedBy,
        string source,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// HU #12167 (Feature #12156) — el OT corrige la placa asignada dentro de la hora siguiente a
    /// <c>plate_assigned_at</c> (una única oportunidad, <c>plate_updated_at</c> nulo). Reutiliza el
    /// mismo mecanismo de escritura de <see cref="AssignPlateAsync"/> (field_value <c>plate</c>,
    /// denormalizado por trigger) y dispara <see cref="PlateAssignmentFailure.PlateUpdateWindowExpired"/>
    /// o <see cref="PlateAssignmentFailure.PlateUpdateAlreadyUsed"/> según cuál de las dos condiciones
    /// falle. Registra un <c>ProcedureInstanceEvent</c> (placa anterior/nueva/usuario/fecha) — no hay
    /// transición de estado, así que no aplica <c>procedure_instance_status_history</c>.
    /// <para>Bug #14904 — solo aplica a un trámite en <c>asignado</c> (<see cref="PlateAssignmentFailure.NotAssigned"/>
    /// en otro estado) y sincroniza el inventario del OT: reserva la placa nueva (si está ocupada falla con
    /// <see cref="PlateAssignmentFailure.PlateAlreadyAssigned"/> sin consumir la corrección) y libera la anterior.</para>
    /// </summary>
    Task<PlateAssignmentOutcome> UpdatePlateAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string plate,
        Guid? changedBy,
        string source,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// HU #12166 (Feature #12156) — el OT deshace su propia aprobación: <c>aprobado → revocado</c>
    /// (única salida de <c>aprobado</c> en <see cref="Domain.Tramites.Estados.TramiteStateMachine"/>,
    /// alcanzable SOLO por este método). En la misma transacción: libera la placa (Revocado entra en
    /// <c>EstadosQueLiberanPlaca</c> y, desde el Bug #14795, la fila de <c>plate_range_details</c> del
    /// trámite vuelve a <c>disponible</c> y se desvincula) y
    /// marca el FUR/certificados vigentes como históricos (<c>ProcedureInstanceAttachment.IsHistorico</c>).
    /// Devuelve <c>null</c> si el trámite no es accesible o no está en <c>aprobado</c> (409
    /// <c>INVALID_STATE</c>, mismo patrón que <see cref="ApproveAsync"/>/<see cref="RejectAsync"/>).
    /// </summary>
    Task<OtClientProcedure?> RevokeAsync(
        Guid otTenantId,
        Guid procedureInstanceId,
        string? reason,
        Guid? changedBy,
        string source,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// HU #12578 (Feature #12565) — expone el MISMO mecanismo de resolución de organismo que ya usan
    /// <see cref="ListAsync"/>/<see cref="GetByIdAsync(Guid,Guid,Guid?,CancellationToken)"/> (y el resto
    /// de la bandeja): <paramref name="transitOfficeIdOverride"/> si viene (SuperAdmin, ya validado
    /// contra el catálogo por el caller), o si no el organismo del perfil OT de
    /// <paramref name="otTenantId"/> (<c>admin.transit_office_profiles</c>). Se extrae a método público
    /// para que otro caso de uso (listado de solicitudes de revocatoria del lado OT) reutilice la MISMA
    /// resolución sin reimplementarla. <c>null</c> si <paramref name="otTenantId"/> no tiene perfil OT
    /// resoluble — igual criterio "sin organismo, sin error" del resto de la superficie OT.
    /// </summary>
    Task<Guid?> ResolveTransitOfficeIdAsync(
        Guid otTenantId,
        Guid? transitOfficeIdOverride = null,
        CancellationToken cancellationToken = default);
}

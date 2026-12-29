using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ReadModels;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Domain.Repositories;

public interface IProcedureInstanceRepository
{
    Task<ProcedureInstance?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Lista los trámites de MATRÍCULA INICIAL del tenant (no eliminados) cuyo VIN coincide con
    /// <paramref name="vinNormalizado"/>, EXCLUYENDO <paramref name="excludeInstanceId"/> (el borrador
    /// en curso, para que no se detecte a sí mismo). Proyecta a <see cref="VinTramiteExistente"/> con la
    /// secretaría (nombre del OT) y la fecha del registro previo, ordenado por recencia descendente para
    /// que <see cref="Tramites.Services.VinPolicyEvaluator.EvaluarConflicto"/> tome el primer bloqueante
    /// como referencia del mensaje. El VIN almacenado se compara normalizado (mayúsculas + trim) contra
    /// <paramref name="vinNormalizado"/>, que ya viene de <see cref="Tramites.Services.VinNormalizer"/>.
    /// Solo lectura (HU #10538, R3). Set vacío si no hay coincidencias.
    /// </summary>
    Task<IReadOnlyList<VinTramiteExistente>> FindTramitesByVinAsync(
        Guid tenantId, string vinNormalizado, Guid excludeInstanceId, CancellationToken ct = default);

    /// <summary>
    /// Lista los trámites de TRASPASO del tenant (no eliminados) cuya placa coincide con
    /// <paramref name="placaNormalizada"/>, EXCLUYENDO <paramref name="excludeInstanceId"/> (el
    /// trámite en curso, para que no se detecte a sí mismo). Simétrico a
    /// <see cref="FindTramitesByVinAsync"/> pero para la familia Traspaso (llave placa): el CF-01 de
    /// duplicidad de trámite EN PROCESO (HU #10876) usa este método cuando la familia es Traspaso, tal
    /// como <see cref="FindTramitesByVinAsync"/> se usa cuando la familia es Matrícula Inicial. La
    /// placa almacenada se compara normalizada (mayúsculas + trim) contra
    /// <paramref name="placaNormalizada"/>. Set vacío si no hay coincidencias. Solo lectura.
    /// </summary>
    Task<IReadOnlyList<PlacaTramiteExistente>> FindTramitesByPlacaAsync(
        Guid tenantId, string placaNormalizada, Guid excludeInstanceId, CancellationToken ct = default);

    Task<ProcedureInstance?> GetByIdWithDetailsAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #12358 (Feature #12257) — detalle en solo lectura para la vista consolidada de la red:
    /// el mismo grafo que <see cref="GetByIdWithDetailsAsync(Guid, Guid, CancellationToken)"/> pero
    /// acotado por <see cref="TenantScope"/> (<c>WhereTenantInScope</c>: conjunto de lectura vacío
    /// ⇒ cero filas, nunca «sin filtro»). Sobrecarga NUEVA: la firma <c>Guid tenantId</c> existente
    /// no cambia ni de forma ni de semántica (AC6/AC9).
    /// </summary>
    Task<ProcedureInstance?> GetByIdWithDetailsAsync(Guid id, TenantScope scope, CancellationToken ct = default);

    /// <summary>
    /// Épica #14775 (F#15071, HU #15079) — versión LIGERA de <see cref="GetByIdWithDetailsAsync(Guid, TenantScope, CancellationToken)"/>
    /// para el muro de mensajes de la red: el mismo <c>WhereTenantInScope</c> (conjunto de lectura vacío ⇒ cero filas) y
    /// el tipo de trámite (para la familia), sin los <c>Include</c> del detalle.
    /// </summary>
    Task<ProcedureInstance?> GetByIdInScopeAsync(Guid id, TenantScope scope, CancellationToken ct = default);

    /// <summary>
    /// Carga la instancia con únicamente sus <c>Actors</c>. Query lean para operaciones
    /// PUT/GET de actores que no necesitan FieldValues ni StatusHistory.
    /// </summary>
    Task<ProcedureInstance?> GetByIdWithActorsAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    Task<ProcedureInstance?> GetByIdWithAttachmentsAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #12791 (Épica #12760) — <c>Source</c> del adjunto MÁS RECIENTE (por <c>UploadedAt</c>) de cada
    /// tipo de consolidado (<c>consolidado</c>, <c>consolidado_maestro</c>) de la instancia, indexado por
    /// tipo (sin distinguir mayúsculas). Tipo ausente del diccionario = no hay PDF de ese tipo
    /// (estado <c>inexistente</c>). UNA consulta lean (sin blobs ni grafo): la usa el detalle del trámite,
    /// cuyo grafo (<see cref="GetByIdWithDetailsAsync(Guid, Guid, CancellationToken)"/>) no carga adjuntos.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetConsolidadoSourcesAsync(
        Guid procedureInstanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Carga la instancia con el grafo necesario para computar el checklist condicional
    /// (RF30/31/35): <c>Attachments</c> (auto-marcado), <c>Actors</c> (NIT vs persona natural),
    /// <c>FieldValues</c> (servicio especial, tipo de documento del propietario) y
    /// <c>Participants</c> (tramitador). Es el grafo que consume <c>GetChecklistHandler</c>.
    /// </summary>
    Task<ProcedureInstance?> GetByIdWithChecklistGraphAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Carga la instancia con sus <c>Actors</c> y <c>Attachments</c>. Query lean para el
    /// cómputo del checklist, que necesita los tipos de documento subidos (auto-marca) y el
    /// tipo de persona de los actores (supresión de <c>cedulas</c> para persona natural, HU #10542).
    /// </summary>
    Task<ProcedureInstance?> GetByIdWithActorsAndAttachmentsAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>Carga la instancia con TODO el grafo del wizard: actores, field values, adjuntos,
    /// datos comerciales y snapshots de preflight (Slice 4 — wizard server-driven).</summary>
    Task<ProcedureInstance?> GetByIdWithWizardGraphAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>Carga la instancia con sus datos comerciales (1:1) para GET/PUT comercial.</summary>
    Task<ProcedureInstance?> GetByIdWithCommercialAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Lista las instancias de un tenant (no eliminadas), las más recientes primero, cargando el grafo
    /// del wizard necesario para el resumen de la tabla de operación (Slice M6): field values
    /// (placa/VIN/marca/línea), actores (comprador), adjuntos (FUR), comercial, snapshots de preflight,
    /// biométricas y firmas — el mismo grafo que consume <c>GetWizardStateHandler.ComputeState</c> para
    /// derivar el paso actual. Limitado a <paramref name="limit"/> filas (cap razonable, p.ej. 200).
    /// </summary>
    /// <param name="tenantId">Tenant a listar; <c>null</c> = TODOS los tenants (solo SuperAdmin, #1).</param>
    Task<IReadOnlyList<ProcedureInstance>> ListWithSummaryGraphAsync(Guid? tenantId, int limit, CancellationToken ct = default);

    /// <summary>
    /// HU #12182 — instancias, de entre las indicadas, con una decisión de prenda VIGENTE que sea un
    /// hecho de gravamen. Alimenta la marca de prenda del listado.
    ///
    /// <para>Va en una consulta aparte y no como <c>Include</c> del grafo porque la decisión vive en
    /// su propia tabla (<c>procedure_instance_prendas</c>) y la instancia no la navega. Una consulta
    /// por listado, nunca por fila.</para>
    ///
    /// <para><b>Solo la VIGENTE, y solo si es un hecho.</b> Las filas están versionadas: mirarlas
    /// todas diría «tiene prenda» de un trámite al que se le quitó. Y <c>omitir</c>/<c>sin_prenda</c>
    /// son exactamente lo contrario a tenerla. Es el mismo predicado que usa la consulta de la
    /// empresa (<c>CompanyQueryRepository</c>), a propósito: dos superficies que responden lo mismo
    /// sobre el mismo trámite no pueden discrepar.</para>
    /// </summary>
    Task<IReadOnlySet<Guid>> ListInstanceIdsConPrendaVigenteAsync(
        IReadOnlyCollection<Guid> instanceIds, CancellationToken ct = default);

    /// <summary>
    /// Feature #12565 — sub-estado de revocatoria RELEVANTE para el indicativo del listado: ACTIVO
    /// (<c>solicitada</c>/<c>en_revision</c>) o <c>rechazada</c> — esta última porque el trámite vuelve
    /// a verse como un "Aprobado" cualquiera y sin el indicativo no queda ningún rastro en el listado de
    /// que ya se intentó. <c>aprobada</c> se omite a propósito: ese desenlace ya se ve solo, el trámite
    /// pasa a <c>revocado</c>. Mapa id→estado; una instancia sin nada que mostrar se omite. Mismo
    /// patrón que <see cref="ListInstanceIdsConPrendaVigenteAsync"/>: una consulta por listado, sin
    /// filtro de tenant (los ids ya vienen acotados por el caller).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetRevocationBadgeStatusesAsync(
        IReadOnlyCollection<Guid> instanceIds, CancellationToken ct = default);

    /// <summary>
    /// Marca «Quipux» del listado: id→<see cref="Flit.Tramites.Domain.Tramites.Estados.QuipuxListadoEstado"/> de los trámites
    /// que van por Quipux (último envío, o <c>en_cola</c> si está <c>preparado</c> con canal activo). Los que no van por
    /// Quipux se omiten (equivale a <c>null</c>). Una consulta por página, sin N+1.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, Flit.Tramites.Domain.Tramites.Estados.QuipuxMarcaListado>> GetQuipuxEstadosAsync(
        IReadOnlyCollection<Guid> instanceIds, CancellationToken ct = default);

    /// <summary>
    /// Resuelve el nombre (razón social) de cada tenant indicado, para la columna "Compañía" del
    /// listado multi-tenant del SuperAdmin (#1). Devuelve un mapa id→nombre; ids sin tenant se omiten.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetTenantNamesAsync(
        IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);

    /// <summary>
    /// HU #14318 — nombre de cada organismo de tránsito indicado (<c>catalogs.transit_offices</c>), para
    /// mostrar el OT del canal en el detalle. Mapa id→nombre en una consulta; ids sin organismo se omiten.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetTransitOfficeNamesAsync(
        IReadOnlyCollection<Guid> transitOfficeIds, CancellationToken ct = default);

    /// <summary>
    /// HU #14469 — pago del portal (punto de atención) ligado al trámite; null si el trámite no tiene (web, histórico,
    /// otro origen). Lectura lean por trámite, sin cargar el grafo.
    /// </summary>
    Task<Flit.Tramites.Domain.Tramites.PersonaNatural.PagoPortalTramite?> GetPagoPortalAsync(
        Guid procedureInstanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #14469 — guarda el pago del portal ligado al trámite. Idempotente: el mismo trámite o el mismo cobro del portal
    /// no se vuelve a guardar. Devuelve true si insertó una fila nueva.
    /// </summary>
    Task<bool> RegistrarPagoPortalAsync(
        Guid procedureInstanceId, Guid tenantId, Flit.Tramites.Domain.Tramites.PersonaNatural.PagoPortalTramite pago, CancellationToken ct = default);

    /// <summary>
    /// HU #11056 — resuelve el nombre visible de cada usuario indicado, para la columna "Gestor" del
    /// listado (la persona que radica, <c>created_by_user_id</c>). Devuelve un mapa id→nombre en UNA
    /// consulta (<c>WHERE id IN …</c>): la columna no debe costar una petición por fila. Los ids sin
    /// usuario o con nombre vacío se omiten, y la columna cae al identificador de la fila.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetUserDisplayNamesAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>
    /// Bug #12526 — correo de cada usuario indicado, mismo criterio que
    /// <see cref="GetUserDisplayNamesAsync"/> (una sola consulta, ids sin correo se omiten). Para la
    /// columna "Correo" de la Línea de tiempo del trámite (quién ejecutó cada transición de estado).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetUserEmailsAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>
    /// Bug #12526 / HU #12184 — compañía (razón social) de cada usuario indicado, mismo criterio y misma
    /// resolución de tenant efectivo que ya usa <c>GetStatusHistoryPageAsync</c> internamente. Se expone
    /// como método público independiente para que otros consumidores (Línea de tiempo del trámite) la
    /// reutilicen sin duplicar la lógica de <c>home_tenant_id</c> + fallback de asignación de rol.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetUserCompaniasAsync(
        IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>
    /// Estado de la firma del BAÚL por persona (clave <see cref="Entities.BiometricRules.IdentidadKey"/>),
    /// para las columnas "Firmado" del listado: <c>true</c> = hay firma vigente hoy; <c>false</c> = hay
    /// firma pero ya no sirve (vencida o revocada); AUSENTE = esa persona no tiene ninguna firma.
    /// <para>
    /// Existe porque la columna necesita distinguir «firmada por baúl» de «baúl vencido», y la ruta de
    /// lote de la identidad biométrica (<see cref="ListVigenteApprovedIdentityKeysAsync"/>)
    /// deliberadamente no consulta el baúl para no caer en N+1. Aquí se resuelve en UNA consulta por los
    /// tenants del listado, que es lo que permite usarlo fila a fila.
    /// </para>
    /// <para>Bug #13194 (P4, D1): solo incluye tenants con el interruptor «Baúl de firmas activo»
    /// (<c>signature_vault_enabled</c>); con el baúl apagado la persona queda AUSENTE, como en el paso de
    /// identidad y el gate.</para>
    /// </summary>
    Task<IReadOnlyDictionary<string, bool>> ListFirmaBaulVigenciaKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, DateOnly hoy, CancellationToken ct = default);

    /// <summary>
    /// Copias activas de la firma de baúl del trámite, tomadas al radicar (<see cref="ProcedureInstance.FirmaBaulCopiadaAt"/>).
    /// Las entidades quedan RASTREADAS: el capturador las reemplaza si el trámite vuelve a borrador y se radica otra vez.
    /// Por defecto vacío (dobles de prueba que no ejercitan la copia).
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceFirmaBaulCopia>> ListFirmaBaulCopiasAsync(
        Guid procedureInstanceId, Guid tenantId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ProcedureInstanceFirmaBaulCopia>>([]);

    /// <summary>
    /// Copias activas de varios trámites en UNA consulta (listado, sin N+1), sin rastreo. Por defecto vacío.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<ProcedureInstanceFirmaBaulCopia>>> ListFirmaBaulCopiasPorInstanciasAsync(
        IReadOnlyCollection<Guid> procedureInstanceIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<ProcedureInstanceFirmaBaulCopia>>>(
            new Dictionary<Guid, IReadOnlyList<ProcedureInstanceFirmaBaulCopia>>());

    /// <summary>Encola copias nuevas; se persisten con el siguiente guardado de la unidad de trabajo. Por defecto no-op.</summary>
    Task AddFirmaBaulCopiasAsync(
        IReadOnlyCollection<ProcedureInstanceFirmaBaulCopia> copias, CancellationToken ct = default) =>
        Task.CompletedTask;

    /// <summary>Carga la instancia con sus validaciones biométricas (Slice 6).</summary>
    Task<ProcedureInstance?> GetByIdWithBiometricsAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Lista las validaciones biométricas del tenant a través de TODAS sus instancias no eliminadas,
    /// las más recientes primero, incluyendo la instancia padre (referencia/modalidad) para la vista
    /// transversal del submódulo "Validaciones de Identidad" (HU #10234). Solo lectura (AsNoTracking),
    /// acotada a <paramref name="limit"/> filas (cap de monitoreo, no exporta el histórico completo).
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListBiometricValidationsByTenantAsync(
        Guid tenantId,
        int skip,
        int take,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Cuenta las validaciones biométricas del tenant agrupadas por estado (KPIs del submódulo de
    /// Validaciones). Independiente del cap de filas de <see cref="ListBiometricValidationsByTenantAsync"/>
    /// para que los totales sean exactos. Si <paramref name="filter"/> tiene criterios activos, el conteo
    /// se aplica sobre el mismo conjunto filtrado (HU #10347).
    /// </summary>
    Task<IReadOnlyDictionary<string, int>> CountBiometricValidationsByEstadoAsync(
        Guid tenantId,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// HU #11270 — listado agrupado por persona (tenant + documento Trim+Upper): una fila por
    /// documento con la validación más reciente (<c>DISTINCT ON</c> / equivalente) y el contador
    /// del grupo. No altera el listado plano. Solo lectura.
    /// </summary>
    Task<(IReadOnlyList<ReadModels.BiometricPersonGroupProjection> Rows, int TotalPersons)>
        ListBiometricValidationsGroupedByPersonAsync(
            Guid tenantId,
            int skip,
            int take,
            BiometricPersonGroupFilter? filter,
            DateTimeOffset now,
            CancellationToken ct = default);

    /// <summary>
    /// Cuenta PERSONAS (tenant + documento Trim+Upper) agrupadas por el estado de su validación más
    /// reciente, sobre el mismo conjunto filtrado que
    /// <see cref="ListBiometricValidationsGroupedByPersonAsync"/>. Alimenta los KPIs de la grilla
    /// agrupada, que cuenta personas — no validaciones — para que los contadores cuadren con las filas
    /// que el gestor tiene delante. Solo lectura.
    /// </summary>
    Task<IReadOnlyDictionary<string, int>> CountBiometricPersonsByEstadoAsync(
        Guid tenantId,
        BiometricPersonGroupFilter? filter,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// HU #12706 — mismo listado plano que <see cref="ListBiometricValidationsByTenantAsync(Guid, int, int, BiometricValidationListFilter?, DateTimeOffset, CancellationToken)"/>
    /// acotado por <see cref="TenantScope"/> (<c>WhereTenantInScope</c>): todas las compañías solo con
    /// <c>TenantScope.All</c> (SuperAdmin sin acotar), un conjunto de lectura vacío ⇒ cero filas. La
    /// firma por <see cref="Guid"/> equivale a <c>TenantScope.Single</c>.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListBiometricValidationsByTenantAsync(
        TenantScope scope,
        int skip,
        int take,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>HU #12706 — KPIs por estado del listado plano, acotados por <see cref="TenantScope"/>.</summary>
    Task<IReadOnlyDictionary<string, int>> CountBiometricValidationsByEstadoAsync(
        TenantScope scope,
        BiometricValidationListFilter? filter,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// HU #12706 — listado agrupado por persona acotado por <see cref="TenantScope"/>. La persona es
    /// compañía + documento: la misma cédula en dos compañías son dos filas
    /// (<see cref="ReadModels.BiometricPersonGroupProjection.TenantId"/>).
    /// </summary>
    Task<(IReadOnlyList<ReadModels.BiometricPersonGroupProjection> Rows, int TotalPersons)>
        ListBiometricValidationsGroupedByPersonAsync(
            TenantScope scope,
            int skip,
            int take,
            BiometricPersonGroupFilter? filter,
            DateTimeOffset now,
            CancellationToken ct = default);

    /// <summary>HU #12706 — KPIs (personas por estado) de la grilla agrupada, acotados por <see cref="TenantScope"/>.</summary>
    Task<IReadOnlyDictionary<string, int>> CountBiometricPersonsByEstadoAsync(
        TenantScope scope,
        BiometricPersonGroupFilter? filter,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// HU #11270 — candidatos para calcular la peor alerta de las personas de una página:
    /// validaciones no terminales o creadas/actualizadas en los últimos <paramref name="alertWindowDays"/> días.
    /// Clave de documento ya normalizada (Trim+Upper). Solo lectura.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListBiometricValidationsForPersonAlertScanAsync(
        Guid tenantId,
        IReadOnlyCollection<(string DocumentTypeNorm, string DocumentNumberNorm)> documents,
        int alertWindowDays,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// HU #11272 — todas las validaciones de una persona (documento normalizado) en el tenant,
    /// más reciente primero, con tope/paginación. <paramref name="AnyNonTerminal"/> indica si existe
    /// alguna no terminal (para detener polling). Solo lectura.
    /// </summary>
    Task<(IReadOnlyList<ProcedureInstanceBiometricValidation> Rows, int Total, bool AnyNonTerminal)>
        ListBiometricValidationsByPersonAsync(
            Guid tenantId,
            string documentType,
            string documentNumber,
            int skip,
            int take,
            CancellationToken ct = default);

    /// <summary>
    /// Igual que <see cref="ListBiometricValidationsByPersonAsync"/> pero SOLO con las validaciones propias de mandatario
    /// de ese documento: el historial de la fila «Mandatario» del módulo Validaciones. Nunca se mezclan con las del
    /// trámite o la prevalidación (no se apalancan entre sí).
    /// </summary>
    Task<(IReadOnlyList<ProcedureInstanceBiometricValidation> Rows, int Total, bool AnyNonTerminal)>
        ListMandatarioValidationsByPersonAsync(
            Guid tenantId,
            string documentType,
            string documentNumber,
            int skip,
            int take,
            CancellationToken ct = default);

    /// <summary>
    /// HU #11765 (ADR-0050) — la validación MÁS RECIENTE de CADA persona (documento normalizado,
    /// ver <see cref="Identity.DocumentCanonicalNormalization"/>) del tenant, en UNA sola consulta
    /// (sin N+1). Reemplaza a <c>admin.admin_identity_validations</c> como fuente de la vigencia de
    /// identidad de los lectores admin de representantes legales y mandatarios (que proyectan
    /// listados largos). No filtra por actividad reciente: a diferencia de
    /// <see cref="ListBiometricValidationsForPersonAlertScanAsync"/>, aquí se necesita SIEMPRE la
    /// última fila —exista o no actividad— para poder clasificarla igual que la resolución de una
    /// sola persona (<c>IdentityVigenciaPorDocumentoResolver.ResolveAsync</c>). Solo devuelve UNA
    /// fila por persona (la más reciente); ausentes en <paramref name="documents"/> sin ninguna
    /// validación simplemente no aparecen en el resultado.
    /// </summary>
    /// <summary>
    /// HU #13246/#13247 (Feature #13245) — validaciones lanzadas PARA los mandatarios indicados (party_role
    /// <c>mandatario</c> + <c>mandate_signer_id</c>), de la más reciente a la más antigua. Es la ÚNICA lectura que
    /// alimenta la identidad del mandatario: no mira el documento ni el tenant, así que la aprobación de un comprador,
    /// un vendedor o una prevalidación con la misma cédula jamás aparece aquí. Solo lectura.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListMandatarioValidationsAsync(
        IReadOnlyCollection<Guid> mandateSignerIds,
        CancellationToken ct = default);

    /// <summary>
    /// HU #13246 — marca como <c>expirado</c> las validaciones EN VUELO del mandatario (la anterior deja de contar al
    /// lanzar una nueva: reenvío, cambio de documento, paso de baúl a biometría) y persiste. Devuelve cuántas cerró.
    /// </summary>
    Task<int> SupersedeMandatarioInFlightAsync(Guid mandateSignerId, DateTimeOffset now, CancellationToken ct = default);

    Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListLatestBiometricValidationsByPersonsAsync(
        Guid tenantId,
        IReadOnlyCollection<(string DocumentTypeNorm, string DocumentNumberNorm)> documents,
        CancellationToken ct = default);

    /// <summary>
    /// Bug #15279 — trámites (tipo, actores y validaciones) por id, en UNA carga, para decidir en lote qué identidades
    /// vencidas se pueden revalidar. El llamador pasa ids ya acotados por compañía.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstance>> ListByIdsConActoresYValidacionesAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    /// <summary>
    /// Carga la instancia con sus validaciones biométricas + actores (Slice M4 — simular biométrica:
    /// resuelve el actor de la parte para poblar nombre/documento/email de la validación aprobada).
    /// </summary>
    Task<ProcedureInstance?> GetByIdWithBiometricsAndActorsAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>Carga la instancia con sus firmas electrónicas (Slice 7).</summary>
    Task<ProcedureInstance?> GetByIdWithSignaturesAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Bug #13194 (punto 4) — trámites del tenant PENDIENTES DE FIRMA
    /// (<see cref="Tramites.Estados.TramiteFirmaPendiente.EntraEnLoteDeFirma"/>) donde la persona
    /// (<paramref name="tipoDoc"/> + <paramref name="documento"/>) es el SUJETO DE IDENTIDAD de una parte
    /// comprador/vendedor: el propio actor si es persona natural, o el representante legal embebido en
    /// <c>actor.metadata</c> si es persona jurídica (el NIT no se biometriza). Solo el tenant indicado:
    /// la identidad nunca se reutiliza entre tenants. Incluye el tipo y los actores; el resto del grafo
    /// lo recargan los handlers de firma/FUR. Orden determinista: <c>draft_finalized_at</c>, consecutivo.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstance>> ListPendientesDeFirmaPorSujetoAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct = default);

    /// <summary>
    /// Bug #13194 (punto 4) — ids de los trámites del tenant que ya tienen un evento de bitácora
    /// <paramref name="tipo"/> correlacionado con <paramref name="validationId"/> (<c>payload.validation_id</c>).
    /// Base de la idempotencia del lote de firma frente a re-entregas del mismo evento.
    /// </summary>
    Task<IReadOnlySet<Guid>> ListInstanceIdsConEventoDeValidacionAsync(
        Guid tenantId, string tipo, Guid validationId, CancellationToken ct = default);

    /// <summary>
    /// Carga la instancia con TODO el grafo necesario para generar el FUR (Slice 7): actores,
    /// field values, adjuntos, comercial, biométricas y firmas.
    /// </summary>
    Task<ProcedureInstance?> GetByIdWithFurGraphAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Busca la validación de identidad APROBADA y VIGENTE más reciente de una persona
    /// (<paramref name="tipoDoc"/> + <paramref name="documento"/>) en CUALQUIER trámite no eliminado del
    /// tenant, para reutilizarla (HU #10350 — reuso de identidad vigente). Vigente = aprobada con
    /// <c>validado_at</c> dentro de los <see cref="Entities.BiometricRules.VigenciaDias"/> días (regla por
    /// fecha de <see cref="Entities.BiometricRules.EsAprobadaVigente"/>, aplicada en memoria sobre los
    /// candidatos). Devuelve null si la persona no tiene ninguna validación vigente. Solo lectura.
    /// </summary>
    Task<ProcedureInstanceBiometricValidation?> FindVigenteApprovedByDocumentAsync(
        Guid tenantId, string tipoDoc, string documento, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// HU #11265 — validaciones EN VUELO (<c>pendiente_envio</c> / <c>enviado</c> / <c>en_proceso</c>)
    /// del documento en el tenant (standalone o ligadas a instancias no eliminadas). Igualdad exacta de
    /// tipo/número como <see cref="FindVigenteApprovedByDocumentAsync"/> (no cambia el gate, AC5).
    /// Solo lectura; lista acotada (máx. 20) ordenada por actividad reciente.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListInFlightByDocumentAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct = default);

    /// <summary>
    /// Bug #13885 — TODAS las validaciones en vuelo que impedirían guardar una nueva para este documento en el tenant:
    /// el mismo predicado que el índice único <c>uq_biometric_validations_inflight_doc_norm</c> (sin mandatario, tipo y
    /// número con <c>Trim</c>+<c>Upper</c>), incluidas las de trámites anulados, revocados o borrados. Rastreadas y con
    /// <see cref="ProcedureInstanceBiometricValidation.ProcedureInstance"/> cargado.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceBiometricValidation>> ListInFlightBlockersByDocumentAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct = default);

    /// <summary>
    /// Claves (<see cref="Entities.BiometricRules.IdentidadKey"/>) de todas las identidades APROBADAS y VIGENTES
    /// de los tenants indicados, en UNA consulta. Para el listado de trámites: resuelve la identidad por PERSONA
    /// sin N+1 (HU #10350 — referenciar la identidad vigente, no clonar por trámite). Set vacío si no hay ninguna.
    /// </summary>
    Task<IReadOnlySet<string>> ListVigenteApprovedIdentityKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// HU #13824 — identidad aprobada que un Super Admin VENCIÓ a mano pero que los trámites ya fuera de borrador siguen
    /// honrando (<see cref="Entities.BiometricRules.EsAprobadaVigenteParaTramite"/>): la más reciente de la persona
    /// (<paramref name="tipoDoc"/> + <paramref name="documento"/>) cuyo fin de vigencia previo aún no llega. Para el
    /// FUR, el certificado y el gate de un trámite que NO está en borrador. Solo lectura.
    /// </summary>
    /// <param name="salidaDeBorradorAt">
    /// Salida de borrador del trámite (<see cref="GetSalidaDeBorradorAtAsync"/>); solo cuentan las identidades vencidas a
    /// mano que estaban aprobadas al salir y aún no vencidas (<see cref="Entities.BiometricRules.ConservaFirmaTrasVencimientoManual(string?, DateTimeOffset?, DateTimeOffset?, DateTimeOffset?)"/>).
    /// Nulo = sin historial (legado): comportamiento previo.
    /// </param>
    Task<ProcedureInstanceBiometricValidation?> FindProtegidaPorVencimientoManualAsync(
        Guid tenantId, string tipoDoc, string documento, DateTimeOffset now,
        DateTimeOffset? salidaDeBorradorAt, CancellationToken ct = default);

    /// <summary>
    /// Momento en que el trámite salió de borrador por primera vez (primera fila de
    /// <c>procedure_instance_status_history</c> con <c>from_status = 'borrador'</c>), o <c>null</c> si no hay fila
    /// (legado o migrados). Un trámite no vuelve a borrador, así que es único.
    /// </summary>
    Task<DateTimeOffset?> GetSalidaDeBorradorAtAsync(Guid instanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// <see cref="GetSalidaDeBorradorAtAsync"/> en lote (UNA consulta, sin N+1) para el listado. Filtra por
    /// <paramref name="tenantIds"/> (la vista de red es multi-tenant) además de por id. Las instancias sin fila de salida no
    /// aparecen en el diccionario.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ListSalidasDeBorradorAsync(
        IReadOnlyCollection<Guid> tenantIds, IReadOnlyCollection<Guid> instanceIds, CancellationToken ct = default);

    /// <summary>
    /// HU #13824 — claves (<see cref="Entities.BiometricRules.IdentidadKey"/>) de las identidades vencidas a mano que los
    /// trámites ya fuera de borrador siguen honrando, en UNA consulta (listado de trámites, sin N+1). Set vacío si no hay.
    /// </summary>
    /// <remarks>
    /// El valor son TODAS las identidades vencidas a mano de esa llave (aprobación y vencimiento): un trámite conserva la
    /// firma si CUALQUIERA estaba aprobada y sin vencer cuando salió de borrador
    /// (<see cref="Entities.BiometricRules.ConservaFirmaTrasVencimientoManual(string?, DateTimeOffset?, IReadOnlyList{Entities.IdentidadVencidaManual}?)"/>).
    /// </remarks>
    Task<IReadOnlyDictionary<string, IReadOnlyList<Entities.IdentidadVencidaManual>>> ListProtegidasPorVencimientoManualKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Identidades aprobadas ya vencidas POR TIEMPO (no a mano) de las personas pedidas, por
    /// <see cref="Entities.BiometricRules.IdentidadKey"/> y marcadas <c>PorTiempo</c>. Las honran los trámites que salieron
    /// de borrador mientras seguían vigentes (<see cref="Entities.BiometricRules.ConservaFirmaTrasVencimientoNatural"/>).
    /// <paramref name="numerosDocumento"/> acota la consulta a las personas de los trámites que se están evaluando.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<Entities.IdentidadVencidaManual>>> ListVencidasPorTiempoKeysAsync(
        IReadOnlyCollection<Guid> tenantIds, IReadOnlyCollection<string> numerosDocumento, DateTimeOffset now,
        CancellationToken ct);

    /// <summary>Primera vez que el trámite quedó aprobado según el historial; <c>null</c> si nunca (o no hay historial).</summary>
    Task<DateTimeOffset?> GetAprobacionAtAsync(Guid instanceId, Guid tenantId, CancellationToken ct);

    /// <summary>Versión en lote de <see cref="GetAprobacionAtAsync"/> para los listados (sin N+1).</summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ListAprobacionesAsync(
        IReadOnlyCollection<Guid> tenantIds, IReadOnlyCollection<Guid> instanceIds, CancellationToken ct);

    /// <summary>
    /// Identidad de la persona con la que se aprobó el trámite (<see cref="Entities.BiometricRules.ConservaFirmaDeAprobado"/>),
    /// la más reciente si hay varias; <c>null</c> si ninguna cumple. La migrada de V1 no se referencia.
    /// </summary>
    Task<Entities.ProcedureInstanceBiometricValidation?> FindFirmaDeAprobadoAsync(
        Guid tenantId, string tipoDoc, string documento, DateTimeOffset now, DateTimeOffset? salidaDeBorradorAt,
        DateTimeOffset aprobadoAt, CancellationToken ct);

    /// <summary>
    /// HU #13824 — trámites EN BORRADOR del tenant (no eliminados) que tienen un actor con ese documento (el propio o el
    /// de su representante legal), con actores y validaciones cargados. Ordenados del más reciente al más antiguo
    /// (<c>updated_at</c> o, si no hay, <c>created_at</c>). La coincidencia exacta con el sujeto de identidad se resuelve
    /// en la capa de aplicación. Solo lectura.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstance>> ListBorradoresConActorDocumentoAsync(
        Guid tenantId, string tipoDoc, string documento, CancellationToken ct = default);

    /// <summary>
    /// Feature #11066 / HU #11069 — trámites del tenant asociados a la misma identidad
    /// (<paramref name="documents"/> = pares tipo+número): por validación biométrica de la instancia
    /// y/o por actores con ese documento. Mapa por <see cref="Entities.BiometricRules.IdentidadKey"/>.
    /// Solo lectura.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<LinkedProcedureSummary>>> ListLinkedProceduresByIdentityDocumentsAsync(
        Guid tenantId,
        IReadOnlyCollection<(string DocumentType, string DocumentNumber)> documents,
        CancellationToken ct = default);

    /// <summary>
    /// Resuelve una validación biométrica por el hash SHA-256 de su token (acceso PÚBLICO vía
    /// magic-link, sin tenant). Devuelve null si no existe — el caller NO debe filtrar existencia.
    /// </summary>
    Task<ProcedureInstanceBiometricValidation?> GetBiometricByTokenHashAsync(string tokenHash, CancellationToken ct = default);

    /// <summary>
    /// Resuelve una validación biométrica por su id (acceso PÚBLICO vía webhook de Kyverum, sin tenant).
    /// La correlación del webhook se hace por este id porque viaja incrustado en la <c>webhookUrl</c>
    /// registrada (el cuerpo del webhook no lo repite). Devuelve null si no existe — el caller NO debe
    /// filtrar existencia (HU #10233, AC2/AC3).
    /// </summary>
    Task<ProcedureInstanceBiometricValidation?> GetBiometricByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// HU #10943 (CF-03) — resuelve una validación biométrica por id, aislada por tenant y TRACKEADA
    /// (para editar/reenviar), incluyendo su <see cref="Person"/> (necesaria para
    /// <c>IniciarPrevalidacionHandler.ResolveSubject</c>). Devuelve null si no existe o no pertenece al
    /// tenant. Aplica tanto a validaciones standalone como ligadas a trámite (el handler decide
    /// editabilidad con <c>ProcedureInstanceId</c>/<c>PersonId</c>).
    /// </summary>
    Task<ProcedureInstanceBiometricValidation?> GetBiometricByIdWithPersonAsync(
        Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #14044 (Épica #14021) — la validación MÁS RECIENTE del portal de Persona Natural para (solicitud, rol, documento),
    /// en cualquier estado, aislada por tenant y TRACKEADA. Solo mira lo de ESA solicitud: una validación de otra solicitud
    /// de la misma cédula nunca se devuelve (decisión del PO: no se reutiliza entre trámites).
    /// </summary>
    Task<ProcedureInstanceBiometricValidation?> FindPortalValidationAsync(
        Guid tenantId, string solicitudRef, string parte, string documentNumber, CancellationToken ct = default);

    /// <summary>
    /// HU #14044 — una validación del portal por id (solo las que tienen <c>portal_solicitud_ref</c>), aislada por tenant y
    /// TRACKEADA (para reenviar). Null si no existe, es de otro tenant o no es del portal.
    /// </summary>
    Task<ProcedureInstanceBiometricValidation?> GetPortalValidationByIdAsync(
        Guid tenantId, Guid validationId, CancellationToken ct = default);

    /// <summary>
    /// Cuenta un intento rechazado de Kyverum de forma ATÓMICA e idempotente: en un ÚNICO <c>UPDATE</c>
    /// incrementa <c>attempts</c>, sella <c>last_attempt_at</c> con la clave del intento y REINICIA
    /// <c>reconcile_poll_count</c>, con la guarda <c>status = en_proceso AND last_attempt_at &lt;&gt; @key</c>.
    /// Dos entregas paralelas del MISMO webhook (misma clave) cuentan una sola vez: Postgres bloquea la fila
    /// y la segunda ya no cumple la guarda. Devuelve <c>true</c> si contó (intento nuevo, aún en proceso);
    /// <c>false</c> si fue un redelivery del mismo intento o la validación ya no está en proceso.
    /// </summary>
    Task<bool> TryCountKyverumAttemptAsync(
        Guid validationId, string attemptKey, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// HU #13290 — persiste de forma ATÓMICA la captura manual ya aplicada en memoria con
    /// <c>RegistrarCapturaManual</c> (rutas, hash de firma y estado) con un <c>UPDATE</c> guardado por
    /// <c>provider = 'manual'</c> y <c>status = 'manual_activo'</c> (o <c>'rechazado'</c> con motivo, HU #13299): dos envíos concurrentes con el mismo token no pueden ganar
    /// ambos (el segundo afecta 0 filas y no pisa las rutas del primero). Devuelve <c>false</c> si otro envío ya consumió el
    /// enlace; la entidad queda sin cambios pendientes en el change tracker (el UPDATE ya escribió sus valores).
    /// </summary>
    /// <summary>
    /// Bug #15224 — la validación manual ABIERTA (con enlace vivo o por revisar) de una persona en el tenant: en captura,
    /// pendiente de revisión o rechazada con motivo (conserva enlace). <c>null</c> si no hay. No cuenta las de trámites
    /// anulados, revocados o borrados. Mientras exista, no se crea ni se activa otro enlace para esa persona.
    /// </summary>
    Task<Entities.ProcedureInstanceBiometricValidation?> FindFlujoManualAbiertoAsync(
        Guid tenantId, string tipoDoc, string documento, Guid? mandateSignerId, Guid? exceptoValidationId,
        CancellationToken ct = default) =>
        Task.FromResult<Entities.ProcedureInstanceBiometricValidation?>(null);

    Task<bool> TryPersistManualCaptureAsync(ProcedureInstanceBiometricValidation validation, CancellationToken ct = default);

    /// <summary>
    /// Bug #15020 — vuelve a dejar PENDIENTE (<c>published_at = NULL</c>, <c>attempts = 0</c>) el evento <c>completed</c> que la
    /// outbox ya tiene para la validación, para que el procesador lo despache otra vez (captura de firma, carta y encadenamiento
    /// del FUR). <c>UPDATE</c> directo, dentro de la transacción ambiente si la hay. Devuelve <c>false</c> si no hay evento
    /// <c>completed</c> para esa validación (el caso de uso publica uno nuevo).
    /// </summary>
    Task<bool> RequeueCompletedIdentityEventAsync(Guid validationId, DateTimeOffset now, CancellationToken ct = default) =>
        Task.FromResult(false);

    /// <summary>
    /// Recarga desde la BD los valores de una validación ya rastreada (tras un <c>UPDATE</c> atómico que no
    /// pasó por el change tracker), para que el caller vea el conteo actualizado antes de terminalizar/enriquecer.
    /// </summary>
    Task ReloadBiometricAsync(ProcedureInstanceBiometricValidation validation, CancellationToken ct = default);

    /// <summary>
    /// Bitácora del ciclo de validación de identidad (envío/webhook/descifrado/reconciliación/errores) de una
    /// validación, ordenada por <c>occurred_at</c>. Solo lectura (AsNoTracking).
    /// </summary>
    Task<IReadOnlyList<IdentityValidationAuditEvent>> ListIdentityAuditByValidationAsync(
        Guid validationId, CancellationToken ct = default);

    /// <summary>Carga la instancia con sus participantes del portal (Slice 7 Part B, vista del gestor).</summary>
    Task<ProcedureInstance?> GetByIdWithParticipantsAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Resuelve un participante del portal por el hash SHA-256 de su token (acceso PÚBLICO vía
    /// magic-link, sin tenant). Carga la instancia con el grafo necesario para agregar el estado de
    /// los pasos del rol (biométricas, firmas, adjuntos). Devuelve null si no existe — el caller NO
    /// debe filtrar existencia (not_found genérico, sin enumeración de PII).
    /// </summary>
    Task<ProcedureInstanceParticipant?> GetParticipantByTokenHashAsync(string tokenHash, CancellationToken ct = default);

    /// <summary>Encola un evento de bitácora (append-only) para persistir en el próximo SaveChanges.</summary>
    Task AddEventAsync(ProcedureInstanceEvent evt, CancellationToken ct = default);

    /// <summary>
    /// Épica #14777 — id del ticket de soporte (work item) de cada solicitud de ayuda de la captura manual, por id de la cabecera.
    /// Solo aparecen las que ya tienen ticket: el despacho lo crea en segundo plano, después del evento de tracking. Solo lectura.
    /// Por defecto no hay ninguno (implementaciones que no persisten la solicitud).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, int>> GetIdentityHelpTicketIdsAsync(
        IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, int>>(new Dictionary<Guid, int>());

    /// <summary>
    /// Bug #14795 — libera la reserva de placa del inventario del OT (<c>plate_range_details</c>) que
    /// tiene este trámite: si la fila está <c>preasignada</c> a él, vuelve a <c>disponible</c> y se
    /// desvincula (mismo efecto que rechazar). No guarda: queda en el contexto para el próximo
    /// <see cref="SaveChangesWithConcurrencyGuardAsync"/>, de modo que va en la misma unidad de trabajo
    /// que el cambio de estado. Devuelve <c>true</c> si había una reserva que liberar.
    /// <para>Solo libera filas <c>preasignada</c>: Anular no aplica a un trámite Aprobado, así que la
    /// placa <c>utilizada</c> nunca llega aquí; esa la libera Revocar.</para>
    /// </summary>
    Task<bool> ReleasePlateReservationAsync(Guid procedureInstanceId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// HU #14494 — <c>CreatedAt</c> del último evento <c>cambio_estado</c> del trámite, o <c>null</c> si no hay historial.
    /// </summary>
    Task<DateTimeOffset?> GetUltimoCambioEstadoCreatedAtAsync(
        Guid procedureInstanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Documentos que se consultaron REALMENTE en el RUNT dentro de este trámite, en la forma
    /// <c>TIPO|NUMERO</c> de <see cref="Tramites.Services.RuntPersonaConsultada.Key"/>. Lo usa el gate
    /// de actores para exigir la consulta en vez de darla por hecha con el documento digitado. Incluye
    /// las confirmaciones manuales de personas sin datos.
    /// </summary>
    Task<IReadOnlySet<string>> ListRuntConsultedDocumentKeysAsync(
        Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Documentos cuya ÚLTIMA respuesta del RUNT en este trámite fue «sin datos» (misma clave
    /// <c>TIPO|NUMERO</c>). Es la condición para aceptar la confirmación manual.
    /// </summary>
    Task<IReadOnlySet<string>> ListRuntNoDataDocumentKeysAsync(
        Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Payloads de las confirmaciones manuales de persona del trámite (nombres y apellidos digitados),
    /// de la más reciente a la más antigua. Lo usa el FUR como desglose del nombre (Bug #15211).
    /// </summary>
    Task<IReadOnlyList<string>> ListRuntManualConfirmationPayloadsAsync(
        Guid id, Guid tenantId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>Último snapshot de preflight de la instancia (por created_at desc), o null.</summary>
    Task<ProcedureInstancePreflightSnapshot?> GetLatestPreflightAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>Encola un nuevo snapshot de preflight para persistir en el próximo SaveChanges.</summary>
    Task AddPreflightSnapshotAsync(ProcedureInstancePreflightSnapshot snapshot, CancellationToken ct = default);

    Task<int> CountByTenantAndYearAsync(Guid tenantId, int year, CancellationToken ct = default);

    /// <summary>
    /// Inserta la instancia. El <c>ReferenceNumber</c> NO se calcula aquí: desde la HU #12151 lo
    /// asigna el <c>DEFAULT</c> de la columna, un consecutivo GLOBAL servido por la secuencia
    /// <c>tramites.procedure_instance_reference_seq</c>. Al ser atómico no hay colisión que
    /// reintentar. Si una FK no existe (tenant/usuario/tipo) devuelve
    /// <c>ReferencedEntityMissing</c> (→ 422).
    /// </summary>
    Task<AddProcedureInstanceOutcome> AddWithUniqueReferenceAsync(ProcedureInstance instance, CancellationToken ct = default);

    /// <summary>
    /// Igual que <see cref="AddWithUniqueReferenceAsync"/>, pero solo inserta si ningún otro trámite EN PROCESO de la
    /// compañía tiene el mismo vehículo. La comprobación y el INSERT van en una transacción con un candado por
    /// vehículo: de dos altas simultáneas, una crea y la otra recibe el id de la que ganó.
    /// </summary>
    Task<(AddProcedureInstanceOutcome Outcome, Guid? DuplicateId)> AddIfVehicleFreeAsync(
        ProcedureInstance instance, VehiculoLlave llave, CancellationToken ct = default);

    /// <summary>
    /// Guarda los cambios pendientes solo si el vehículo está libre (mismo candado que
    /// <see cref="AddIfVehicleFreeAsync"/>). Devuelve el id del trámite que lo ocupa, sin guardar nada, o <c>null</c>.
    /// </summary>
    Task<Guid?> SaveChangesIfVehicleFreeAsync(
        Guid tenantId, VehiculoLlave llave, Guid instanceId, CancellationToken ct = default);

    /// <summary>
    /// Resuelve el <c>FormField.Id</c> de un <paramref name="fieldKey"/> dentro del grafo
    /// steps→sections→fields del <paramref name="procedureTypeId"/>. Null si no existe.
    /// </summary>
    Task<Guid?> GetFormFieldIdByKeyAsync(Guid procedureTypeId, string fieldKey, CancellationToken ct = default);

    Task AddAsync(ProcedureInstance instance, CancellationToken ct = default);

    /// <summary>
    /// Marca explícitamente una entidad NUEVA como <c>Added</c> en el contexto para forzar un
    /// INSERT. Necesario para hijos creados vía colección de navegación cuya PK está mapeada como
    /// store-generated (<c>DEFAULT uuidv7()</c>) pero se asigna en código (<c>Id = Guid.NewGuid()</c>):
    /// EF infiere estado a partir de la PK store-generated y, al verla con valor no-default, asume
    /// que la fila ya existe → la marca <c>Modified</c> → emite UPDATE de 0 filas → DbUpdateConcurrencyException.
    /// <c>Add</c> deja el estado en <c>Added</c> → EF emite INSERT con ese Id.
    /// </summary>
    void Add<TEntity>(TEntity entity) where TEntity : class;

    Task UpdateAsync(ProcedureInstance instance, CancellationToken ct = default);
    void RemoveAttachment(ProcedureInstanceAttachment attachment);

    /// <summary>
    /// HU #15252 — versiones anteriores del trámite (almacén reservado y las que siguen como históricas en la tabla de
    /// adjuntos) y los nombres de los documentos que no lo son.
    /// </summary>
    Task<VersionesAnterioresDelTramite> GetVersionesAnterioresAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #15249 — adjuntos del trámite que una solicitud de revocatoria referencia como soporte o decisión (FK
    /// <c>ON DELETE RESTRICT</c>, DDL 115): no pueden salir de la tabla de adjuntos.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListAttachmentIdsReferencedByRevocationAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #15249 — <c>true</c> si el guardado falló porque otro cambió lo mismo a la vez (concurrencia optimista, PK o FK):
    /// la transacción se revirtió completa.
    /// </summary>
    bool IsConcurrentWriteConflict(Exception ex);

    /// <summary>
    /// HU #12776 — MARCA para borrar UNA llave de <c>field_values</c> escrita por el OCR (origen
    /// <c>ocr</c>); el borrado se confirma con el <c>SaveChangesAsync</c> del caso de uso, en la misma
    /// transacción que el resto de sus cambios. Existe para que la fecha de expedición del certificado
    /// de Cámara de Comercio no sobreviva al documento del que salió. Solo toca valores de origen OCR:
    /// un valor digitado o de consulta nunca se borra por esta vía. Devuelve cuántas filas marcó.
    /// </summary>
    Task<int> RemoveOcrFieldValueAsync(
        Guid instanceId, Guid tenantId, string fieldKey, CancellationToken ct = default);

    /// <summary>
    /// <c>true</c> si existe un usuario con ese id en <c>identity.users</c>. Usado como guarda FK
    /// antes de sellar <c>changed_by</c> en <c>status_history</c> (HU #10431): si el sujeto no existe
    /// (proceso automático o <c>sub</c> inválido), el llamador resuelve <c>changed_by</c> a null.
    /// </summary>
    Task<bool> UserExistsAsync(Guid userId, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Bug #15233 — guardado aparte, releyendo la fila (triggers suben <c>row_version</c>); solo borrador.</summary>
    Task GuardarOrganismoDeBorradorAsync(
        ProcedureInstance instance, Guid? transitOfficeId, CancellationToken ct = default)
    {
        instance.TransitOfficeId = transitOfficeId;
        return SaveChangesAsync(ct);
    }

    /// <summary>
    /// Olvida TODO lo rastreado por el contexto (HU #11029). Necesario cuando un flujo encadena varios
    /// handlers que guardan sobre la misma instancia: los adjuntos borrados por el handler anterior
    /// quedan como referencias muertas en las colecciones de navegación ya cargadas, y volver a
    /// borrarlos o leerlos revienta con un error de concurrencia («se esperaba afectar 1 fila, se
    /// afectaron 0») o intenta abrir del almacenamiento un archivo que ya no existe.
    /// </summary>
    void ResetTracking();

    /// <summary>
    /// Persiste la unidad de trabajo protegiendo la concurrencia optimista de
    /// <c>procedure_instances.row_version</c> (RNF01, N 03): si otro proceso transicionó la
    /// instancia entre la carga y el commit, devuelve <c>false</c> SIN efectos parciales
    /// (la capa Application no referencia EF, por eso el mapeo de
    /// <c>DbUpdateConcurrencyException</c> vive en el repositorio). <c>true</c> = commit OK.
    /// </summary>
    Task<bool> SaveChangesWithConcurrencyGuardAsync(CancellationToken ct = default);

    /// <summary>
    /// <see cref="SaveChangesWithConcurrencyGuardAsync"/> con el candado por vehículo de
    /// <see cref="AddIfVehicleFreeAsync"/>: <c>Ocupado</c> es el trámite que tiene el vehículo y <c>Conflicto</c> indica que
    /// otro proceso cambió la instancia. En ambos casos no se guarda nada. Con <paramref name="cuentanBorradores"/> en
    /// <c>false</c> un borrador no ocupa el vehículo.
    /// </summary>
    Task<(Guid? Ocupado, bool Conflicto)> SaveChangesWithConcurrencyGuardIfVehicleFreeAsync(
        Guid tenantId, VehiculoLlave llave, Guid instanceId, bool cuentanBorradores, CancellationToken ct = default);

    /// <summary>
    /// HU #12797 (Épica #12760) — ¿<paramref name="ex"/> es un conflicto de concurrencia optimista del
    /// guardado (otro proceso cambió o borró las filas entre la carga y el commit)? La capa Application
    /// no referencia EF: el mapeo de <c>DbUpdateConcurrencyException</c> vive en el repositorio. Por
    /// defecto <c>false</c> (dobles de prueba y composiciones sin EF).
    /// </summary>
    bool IsConcurrencyConflict(Exception ex) => false;

    /// <summary>
    /// HU #13265 — ¿<paramref name="ex"/> es el rechazo del motor «gana quien carga primero» (23505 con
    /// <c>ck_attachments_flito_gana_primero</c>, DDL 131)? Pasa solo si FLITO y el gestor/portal cargan el mismo tipo a la vez.
    /// Por defecto <c>false</c> (dobles de prueba).
    /// </summary>
    bool IsFlitoFirstWinsConflict(Exception ex) => false;

    /// <summary>
    /// HU #12797 (Épica #12760) — difiere <paramref name="alConfirmar"/> hasta que la transacción AMBIENTE
    /// (abierta por quien envuelve el caso de uso, p. ej. el scope de tenant de la consola OT) confirme de
    /// verdad, y <paramref name="alRevertir"/> hasta que se revierta. Devuelve <c>false</c> si no hay una
    /// transacción ambiente gestionada: entonces el guardado que acaba de hacer el llamador YA confirmó y
    /// debe ejecutar la acción él mismo. Por defecto <c>false</c> (sin transacción ambiente).
    /// </summary>
    bool TryDeferUntilTransactionEnds(Action alConfirmar, Action? alRevertir = null) => false;

    /// <summary>
    /// Página del historial de transiciones de estado de la instancia (HU-2 N03, RF05), ordenada
    /// por <c>changed_at</c> DESC, con el nombre del usuario resuelto contra <c>identity.users</c>
    /// (null si el usuario no existe). Devuelve <c>null</c> si la instancia no existe o no
    /// pertenece al tenant (→ 404); si existe pero no tiene historial, página vacía con Total 0.
    /// </summary>
    Task<(IReadOnlyList<ProcedureInstanceStatusHistoryEntry> Items, int Total)?> GetStatusHistoryPageAsync(
        Guid id, Guid tenantId, int skip, int take, CancellationToken ct = default);

    /// <summary>
    /// HU #14173 — eventos <c>dato_modificado</c> de la instancia (campo a campo), ordenados por
    /// <c>created_at</c> DESC (más reciente primero), con nombre y compañía del actor resueltos igual
    /// que <see cref="GetStatusHistoryPageAsync"/>. Incluye filas escritas en borrador: no filtra por
    /// estado. Devuelve <c>null</c> si la instancia no existe o no pertenece al tenant (mismo criterio
    /// que <see cref="GetStatusHistoryPageAsync"/>: TenantId + DeletedAt == null). Si existe pero no
    /// hay eventos, devuelve página vacía con Total 0. El tiempo se conserva en UTC.
    /// </summary>
    Task<(IReadOnlyList<ProcedureInstanceModificacionEntry> Items, int Total)?> GetModificacionesPageAsync(
        Guid id, Guid tenantId, int skip, int take, CancellationToken ct = default);

    /// <summary>
    /// HU #11470 — despachos de correo de cambio de estado del trámite.
    /// <c>null</c> si la instancia no existe en el tenant; lista vacía si no hay avisos.
    /// </summary>
    Task<IReadOnlyList<ProcedureStateChangeEmailDispatch>?> ListEmailDispatchesAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Resuelve el <c>DisplayName</c> de un usuario contra <c>identity.users</c> (operador que radica
    /// una generación de impronta desde el trámite). Null si el usuario no existe.
    /// </summary>
    Task<string?> GetUserDisplayNameAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// HU #10872 (AC1) — field values ACTUALES de la instancia, proyección lean (sin el resto del
    /// grafo del wizard). Lo usan los callers que transicionan a <c>subsanacion</c> pero no cargan
    /// <c>GetByIdWithWizardGraphAsync</c> (p. ej. <c>ConsultarEstadoQuipuxHandler</c>) para capturar el
    /// snapshot baseline (<see cref="Tramites.Services.FieldValueSnapshot.Capture"/>) del diff que la
    /// re-radicación computará. Lista vacía si la instancia no existe o no tiene field values.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceFieldValue>> GetFieldValuesAsync(
        Guid instanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #10872 (AC1) — <c>metadata</c> (jsonb, deserializable con
    /// <c>SubsanacionObservation.FromJson</c>) del registro MÁS RECIENTE de historial con
    /// snapshot de field values (activación de subsanación, observación OT, o legado
    /// <c>to_status = 'subsanacion'</c>): baseline del DIFF al re-radicar
    /// (<c>rechazado → entregado</c>). <c>null</c> si no hay baseline (fail-safe del caller:
    /// re-evalúa todos los gates).
    /// </summary>
    Task<string?> GetLatestSubsanacionMetadataAsync(Guid instanceId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #10955 (AC2/AC3/AC5) — actor MÁS RECIENTE (por <c>CreatedAt</c>) de esa persona
    /// (<paramref name="documentType"/> + <paramref name="documentNumber"/>) en CUALQUIER trámite NO
    /// eliminado del tenant, para precargar sus datos de CONTACTO (ciudad, email, dirección, teléfono)
    /// en el paso de actores. Aislamiento por tenant explícito en el <c>WHERE</c> (AC5), como el resto
    /// del repositorio. Devuelve <c>null</c> si la persona nunca ha sido actor de un trámite del
    /// tenant — el caller responde 200 con los campos vacíos, NUNCA 404 (AC3). Solo lectura
    /// (AsNoTracking).
    /// </summary>
    Task<ProcedureInstanceActor?> FindLatestActorContactAsync(
        Guid tenantId, string documentType, string documentNumber, CancellationToken ct = default);

    /// <summary>
    /// Listado FILTRADO y ORDENADO server-side (a diferencia de <see cref="ListWithSummaryGraphAsync"/>,
    /// que trae el TOP-N más reciente sin filtros ni paginación real): el <c>WHERE</c>/<c>ORDER BY</c> se
    /// resuelve en SQL sobre columnas propias o denormalizadas (VIN/placa/vendedor/comprador — migración
    /// TramitesCamposBusqueda), NUNCA en memoria. Carga el mismo grafo que
    /// <see cref="ListWithSummaryGraphAsync"/> (necesario para <c>ListProcedureInstancesHandler.ToSummary</c>)
    /// solo para las filas de la página pedida. <paramref name="tenantId"/> <c>null</c> = TODOS los
    /// tenants (superadmin, #1). Devuelve también el TOTAL de filas que matchean el filtro (sin
    /// paginar), para que el caller arme la paginación.
    /// </summary>
    Task<(IReadOnlyList<ProcedureInstance> Items, int Total)> ListWithSummaryGraphFilteredAsync(
        Guid? tenantId,
        int skip,
        int take,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        CancellationToken ct = default);

    /// <summary>
    /// HU #12358 (Feature #12257) — listado consolidado de la red: idéntico a
    /// <see cref="ListWithSummaryGraphFilteredAsync(Guid?, int, int, ProcedureInstanceListFilter, ProcedureInstanceSortBy, SortDirection, CancellationToken)"/>
    /// (mismos filtros, orden y grafo) pero el alcance se aplica con <see cref="TenantScope"/> vía
    /// <c>WhereTenantInScope</c>: {padre} ∪ hijos para una cabeza, un conjunto de lectura vacío ⇒
    /// cero filas. Sobrecarga NUEVA; la firma <c>Guid?</c> existente (null = TODOS) no se toca.
    /// </summary>
    Task<(IReadOnlyList<ProcedureInstance> Items, int Total)> ListWithSummaryGraphFilteredAsync(
        TenantScope scope,
        int skip,
        int take,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        CancellationToken ct = default);

    /// <summary>
    /// Conteo por ESTADO del ciclo de vida, aplicando <paramref name="filter"/> sobre TODO el universo
    /// (no sobre una página): un <c>GROUP BY status</c> en SQL, sin cargar entidades ni el grafo.
    /// <para>
    /// Existe porque la tira de KPIs del listado necesita el conteo del universo completo mientras la
    /// tabla trae solo una página. Calcularlo en el cliente sobre las filas ya traídas daba números que
    /// solo eran ciertos si el tenant cabía entero en la ventana; a partir de ahí la tarjeta decía "69
    /// borradores" cuando el tenant tenía muchos más.
    /// </para>
    /// <para>
    /// Quien pide los conteos debe pasar el filtro SIN <see cref="ProcedureInstanceListFilter.Estados"/>:
    /// las tarjetas muestran cuántos hay de cada estado bajo el resto de criterios, y acotarlas al estado
    /// ya elegido dejaría las otras seis en cero.
    /// </para>
    /// </summary>
    Task<IReadOnlyDictionary<string, int>> CountByStatusFilteredAsync(
        Guid? tenantId,
        ProcedureInstanceListFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// HU #12358 (Feature #12257) — conteo por estado del universo consolidado de la red, acotado por
    /// <see cref="TenantScope"/> (<c>WhereTenantInScope</c>). Sobrecarga NUEVA; la firma <c>Guid?</c>
    /// existente no cambia.
    /// </summary>
    Task<IReadOnlyDictionary<string, int>> CountByStatusFilteredAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Mejora sin HU (pestañas del listado) — conteo por FAMILIA del universo que cumple el filtro: un único
    /// <c>GROUP BY</c> sobre el mismo predicado de <see cref="CountByStatusFilteredAsync(Guid?, ProcedureInstanceListFilter, CancellationToken)"/>.
    /// Clave = código de familia en MAYÚSCULAS. Quien llama pasa el filtro SIN <c>Modalidad</c> (se cuentan todas).
    /// </summary>
    Task<IReadOnlyDictionary<string, int>> CountByFamilyFilteredAsync(
        Guid? tenantId,
        ProcedureInstanceListFilter filter,
        CancellationToken ct = default);

    /// <summary>Igual que la sobrecarga <c>Guid?</c> pero sobre el alcance de la red (<c>WhereTenantInScope</c>).</summary>
    Task<IReadOnlyDictionary<string, int>> CountByFamilyFilteredAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// HU #12361 (Feature #12257) — clientes DISTINTOS del alcance que tienen al menos un trámite que
    /// cumple el filtro (<c>SELECT DISTINCT tenant_id</c>, sin cargar entidades). Alimenta la auditoría
    /// de acceso consolidado de las estadísticas: los conteos por estado no dicen a qué hijos alcanzan.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListTenantIdsWithMatchesAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Épica #13216 (HU #13370) — TODOS los trámites que cumplen el filtro del listado, sin el tope de
    /// página, en el mismo orden que <see cref="ListWithSummaryGraphFilteredAsync(Guid?, int, int, ProcedureInstanceListFilter, ProcedureInstanceSortBy, SortDirection, CancellationToken)"/>.
    /// Misma base (<c>deleted_at IS NULL</c> + tenant), mismos filtros y mismo orden: solo cambia la
    /// proyección (<see cref="ProcedureInstanceRef"/>, sin grafo) y la ausencia de <c>Skip/Take</c>.
    /// <c>tenantId</c> <c>null</c> = todas las compañías (solo Super Admin; el guard vive en quien llama).
    /// <para>Code review épica #13216 (Obs2): <paramref name="limite"/> corta la lectura en SQL (<c>LIMIT</c>, después
    /// del mismo orden) para que el tope M1 no obligue a cargar toda la selección; <c>null</c> = sin límite.</para>
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceRef>> ListIdsFilteredAsync(
        Guid? tenantId,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        int? limite = null,
        CancellationToken ct = default);

    /// <summary>
    /// Code review épica #13216 (Obs2) — cuántos trámites devolvería
    /// <see cref="ListIdsFilteredAsync(Guid?, ProcedureInstanceListFilter, ProcedureInstanceSortBy, SortDirection, int?, CancellationToken)"/>
    /// sin límite: misma base y mismo predicado, solo cambia la proyección (<c>COUNT</c>). Lo usa el 422
    /// <c>seleccion_excede_tope</c> para informar el total sin cargar la selección.
    /// </summary>
    Task<int> CountIdsFilteredAsync(
        Guid? tenantId,
        ProcedureInstanceListFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// HU #13417 (épica #13216, ADR-0070 adenda v7) — selección del lote desde la vista de red: idéntica a
    /// <see cref="ListIdsFilteredAsync(Guid?, ProcedureInstanceListFilter, ProcedureInstanceSortBy, SortDirection, int?, CancellationToken)"/>
    /// (misma base, filtros, orden y <c>LIMIT</c>) pero el alcance entra por <see cref="TenantScope"/> con
    /// <c>WhereTenantInScope</c>, como el listado de red: {cabeza} ∪ hijas, una sola hija tras <c>Narrow</c>, y un
    /// conjunto de lectura vacío ⇒ cero filas. Con <c>IdsIncluidos</c> es la intersección en SQL de los ids del cuerpo
    /// con el alcance (defensa contra ids inyectados). Nombre propio y no sobrecarga: <c>ListIdsFilteredAsync(null, …)</c>
    /// (Super Admin) quedaría ambiguo.
    /// </summary>
    Task<IReadOnlyList<ProcedureInstanceRef>> ListIdsFilteredInScopeAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        ProcedureInstanceSortBy sortBy,
        SortDirection direction,
        int? limite = null,
        CancellationToken ct = default);

    /// <summary>
    /// HU #13417 — cuántos devolvería <see cref="ListIdsFilteredInScopeAsync"/> sin límite (mismo predicado contado en
    /// SQL). Lo usa el 422 <c>seleccion_excede_tope</c> del lote de red.
    /// </summary>
    Task<int> CountIdsFilteredInScopeAsync(
        TenantScope scope,
        ProcedureInstanceListFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// Las opciones de los filtros que dependen de los datos del tenant: los organismos con los que
    /// esta empresa tramita de verdad y los tipos de trámite que usa (HU #12106).
    ///
    /// <para>Se resuelven contra los datos y no contra el catálogo completo de la plataforma porque
    /// ofrecer un organismo con el que nunca se ha tramitado es ofrecer un filtro que solo puede
    /// devolver cero — el mismo criterio que sigue el catálogo de Consultas.</para>
    /// </summary>
    Task<TramitesFilterOptions> GetFilterOptionsAsync(Guid? tenantId, CancellationToken ct = default);

    /// <summary>
    /// HU #12162 (AC2) — evalúa al usuario destino de una reasignación de gestor: existencia,
    /// pertenencia al tenant y disponibilidad (activo, sin suspensión vigente). <c>null</c> si el
    /// usuario no existe en absoluto; con resultado no-null, el caller decide con
    /// <see cref="ReadModels.GestorCandidate.IsAvailable"/>. Ver XML doc de
    /// <see cref="ReadModels.GestorCandidate"/> para el porqué de reusar el mismo criterio de
    /// pertenencia que el módulo Security en vez de una validación paralela.
    /// </summary>
    Task<ReadModels.GestorCandidate?> FindGestorCandidateAsync(
        Guid userId, Guid tenantId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// HU #12162 (AC-selector) — gestores DISPONIBLES (activos, no eliminados, sin suspensión vigente,
    /// pertenecientes al tenant) para el selector de reasignación (HU #12163), ordenados por nombre
    /// visible. Deliberadamente NO reutiliza <c>GET /api/v1/security/users</c>: ese endpoint mezcla
    /// usuarios reales con invitaciones pendientes (ids que no son FK válidas de
    /// <c>assigned_to_user_id</c>), no filtra por disponibilidad y está gateado por un permiso de
    /// administración de usuarios distinto del de esta acción (<c>AdminTramiteReasignarGestor</c>).
    /// </summary>
    Task<IReadOnlyList<ReadModels.GestorOption>> ListAvailableGestoresAsync(
        Guid tenantId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// HU #12116 — candidatos para el backfill de firma automática de impronta manual: trámites
    /// <c>entregado</c>/<c>aprobado</c> (no eliminados) con un adjunto activo tipo <c>impronta</c>
    /// NO Kyverum sin fila activa en <c>vehicle_signature_imprints</c> para ese adjunto. Cross-tenant
    /// (acción de plataforma, RLS decorativo): no filtra por tenant. Solo lectura, tope
    /// <paramref name="limit"/>, orden por antigüedad para procesar primero los más rezagados.
    /// </summary>
    Task<IReadOnlyList<(Guid InstanceId, Guid TenantId)>> ListImprontaManualBackfillCandidatesAsync(
        int limit, CancellationToken ct = default);
}

/// <summary>Opciones de filtro que salen de los datos del tenant, no de una lista fija.</summary>
/// <param name="Organismos">Nombres de organismo presentes en los trámites, ordenados.</param>
/// <param name="Tipos">Tipos de trámite usados: código canónico y nombre que se muestra.</param>
/// <param name="MetodosPago">Métodos de pago realmente registrados; es texto libre en la base.</param>
/// <param name="Companias">
/// Compañías con trámites. Solo se llena cuando la consulta NO viene acotada a un tenant: para
/// quien solo ve la suya, ofrecer el filtro sería ofrecer una única opción que no acota nada.
/// </param>
public sealed record TramitesFilterOptions(
    IReadOnlyList<string> Organismos,
    IReadOnlyList<TramitesFilterTipoOption> Tipos,
    IReadOnlyList<string> MetodosPago,
    IReadOnlyList<TramitesFilterCompaniaOption> Companias);

public sealed record TramitesFilterTipoOption(string Code, string Name, string Family);

public sealed record TramitesFilterCompaniaOption(Guid Id, string Nombre);

/// <summary>
/// HU #14173 — proyección de un evento <c>dato_modificado</c> con nombre y compañía del actor
/// resueltos en batch. El tiempo (<see cref="ChangedAt"/>) es el <c>created_at</c> UTC del evento;
/// no se convierte a hora Colombia.
/// </summary>
public sealed record ProcedureInstanceModificacionEntry(
    Guid Id,
    string Etiqueta,
    string Campo,
    string Anterior,
    string Nuevo,
    DateTimeOffset ChangedAt,
    Guid? ChangedByUserId,
    string? ChangedByName,
    string? ChangedByCompania,
    // Bug #14604 — solo en «documento actualizado por el administrador»: qué documento cambió y los
    // adjuntos nuevo y anterior, para abrirlos desde la línea de tiempo.
    DocumentoActualizadoLectura? Documento = null,
    // Bug #14820 — correo de quien hizo el cambio de dato; null para actores de sistema.
    string? ChangedByEmail = null,
    // HU #15252 — motivo del retiro de un documento por el Super Admin.
    string? Motivo = null,
    // HU #15253 — «Super Admin» si el cambio de documento se hizo con ese rol.
    string? ActorRol = null);

/// <summary>
/// Bug #14604 — documento que el administrador actualizó: tipo, adjunto nuevo y el que estaba antes (si
/// había uno). Los ids son de <c>procedure_instance_attachments</c> del mismo trámite.
/// </summary>
public sealed record DocumentoActualizadoLectura(
    string Tipo,
    // HU #15252 — null sin rol Super Admin cuando ese archivo ya no es el vigente: queda el tipo, sin archivo.
    Guid? AttachmentId,
    string Filename,
    Guid? AnteriorAttachmentId,
    string? AnteriorFilename,
    // HU #15252 — solo para el Super Admin: el id es de una versión anterior y se abre por los endpoints de versiones.
    bool EsVersion = false,
    bool AnteriorEsVersion = false);

/// <summary>HU #15252 — ver <see cref="IProcedureInstanceRepository.GetVersionesAnterioresAsync"/>.</summary>
public sealed record VersionesAnterioresDelTramite(
    IReadOnlyList<ProcedureInstanceAttachmentVersion> Versiones,
    IReadOnlyList<string> NombresVigentes);

/// <summary>
/// Proyección de lectura de una fila de <c>procedure_instance_status_history</c> con el nombre
/// del usuario que ejecutó la transición ya resuelto (HU-2 N03).
/// </summary>
public sealed record ProcedureInstanceStatusHistoryEntry(
    Guid Id,
    string? FromStatus,
    string ToStatus,
    DateTimeOffset ChangedAt,
    Guid? ChangedByUserId,
    string? ChangedByName,
    string? Reason)
{
    /// <summary>
    /// HU #12184 — razón social de la compañía a la que pertenecía quien ejecutó el movimiento.
    ///
    /// <para>No es el tenant del trámite, que ya se conoce y es el mismo en todas las filas: es
    /// <b>quién hizo cada paso</b>. Un trámite lo abre una compañía y lo mueve, después, quien lo
    /// revisa. Sin este dato el historial dice «Preparado · Laura Restrepo» y no distingue si Laura
    /// es de la empresa dueña o del organismo.</para>
    ///
    /// <para><c>null</c> si el movimiento lo hizo un proceso automático, si el usuario ya no existe
    /// o si no se le puede resolver compañía. Es opcional a propósito: los movimientos anteriores a
    /// esta HU no la traen y el historial tiene que seguir leyéndose igual.</para>
    /// </summary>
    public string? ChangedByCompania { get; init; }

    /// <summary>Bug #14820 — correo de quien ejecutó el movimiento; solo para mostrarlo en la línea de tiempo.</summary>
    public string? ChangedByEmail { get; init; }

    /// <summary>
    /// Metadata jsonb crudo del evento. En eventos de migración V1→V2 conserva el actor REAL de V1
    /// (<c>usuario</c>/<c>usuario_rol</c>/<c>usuario_email</c>) y el marcador <c>origen=migration_v1</c>,
    /// que la capa de aplicación usa para mostrar el usuario real en vez del sistema "Migración V1".
    /// </summary>
    public string? Metadata { get; init; }
}

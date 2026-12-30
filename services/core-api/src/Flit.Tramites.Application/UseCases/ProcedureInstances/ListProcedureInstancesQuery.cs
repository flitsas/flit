using Flit.Queries.Domain.Documentos;
using Flit.Tramites.Domain.Entities;
using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Resumen por instancia para la tabla de operación (Slice M6). Los nombres de campo son contrato
/// con el frontend: NO renombrar sin coordinar. Campos derivados de field_values, actores y el grafo
/// del wizard; <c>PasoActual</c>/<c>TotalPasos</c> reusan los gates del wizard server-driven.
/// </summary>
public sealed record InstanceSummaryDto(
    Guid Id,
    string ReferenceNumber,
    string Modalidad,            // "matricula_inicial" | "traspaso"
    string Estado,               // TramiteEstado (N 03): "borrador" | "preparado" | "entregado" | ...
    string? Placa,
    string? Vin,
    string? VehiculoMarca,
    string? VehiculoLinea,
    string? CompradorNombre,
    string? CompradorDocumento,
    string? OrganismoTransito,   // nombre del OT elegido (field_value transit_office_name)
    int PasoActual,              // 1..TotalPasos
    int TotalPasos,              // 5 matrícula | 6 traspaso
    DateTimeOffset CreatedAt,
    Guid TenantId,                            // compañía dueña (para el scoping/columna del superadmin, #1)
    string? CompaniaNombre,                   // razón social; solo se resuelve en el listado multi-tenant (superadmin)
                                              // HU #10350 — desacople de la validación de identidad async. Estos campos alimentan los chips
                                              // del listado ("Pendiente validación" / "Pendiente firma" / "Radicar") y la acción de la fila sin
                                              // que el frontend recalcule gates. Opcionales (default) para compat con consumidores existentes.
    DateTimeOffset? DraftFinalizedAt = null,
    string? IdentityValidationStatus = null,  // aprobado | en_proceso | rechazado | null (sin iniciar)
    bool SignaturePending = false,            // traspaso: compraventa de alguna parte sin firmar
    bool CanSubmit = false,                   // gates de radicación satisfechos (mismo cómputo que el wizard)
    bool Prioritario = false,                 // HU #10536 — marcado prioritario (ordenamiento con primacía)
                                              // HU #11020 — la parte SALIENTE del traspaso, para identificar el
                                              // trámite en el dashboard sin abrirlo. null en matrícula inicial.
    string? VendedorNombre = null,
    string? VendedorDocumento = null,
    bool SubsanacionActiva = false,           // flag de edición sobre rechazado
    int SubsanacionCount = 0,                 // veces que se activó la subsanación
    string? UltimoRechazoMotivo = null,      // reason (texto libre) del último rechazo OT
                                              // ICT (servicio v1 pauseDraftProcess / bandera starts_procedure_in_paused):
                                              // el trámite está pausado y no avanza; la observación es informativa (dashboard).
    bool IsPaused = false,
    string? PausedObservation = null,
    // ICT — origen del trámite ('ict' para los creados por la integración). Habilita en la UI la acción
    // de pausar/reanudar SOLO para esos; null/"" en trámites de plataforma (no se ofrece la acción).
    // OJO: es el valor CRUDO. La columna "Fuente" del listado NO lo usa directo, sino `Fuente` (abajo),
    // que además contempla los trámites migrados de V1.
    string? Origin = null,
                                              // HU #11056 — columnas de seguimiento del listado. Todo se DERIVA del grafo que ya
                                              // carga ListWithSummaryGraphAsync; lo único que cuesta una consulta extra es el
                                              // nombre del gestor (resuelto en lote, nunca por fila).
    DateTimeOffset? UpdatedAt = null,         // última modificación; null si nunca se modificó tras crearse
                                              // HU #12162 — "Gestor" ahora prioriza a QUIEN ES RESPONSABLE
                                              // HOY (assigned_to_user_id); solo cae a QUIEN RADICÓ
                                              // (created_by_user_id) cuando el trámite nunca se reasignó.
                                              // Ver la nota de colisión terminológica en
                                              // ListProcedureInstancesHandler.HandleAsync.
    string? GestorNombre = null,
    string Fuente = TramiteFuente.Dashboard,  // dashboard | integracion | migrado (ver TramiteFuente)
                                              // Cómo queda ACREDITADA cada parte (ajuste del PO): pendiente | firmado |
                                              // rechazado (solo VID propia rechazada), por validación de identidad o firma del baúl — NO por la firma
                                              // electrónica de la compraventa. null = no aplica (vendedor en matrícula).
    string? FirmaVendedorEstado = null,
    string? FirmaCompradorEstado = null,
                                              // Expediente consolidado del wizard (adjunto tipo 'consolidado') ya generado. El
                                              // id viaja para que la fila lo previsualice sin consultar los adjuntos (HU #11055).
    Guid? ConsolidadoAttachmentId = null,
                                              // ADR-0050 — identidad del TIPO, no solo su familia. En MATRICULAS y TRASPASO la
                                              // familia alcanza para identificar la fila, pero OTROS agrupa quince tipos
                                              // distintos: un blindaje, un cambio de color y un levantamiento de prenda se
                                              // veían los tres como «Otros» y no había forma de distinguirlos sin abrirlos.
                                              // La navegación del tipo ya viene cargada en el grafo del listado.
    string? TipoNombre = null,
    string? TipoCodigo = null,
                                              // Rótulo del paso en curso, tomado del recorrido del TIPO. El frontend lo derivaba de
                                              // un array de nombres por familia, que para OTROS estaba vacío —salía «—»— y que de
                                              // todos modos no puede acertar: cada tipo tiene su propio recorrido desde ADR-0050.
    string? PasoNombre = null,
                                              // HU #12182 — marcas informativas de la fila. `TienePrenda` necesita una consulta
                                              // en lote (la decisión vive en su propia tabla); `TieneTransformacion` sale de los
                                              // field_values que el grafo del listado YA carga, así que no cuesta nada.
                                              // Las dos las decide `TramiteMarcas`, no este mapeo.
    bool TienePrenda = false,
    bool TieneTransformacion = false,
                                              // Feature #12276 (HU #12312) — «Confirmado en RUNT»: "yes" | "no" | "not_consulted",
                                              // o null cuando el trámite no está aprobado. SOLO eso: ni intentos, ni marca, ni
                                              // motivo (son del Historial interno, no del cliente). Lo decide RuntConfirmedColumn.
    string? RuntConfirmed = null,
                                              // Feature #12565 — sub-estado ACTIVO ('solicitada' | 'en_revision') de la solicitud
                                              // de revocatoria del trámite; null si nunca se solicitó o ya se decidió. Alimenta el
                                              // indicativo "Revocatoria en curso" del listado (no reemplaza el detalle del modal).
    string? RevocationRequestStatus = null,
                                              // ADR-0059 (HU #12597) — estado desde el que el OT rechazó por última vez
                                              // (entregado | preasignacion). El gestor pinta «Rechazado preasignación» cuando
                                              // vale preasignacion; null si nunca se rechazó o ya se subsanó.
    string? RejectedFrom = null,
                                              // HU #12791 (Épica #12760) — vigencia + sello del consolidado del WIZARD (el
                                              // que muestra la fila). Se deriva de columnas de la instancia y de los adjuntos
                                              // que el grafo del listado YA carga (Include de Attachments en la misma consulta
                                              // dividida): cero consultas por fila. Aditivo (default null).
    ConsolidadoVigenciaDto? ConsolidadoWizard = null,
                                              // ADR-0053 (Múltiple Propietario) — TODOS los actores de cada lado, principal
                                              // primero (orden por `Ordinal`), con la acreditación de CADA persona. Las
                                              // columnas de un solo nombre siguen trayendo al principal para no romper a sus
                                              // consumidores; la tabla usa estas listas para el desplegable de copropietarios.
                                              // Salen del grafo que el listado YA carga: cero consultas extra. Aditivo.
    IReadOnlyList<ActorListadoDto>? VendedoresActores = null,
    IReadOnlyList<ActorListadoDto>? CompradoresActores = null,
                                              // Marca informativa de la fila: algún lado tiene 2+ propietarios.
    bool MultiplesPropietarios = false,
                                              // Marca «Quipux» de la fila (QuipuxListadoEstado): "en_cola" | "radicado" | "fallido" |
                                              // "rechazado" | "aprobado"; null = el trámite no va por Quipux. Aditivo.
    string? QuipuxEstado = null,
                                              // Id del ÚLTIMO envío Quipux del trámite (para enlazar a la trazabilidad); null si no tiene envíos o no va por Quipux.
    Guid? QuipuxEnvioId = null,
                                              // HU #14743 (Épica #14503) — preferencia de placa de la matrícula inicial, derivada de los
                                              // field_values que el grafo ya carga (sin consultas extra). null en cualquier otro trámite.
                                              // PlateDigitoPreferido: dígito pedido (null si no indicó); PlateDigitoDeclarado: el gestor
                                              // decidió explícitamente (true) o no (false/null); Clase: vehicle_class; PlacaRutaCorta: la
                                              // placa vino del RUNT (source 'consultation'), aunque ya tenga placa.
    string? PlateDigitoPreferido = null,
    bool? PlateDigitoDeclarado = null,
    string? Clase = null,
    bool? PlacaRutaCorta = null,
                                              // Bug #15279 — sin firma porque la identidad venció y se puede reenviar la validación.
    bool IdentidadVencida = false,
    IReadOnlyList<string>? PartesIdentidadVencida = null);

/// <summary>
/// ADR-0053 — un propietario de un lado en el listado: su nombre y cómo está acreditado
/// (<c>firmado</c> | <c>rechazado</c> | <c>pendiente</c>, mismos valores que <c>FirmaVendedorEstado</c>).
/// <c>FirmaEstado</c> es <c>null</c> cuando el tipo no manda a ese lado a validar identidad.
/// <c>Ordinal</c> y <c>NumeroDocumento</c> identifican a la persona dentro del lado: con ellos la
/// tabla abre el tracking de identidad de ESE propietario (mismo emparejamiento que el Resumen:
/// por ordinal de la validación y, en validaciones antiguas sin ordinal, por documento).
/// </summary>
public sealed record ActorListadoDto(string Nombre, string? FirmaEstado, int Ordinal = 1, string? NumeroDocumento = null);

/// <summary>
/// Lista las instancias de un tenant (más recientes primero, cap del repo) y las mapea a
/// <see cref="InstanceSummaryDto"/> para la tabla de operación.
/// </summary>
public sealed class ListProcedureInstancesHandler(
    IProcedureInstanceRepository repo, ITransitOfficeQuipuxCanalReader? quipuxCanalReader = null)
{
    /// <summary>Tope de filas devueltas (la tabla muestra un resumen, no es un export paginado).</summary>
    public const int MaxItems = 200;

    private const string BuyerActorType = "comprador";
    private const string SellerActorType = "vendedor";

    /// <summary>
    /// Lista las instancias visibles para el caller. <paramref name="tenantId"/> <c>null</c> = TODAS
    /// las compañías (#1, el superadmin ve todo); un usuario de compañía siempre llega con su
    /// <paramref name="tenantId"/>, resuelto del JWT por el middleware.
    /// <para>
    /// HU #11056 — el nombre de compañía ya no depende de si el caller es superadmin: la columna
    /// "Gestor" lo necesita en los dos listados. El aislamiento por compañía lo sigue garantizando
    /// <paramref name="tenantId"/>, que es lo único que llega al <c>WHERE</c>.
    /// </para>
    /// <para>
    /// <b>HU #12162 — colisión terminológica de "gestor" (nota del database-agent, resuelta en la capa
    /// de aplicación):</b> antes de la HU #12162 esta columna solo existía como "quien radica"
    /// (<c>CreatedByUserId</c>, auditoría inmutable). Con la reasignación administrativa aparece
    /// <c>ProcedureInstance.AssignedToUserId</c> — quien es responsable HOY —, y "gestor" pasa a tener
    /// dos acepciones posibles. Se resuelve así: si <c>AssignedToUserId</c> tiene valor, ESE es el
    /// "gestor" que expone <c>GestorNombre</c>; si es <c>null</c> (trámite nunca reasignado), la columna
    /// sigue cayendo a <c>CreatedByUserId</c> como fallback de PRESENTACIÓN — el mismo criterio que ya
    /// fijó la migración de esquema al no backfillear la columna nueva (ver XML doc de
    /// <c>ProcedureInstance.AssignedToUserId</c>). La reasignación en sí (<c>AdminReasignarGestorHandler</c>,
    /// HU #12162) SIEMPRE opera sobre <c>AssignedToUserId</c>, nunca sobre <c>CreatedByUserId</c>.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<InstanceSummaryDto>> HandleAsync(
        Guid? tenantId, CancellationToken ct = default)
    {
        var instances = await repo.ListWithSummaryGraphAsync(tenantId, MaxItems, ct);

        // HU #11056 — la razón social se resuelve SIEMPRE, no solo para el superadmin: la columna
        // "Gestor" es «empresa – persona» también para un usuario de compañía. Para un solo tenant la
        // consulta trae una fila (los ids van distintos), así que el coste es el mismo de antes.
        IReadOnlyDictionary<Guid, string> nombres =
            await repo.GetTenantNamesAsync(instances.Select(i => i.TenantId).ToList(), ct) ?? EmptyNames;

        // Nombre del "gestor" efectivo de cada fila (HU #12162 — ver nota de colisión terminológica de
        // arriba): AssignedToUserId si el trámite ya fue reasignado, si no CreatedByUserId (quien
        // radica). En lote por los ids EFECTIVOS del listado (sin N+1).
        IReadOnlyDictionary<Guid, string> gestores =
            await repo.GetUserDisplayNamesAsync(
                instances.Select(i => i.GestorEfectivoUserId).ToList(), ct)
            ?? EmptyNames;

        // Identidad PER-PERSONA (documento) para los chips/progreso: se referencia la identidad vigente de
        // la persona en N trámites sin clonar (HU #10350). Una sola consulta para TODOS los tenants del
        // listado (WHERE tenant_id IN …) → sin N+1.
        var now = DateTimeOffset.UtcNow;
        IReadOnlySet<string> identidadKeys = await repo.ListVigenteApprovedIdentityKeysAsync(
            instances.Select(i => i.TenantId).Distinct().ToList(), now, ct) ?? new HashSet<string>();

        // Identidades ya vencidas (a mano, HU #13824, o por tiempo) que los trámites fuera de borrador siguen honrando
        // (consultas en lote; la de vencidas por tiempo se acota a las personas de esta página).
        IReadOnlyDictionary<string, IReadOnlyList<IdentidadVencidaManual>> protegidasKeys = await IdentityApprovalResolver.ListarProtegidasAsync(
            repo, instances, instances.Select(i => i.TenantId).Distinct().ToList(), now, ct);

        // Salida de borrador (en lote, sin N+1) de los tramites a los que importa: una identidad ya vencida solo
        // vale para quien salio de borrador ANTES del vencimiento (BiometricRules.EsAprobadaVigenteParaTramite).
        var salidas = await ListProcedureInstancesHandler
            .ResolverSalidasDeBorradorAsync(repo, instances, protegidasKeys, now, ct).ConfigureAwait(false);
        var aprobaciones = await ResolverAprobacionesAsync(repo, instances, now, protegidasKeys, ct)
            .ConfigureAwait(false);

        // Ajuste del PO sobre HU #11056 — las columnas "Firmado" acreditan por identidad O por firma del
        // baúl, y tienen que distinguir «baúl vigente» de «baúl vencido». UNA consulta para todos los
        // tenants del listado, con la MISMA llave que la identidad (tenant|TIPO|NÚMERO).
        // HU #11667 — ese mismo diccionario alimenta ahora la acreditación por baúl de los chips: sin él,
        // el chip contradecía al gate de radicación y al FUR. Pasarlo no cuesta ninguna consulta.
        var hoy = DateOnly.FromDateTime(now.ToOffset(ColombiaTime.Offset).DateTime);
        IReadOnlyDictionary<string, bool> firmaBaul = await repo.ListFirmaBaulVigenciaKeysAsync(
            instances.Select(i => i.TenantId).Distinct().ToList(), hoy, ct) ?? EmptyFirmaBaul;

        // HU #12182 — marca de prenda: UNA consulta para todo el listado (la decisión vive en tabla
        // aparte y la instancia no la navega). La de transformación no aparece aquí porque sale de
        // los field_values que el grafo ya trae.
        IReadOnlySet<Guid> conPrenda = await repo.ListInstanceIdsConPrendaVigenteAsync(
            instances.Select(i => i.Id).ToList(), ct) ?? new HashSet<Guid>();

        // Feature #12565 — igual patrón que la marca de prenda: una consulta en lote para el indicativo
        // de revocatoria activa del listado.
        IReadOnlyDictionary<Guid, string> revocacionesActivas = await repo.GetRevocationBadgeStatusesAsync(
            instances.Select(i => i.Id).ToList(), ct) ?? EmptyNames;

        // Marca «Quipux»: una consulta en lote para la página (último envío o en_cola).
        IReadOnlyDictionary<Guid, QuipuxMarcaListado> quipuxEstados = await repo.GetQuipuxEstadosAsync(
            instances.Select(i => i.Id).ToList(), ct)
            ?? new Dictionary<Guid, QuipuxMarcaListado>();

        // Excepción de firma (matrícula sin placa, canal gestor/OT): se resuelve en lote con caché de canal por OT
        // para que `canSubmit` de la fila coincida con el del wizard.
        var exentas = await ResolverExentasAsync(instances, quipuxCanalReader, ct).ConfigureAwait(false);

        // Radicados con la firma de baúl copiada al radicar: su baúl sale de la copia (una consulta en lote), nunca
        // del baúl en vivo. Borradores y anteriores a la mejora siguen con `firmaBaul`.
        var baulPorTramite = await ResolverBaulPorTramiteAsync(repo, instances, ct).ConfigureAwait(false);

        return instances
            .Select(e =>
            {
                var baulDeE = baulPorTramite.TryGetValue(e.Id, out var baulCopiado) ? baulCopiado : firmaBaul;
                var cubiertos = IdentityApprovalResolver.ApprovedActorsFromKeys(
                        e, identidadKeys, now, baulDeE, protegidasKeys, salidas.TryGetValue(e.Id, out var salidaActores) ? salidaActores : null,
                        aprobaciones.TryGetValue(e.Id, out var salidaActoresAprobacion) ? salidaActoresAprobacion : null);
                return ToSummary(
                    e,
                    IdentityApprovalResolver.ApprovedPartiesFromKeys(
                        e, identidadKeys, now, baulDeE, protegidasKeys, salidas.TryGetValue(e.Id, out var salida) ? salida : null,
                        aprobaciones.TryGetValue(e.Id, out var salidaAprobacion) ? salidaAprobacion : null),
                    nombres.GetValueOrDefault(e.TenantId),
                    // HU #12162 — mismo id EFECTIVO usado para resolver el lote de arriba.
                    gestores.GetValueOrDefault(e.GestorEfectivoUserId),
                    baulDeE,
                    conPrenda.Contains(e.Id),
                    revocacionesActivas.GetValueOrDefault(e.Id),
                    exentas.Contains(e.Id),
                    // ADR-0053 — misma comprobación, actor por actor, para el desplegable de copropietarios.
                    cubiertos,
                    quipuxEstados.GetValueOrDefault(e.Id),
                    IdentidadVencidaRevalidacion.PartesVencidas(e, cubiertos, now));
            })
            .ToList();
    }

    /// <summary>
    /// Trámites ya radicados con la firma de baúl COPIADA al radicar: su mapa de «baúl vigente» sale de la copia (UNA
    /// consulta en lote), nunca del baúl en vivo. Los borradores y los anteriores a la mejora no aparecen aquí y siguen
    /// con el mapa en vivo.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, bool>>> ResolverBaulPorTramiteAsync(
        IProcedureInstanceRepository repo, IEnumerable<ProcedureInstance> instances, CancellationToken ct)
    {
        var conCopia = instances.Where(i => i.FirmaBaulCopiadaAt is not null).ToList();
        var resultado = new Dictionary<Guid, IReadOnlyDictionary<string, bool>>();
        if (conCopia.Count == 0)
            return resultado;

        var copias = await repo.ListFirmaBaulCopiasPorInstanciasAsync(conCopia.Select(i => i.Id).ToList(), ct)
            .ConfigureAwait(false);
        foreach (var e in conCopia)
        {
            IReadOnlyList<ProcedureInstanceFirmaBaulCopia> deE =
                copias is not null && copias.TryGetValue(e.Id, out var lista) ? lista : [];
            resultado[e.Id] = FirmaBaulCopias.ToVigenciaKeys(e.TenantId, deE);
        }

        return resultado;
    }

    /// <summary>
    /// Ids de las filas con la firma exenta por preasignación (<see cref="FirmaGate.EximidaPorPreasignacionAsync"/>),
    /// con UNA lectura de canal Quipux por OT/tipo dentro de la llamada.
    /// </summary>
    internal static async Task<IReadOnlySet<Guid>> ResolverExentasAsync(
        IEnumerable<ProcedureInstance> instances, ITransitOfficeQuipuxCanalReader? reader, CancellationToken ct)
    {
        var exentas = new HashSet<Guid>();
        var cache = new Dictionary<(Guid Ot, string? Refs), bool>();
        foreach (var e in instances)
        {
            if (await FirmaGate.EximidaPorPreasignacionAsync(e, reader, ct, cache).ConfigureAwait(false))
                exentas.Add(e.Id);
        }

        return exentas;
    }

    private static readonly IReadOnlyDictionary<Guid, string> EmptyNames = new Dictionary<Guid, string>();

    private static readonly IReadOnlyDictionary<string, bool> EmptyFirmaBaul = new Dictionary<string, bool>();

    internal static readonly IReadOnlyDictionary<string, IReadOnlyList<IdentidadVencidaManual>> EmptyProtegidas =
        new Dictionary<string, IReadOnlyList<IdentidadVencidaManual>>();

    /// <summary>
    /// Salida de borrador (UNA consulta) de las filas a las que les importa: las que ya salieron de borrador y bien hay
    /// identidades vencidas a mano en su tenant o ellas mismas tienen una fila propia vencida a mano. Sin candidatas no
    /// se consulta nada.
    /// </summary>
    /// <summary>
    /// Fechas de aprobación (en lote) de los trámites aprobados o revocados que pueden estar honrando una identidad ya
    /// vencida. Sin candidatos no consulta.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ResolverAprobacionesAsync(
        IProcedureInstanceRepository repo,
        IEnumerable<ProcedureInstance> instances,
        DateTimeOffset now,
        IReadOnlyDictionary<string, IReadOnlyList<IdentidadVencidaManual>> protegidasKeys,
        CancellationToken ct)
    {
        var candidatas = instances
            .Where(i => BiometricRules.FijaFirmaDeAprobacion(i.Status)
                        && (protegidasKeys.Count > 0 || IdentityApprovalResolver.TieneVencidaLocal(i, now)))
            .ToList();
        if (candidatas.Count == 0)
            return new Dictionary<Guid, DateTimeOffset>();

        var tenantIds = candidatas.Select(i => i.TenantId).Distinct().ToList();
        var ids = candidatas.Select(i => i.Id).ToList();
        return await repo.ListAprobacionesAsync(tenantIds, ids, ct).ConfigureAwait(false)
               ?? new Dictionary<Guid, DateTimeOffset>();
    }

    internal static async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ResolverSalidasDeBorradorAsync(
        IProcedureInstanceRepository repo,
        IEnumerable<ProcedureInstance> instances,
        IReadOnlyDictionary<string, IReadOnlyList<IdentidadVencidaManual>> protegidasKeys,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var candidatas = instances
            .Where(i => !string.Equals(i.Status, TramiteEstado.Borrador, StringComparison.OrdinalIgnoreCase)
                        && (protegidasKeys.Count > 0 || IdentityApprovalResolver.TieneVencidaLocal(i, now)))
            .ToList();
        if (candidatas.Count == 0)
            return new Dictionary<Guid, DateTimeOffset>();

        // Filtra por tenant además de por id: la vista de red es multi-tenant.
        var tenantIds = candidatas.Select(i => i.TenantId).Distinct().ToList();
        var ids = candidatas.Select(i => i.Id).ToList();
        return await repo.ListSalidasDeBorradorAsync(tenantIds, ids, ct).ConfigureAwait(false)
               ?? new Dictionary<Guid, DateTimeOffset>();
    }

    internal static InstanceSummaryDto ToSummary(
        ProcedureInstance e,
        IReadOnlySet<string> identidadAprobadaPartes,
        string? companiaNombre = null,
        string? gestorNombre = null,
        IReadOnlyDictionary<string, bool>? firmaBaulPorPersona = null,
        bool prendaVigente = false,
        string? revocationRequestStatus = null,
        bool firmaExenta = false,
        IReadOnlySet<ProcedureInstanceActor>? actoresAprobados = null,
        QuipuxMarcaListado? quipuxMarca = null,
        IReadOnlyList<string>? partesVencidas = null)
    {
        var fv = e.FieldValues.ToDictionary(f => f.FieldKey, f => f.ValueText, StringComparer.OrdinalIgnoreCase);
        // ADR-0053 — un lado puede tener hasta 4 propietarios. Se ordena por `Ordinal` para que el
        // principal (1) quede primero: antes se tomaba el primero que llegara en el grafo, que no
        // garantiza ser el principal.
        var buyers = ActoresDelLado(e, BuyerActorType);
        // HU #11020 — el vendedor solo existe en traspaso; en matrícula queda vacío y la columna sale vacía.
        var sellers = ActoresDelLado(e, SellerActorType);
        var buyer = buyers.FirstOrDefault();
        var seller = sellers.FirstOrDefault();

        var modalidad = e.Family;
        var preferenciaPlaca = PreferenciaPlacaListado.Desde(modalidad, e.FieldValues);
        var modalidadCode = ProcedureFamilyCodes.ToCode(modalidad);

        // ADR-0051 — quién valida identidad y quién firma lo declara el TIPO (`biometricActors` /
        // `signatureActors`), no la familia. Con la familia, `TRASPASO_UNILATERAL` heredaba las dos
        // partes de un traspaso estándar y el listado pedía identidad y firma de un comprador que
        // en ese trámite no comparece. Se resuelve una sola vez por fila: el perfil ya viene con el
        // grafo del listado (`ListWithSummaryGraphAsync` incluye `ProcedureType`), sin consulta extra.
        var profile = ProcedureTypeGateProfile.FromJson(e.ProcedureType?.GateProfile);
        var partesIdentidad = PartesDeclaradas.Identidad(profile);

        // Estado server-driven del wizard: misma fuente de verdad que el frontend (canSubmit) y de
        // la que se deriva el progreso (PasoActual/TotalPasos). Se computa una sola vez.
        var state = GetWizardStateHandler.ComputeState(e, identidadAprobadaPartes, firmaExenta: firmaExenta);
        var (pasoActual, totalPasos) = ComputeProgress(state, e.Status);

        return new InstanceSummaryDto(
            e.Id,
            e.ReferenceNumber,
            modalidadCode,
            e.Status,
            Field(fv, "plate"),
            Field(fv, "vin"),
            Field(fv, "vehicle_brand"),
            Field(fv, "vehicle_line"),
            string.IsNullOrWhiteSpace(buyer?.FullName) ? null : buyer.FullName,
            string.IsNullOrWhiteSpace(buyer?.DocumentNumber) ? null : buyer.DocumentNumber,
            Field(fv, "transit_office_name"),
            pasoActual,
            totalPasos,
            e.CreatedAt,
            e.TenantId,
            string.IsNullOrWhiteSpace(companiaNombre) ? null : companiaNombre,
            e.DraftFinalizedAt,
            DeriveIdentityStatus(e, partesIdentidad, identidadAprobadaPartes),
            DeriveSignaturePending(e, profile),
            state.CanSubmit,
            e.Prioritario,
            string.IsNullOrWhiteSpace(seller?.FullName) ? null : seller.FullName,
            string.IsNullOrWhiteSpace(seller?.DocumentNumber) ? null : seller.DocumentNumber,
            e.SubsanacionActiva,
            e.SubsanacionCount,
            DeriveUltimoRechazoMotivo(e),
            // El ORDEN de estos argumentos debe seguir al del record posicional de arriba: son casi
            // todos string?/bool, así que una desalineación compilaría igual e intercambiaría valores.
            e.IsPaused,
            // Solo tiene sentido mostrar la nota cuando está pausado; se limpia al reanudar de todos modos.
            e.IsPaused ? e.PausedObservation : null,
            e.Origin,
            e.UpdatedAt,
            string.IsNullOrWhiteSpace(gestorNombre) ? null : gestorNombre.Trim(),
            TramiteFuente.Desde(e.Origin, e.IsMigrated),
            DeriveFirmaParte(e, partesIdentidad, SellerActorType, identidadAprobadaPartes, firmaBaulPorPersona ?? EmptyFirmaBaul),
            DeriveFirmaParte(e, partesIdentidad, BuyerActorType, identidadAprobadaPartes, firmaBaulPorPersona ?? EmptyFirmaBaul),
            DeriveConsolidadoAttachmentId(e),
            e.TypeName,
            e.TypeCode,
            // `pasoActual` es 1-based sobre el MISMO `state.Steps` del que sale, así que el rótulo
            // es el de esa posición. Null si el tipo no tiene recorrido parametrizado.
            pasoActual >= 1 && pasoActual <= state.Steps.Count
                ? state.Steps[pasoActual - 1].Label
                : null,
            TramiteMarcas.TienePrenda(prendaVigente, e.TypeCode, e.FieldValues),
            TramiteMarcas.TieneTransformacion(fv, e.TypeCode),
            Flit.Tramites.Domain.RuntConfirmation.RuntConfirmedColumn.Derive(e.Status, e.RuntConfirmedAt, e.RuntAttempts, e.RuntFlag),
            revocationRequestStatus,
            RejectedFrom: e.RejectedFrom,
            ConsolidadoWizard: ConsolidadoVigenciaProyeccion.Wizard(e),
            VendedoresActores: ActoresListado(e, partesIdentidad, SellerActorType, sellers, actoresAprobados, firmaBaulPorPersona ?? EmptyFirmaBaul),
            CompradoresActores: ActoresListado(e, partesIdentidad, BuyerActorType, buyers, actoresAprobados, firmaBaulPorPersona ?? EmptyFirmaBaul),
            MultiplesPropietarios: sellers.Count > 1 || buyers.Count > 1,
            QuipuxEstado: quipuxMarca?.Estado,
            QuipuxEnvioId: quipuxMarca?.EnvioId,
            PlateDigitoPreferido: preferenciaPlaca.Digito,
            PlateDigitoDeclarado: preferenciaPlaca.Declarado,
            Clase: preferenciaPlaca.Clase,
            PlacaRutaCorta: preferenciaPlaca.RutaCorta,
            // Bug #15279 — un trámite exento de firma no se marca.
            IdentidadVencida: !firmaExenta && partesVencidas is { Count: > 0 },
            PartesIdentidadVencida: firmaExenta ? [] : partesVencidas ?? []);
    }

    /// <summary>
    /// ADR-0053 — propietarios de un lado con la acreditación de cada uno; <c>null</c> si el lado no
    /// tiene actores con nombre. La firma de cada persona sale de <paramref name="actoresAprobados"/>
    /// (misma comprobación que la parte, actor por actor) y, si no está acreditada, del mismo criterio
    /// de rechazo/pendiente que la columna de la parte (<see cref="DeriveFirmaActor"/>).
    /// </summary>
    private static List<ActorListadoDto>? ActoresListado(
        ProcedureInstance e,
        IReadOnlyList<string> partesIdentidad,
        string parte,
        List<ProcedureInstanceActor> actores,
        IReadOnlySet<ProcedureInstanceActor>? actoresAprobados,
        IReadOnlyDictionary<string, bool> firmaBaulPorPersona)
    {
        var aplica = PartesDeclaradas.Incluye(partesIdentidad, parte);
        var lista = actores
            .Where(a => !string.IsNullOrWhiteSpace(a.FullName))
            .Select(a => new ActorListadoDto(
                a.FullName.Trim(),
                aplica
                    ? DeriveFirmaActor(e, parte, a, actoresAprobados?.Contains(a) == true, firmaBaulPorPersona)
                    : null,
                a.Ordinal,
                string.IsNullOrWhiteSpace(a.DocumentNumber) ? null : a.DocumentNumber.Trim()))
            .ToList();
        return lista.Count > 0 ? lista : null;
    }

    /// <summary>Actores de un lado (rol), principal primero.</summary>
    private static List<ProcedureInstanceActor> ActoresDelLado(ProcedureInstance e, string rol) =>
        e.Actors
            .Where(a => string.Equals(a.ActorType, rol, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Ordinal)
            .ToList();

    /// <summary>
    /// Estado de "Firmado" de UNA parte (ajuste del PO sobre la HU #11056). La columna acredita a la
    /// parte por <b>validación de identidad o firma del baúl</b>, no por la firma electrónica de la
    /// compraventa. Precedencia, en este orden:
    /// <list type="number">
    ///   <item><b>firmado</b> — identidad aprobada y vigente, o firma del baúl vigente. Lo positivo
    ///   gana: una identidad aprobada acredita a la parte aunque su baúl esté caducado.</item>
    ///   <item><b>rechazado</b> — SOLO una VID propia rechazada/expirada del sujeto actual. Un baúl
    ///   vencido o inactivo ya NO produce «Rechazado»: no es un rechazo de nadie, es la ausencia de firma.</item>
    ///   <item><b>pendiente</b> — no hay nada hecho todavía, o solo hay un baúl vencido/inactivo (el front lo
    ///   pinta «Sin firma»).</item>
    /// </list>
    /// Los trámites ya radicados no leen el baúl en vivo: su mapa sale de la copia tomada al radicar
    /// (<see cref="FirmaBaulCopias"/>), de modo que el baúl que vence después no les quita la firma.
    /// <c>null</c> = NO APLICA: el tipo no manda a esta parte a validar identidad — el vendedor en
    /// matrícula inicial y, desde ADR-0051, el comprador en <c>TRASPASO_UNILATERAL</c>, donde el
    /// locatario formaliza a su nombre y el único que acredita es el propietario.
    ///
    /// <para><b>Bug #11670 — el baúl solo cuenta si <see cref="FirmaBaulCobertura.Aplica"/> lo permite.</b>
    /// Esta columna resolvía el baúl por su cuenta: bastaba con encontrar la llave de la persona en el
    /// diccionario, sin mirar si el actor era jurídico ni qué mecanismo de firma eligió el gestor. Con la
    /// HU #11667 el chip de identidad de la MISMA fila pasó a respetar el mecanismo, y las dos superficies
    /// contiguas se contradecían: chip «pendiente» y columna «firmado» para un actor jurídico con
    /// <c>mecanismoFirma = identidad</c> y baúl vigente. Es la raíz del Bug #11141 — consumidores que
    /// resuelven el baúl por su cuenta en vez de delegar en el predicado único—, así que aquí también se
    /// delega. Cuando el baúl no procede, no cuenta <i>en ninguno de los dos sentidos</i>: ni acredita ni
    /// rechaza, y la parte queda a merced de su validación de identidad. Coste: cero consultas nuevas.</para>
    ///
    /// <para>Bug #13194 (P4, D1) — la asimetría de la HU #11667 se cerró en el origen de las claves: el
    /// diccionario ya solo trae firmas de tenants con <c>signature_vault_enabled</c> activo, así que con el
    /// interruptor apagado la columna deja de pintar «Firmado» por baúl (como el paso de identidad y el
    /// gate). La validación propia del rechazo exige ahora coincidencia ESTRICTA de documento.</para>
    ///
    /// <para><b>Reporte 2026-09-03 — el rechazo NO puede sobrevivir a un cambio de persona.</b> El chequeo
    /// de rechazo miraba <c>PartyRole</c> con <c>Any(...)</c> sobre TODO el historial: al reemplazar al
    /// representante legal de la parte (correo distinto → HU #10880 expira la validación previa y reenvía
    /// una nueva), la fila vieja del representante ANTERIOR seguía teniendo <c>PartyRole = parte</c> y
    /// <c>Expirado</c>, así que seguía marcando «Rechazado» al representante NUEVO aunque a este nunca se
    /// le hubiera enviado nada — mientras el wizard, que sí correlaciona por actor/documento, mostraba
    /// «Pendiente de validación». Ahora se mira solo la fila MÁS RECIENTE que corresponda al documento del
    /// sujeto ACTUAL (<see cref="BiometricRules.DocumentoCoincide"/>, la misma defensa que ya usaba el gate
    /// de identidad para este mismo problema), no cualquier fila histórica del rol.</para>
    /// </summary>
    private static string? DeriveFirmaParte(
        ProcedureInstance e,
        IReadOnlyList<string> partesIdentidad,
        string parte,
        IReadOnlySet<string> identidadAprobadaPartes,
        IReadOnlyDictionary<string, bool> firmaBaulPorPersona)
    {
        // ADR-0051 — la columna solo acredita a las partes que el tipo manda a validar. Antes se
        // preguntaba por la familia y el corte solo contemplaba al vendedor: el comprador se daba por
        // presente SIEMPRE, así que un TRASPASO_UNILATERAL mostraba «pendiente» eterno en una parte
        // que ese trámite nunca convoca.
        if (!PartesDeclaradas.Incluye(partesIdentidad, parte))
            return null;

        var actor = e.Actors.FirstOrDefault(a =>
            string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase));

        return DeriveFirmaActor(e, parte, actor, identidadAprobadaPartes.Contains(parte), firmaBaulPorPersona);
    }

    /// <summary>
    /// Acreditación de UN actor de la parte, con la precedencia de <see cref="DeriveFirmaParte"/>:
    /// <paramref name="acreditado"/> (identidad aprobada) o baúl vigente → firmado; VID propia rechazada/expirada
    /// → rechazado (un baúl vencido/inactivo ya no rechaza); si no, pendiente. La usa la columna de la parte (con su principal y el
    /// veredicto «todos firman») y el desplegable de copropietarios (ADR-0053, actor por actor).
    /// </summary>
    private static string DeriveFirmaActor(
        ProcedureInstance e,
        string parte,
        ProcedureInstanceActor? actor,
        bool acreditado,
        IReadOnlyDictionary<string, bool> firmaBaulPorPersona)
    {
        // Sujeto de identidad ACTUAL de esta parte (el representante legal cuando el actor es jurídico).
        // Se resuelve una sola vez y se reusa para el baúl y para filtrar las validaciones propias: ambos
        // deben acreditar/rechazar a la persona que hoy ocupa el rol, no a quien lo ocupó antes.
        var subject = actor is not null ? IdentitySubjectResolver.For(actor) : null;

        // Firma del baúl de la PERSONA que acredita a esta parte, resuelta con la misma llave que la
        // identidad. Bug #11670: solo se mira si el baúl PROCEDE para este actor —actor jurídico y
        // mecanismo de firma compatible—, el mismo predicado que usan el gate de radicación, el chip del
        // listado y el FUR.
        bool? baulVigente = null;
        if (FirmaBaulCobertura.Aplica(actor)
            && !string.IsNullOrWhiteSpace(subject?.TipoDocumento)
            && !string.IsNullOrWhiteSpace(subject?.NumeroDocumento))
        {
            var key = BiometricRules.IdentidadKey(
                e.TenantId, subject!.TipoDocumento, subject.NumeroDocumento);
            if (firmaBaulPorPersona.TryGetValue(key, out var vigente))
                baulVigente = vigente;
        }

        if (acreditado || baulVigente == true)
            return FirmaParteEstados.Firmado;

        // Rechazo explícito de la identidad de ESTA parte: la fila MÁS RECIENTE cuyo rol y documento
        // correspondan al sujeto actual (no cualquier fila histórica de quien ocupó el rol antes).
        var ultimaPropia = e.BiometricValidations
            .Where(v => string.Equals(v.PartyRole, parte, StringComparison.OrdinalIgnoreCase)
                && BiometricRules.DocumentoCoincide(v, subject?.TipoDocumento, subject?.NumeroDocumento))
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefault();
        var rechazada = ultimaPropia?.Status is BiometricEstados.Rechazado or BiometricEstados.Expirado;

        // Un baúl vencido/inactivo (baulVigente == false) ya NO rechaza: solo una VID propia rechazada/expirada.
        return rechazada
            ? FirmaParteEstados.Rechazado
            : FirmaParteEstados.Pendiente;
    }

    /// <summary>
    /// HU #11055 — adjunto del expediente consolidado del wizard (tipo <c>consolidado</c>) ya generado,
    /// o <c>null</c> si no existe. El id viaja en el resumen para que la fila lo previsualice con el
    /// endpoint de URL prefirmada sin consultar los adjuntos del trámite (una petición por fila).
    /// <para>
    /// Es el consolidado del GESTOR, no el <c>consolidado_maestro</c> del organismo de tránsito: son
    /// dos documentos distintos y el listado de operación muestra el primero.
    /// </para>
    /// </summary>
    private static Guid? DeriveConsolidadoAttachmentId(ProcedureInstance e) =>
        e.Attachments
            .Where(a => string.Equals(a.Tipo, ConsolidadoAttachmentTipo, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.UploadedAt)
            .FirstOrDefault()?.Id;

    private const string ConsolidadoAttachmentTipo = "consolidado";

    /// <summary>
    /// Motivo (texto libre) de la última transición REAL a <c>rechazado</c> (p. ej. entregado→rechazado
    /// del OT/Quipux). Se excluyen entradas auditoría <c>rechazado→rechazado</c> (activar subsanación),
    /// para no mostrar textos del operador como "Subsanación iniciada…".
    /// </summary>
    private static string? DeriveUltimoRechazoMotivo(ProcedureInstance e)
    {
        var latest = e.StatusHistory
            .Where(h => string.Equals(h.ToStatus, TramiteEstado.Rechazado, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(h.FromStatus, TramiteEstado.Rechazado, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(h.Reason))
            .OrderByDescending(h => h.ChangedAt)
            .ThenByDescending(h => h.Id)
            .FirstOrDefault();
        return latest?.Reason?.Trim();
    }

    /// <summary>
    /// Estado agregado de la validación de identidad para los chips del listado (HU #10350): <c>aprobado</c>
    /// si TODAS las partes requeridas tienen una validación aprobada; <c>en_proceso</c> si alguna relevante
    /// está enviada/en proceso; <c>rechazado</c> si alguna relevante quedó rechazada/expirada; <c>null</c> si
    /// no hay ninguna validación iniciada. En matrícula la única parte (comprador) puede venir con
    /// <c>Parte</c> null o "comprador".
    ///
    /// <para>ADR-0051 — las partes requeridas son las que declara <c>biometricActors</c>, no las de la
    /// familia: en <c>TRASPASO_UNILATERAL</c> es solo el vendedor, y exigirle también al comprador
    /// dejaba el chip clavado en «sin iniciar» aunque el propietario ya hubiera validado.</para>
    /// </summary>
    private static string? DeriveIdentityStatus(
        ProcedureInstance e, string[] partes, IReadOnlySet<string> identidadAprobadaPartes)
    {

        // Aprobado PER-PERSONA: TODAS las partes requeridas tienen identidad vigente aprobada (referenciada,
        // aunque el trámite no tenga fila propia). Se evalúa ANTES de mirar filas locales, porque un trámite
        // que referencia una identidad de otro trámite no tiene validaciones propias.
        if (partes.All(identidadAprobadaPartes.Contains))
            return BiometricEstados.Aprobado;

        // Estados NO terminales/aprobados sí dependen de las validaciones PROPIAS del trámite (una captura en
        // curso o rechazada vive en su instancia): en_proceso / rechazado / sin iniciar.
        //
        // Filas SIN rol (legacy de matrícula) solo se atribuyen cuando la ÚNICA parte requerida es el
        // comprador — mismo criterio que ya aplica `BiometricaCommand` al listar. Con cualquier otra
        // combinación (traspaso, y también el TRASPASO_UNILATERAL de una sola parte vendedora) se
        // exige coincidencia exacta de rol, para no atribuirle a una parte la captura de otra.
        var legacySinRol = partes.Length == 1
            && string.Equals(partes[0], BuyerActorType, StringComparison.OrdinalIgnoreCase);
        bool Relevant(ProcedureInstanceBiometricValidation v) =>
            partes.Any(p => string.Equals(v.PartyRole, p, StringComparison.OrdinalIgnoreCase))
            || (legacySinRol && v.PartyRole is null);

        var relevant = e.BiometricValidations.Where(Relevant).ToList();
        if (relevant.Count == 0)
            return null;

        if (relevant.Any(v => v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso))
            return BiometricEstados.EnProceso;

        if (relevant.Any(v => v.Status is BiometricEstados.Rechazado or BiometricEstados.Expirado))
            return BiometricEstados.Rechazado;

        return null;
    }

    /// <summary>
    /// Firma de la compraventa pendiente: alguna de las partes firmantes aún no tiene su firma
    /// <c>firmada</c>. Donde no hay compraventa que firmar → siempre false.
    ///
    /// <para>ADR-0051 — las dos preguntas las responde el TIPO, no la familia: si el expediente
    /// autogenera compraventa (<c>generatesSaleDocument</c>, ADR-0035) y quiénes la firman
    /// (<c>signatureActors</c>). <c>TRASPASO_UNILATERAL</c> es de familia traspaso y NO genera
    /// compraventa —el locatario ya tenía el vehículo por el contrato de leasing—, así que con el
    /// criterio anterior el listado le reclamaba para siempre la firma de un documento inexistente.</para>
    /// </summary>
    private static bool DeriveSignaturePending(ProcedureInstance e, ProcedureTypeGateProfile profile)
    {
        if (!profile.GeneratesSaleDocumentAllowed(e.ProcedureType?.Family))
            return false;

        bool Firmada(string parte) => e.Signatures.Any(s =>
            string.Equals(s.Parte, parte, StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.DocTipo, SignatureDocTipos.Compraventa, StringComparison.OrdinalIgnoreCase)
            && s.Estado == SignatureEstados.Firmada);

        return !PartesDeclaradas.Firma(profile).All(Firmada);
    }

    /// <summary>
    /// Computa (PasoActual, TotalPasos) reusando el estado server-driven del wizard
    /// (<see cref="GetWizardStateHandler.ComputeState"/>) — misma fuente de verdad que los gates
    /// (VIN consultado, documentos obligatorios, comprador presente, biométrica aprobada, FUR generado).
    /// <para><c>PasoActual</c> = paso ACTIVO (1-based) = la "frontera" del flujo: el primer paso aún
    /// no <c>complete</c>. Es donde el wizard reanuda (Track B), de modo que la columna "Paso" del
    /// listado coincide con el paso en que se abre el trámite. Si todos los pasos están completos, o
    /// la instancia ya está radicada (Submitted o posterior), se reporta <c>PasoActual = TotalPasos</c>.</para>
    /// </summary>
    private static (int PasoActual, int TotalPasos) ComputeProgress(WizardStateDto state, string status)
    {
        var total = state.TotalSteps;

        if (!string.Equals(status, TramiteEstado.Borrador, StringComparison.OrdinalIgnoreCase))
            return (total, total);

        // Frontera = primer paso no completo (mismo criterio que frontierIndex del frontend).
        // PasoActual 1-based = frontera + 1; si no hay incompletos, el último paso.
        var frontier = state.Steps
            .ToList()
            .FindIndex(s => !string.Equals(s.Status, "complete", StringComparison.Ordinal));
        var paso = frontier < 0 ? total : Math.Min(frontier + 1, total);
        return (paso, total);
    }

    private static string? Field(Dictionary<string, string?> fv, string key) =>
        fv.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
}

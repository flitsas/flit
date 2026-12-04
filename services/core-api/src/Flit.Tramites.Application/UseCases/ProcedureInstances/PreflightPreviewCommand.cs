using System.Collections.Concurrent;
using System.Text.Json;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Flit.Tramites.Domain.Enums;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// CF-02 (HU #10879, AC3) — consulta del vehículo del PASO 1 cuando el trámite todavía NO existe.
/// Lleva el identificador capturado por el operador (VIN en matrícula inicial, placa + documento del
/// propietario en traspaso) y NO referencia ninguna instancia.
/// </summary>
public sealed record PreflightPreviewRequest(
    Guid TenantId,
    string Modalidad,
    string? Vin,
    string? Plate,
    string? OwnerDocumentType,
    string? OwnerDocumentNumber,
    /// <summary>
    /// HU #11199 — secretaría elegida en el primer paso. OBLIGATORIA en matrícula inicial: sin ella
    /// no se consulta el VIN. En traspaso llega nula (el organismo lo impone el RUNT, HU #11200).
    /// </summary>
    Guid? TransitOfficeId = null,
    /// <summary>
    /// ADR-0050 — <c>code</c> del tipo elegido. Decide qué identificador exige la consulta; sin él
    /// se cae a la familia heredada, que solo distingue matrícula de traspaso.
    /// </summary>
    string? ProcedureTypeCode = null,
    /// <summary>
    /// Forzar matrícula — el Admin FLIT (SuperAdmin) pide seguir pese al bloqueo «ya matriculado». El
    /// ENDPOINT es quien lo habilita (solo lo pone en <c>true</c> si el llamador es SuperAdmin); este
    /// handler no conoce roles. Solo salta bloqueos forzables (RUNT ACTIVO / APROBADO_FLIT).
    /// </summary>
    bool ForzarMatricula = false,
    /// <summary>
    /// Token del 422 forzable previo (<see cref="VehicleStateBlock.PreviewToken"/>). Solo se usa con
    /// <see cref="ForzarMatricula"/> en matrícula inicial: reusa la consulta guardada en vez de llamar al
    /// proveedor. Token ausente, vencido, de otro tenant o de otro VIN ⇒ se consulta de nuevo.
    /// </summary>
    string? PreviewToken = null,
    /// <summary>
    /// El llamador PODRÍA forzar la matrícula (lo calcula el endpoint: SuperAdmin). Solo entonces el 422
    /// forzable guarda la consulta cruda y devuelve su token; para cualquier otro rol no se guarda nada.
    /// </summary>
    bool PuedeForzar = false);

/// <summary>Atributo del vehículo hidratado por la consulta, en la forma que ya consume el wizard.</summary>
public sealed record PreflightPreviewFieldDto(string FieldKey, string? ValueText, string? ValueJson);

/// <summary>
/// Semáforo del paso 1 sin trámite creado. <see cref="PreviewToken"/> identifica la consulta guardada
/// en el servidor: al avanzar al paso 2 se envía de vuelta para crear el trámite REUSANDO esta consulta,
/// sin volver a llamar al proveedor externo (AC5).
/// </summary>
public sealed record PreflightPreviewDto(
    string PreviewToken,
    string Overall,
    IReadOnlyList<PreflightCheckDto> Checks,
    string? Provider,
    DateTimeOffset CreatedAt,
    IReadOnlyList<PreflightPreviewFieldDto> VehicleFields,
    /// <summary>
    /// Epic #12550 — ruta de la matrícula inicial que decide el RUNT (<see cref="MatriculaRuta"/>):
    /// <c>corta</c> con placa, <c>larga</c> sin ella. <c>null</c> fuera de matrícula inicial.
    /// </summary>
    string? Route = null,
    /// <summary>
    /// Organismo ante el que se radica la Ruta Corta: el que el RUNT reporta para el vehículo, ya
    /// resuelto contra los habilitados de la compañía. <c>null</c> en Ruta Larga (lo elige el gestor) y
    /// en la Corta cuando el RUNT no dijo organismo (el gestor lo elige, caso no visto en capturas).
    /// </summary>
    PreflightPreviewTransitOfficeDto? TransitOffice = null,
    /// <summary>
    /// HU9 (Caso C 2026-11-09) — grupo de placa de <c>vehicle_class</c> consultado: <c>CARRO</c> |
    /// <c>MOTO</c> | <c>MOTOCARRO</c> | <c>REMOLQUE</c> | <c>MAQUINARIA</c> | <c>null</c> (vacía, «SIN CLASE» o desconocida).
    /// Misma regla que la bandeja OT (HU8), vía <see cref="IVehiclePlateGroupResolver"/>.
    /// </summary>
    string? GrupoPlaca = null);

/// <summary>Organismo resuelto para la Ruta Corta, en la forma que el paso 1 pinta y la creación reconfirma.</summary>
public sealed record PreflightPreviewTransitOfficeDto(Guid Id, string Code, string Name, string? CityName);

/// <summary>
/// Consulta de vehículo ya resuelta, lista para inyectarse en <see cref="RunPreflightHandler"/> cuando
/// la instancia ya existe. Solo cubre el tramo del VEHÍCULO: el resto de checks (comparendos, VIN con
/// matrícula previa, duplicidad) se recalcula siempre contra la instancia real.
/// </summary>
public sealed record PreflightVehicleSnapshot(
    IReadOnlyList<PreflightCheckDto> Checks,
    IReadOnlyList<HydratedField> HydratedFields,
    IReadOnlyList<string> Providers)
{
    /// <summary>
    /// Bug #13304 — única fuente del mapeo <c>ConsultationResult → snapshot</c>: la usan el preflight
    /// (consulta fresca) y la fachada gRPC de ICT, para que la consulta reutilizada sea idéntica a la
    /// que habría hecho el preflight. Deja fuera <c>RawPayload</c> y <c>Certifications</c>.
    /// </summary>
    public static PreflightVehicleSnapshot FromConsultation(ConsultationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new PreflightVehicleSnapshot(
            result.Checks
                .Select(c => new PreflightCheckDto(c.Key, c.Label, c.Status, c.Source, c.Message, c.Details, c.Datos))
                .ToList(),
            result.HydratedFields.ToList(),
            [result.Provider]);
    }

    /// <summary>
    /// Bug #13304 (M-1) — copia con solo los <see cref="PreflightVehicleSnapshotAllowList.FieldKeys"/> y los
    /// <see cref="PreflightVehicleSnapshotAllowList.CheckKeys"/> que puede producir la consulta de vehículo;
    /// el resto se descarta en silencio. La aplica el camino ICT al emitir y al recibir el snapshot, para que
    /// un JSON alterado no pueda sobrescribir OT, titular ni actores, ni inyectar checks del preflight. El
    /// wizard (precomputed del preview) no la usa.
    /// </summary>
    public PreflightVehicleSnapshot SoloClavesDeVehiculo() => new(
        Checks
            .Where(c => c?.Key is not null && PreflightVehicleSnapshotAllowList.CheckKeys.Contains(c.Key))
            .ToList(),
        HydratedFields
            .Where(f => f?.FieldKey is not null && PreflightVehicleSnapshotAllowList.FieldKeys.Contains(f.FieldKey))
            .ToList(),
        Providers);
}

/// <summary>
/// Bug #13304 (M-1) — fuente única de lo que una consulta de vehículo puede traer: unión literal de lo que
/// emiten los mappers de vehículo (<see cref="KyverumRuntVehicleResultMapper"/>, <see cref="VerifikResultMapper"/>,
/// <see cref="IntempoVehicleResultMapper"/>, con <see cref="RuntGarantiasMobiliarias"/>) más los checks de
/// «no encontrado», error y entrada de sus proveedores y de la cadena. Si un mapper añade una clave, se añade
/// aquí: el test de deriva <c>PreflightVehicleSnapshotAllowListTests</c> falla si no.
/// </summary>
public static class PreflightVehicleSnapshotAllowList
{
    /// <summary>Claves de <c>HydratedField</c> que los mappers de vehículo pueden hidratar.</summary>
    public static readonly IReadOnlySet<string> FieldKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Kyverum siembra el tipo de documento del propietario (HU #10478) y los tres el organismo del RUNT.
        "owner_document_type",
        "transit_office_name",
        VehicleFieldKeys.Plate,
        VehicleFieldKeys.Vin,
        VehicleFieldKeys.Year,
        VehicleFieldKeys.Brand,
        VehicleFieldKeys.Line,
        VehicleFieldKeys.Color,
        VehicleFieldKeys.Class,
        VehicleFieldKeys.Fuel,
        VehicleFieldKeys.EngineDisplacement,
        VehicleFieldKeys.State,
        VehicleFieldKeys.Service,
        VehicleFieldKeys.BodyType,
        VehicleFieldKeys.Chassis,
        VehicleFieldKeys.EngineNumber,
        VehicleFieldKeys.Series,
        VehicleFieldKeys.Passengers,
        VehicleFieldKeys.Axles,
        "vehicle_weight",
        "vehicle_height",
        "vehicle_width",
        "vehicle_length",
        "vehicle_tires",
        "vehicle_traction",
        "vehicle_registration_date",
        RuntGravamenSignal.GravamenesKey,
        RuntGravamenSignal.PrendasKey,
        RuntGravamenSignal.DetalleKey,
        RuntGarantiasMobiliarias.NombreAcreedorKey,
        RuntGravamenSignal.PrendarioKey,
        RuntGravamenSignal.LimitacionesKey,
        "soat_vencimiento",
        "soat_aseguradora",
        "soat_poliza",
        "soat_expedicion",
        "soat_vigencia",
        SoatGate.FieldKey,
        "rtm_vencimiento",
        "rtm_estado",
        "rtm_numero",
        "rtm_expedicion",
        "rtm_entidad",
    };

    /// <summary>Claves de <c>ConsultationCheck</c> que emite la consulta de vehículo (mappers, proveedores y cadena).</summary>
    public static readonly IReadOnlySet<string> CheckKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "estado_vehiculo",
        "soat",
        "tecnomecanica",
        VehiclePrendaPolicy.GravamenCheckKey,
        KyverumRuntVehicleResultMapper.CheckMatriculaPreviaRunt,
        // «No encontrado» de los proveedores y salidas de error/entrada de proveedor, cadena y gateway.
        "vehiculo",
        "provider",
        "input",
        "gateway",
    };
}

/// <summary>
/// Bug #13304 — formato del snapshot de vehículo que viaja opaco por ICT
/// (<c>ConsultationReply.vehicle_snapshot_json</c> → <c>PrecomputedVehicleConsultation.snapshot_json</c>).
/// core-api lo produce y lo consume con las MISMAS opciones; core-ict nunca lo interpreta. Contiene PII
/// (titular, acreedor): no se loguea.
/// </summary>
public static class PreflightVehicleSnapshotJson
{
    /// <summary>Bug #13304 (L-2) — tope del texto recibido, en bytes UTF-8, antes de deserializar.</summary>
    public const int MaxSnapshotBytes = 256 * 1024;

    /// <summary>Bug #13304 (L-2) — profundidad máxima explícita (un snapshot real no pasa de 5 niveles).</summary>
    public const int MaxDepth = 16;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { MaxDepth = MaxDepth };

    public static string Serialize(PreflightVehicleSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(snapshot, Options);
    }

    /// <summary>
    /// <c>false</c> si el texto está vacío, supera <see cref="MaxSnapshotBytes"/>, no es JSON, anida más de
    /// <see cref="MaxDepth"/> niveles o no trae checks/campos/proveedores.
    /// </summary>
    public static bool TryDeserialize(string? json, out PreflightVehicleSnapshot? snapshot)
    {
        snapshot = null;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        // Cota barata primero (cada carácter ocupa al menos 1 byte UTF-8); conteo exacto solo si hace falta.
        if (json.Length > MaxSnapshotBytes || System.Text.Encoding.UTF8.GetByteCount(json) > MaxSnapshotBytes)
            return false;

        try
        {
            var parsed = JsonSerializer.Deserialize<PreflightVehicleSnapshot>(json, Options);
            if (parsed?.Checks is null || parsed.HydratedFields is null || parsed.Providers is null)
                return false;

            snapshot = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }
}

/// <summary>
/// Custodia server-side de las consultas del paso 1 mientras el trámite aún no existe. El payload
/// NUNCA viaja por el cliente (solo el token), así que la creación del trámite no confía en datos
/// suministrados por el navegador.
/// </summary>
public interface IPreflightPreviewStore
{
    /// <summary>
    /// Guarda la consulta y devuelve el token con el que se recupera. <paramref name="bindingKey"/> (p. ej. el
    /// VIN normalizado consultado) opcional: si se guarda, <see cref="TryTake"/> solo entrega la consulta a
    /// quien presente la misma llave.
    /// </summary>
    string Save(Guid tenantId, PreflightVehicleSnapshot snapshot, string? bindingKey = null);

    /// <summary>
    /// Consume (one-shot) la consulta del token. <c>null</c> si no existe, expiró o pertenece a otro
    /// tenant: el llamador degrada a consulta fresca, nunca falla por esto.
    /// </summary>
    PreflightVehicleSnapshot? TryTake(Guid tenantId, string? token, string? bindingKey = null);

    /// <summary>
    /// Consume la consulta MÁS RECIENTE guardada con esa <paramref name="bindingKey"/> en el tenant (sin
    /// necesitar el token). La usa «Forzar matrícula» de un trámite ya creado: el preflight que lo bloqueó
    /// dejó su consulta guardada por instancia+VIN. <c>null</c> si no hay ninguna vigente.
    /// </summary>
    PreflightVehicleSnapshot? TryTakeByBinding(Guid tenantId, string bindingKey);
}

/// <summary>
/// Implementación en memoria del proceso, con expiración por TTL. Suficiente porque la ventana de vida
/// es la de un paso del wizard (minutos) y la ausencia del token degrada a consulta fresca — en un
/// despliegue multi-instancia el peor caso es repetir la consulta al RUNT, nunca un dato incorrecto.
/// </summary>
public sealed class InMemoryPreflightPreviewStore : IPreflightPreviewStore
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    private sealed record Entry(Guid TenantId, PreflightVehicleSnapshot Snapshot, DateTimeOffset ExpiresAt, string? BindingKey);

    public string Save(Guid tenantId, PreflightVehicleSnapshot snapshot, string? bindingKey = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var now = DateTimeOffset.UtcNow;
        PurgeExpired(now);

        var token = Guid.NewGuid().ToString("N");
        _entries[token] = new Entry(tenantId, snapshot, now.Add(Ttl), bindingKey);
        return token;
    }

    public PreflightVehicleSnapshot? TryTake(Guid tenantId, string? token, string? bindingKey = null)
    {
        if (string.IsNullOrWhiteSpace(token) || !_entries.TryGetValue(token, out var peek))
            return null;

        // Tenant o llave que no coinciden: no se entrega NI se consume (el token legítimo sigue vivo).
        if (peek.TenantId != tenantId)
            return null;

        if (bindingKey is not null && !string.Equals(peek.BindingKey, bindingKey, StringComparison.Ordinal))
            return null;

        if (!_entries.TryRemove(token, out var entry))
            return null;

        if (DateTimeOffset.UtcNow >= entry.ExpiresAt)
            return null;

        return entry.Snapshot;
    }

    public PreflightVehicleSnapshot? TryTakeByBinding(Guid tenantId, string bindingKey)
    {
        if (string.IsNullOrWhiteSpace(bindingKey))
            return null;

        var now = DateTimeOffset.UtcNow;
        PreflightVehicleSnapshot? latest = null;
        var latestExpiry = DateTimeOffset.MinValue;
        foreach (var (key, entry) in _entries)
        {
            if (entry.TenantId != tenantId
                || !string.Equals(entry.BindingKey, bindingKey, StringComparison.Ordinal))
                continue;

            // Se consumen todas las de esa llave (las viejas ya no sirven); solo se entrega la más reciente vigente.
            if (_entries.TryRemove(key, out _) && now < entry.ExpiresAt && entry.ExpiresAt >= latestExpiry)
            {
                latest = entry.Snapshot;
                latestExpiry = entry.ExpiresAt;
            }
        }

        return latest;
    }

    private void PurgeExpired(DateTimeOffset now)
    {
        foreach (var (key, entry) in _entries)
        {
            if (now >= entry.ExpiresAt)
                _entries.TryRemove(key, out _);
        }
    }
}

/// <summary>
/// CF-02 (HU #10879, AC3/AC4) — corre la consulta del vehículo y las precondiciones de entrada SIN
/// crear ni tocar ninguna instancia, para que el paso 1 del wizard funcione antes de que el trámite
/// exista. Reusa las MISMAS reglas que <see cref="RunPreflightHandler"/> (política de bloqueo por
/// compañía/OT, endurecimiento de <c>estado_vehiculo</c> en matrícula, duplicidad por familia y
/// precondición registral) para que el semáforo del paso 1 no diverja del que se persiste al crear.
///
/// <para>Lo que NO hace, por no haber instancia: hidratar field_values, fijar el OT desde el RUNT y
/// persistir el snapshot. Todo eso ocurre en <see cref="RunPreflightHandler"/> al crear el trámite
/// (AC5), reusando la consulta guardada en <see cref="IPreflightPreviewStore"/>.</para>
/// </summary>
public sealed class RunPreflightPreviewHandler(
    IProcedureInstanceRepository repo,
    IConsultationProviderRegistry registry,
    IConsultationProviderChainResolver chainResolver,
    IConsultationTenantOverrideProvider overrideProvider,
    IConsultationRestrictionPolicy restrictionPolicy,
    IPreflightPreviewStore previewStore,
    ITransitOfficeResolver transitOfficeResolver,
    IConsultationBlockingPolicy? blockingPolicy = null,
    TramiteValidationPolicy? validationPolicy = null,
    IOtOperabilityGate? otOperability = null,
    IProcedureTypeRepository? typeRepo = null,
    IVehiclePlateGroupResolver? plateGroupResolver = null)
{
    private readonly IConsultationBlockingPolicy _blockingPolicy =
        blockingPolicy ?? NullConsultationBlockingPolicy.Instance;

    // HU9 (Caso C 2026-11-09) — grupo de placa de la clase consultada (regla de HU8 vía Infrastructure).
    // Sin inyectar (tests que no lo ejercitan) ⇒ grupoPlaca null: el wizard cae a sus listas exactas.
    private readonly IVehiclePlateGroupResolver? _plateGroupResolver = plateGroupResolver;

    // HU #11200 — el gate del paso 1 comprueba lo MISMO que el de radicación: grant vigente (resolver)
    // + organismo operativo en la plataforma (esta compuerta). Si comprobara menos, el paso 1 dejaría
    // pasar trámites que la radicación rechaza, que es justamente lo que la HU viene a evitar. Sin
    // inyectar ⇒ permisivo, para no bloquear a los tests que no ejercitan la operabilidad.
    private readonly IOtOperabilityGate _otOperability = otOperability ?? NullOtOperabilityGate.Instance;

    // HU #10970 — mismos modos por ambiente que RunPreflightHandler: el paso 1 del wizard no puede
    // divergir del preflight que se persiste al crear el trámite. Sin inyectar ⇒ bloqueo duro.
    private readonly TramiteValidationPolicy _validationPolicy =
        validationPolicy ?? TramiteValidationPolicy.BlockAll;

    public async Task<(PreflightPreviewDto? Result, string? Error, Guid? ExistingProcedureInstanceId, VehicleStateBlock? VehicleState)> HandleAsync(
        PreflightPreviewRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // ADR-0050 — el tipo elegido manda sobre la familia heredada.
        ProcedureType? procedureType = null;
        if (typeRepo is not null && !string.IsNullOrWhiteSpace(request.ProcedureTypeCode))
        {
            procedureType = await typeRepo
                .GetByCodePublishedAsync(request.ProcedureTypeCode!.Trim(), ct)
                .ConfigureAwait(false);
            if (procedureType is null)
                return (null, "procedure_type_not_found", null, null);
        }

        var modalidad = procedureType is not null
            ? ProcedureFamilyCodes.FromCodeOrOtros(procedureType.Family)
            : ProcedureFamilyCodes.FromCodeOrLegacyModalidad(request.Modalidad);
        if (modalidad is null)
            return (null, "modalidad_not_available", null, null);

        // Qué identificador pide la consulta lo declara el tipo (`entryMode`): un trámite de la
        // familia OTROS entra por placa, y por familia habría pedido un VIN que el vehículo ya
        // matriculado no es lo que lo identifica.
        var perfil = ProcedureTypeGateProfile.FromJson(procedureType?.GateProfile);
        var esMatricula = procedureType is not null
            ? string.Equals(perfil.EntryMode, "VIN", StringComparison.OrdinalIgnoreCase)
            : modalidad == ProcedureFamily.Matriculas;
        var vin = Trim(request.Vin);
        var plate = Trim(request.Plate);

        // El identificador de la familia es obligatorio: sin él no hay nada que consultar (el
        // frontend ya lo valida, pero el contrato no puede depender de eso).
        if (esMatricula ? vin is null : plate is null)
            return (null, "identificador_requerido", null, null);

        // HU #11199 (AC2/AC5) — en MATRÍCULA INICIAL la secretaría es requisito para consultar: sin ella
        // no se gasta la consulta al RUNT. Se confirma contra los grants y el catálogo (AC3) porque la
        // lista pudo cargarse antes de que un administrador desactivara el organismo o revocara el grant.
        // En traspaso no aplica: allí el organismo lo impone el RUNT y se valida después (HU #11200).
        // El organismo es OPCIONAL en la consulta: el paso 1 pregunta dónde se radica DESPUÉS de
        // identificar el vehículo, y exigirlo aquí obligaba a elegirlo a ciegas. Cuando llega se
        // valida igual que antes (grants + catálogo + operabilidad, AC3); cuando no, las políticas
        // de abajo caen a los valores del tenant — exactamente lo que ya hacía traspaso, que nunca
        // trae organismo en este punto.
        //
        // El requisito NO desaparece: `CreateFromConsultaCommand` sigue cortando con
        // `transit_office_required` al crear el trámite, que es cuando el organismo tiene que
        // quedar guardado. Aquí solo se consulta el RUNT y no se persiste nada.
        // Un radicado de cuenta invierte el orden: el organismo de DESTINO no depende del vehículo
        // —es a dónde se lleva la cuenta— y sin él la consulta no tiene sentido, porque el destino es
        // quien aprueba. Así que aquí sí es requisito previo, y se rechaza antes de gastar el RUNT.
        var eligeElOperador = perfil.OperatorChoosesTransitOffice();
        var destinoObligatorio = eligeElOperador && !esMatricula;

        ResolvedTransitOffice? secretaria = null;
        if (request.TransitOfficeId is { } elegido && elegido != Guid.Empty)
        {
            if (esMatricula || eligeElOperador)
            {
                secretaria = await transitOfficeResolver
                    .ResolveEnabledByIdAsync(request.TenantId, elegido, ct)
                    .ConfigureAwait(false);
                if (secretaria is null
                    || !await _otOperability.IsOperableAsync(secretaria.Id, ct).ConfigureAwait(false))
                    return (null, TransitOfficeSelectionPolicy.UnavailableErrorCode, null, null);
            }
        }
        else if (destinoObligatorio)
        {
            return (null, TransitOfficeSelectionPolicy.RequiredErrorCode, null, null);
        }

        var fieldValues = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (Trim(request.OwnerDocumentType) is { } docType) fieldValues["owner_document_type"] = docType;
        if (Trim(request.OwnerDocumentNumber) is { } docNumber) fieldValues["owner_document_number"] = docNumber;

        // CF-01 PRIMERO, antes de gastar la consulta externa: la duplicidad se decide solo con la llave
        // de la familia (VIN o placa), que ya tenemos. Consultar el RUNT para luego descartar el
        // resultado por duplicidad quemaba una consulta de pago en cada intento y retrasaba el aviso.
        // HU #10970 — este atajo solo tiene sentido en modo block (es el único que descarta la corrida).
        // En warn/off la consulta externa se hace igual, así que la duplicidad se evalúa más abajo, una
        // sola vez, junto con el resto de los checks.
        if (_validationPolicy.DuplicateActiveProcedure == TramiteValidationMode.Block)
        {
            var duplicateBeforeQuery = await FindDuplicateActiveProcedureAsync(
                modalidad.Value, request.TenantId, vin, plate, ct);
            if (duplicateBeforeQuery is not null)
                return (null, InitialProcedureValidationGate.DuplicateActiveProcedure, duplicateBeforeQuery, null);
        }

        var tenantOverride = await overrideProvider.GetAsync(request.TenantId, ct);
        // HU #11199 — en matrícula la secretaría YA se conoce en el paso 1, así que las políticas por OT
        // se resuelven contra el organismo real y el semáforo del paso 1 deja de divergir del que se
        // persiste al crear el trámite. En traspaso el OT aún no se conoce (lo trae el RUNT en la
        // consulta que viene justo después) y ambas políticas siguen cayendo a su default —permisivo en
        // restricciones, defaults por criterio en bloqueo—, igual que antes.
        var restrictions = await restrictionPolicy.GetAsync(request.TenantId, secretaria?.Id, ct);
        var blockingRules = await _blockingPolicy.GetAsync(request.TenantId, secretaria?.Id, ct);

        var checks = new List<PreflightCheckDto>();
        var providersUsed = new SortedSet<string>(StringComparer.Ordinal);

        // Tramo del vehículo aislado: es el ÚNICO que se guarda para reusar al crear el trámite.
        var vehicleChecks = new List<PreflightCheckDto>();
        var vehicleProviders = new SortedSet<string>(StringComparer.Ordinal);
        // Forzar matrícula: el 422 forzable anterior dejó la consulta del VIN guardada (VehicleStateBlock.PreviewToken).
        // Con el token válido (mismo tenant y mismo VIN normalizado) se reusa y NO se vuelve a llamar al proveedor;
        // sin token / vencido / otro VIN ⇒ consulta fresca como siempre.
        var vinNormConsulta = esMatricula ? VinNormalizer.Normalize(vin) : null;
        PreflightVehicleSnapshot? reutilizada = null;
        if (esMatricula && request.ForzarMatricula && vinNormConsulta is not null
            && !string.IsNullOrWhiteSpace(request.PreviewToken))
        {
            reutilizada = previewStore.TryTake(request.TenantId, request.PreviewToken, vinNormConsulta);
        }

        var vehicleFields = await RunPreflightHandler.RunVehiculoAsync(
            chainResolver,
            vehicleChecks,
            vehicleProviders,
            esMatricula ? ConsultationKind.VehicleVin : ConsultationKind.VehiclePlate,
            instanceId: Guid.Empty,
            request.TenantId,
            vin,
            plate,
            fieldValues,
            tenantOverride,
            precomputed: reutilizada,
            ct);

        checks.AddRange(vehicleChecks);
        foreach (var p in vehicleProviders)
            providersUsed.Add(p);

        // HU #11200 — TRASPASO: el organismo no se elige, lo impone el RUNT (donde está matriculado el
        // vehículo). Lo que se adelanta al paso 1 es la comprobación de que ahí se puede radicar. Va
        // aquí, justo después de la consulta del vehículo y antes de los comparendos, para no gastar
        // consultas de un trámite que no va a poder seguir.
        // Se salta cuando el organismo lo ELIGE el operador: ahí el del RUNT es de dónde SALE la
        // cuenta, no a dónde va. Comprobar que la compañía puede radicar en él bloquearía justo el
        // caso normal de un radicado —irse de un organismo con el que no se opera— y el que sí
        // importa, el destino, ya se validó arriba contra los grants.
        if (!esMatricula && !eligeElOperador)
        {
            var bloqueoOt = await ValidarOrganismoDelRuntAsync(request.TenantId, vehicleFields, ct)
                .ConfigureAwait(false);
            if (bloqueoOt is not null)
                return (null, bloqueoOt, null, null);
        }

        VehicleStateBlock? vehicleStateBlock = null;

        if (esMatricula)
        {
            vehicleStateBlock = await DetectVinYaMatriculadoAsync(checks, request.TenantId, vin, ct);
        }
        else if (restrictions.IsDisabled(ConsultationRestrictionKinds.Fines))
        {
            RunPreflightHandler.AddOmittedCheck(
                checks, "simit_omitida", "Consulta de comparendos omitida", "No se consultaron los comparendos");
        }
        else
        {
            // HU #14221 — con el documento del propietario (PN/OT lo envían en el diagnóstico) se
            // consulta SIMIT por las mismas fuentes que FLIT 2 (FinesProviderResolver → core-consultas).
            // Sin documento el check queda en `unknown`, como cuando aún no hay actor.
            // Preview sin instancia: InstanceId vacío; TenantId sí (core-consultas exige empresa).
            RunPreflightHandler.ActorRef? propietario = null;
            if (Trim(request.OwnerDocumentType) is { } tipoDoc
                && Trim(request.OwnerDocumentNumber) is { } numeroDoc)
            {
                propietario = new RunPreflightHandler.ActorRef(tipoDoc, numeroDoc, null);
            }

            if (modalidad == ProcedureFamily.Traspaso)
            {
                // Propietario actual del vehículo = vendedor. El comprador se consulta en Actores.
                await RunPreflightHandler.RunSimitAsync(
                    registry, checks, providersUsed, "simit_vendedor", "SIMIT vendedor", propietario,
                    Guid.Empty, request.TenantId, tenantOverride, ct);
                await RunPreflightHandler.RunSimitAsync(
                    registry, checks, providersUsed, "simit_comprador", "SIMIT comprador", null,
                    Guid.Empty, request.TenantId, tenantOverride, ct);
            }
            else
            {
                // OTROS: un solo actor (propietario inscrito), igual que el preflight con instancia.
                await RunPreflightHandler.RunSimitAsync(
                    registry, checks, providersUsed, "simit_comprador", "SIMIT propietario", propietario,
                    Guid.Empty, request.TenantId, tenantOverride, ct);
            }
        }

        RunPreflightHandler.AplicarPoliticaDeBloqueo(checks, blockingRules);

        var bloqueoFlit = vehicleStateBlock;
        vehicleStateBlock ??= RunPreflightHandler.EndurecerEstadoVehiculoMatricula(
            checks, modalidad, _validationPolicy.VehicleRegistrationState, vehicleFields);

        // Forzar matrícula — mismo criterio que RunPreflightHandler: el SuperAdmin salta SOLO el bloqueo
        // «ya matriculado» (RUNT ACTIVO / APROBADO_FLIT); DESCONOCIDO sigue bloqueando. Aquí no hay
        // instancia donde dejar la marca: la deja la creación (CreateFromConsulta) con el mismo pedido.
        if (vehicleStateBlock is { Forzable: true } && request.ForzarMatricula)
        {
            vehicleStateBlock = bloqueoFlit is not null
                ? RunPreflightHandler.EndurecerEstadoVehiculoMatricula(
                    checks, modalidad, _validationPolicy.VehicleRegistrationState, vehicleFields)
                : null;
            if (vehicleStateBlock is { Forzable: true })
                vehicleStateBlock = null;

            if (vehicleStateBlock is null)
            {
                RunPreflightHandler.RelajarChecksDeMatriculaForzada(checks);
                checks.Add(RunPreflightHandler.BuildMatriculaForzadaCheck());
            }
        }

        if (vehicleStateBlock is not null)
        {
            // Bloqueo «ya matriculado» forzable: se guarda la consulta CRUDA del vehículo (antes de la política
            // de bloqueo y del endurecimiento) y su token viaja en el 422, para que «Forzar matrícula» no
            // repita la consulta paga. No aplica a DESCONOCIDO (no forzable), ni si el proveedor no respondió
            // (nada que reusar), ni cuando esta corrida ya vino de un token (no se vuelve a bloquear aquí).
            // Solo se guarda si el llamador podría forzar (SuperAdmin): para otros roles el token no se usa.
            if (request.PuedeForzar && esMatricula && vehicleStateBlock.Forzable && vinNormConsulta is not null
                && vehicleFields.Count > 0)
            {
                var cruda = new PreflightVehicleSnapshot(
                    vehicleChecks.Where(c => c.Key != RunPreflightHandler.CheckRutaMatricula).ToList(),
                    vehicleFields,
                    vehicleProviders.ToList());
                vehicleStateBlock = vehicleStateBlock with
                {
                    PreviewToken = previewStore.Save(request.TenantId, cruda, vinNormConsulta),
                };
            }

            return (null, VehicleStatePolicy.ErrorCode, null, vehicleStateBlock);
        }

        // Epic #12550 (HU #12648) — la ruta la decide el RUNT: con placa el trámite va por la Ruta
        // Corta ante el organismo que el RUNT reporta. Se resuelve AQUÍ, con el vehículo ya libre de
        // bloqueos registrales, para que el gestor vea placa y organismo antes de crear nada y para que
        // un organismo no habilitado corte antes de gastar más consultas. En Ruta Larga no hay nada
        // que resolver: el gestor elige la secretaría.
        string? route = null;
        PreflightPreviewTransitOfficeDto? organismoRutaCorta = null;
        if (esMatricula)
        {
            var (ruta, organismo, bloqueoRuta) = await ResolverRutaMatriculaAsync(
                request.TenantId, vehicleFields, ct).ConfigureAwait(false);
            if (bloqueoRuta is not null)
                return (null, VehicleStatePolicy.OrganismoRuntNoHabilitadoErrorCode, null, bloqueoRuta);

            route = ruta;
            organismoRutaCorta = organismo is null
                ? null
                : new PreflightPreviewTransitOfficeDto(organismo.Id, organismo.Code, organismo.Name, organismo.CityName);
            vehicleChecks.Add(RunPreflightHandler.BuildRutaMatriculaCheck(ruta, PlacaDe(vehicleFields), organismo?.Name));
            checks.Add(vehicleChecks[^1]);
        }

        // Cambio de carrocería sobre un vehículo que el RUNT no reporta con ninguna. Se comprueba AQUÍ
        // y no solo al crear el trámite porque este es el momento en que el gestor todavía puede
        // escoger otro tipo: enterarse después es enterarse con el expediente ya abierto. Sin respuesta
        // del proveedor no se bloquea (ver VehicleBodyTypePolicy).
        if (_validationPolicy.VehicleBodyTypeRequired != TramiteValidationMode.Off)
        {
            var bodyTypeBlock = VehicleBodyTypePolicy.Evaluar(
                procedureType?.Code,
                consultaRespondio: vehicleFields.Count > 0,
                carroceriaReportada: vehicleFields
                    .FirstOrDefault(f => string.Equals(
                        f.FieldKey, VehicleBodyTypePolicy.BodyTypeFieldKey, StringComparison.OrdinalIgnoreCase))
                    ?.ValueText);

            if (bodyTypeBlock is not null)
            {
                if (_validationPolicy.VehicleBodyTypeRequired == TramiteValidationMode.Block)
                    return (null, VehicleBodyTypePolicy.ErrorCode, null, null);

                checks.Add(RunPreflightHandler.BuildCarroceriaAusenteCheck());
            }
        }

        // Levantamiento de prenda sobre un vehículo sin gravamen reportado. Se comprueba aquí, con el
        // trámite aún sin crear, porque es el momento en que el gestor todavía puede escoger otro
        // tipo. HU #12131/#12129 — regla de NEGOCIO, no de ambiente: nunca bloquea, solo informa
        // (check warn) y deja continuar la radicación con captura manual. Sin información de
        // gravámenes tampoco avisa (ver VehiclePrendaPolicy).
        if (VehiclePrendaPolicy.Evaluar(
                procedureType?.Code,
                RunPreflightHandler.EstadoDelCheck(checks, VehiclePrendaPolicy.GravamenCheckKey)))
        {
            checks.Add(RunPreflightHandler.BuildPrendaAusenteCheck());
        }

        // Segunda pasada: la llave pudo ocuparse mientras corría la consulta externa (otro operador
        // abriendo el mismo VIN/placa). Barato (solo BD) y cierra la ventana de carrera.
        // HU #10970 — en modo off no se evalúa; en modo warn el hallazgo va como check amarillo.
        if (_validationPolicy.DuplicateActiveProcedure != TramiteValidationMode.Off)
        {
            var duplicateId = await FindDuplicateActiveProcedureAsync(modalidad.Value, request.TenantId, vin, plate, ct);
            if (duplicateId is not null)
            {
                if (_validationPolicy.DuplicateActiveProcedure == TramiteValidationMode.Block)
                    return (null, InitialProcedureValidationGate.DuplicateActiveProcedure, duplicateId, null);

                checks.Add(RunPreflightHandler.BuildDuplicidadCheck(duplicateId.Value));
            }
        }

        // El endurecimiento de `estado_vehiculo` puede haber reescrito checks del tramo del vehículo:
        // se guardan los ya reescritos para que el snapshot persistido al crear sea idéntico al visto.
        // EXCEPCIÓN — preview forzado: el relajado de «Forzar matrícula» (fail→warn) NO se persiste. Si el
        // snapshot llegara relajado, el preflight de CreateFromConsulta no vería el ACTIVO, no habría bloqueo
        // forzable y nunca escribiría la marca `matricula_forzada` ni la bitácora (el trámite quedaría sin
        // marca y la radicación lo bloquearía). Se guarda el tramo CRUDO (`vehicleChecks`, sin política ni
        // endurecimiento ni relajado), el mismo formato que ya guarda el 422 forzable: el preflight al crear
        // re-aplica política, endurecimiento y forzado, de modo que el estado persistido coincide con el visto.
        var vehicleKeys = vehicleChecks.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var forzadoEnPreview = checks.Any(c => c.Key == RunPreflightHandler.CheckMatriculaForzada);
        var snapshot = new PreflightVehicleSnapshot(
            forzadoEnPreview
                ? vehicleChecks.ToList()
                : checks.Where(c => vehicleKeys.Contains(c.Key)).ToList(),
            vehicleFields,
            vehicleProviders.ToList());

        var token = previewStore.Save(request.TenantId, snapshot, vinNormConsulta);
        var overall = RunPreflightHandler.ComposeOverall(checks);
        var provider = providersUsed.Count == 0 ? null : string.Join(",", providersUsed);

        // HU9 (Caso C 2026-11-09) — grupo de placa de la clase consultada, misma regla que la bandeja OT.
        var grupoPlaca = _plateGroupResolver is null
            ? null
            : await _plateGroupResolver.ResolveContractValueAsync(
                vehicleFields.FirstOrDefault(f => string.Equals(
                    f.FieldKey, VehicleFieldKeys.Class, StringComparison.OrdinalIgnoreCase))?.ValueText,
                ct).ConfigureAwait(false);

        return (
            new PreflightPreviewDto(
                token,
                overall,
                checks,
                provider,
                DateTimeOffset.UtcNow,
                vehicleFields.Select(f => new PreflightPreviewFieldDto(f.FieldKey, f.ValueText, f.ValueJson)).ToList(),
                route,
                organismoRutaCorta,
                grupoPlaca),
            null,
            null,
            null);
    }

    /// <summary>
    /// Epic #12550 — ruta y organismo de una matrícula inicial a partir de lo hidratado por el RUNT.
    /// Ruta Corta ⇔ hay placa. Con placa y nombre de organismo, este se resuelve contra los OT
    /// habilitados de la compañía (por nombre, como el traspaso en HU #10659) y debe ser operable; si no
    /// lo es, bloqueo <see cref="VehicleStatePolicy.OrganismoRuntNoHabilitadoErrorCode"/> con el nombre
    /// en <see cref="VehicleStateBlock.Detalle"/>. Con placa y SIN nombre no se bloquea (no hay nada que
    /// validar): el gestor elige el organismo, igual que en la Ruta Larga.
    /// </summary>
    internal static async Task<(string Ruta, ResolvedTransitOffice? Organismo, VehicleStateBlock? Bloqueo)> ResolverRutaMatriculaAsync(
        ITransitOfficeResolver resolver,
        IOtOperabilityGate operability,
        Guid tenantId,
        IReadOnlyList<HydratedField> vehicleFields,
        CancellationToken ct)
    {
        var placa = PlacaDe(vehicleFields);
        var ruta = MatriculaRuta.Por(!string.IsNullOrWhiteSpace(placa));
        if (ruta == MatriculaRuta.Larga)
            return (ruta, null, null);

        var runtName = vehicleFields
            .FirstOrDefault(f => string.Equals(f.FieldKey, TransitOfficeFieldKeys.Name, StringComparison.OrdinalIgnoreCase))
            ?.ValueText?.Trim();
        if (string.IsNullOrWhiteSpace(runtName))
            return (ruta, null, null);

        var match = await resolver.ResolveEnabledByNameAsync(tenantId, runtName, ct).ConfigureAwait(false);
        if (match is null || !await operability.IsOperableAsync(match.Id, ct).ConfigureAwait(false))
        {
            return (ruta, null, new VehicleStateBlock(
                VehicleStatePolicy.VehicleStatusOrganismoRuntNoHabilitado,
                VehicleStatePolicy.ProcedureTypeMatriculaInicial,
                VehicleStateSource.Runt,
                runtName));
        }

        return (ruta, match, null);
    }

    private Task<(string Ruta, ResolvedTransitOffice? Organismo, VehicleStateBlock? Bloqueo)> ResolverRutaMatriculaAsync(
        Guid tenantId, IReadOnlyList<HydratedField> vehicleFields, CancellationToken ct) =>
        ResolverRutaMatriculaAsync(transitOfficeResolver, _otOperability, tenantId, vehicleFields, ct);

    internal static string? PlacaDe(IReadOnlyList<HydratedField> vehicleFields) =>
        vehicleFields
            .FirstOrDefault(f => string.Equals(f.FieldKey, VehicleFieldKeys.Plate, StringComparison.OrdinalIgnoreCase))
            ?.ValueText?.Trim();

    /// <summary>
    /// HU #11200 (AC1/AC2/AC3) — comprueba que el organismo donde el RUNT dice que está matriculado el
    /// vehículo sirve para radicar: activo en el catálogo y con grant vigente (resolver), y operativo en
    /// la plataforma (compuerta). Devuelve el código de bloqueo, o <c>null</c> si se puede continuar.
    ///
    /// <para>Si el RUNT no devolvió el nombre del organismo NO se bloquea: no hay nada que validar y
    /// negarle el trámite al gestor por un dato que no vino sería castigarlo por un fallo ajeno. Ese caso
    /// lo sigue cubriendo la comprobación de la radicación, que es la que no se puede eludir.</para>
    /// </summary>
    private async Task<string?> ValidarOrganismoDelRuntAsync(
        Guid tenantId,
        IReadOnlyList<HydratedField> vehicleFields,
        CancellationToken ct)
    {
        var runtName = vehicleFields
            .FirstOrDefault(f => string.Equals(f.FieldKey, "transit_office_name", StringComparison.OrdinalIgnoreCase))
            ?.ValueText;
        if (string.IsNullOrWhiteSpace(runtName))
            return null;

        var organismo = await transitOfficeResolver
            .ResolveEnabledByNameAsync(tenantId, runtName, ct)
            .ConfigureAwait(false);

        return organismo is null
            || !await _otOperability.IsOperableAsync(organismo.Id, ct).ConfigureAwait(false)
            ? TransitOfficeSelectionPolicy.UnavailableErrorCode
            : null;
    }

    /// <summary>
    /// CF-03 (HU #10877, AC2) sin instancia: VIN con matrícula APROBADA en FLIT → bloqueo duro; con
    /// una previa EN PROCESO → check informativo que ofrece la ruta de traspaso (HU #10538). La señal
    /// <c>vin_conflicto_traspaso</c> no se puede fijar aquí (no hay field_values): la escribe el
    /// preflight al crear el trámite.
    /// </summary>
    private async Task<VehicleStateBlock?> DetectVinYaMatriculadoAsync(
        List<PreflightCheckDto> checks,
        Guid tenantId,
        string? vin,
        CancellationToken ct)
    {
        var vinNorm = VinNormalizer.Normalize(vin);
        if (vinNorm is null)
            return null;

        var conflicto = VinPolicyEvaluator.EvaluarConflicto(
            await repo.FindTramitesByVinAsync(tenantId, vinNorm, Guid.Empty, ct));

        if (conflicto is null)
            return null;

        // HU #10970 — mismo criterio que RunPreflightHandler.DetectVinConflictoTraspasoAsync: fuera de
        // modo block, la matrícula APROBADA degrada al check informativo de la HU #10538 en vez de
        // bloquear.
        if (conflicto.Code == VinConflictCode.TramiteMatriculaCompletada
            && _validationPolicy.VehicleRegistrationState == TramiteValidationMode.Block)
        {
            return new VehicleStateBlock(
                VehicleStatePolicy.VehicleStatusAprobadoFlit,
                VehicleStatePolicy.ProcedureTypeMatriculaInicial,
                VehicleStateSource.Flit,
                TransitOfficeName: string.IsNullOrWhiteSpace(conflicto.ExistingTramite.Secretaria)
                    ? null
                    : conflicto.ExistingTramite.Secretaria,
                RegistrationDate: RunPreflightHandler.FechaDeRegistro(conflicto.ExistingTramite.FechaRegistro));
        }

        checks.Add(RunPreflightHandler.BuildVinMatriculaCheck(conflicto.ExistingTramite));
        return null;
    }

    /// <summary>
    /// CF-01 (HU #10876) sin instancia — misma política y misma activación por familia que el preflight
    /// de la instancia, con <c>Guid.Empty</c> como exclusión (no hay trámite propio que excluir).
    /// </summary>
    private async Task<Guid?> FindDuplicateActiveProcedureAsync(
        ProcedureFamily modalidad,
        Guid tenantId,
        string? vin,
        string? plate,
        CancellationToken ct)
    {
        if (modalidad == ProcedureFamily.Matriculas)
        {
            var vinNorm = VinNormalizer.Normalize(vin);
            if (vinNorm is null)
                return null;

            var existentes = await repo.FindTramitesByVinAsync(tenantId, vinNorm, Guid.Empty, ct);
            return DuplicateActiveProcedurePolicy.FindActiveDuplicate(
                existentes.Select(e => (e.Id, e.Estado, e.SubsanacionActiva)).ToList());
        }

        if (modalidad == ProcedureFamily.Traspaso)
        {
            var placaNorm = plate?.ToUpperInvariant();
            if (string.IsNullOrEmpty(placaNorm))
                return null;

            var existentes = await repo.FindTramitesByPlacaAsync(tenantId, placaNorm, Guid.Empty, ct);
            return DuplicateActiveProcedurePolicy.FindActiveDuplicate(
                existentes.Select(e => (e.Id, e.Estado, e.SubsanacionActiva)).ToList());
        }

        return null;
    }

    private static string? Trim(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

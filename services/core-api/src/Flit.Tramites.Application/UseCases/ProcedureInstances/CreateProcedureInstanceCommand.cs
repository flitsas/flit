using System.Text.Json.Serialization;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Enums;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

public sealed record CreateProcedureInstanceRequest(
    Guid TenantId,
    Guid? ProcedureTypeId,
    Guid CreatedByUserId,
    Guid? TransitOfficeId,
    string? Modalidad = null,
    // FEATURE-08 / HU-BE-08 (CFD-12): código del tipo. Tiene precedencia sobre modalidad.
    string? ProcedureTypeCode = null,
    // ICT — origen ('ict') y referencia externa (id del pre-trámite) para materialización idempotente.
    string? Origin = null,
    string? ExternalRef = null,
    // HU #14318 (Épica #14296) — canal del trámite y OT del punto. Los fija el SERVIDOR en cada llamador
    // (ICT → integracion, portal → pn_web/pn_punto, resto → tramites), nunca el cliente: no se leen del
    // JSON de POST /instances ([property: JsonIgnore]) y además el endpoint los reescribe.
    [property: JsonIgnore] string Channel = TramiteCanal.Tramites,
    [property: JsonIgnore] Guid? ChannelTransitOfficeId = null,
    // Vehículo del trámite (opcional). Si viene, se guarda en el MISMO INSERT: no queda un borrador sin identificar y
    // la duplicidad se decide antes de crear. Sin él, la creación sigue igual que antes.
    string? Vin = null,
    string? Plate = null);

public sealed record ProcedureInstanceSummary(
    Guid Id,
    string ReferenceNumber,
    string Status,
    Guid ProcedureTypeId,
    Guid TenantId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? DraftFinalizedAt = null);

public sealed class CreateProcedureInstanceHandler(
    IProcedureInstanceRepository repo,
    IProcedureTypeRepository typeRepo,
    CaptureTypeSnapshotHandler? snapshotCapture = null,
    IOtOperabilityGate? otOperability = null,
    ITransitOfficeGrantGate? companyGrant = null,
    IProcedureFamilyCreationGate? familyCreationGate = null,
    IProcedureRadicationGate? radicationGate = null,
    IProcedureFamilyPermissionGate? familyPermissions = null,
    TramiteValidationPolicy? validationPolicy = null)
{
    private readonly TramiteValidationPolicy _validationPolicy = validationPolicy ?? TramiteValidationPolicy.BlockAll;

    /// <summary>Error: el VIN o la placa no caben en la columna (400).</summary>
    public const string IdentificadorInvalidoError = "identificador_invalido";

    // M0: mapeo modalidad → código canónico del procedure_type sembrado (dev seed).
    // matricula_inicial → MATRICULA_NUEVA (familia MATRICULAS), traspaso → TRASPASO_STANDARD (familia TRASPASO).
    // Resolvemos por el código estable y publicado para que la selección sea determinista incluso
    // si en el futuro coexisten varios tipos publicados en la misma familia.
    private static readonly Dictionary<string, string> ModalidadToCanonicalCode =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [ProcedureFamilyCodes.Matriculas] = "MATRICULA_NUEVA",
            [ProcedureFamilyCodes.Traspaso] = "TRASPASO_STANDARD",
            // PUENTE TEMPORAL — el cliente todavía envía la modalidad. Se retira cuando pase a
            // enviar procedureTypeCode (HU del selector familia → tipo).
            ["matricula_inicial"] = "MATRICULA_NUEVA",
            ["traspaso"] = "TRASPASO_STANDARD",
        };

    public async Task<(ProcedureInstanceSummary? Result, string? Error)> HandleAsync(
        CreateProcedureInstanceRequest request,
        CancellationToken ct = default)
    {
        // HU #14318 — defensa: canal fuera del catálogo o OT del canal incoherente (solo pn_punto lo lleva)
        // se rechaza antes de tocar la base, en vez de dejar que el CHECK devuelva un 500.
        if (!TramiteCanal.EsValido(request.Channel)
            || (request.Channel == TramiteCanal.PersonaNaturalOt) != (request.ChannelTransitOfficeId is { } channelOffice && channelOffice != Guid.Empty))
            return (null, "invalid_request");

        var vin = VinNormalizer.Normalize(request.Vin);
        var plate = VehiculoLlave.NormalizarPlaca(request.Plate);
        if (vin?.Length > VehiculoLlave.LargoMaximo || plate?.Length > VehiculoLlave.LargoMaximo)
            return (null, IdentificadorInvalidoError);

        var hasCode = !string.IsNullOrWhiteSpace(request.ProcedureTypeCode);
        var hasTypeId = request.ProcedureTypeId is { } id && id != Guid.Empty;
        var hasModalidad = !string.IsNullOrWhiteSpace(request.Modalidad);

        ProcedureType? procedureType;
        if (hasCode)
        {
            // CFD-12: el código tiene precedencia. Resuelve solo tipos publicados.
            procedureType = await typeRepo.GetByCodePublishedAsync(request.ProcedureTypeCode!.Trim(), ct);
            if (procedureType is null)
                return (null, "not_found");
        }
        else if (hasTypeId == hasModalidad)
        {
            // Exactamente uno de {procedureTypeId, modalidad} debe venir cuando no hay código.
            return (null, "invalid_request");
        }
        else if (hasTypeId)
        {
            procedureType = await typeRepo.GetByIdAsync(request.ProcedureTypeId!.Value, ct);
            if (procedureType is null)
                return (null, "not_found");

            if (procedureType.PublicationStatus != PublicationStatus.Published)
                return (null, "not_published");
        }
        else
        {
            // Resolución por modalidad: si la modalidad no es canónica o no hay tipo publicado → no disponible.
            if (!ModalidadToCanonicalCode.TryGetValue(request.Modalidad!.Trim(), out var canonicalCode))
                return (null, "modalidad_not_available");

            procedureType = await typeRepo.GetByCodePublishedAsync(canonicalCode, ct);
            if (procedureType is null)
                return (null, "modalidad_not_available");
        }

        // HU #13664 — Crear por familia (AND con tramites.create de la ruta); sin exigencia activa siempre pasa.
        if (familyPermissions is not null && !familyPermissions.CanCreate(ProcedureFamilyCodes.FromCodeOrOtros(procedureType.Family)))
            return (null, "family_permission_denied");

        // ADR-0050 — barrera de operación del tipo. Publicado significa que existe en el catálogo;
        // habilitado, que su recorrido ya se puede recorrer. Sin este corte la barrera era solo un
        // filtro del selector: cualquier llamada directa —ICT, una integración, un enlace guardado—
        // podía abrir un trámite de un tipo a medio parametrizar, y el gestor se encontraba con un
        // asistente vacío y bloqueado en vez de con un rechazo que dice por qué.
        if (!procedureType.WizardEnabled)
            return (null, "procedure_type_not_enabled");

        // Compañía puede bloquear creación por familia (config admin → Trámites).
        var familyGate = familyCreationGate ?? new NullProcedureFamilyCreationGate();
        if (await familyGate.IsFamilyBlockedAsync(request.TenantId, procedureType.Family, ct))
            return (null, "procedure_family_blocked");

        // HU #12348 / #12409 — OT permitido y compañía/red activa antes de persistir.
        if (radicationGate is not null)
        {
            var radication = await radicationGate
                .ValidateCreateAsync(request.TenantId, request.CreatedByUserId, request.TransitOfficeId, ct)
                .ConfigureAwait(false);

            if (!radication.IsAllowed)
                return (null, radication.ErrorCode);
        }

        // FEATURE-08 / HU-BE-02 (CFD-03): validaciones iniciales configurables por gate_profile,
        // evaluadas ANTES de persistir. La duplicidad por placa/VIN se decide al insertar, si la
        // petición trae el vehículo; si no lo trae, al guardarlo (PATCH field-values) y en el preflight.
        var gateProfile = ProcedureTypeGateProfile.FromJson(procedureType.GateProfile);
        if (gateProfile.RequiresInitialValidation)
        {
            var validation = await EvaluateInitialValidationsAsync(gateProfile, request, ct);
            if (!validation.Ok)
                return (null, validation.Code);
        }

        var now = DateTimeOffset.UtcNow;

        var instance = new ProcedureInstance
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            ProcedureTypeId = procedureType.Id,
            // ADR-0050 — la instancia recién creada no viene del repositorio, así que hay que darle
            // la navegación al tipo aquí: de ella dependen Family/TypeCode/TypeName, que los pasos
            // posteriores de la creación (snapshot, field values, preflight) ya consultan.
            ProcedureType = procedureType,
            // HU #12151 — lo asigna el DEFAULT de la columna (secuencia global). Se deja en
            // string.Empty porque la propiedad no es anulable; EF tiene la columna marcada como
            // BeforeSaveBehavior.Ignore, así que NO la manda en el INSERT y la lee de vuelta.
            ReferenceNumber = string.Empty,
            Status = TramiteEstado.Borrador,
            TransitOfficeId = request.TransitOfficeId,
            CreatedByUserId = request.CreatedByUserId,
            // ICT — correlación idempotente (null para trámites de plataforma). Van en el MISMO INSERT
            // que AddWithUniqueReferenceAsync: nada de UPDATE posterior que dejaría external_ref sin grabar.
            Origin = request.Origin,
            ExternalRef = request.ExternalRef,
            // HU #14318 — canal y OT del canal en el MISMO INSERT; nunca se actualizan después.
            Channel = request.Channel,
            ChannelTransitOfficeId = request.ChannelTransitOfficeId,
            // HU #13402 — se congela el parámetro «generar improntas» de la compañía en este instante:
            // cambiarlo o reactivarlo después no altera este trámite.
            ImprontaGeneracionHabilitada = await familyGate
                .IsImprontaGenerationEnabledAsync(request.TenantId, ct)
                .ConfigureAwait(false),
            CreatedAt = now,
            CreatedBy = request.CreatedByUserId
        };

        instance.StatusHistory.Add(new ProcedureInstanceStatusHistory
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            ProcedureInstanceId = instance.Id,
            FromStatus = null,
            ToStatus = TramiteEstado.Borrador,
            ChangedAt = now,
            ChangedBy = request.CreatedByUserId
        });

        await AgregarIdentificadorAsync(instance, "vin", vin, now, ct);
        await AgregarIdentificadorAsync(instance, "plate", plate, now, ct);

        var llave = _validationPolicy.DuplicateActiveProcedure == TramiteValidationMode.Block
            ? VehiculoLlave.Para(ProcedureFamilyCodes.FromCodeOrOtros(procedureType.Family), vin, plate)
            : null;

        AddProcedureInstanceOutcome outcome;
        if (llave is null)
        {
            outcome = await repo.AddWithUniqueReferenceAsync(instance, ct);
        }
        else
        {
            (outcome, var duplicado) = await repo.AddIfVehicleFreeAsync(instance, llave, ct);
            if (duplicado is { } existente)
                return (null, TramiteActivoDuplicado.Error(existente));
        }

        if (outcome == AddProcedureInstanceOutcome.ReferenceConflict)
            return (null, "reference_conflict");
        if (outcome == AddProcedureInstanceOutcome.ReferencedEntityMissing)
            return (null, "invalid_reference");

        // CFD-01 / AC#5 (BE-01-AC-03): al crear la instancia se captura un snapshot inmutable del
        // perfil de conformación del tipo. La instancia en curso quedará protegida de cambios de
        // configuración posteriores del tipo (lo consume el wizard dinámico en HU-BE-06). Se ejecuta
        // tras persistir la instancia (la FK del snapshot exige que exista). Opcional para no romper
        // callers/tests que no ejercen versionado; en runtime siempre se inyecta.
        if (snapshotCapture is not null)
        {
            await snapshotCapture.HandleAsync(
                instance.Id, procedureType.Id, request.TenantId, request.CreatedByUserId, ct);
        }

        return (ToSummary(instance), null);
    }

    private async Task AgregarIdentificadorAsync(
        ProcedureInstance instance, string fieldKey, string? valor, DateTimeOffset now, CancellationToken ct)
    {
        if (valor is null)
            return;

        instance.FieldValues.Add(new ProcedureInstanceFieldValue
        {
            Id = Guid.NewGuid(),
            TenantId = instance.TenantId,
            ProcedureInstanceId = instance.Id,
            FormFieldId = await repo.GetFormFieldIdByKeyAsync(instance.ProcedureTypeId, fieldKey, ct),
            FieldKey = fieldKey,
            ValueText = valor,
            Source = "user",
            CreatedAt = now,
        });
    }

    /// <summary>
    /// Resuelve las señales disponibles al crear y delega en el gate puro (CFD-03). La regla de
    /// compañía se interpreta como el grant OT↔compañía (<see cref="ITransitOfficeGrantGate"/>) y la
    /// operabilidad como <see cref="IOtOperabilityGate"/>: ambas solo son evaluables cuando el OT
    /// destino es conocido en la creación; si no, quedan en <c>null</c> (no bloquean, se validan al
    /// radicar). La duplicidad por placa/VIN queda en <c>null</c> (no evaluable en creación).
    /// </summary>
    private async Task<GateResult> EvaluateInitialValidationsAsync(
        ProcedureTypeGateProfile profile,
        CreateProcedureInstanceRequest request,
        CancellationToken ct)
    {
        bool? companyRuleOk = null;
        bool? otAuthorized = null;

        if (request.TransitOfficeId is { } otId && otId != Guid.Empty)
        {
            if (profile.ValidateCompanyRule && companyGrant is not null)
                companyRuleOk = await companyGrant.IsEnabledForTenantAsync(request.TenantId, otId, ct);

            if (profile.ValidateOtOperability && otOperability is not null)
                otAuthorized = await otOperability.IsOperableAsync(otId, ct);
        }

        var context = new InitialProcedureValidationContext(
            CompanyRuleSatisfied: companyRuleOk,
            OtAuthorized: otAuthorized,
            DuplicateActiveExists: null);

        return InitialProcedureValidationGate.Evaluate(profile, context);
    }

    internal static ProcedureInstanceSummary ToSummary(ProcedureInstance e) =>
        new(e.Id, e.ReferenceNumber, e.Status, e.ProcedureTypeId, e.TenantId, e.CreatedAt, e.SubmittedAt, e.DraftFinalizedAt);
}

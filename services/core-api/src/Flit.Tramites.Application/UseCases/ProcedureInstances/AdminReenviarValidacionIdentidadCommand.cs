using System.Text.Json;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

// ── DTOs ─────────────────────────────────────────────────────────────────────

/// <summary>
/// Orden de reenvío ADMINISTRATIVO de la validación de identidad de un trámite (HU #12161).
/// <see cref="Email"/> es OPCIONAL: si viene vacío/omitido, reenvía al correo actual (AC1); si trae un
/// valor distinto (case-insensitive/trim), se persiste ANTES de reenviar y el envío va al nuevo
/// destinatario (AC2).
/// <para>
/// HU #14627 (Bug #14627, FLIT - SOPORTE) — <see cref="ValidationId"/> es OPCIONAL: con valor, es el
/// REENVÍO de siempre (fila existente). <c>null</c> ⇒ "enviar por primera vez": el actor nunca tuvo una
/// fila propia (<see cref="ListValidacionesReenviablesHandler"/> lo lista con
/// <see cref="ValidacionReenviableEstados.SinIniciar"/>) y se identifica por <see cref="PartyRole"/> +
/// <see cref="Ordinal"/> en su lugar (mismo par que distingue copropietarios, ADR-0053). Mismo permiso,
/// mismo gate de estado del trámite (AC3) — no es una acción nueva, es el mismo mecanismo cubriendo el
/// caso que antes se descartaba.
/// </para>
/// </summary>
public sealed record AdminReenviarValidacionIdentidadCommand(
    Guid InstanceId,
    Guid? ValidationId,
    string? PartyRole,
    int? Ordinal,
    Guid TenantId,
    string? Email,
    Guid? ChangedByUserId)
{
    /// <summary>Bug #15279 — aprobada vencida que se está revalidando (la fija el handler, para el historial).</summary>
    internal Guid? RevalidaValidationId { get; init; }
}

/// <summary>Resultado del reenvío administrativo (AC1/AC2/AC4): la validación actualizada + si se encoló.</summary>
public sealed record AdminReenviarValidacionIdentidadResult(
    BiometricValidationDto Validation,
    string CaptureUrl,
    bool EmailActualizado,
    bool Queued);

/// <summary>
/// "Reenviar validación de identidad" (Feature #12155, HU #12161): reenvía la validación de identidad de
/// UNA parte de un trámite fuera del flujo normal del wizard, para destrabar validaciones con datos de
/// contacto incorrectos MIENTRAS la identidad sigue siendo accionable (AC3).
///
/// <para>
/// <b>Por qué NO reutiliza ninguno de los dos mecanismos existentes (investigación previa a esta HU):</b>
/// <list type="bullet">
/// <item><description><c>POST /instances/{id}/biometric</c> (<see cref="IniciarKyverumVerifyHandler"/> /
/// <see cref="IniciarBiometriaHandler"/>) solo INICIA una validación NUEVA y está gateado a
/// <see cref="TramiteEstado.PermiteEdicionDatos"/> (<c>not_draft</c>): únicamente borrador o subsanación
/// activa. Ese gate existe para que los datos del expediente no se editen fuera de borrador/subsanación en
/// el flujo NORMAL del gestor; el admin, en cambio, necesita actuar sobre un trámite YA <c>entregado</c>
/// (u otro estado en curso) que ese gate rechaza por diseño — con razón, para el caso que protege.
/// </description></item>
/// <item><description><c>POST /biometric-validations/{id}/resend</c>
/// (<see cref="ReenviarPrevalidacionHandler"/>) SÍ reenvía + permite cambiar el correo (D8, HU #10943),
/// pero rechaza EXPLÍCITAMENTE (<c>no_editable</c>) cualquier validación con
/// <c>ProcedureInstanceId IS NOT NULL</c>: es el mecanismo de la prevalidación STANDALONE, anclada a
/// <c>Person</c> (HU #10865/ADR-0036) — las validaciones ligadas a trámite NUNCA pueblan
/// <c>PersonId</c>/<c>Person</c>. Relajar ese gate mezclaría dos modelos de datos distintos (persona
/// standalone vs. fila de validación de trámite) en un mismo endpoint público.</description></item>
/// </list>
/// </para>
///
/// <para>
/// <b>Diseño elegido:</b> un handler y endpoint ADMIN nuevos, gateados por el permiso
/// <c>AdminTramiteReenviarValidacion</c> (catálogo HU #12157), que operan directamente sobre la fila
/// <see cref="ProcedureInstanceBiometricValidation"/> (que YA trae <c>Name</c>/<c>DocumentType</c>/
/// <c>DocumentNumber</c>/<c>Email</c> propios, capturados del actor al iniciar la validación — no depende
/// de <c>Person</c>) y REUTILIZAN el núcleo de reenvío ya escrito, <see cref="PrevalidacionResendService"/>
/// (mismo registro, token/enlace nuevo, TTL 24h, tope y cooldown de D10): NO se duplica la llamada al
/// proveedor (Kyverum/mock). La única pieza nueva de esta HU es la regla de negocio de QUÉ estados de
/// trámite bloquean la acción (AC3), que es completamente distinta de <c>not_draft</c> y de la
/// editabilidad standalone.
/// </para>
///
/// <para>
/// AC3 — el trámite en <see cref="TramiteEstado.Aprobado"/>, <see cref="TramiteEstado.Anulado"/> o
/// "revocado" (string; ese estado TODAVÍA NO EXISTE en <see cref="TramiteEstado"/>, lo introducirá la
/// Feature hermana #12156/HU #12165 — mismo criterio de comparación por string que
/// <c>AdminAnularHandler</c>, HU #12160) rechaza el reenvío: en esos tres estados la identidad ya no es
/// accionable (decisión ya tomada por el organismo de tránsito, o trámite descartado). Cualquier otro
/// estado (incluido <c>entregado</c>, el caso central de esta HU) permite el reenvío.
/// </para>
///
/// <para>
/// Trazabilidad (AC1/AC2): además de la bitácora TÉCNICA de <see cref="IIdentityValidationAuditLog"/> (que
/// ya cubre el reenvío standalone, stage <see cref="IdentityValidationAuditStages.Resend"/>, con el correo
/// SIEMPRE enmascarado — Habeas Data), persiste un evento PROPIO <see cref="EventoTipo"/> en
/// <c>ProcedureInstanceEvent</c> (mismo patrón <c>AddEventAsync</c> que <c>AdminAnularHandler</c> /
/// <c>AdminCambiarEstadoHandler</c> de este mismo lote) para que el reenvío administrativo quede visible en
/// el HISTORIAL del trámite que consume el dashboard — la bitácora técnica de identidad no lo es.
/// </para>
/// </summary>
public sealed class AdminReenviarValidacionIdentidadHandler(
    IProcedureInstanceRepository repo,
    IKyverumVerifyClient kyverum,
    BiometricsProviderOptions providerOptions,
    IWebhookSecretProtector secretProtector,
    IIdentityValidationEventPublisher events,
    IIdentityValidationAuditLog audit,
    IniciarKyverumVerifyHandler kyverumVerify,
    IIdentityRoundsPolicy? rounds = null,
    ISignatureVaultPolicy? vaultPolicy = null)
{
    private readonly ISignatureVaultPolicy _vaultPolicy = vaultPolicy ?? NullSignatureVaultPolicy.Instance;
    /// <summary>Tipo del evento PROPIO de bitácora del trámite (historial visible en el dashboard admin).</summary>
    public const string EventoTipo = "reenvio_validacion_admin";

    /// <summary>
    /// Identidad ya aprobada: no aplica reenvío (revalidar exige iniciar una validación nueva). Mismo
    /// guard D9 del mecanismo standalone (<see cref="ReenviarPrevalidacionHandler"/>); no forma parte del
    /// catálogo <see cref="TramiteEstadoErrores"/> porque no es un error de ESTADO DE TRÁMITE sino de
    /// estado de la VALIDACIÓN DE IDENTIDAD (mismo criterio que ese handler).
    /// </summary>
    public const string IdentidadAprobada = "identidad_aprobada";

    /// <summary>
    /// HU #12165 (Feature #12156) TODAVÍA no agrega <c>Revocado</c> a <see cref="TramiteEstado"/>: se
    /// compara contra este literal mientras tanto (mismo criterio que <c>AdminAnularHandler</c>, ver XML
    /// doc de la clase).
    /// </summary>
    private const string RevocadoPendienteHu12165 = "revocado";

    private readonly PrevalidacionResendService _resend = new(kyverum, providerOptions, secretProtector, events, rounds, repo);

    /// <summary>
    /// HU #14937 — <c>; usuario=&lt;guid&gt;</c> al final del Detail: quién envió/reenvió (solo el guid, sin PII; el nombre se
    /// resuelve al leer y solo lo ve el Super Admin). Vacío si no hay usuario humano.
    /// </summary>
    internal static string UsuarioDetail(Guid? userId) => userId is { } id && id != Guid.Empty ? $"; usuario={id}" : string.Empty;

    public async Task<(AdminReenviarValidacionIdentidadResult? Result, string? Error, string? ErrorDetail, int? CooldownMinutos)> HandleAsync(
        AdminReenviarValidacionIdentidadCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var instance = await repo.GetByIdAsync(command.InstanceId, command.TenantId, ct).ConfigureAwait(false);
        if (instance is null)
            return (null, TramiteEstadoErrores.NoEncontrado, null, null);

        // AC3 — aprobado/anulado/revocado (string, ver XML doc de la clase): la identidad deja de ser
        // accionable, sin importar de dónde venga la solicitud.
        if (string.Equals(instance.Status, TramiteEstado.Aprobado, StringComparison.Ordinal)
            || string.Equals(instance.Status, TramiteEstado.Anulado, StringComparison.Ordinal)
            || string.Equals(instance.Status, RevocadoPendienteHu12165, StringComparison.OrdinalIgnoreCase))
            return (null, TramiteEstadoErrores.IdentidadReenvioNoDisponible,
                $"El trámite está en estado '{instance.Status}': la validación de identidad ya no es " +
                "accionable (decisión del organismo de tránsito, o trámite descartado).", null);

        // HU #14627 — sin ValidationId, el actor nunca tuvo una fila propia: "enviar por primera vez".
        if (command.ValidationId is not { } validationId)
            return await HandleEnviarPrimeraVezAsync(command, ct).ConfigureAwait(false);

        // Tenant-scoped y tracked (mismo método que el mecanismo standalone); sirve tanto a validaciones
        // standalone como a las ligadas a trámite (ver XML doc del repositorio).
        var validation = await repo.GetBiometricByIdWithPersonAsync(validationId, command.TenantId, ct)
            .ConfigureAwait(false);
        if (validation is null || validation.ProcedureInstanceId != instance.Id)
            return (null, TramiteEstadoErrores.NoEncontrado, null, null);

        if (validation.Status == BiometricEstados.Aprobado)
        {
            // Bug #15279 — vencida y sin firma conservada: «reenviar» crea una validación NUEVA; la aprobada no se toca.
            return await RevalidarVencidaAsync(command, validation, ct).ConfigureAwait(false)
                ?? (null, IdentidadAprobada, null, null);
        }

        var now = DateTimeOffset.UtcNow;

        // Las validaciones ligadas a trámite NUNCA pueblan PersonId/Person (solo lo hace la prevalidación
        // standalone, HU #10865): el sujeto se arma directamente desde la fila, que ya trae su propia
        // copia de nombre/documento (capturados del actor al iniciar la validación, HU #10688).
        var emailActual = (validation.Email ?? string.Empty).Trim();
        var emailSolicitado = string.IsNullOrWhiteSpace(command.Email) ? null : command.Email.Trim();
        var emailActualizado = emailSolicitado is not null
            && !string.Equals(emailActual, emailSolicitado, StringComparison.OrdinalIgnoreCase);
        var emailDestino = emailActualizado ? emailSolicitado! : emailActual;

        var subject = new IdentitySubjectStandalone(
            validation.Name, validation.DocumentType, validation.DocumentNumber, emailDestino);

        // D10 (tope/cooldown) + envío real al proveedor: núcleo COMPARTIDO con el reenvío standalone, sin
        // duplicar la integración con Kyverum/mock.
        var (error, queued, cooldownMinutos, captureUrl) =
            await _resend.ResendAsync(command.TenantId, validation, subject, now, ct).ConfigureAwait(false);
        if (error is not null)
            return (null, error, null, cooldownMinutos);

        validation.Name = subject.Nombre;
        validation.Email = emailDestino;

        // HU #13821 (Épica #13817) — el correo corregido también queda en el ACTOR del trámite: si solo se
        // guardaba en la validación, el siguiente disparo de identidad (o el FUR) volvía a leer el correo viejo.
        var actorActualizado = emailActualizado
            && await SincronizarCorreoDelActorAsync(command, validation, emailDestino, ct).ConfigureAwait(false);

        // Habeas Data — bitácora TÉCNICA del ciclo de identidad. Correo SIEMPRE enmascarado.
        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.Resend,
            IdentityValidationAuditOutcomes.Ok,
            TenantId: command.TenantId,
            ProcedureInstanceId: instance.Id,
            ValidationId: validation.Id,
            PartyRole: validation.PartyRole,
            Message: emailActualizado
                ? "Reenvío administrativo con actualización de correo: "
                    + $"{EditarPrevalidacionHandler.MaskEmail(emailActual)} -> {EditarPrevalidacionHandler.MaskEmail(emailDestino)}."
                : $"Reenvío administrativo al correo actual ({EditarPrevalidacionHandler.MaskEmail(emailDestino)}).",
            Detail: $"correo_destino={EditarPrevalidacionHandler.MaskEmail(emailDestino)}; "
                + $"correo_actualizado={emailActualizado}; reenvios_acumulados={validation.ResendCount}; encolado={queued}"
                + UsuarioDetail(command.ChangedByUserId)),
            ct).ConfigureAwait(false);

        // Evento PROPIO — historial visible del trámite (dashboard admin, AC1/AC2), distinto de la
        // bitácora técnica de identidad. Correo en claro (a pedido del producto): el admin que reenvía
        // necesita ver a qué dirección exacta se mandó, no una versión enmascarada.
        await repo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = command.TenantId,
            ProcedureInstanceId = instance.Id,
            Tipo = EventoTipo,
            Payload = JsonSerializer.Serialize(new
            {
                validation_id = validation.Id,
                party_role = validation.PartyRole,
                email_actualizado = emailActualizado,
                correo_anterior = emailActualizado ? emailActual : null,
                correo_destino = emailDestino,
                actor_actualizado = actorActualizado,
                encolado = queued,
                revalidacion = command.RevalidaValidationId is not null,
                validation_id_anterior = command.RevalidaValidationId,
            }),
            CreatedAt = now,
            CreatedBy = command.ChangedByUserId,
        }, ct).ConfigureAwait(false);

        // HU #11266 (D12) — mismo guard que el reenvío standalone (ver comentario en
        // EditarPrevalidacionCommand.cs): el reenvío puede colisionar con OTRA fila en vuelo del mismo
        // (tenant, documento normalizado).
        try
        {
            await repo.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Flit.Tramites.Domain.Identity.IdentityInFlightConflictException)
        {
            return (null, "validacion_en_curso", null, null);
        }

        var dto = IniciarBiometriaHandler.ToDto(validation, now);
        return (new AdminReenviarValidacionIdentidadResult(dto, captureUrl, emailActualizado, queued), null, null, null);
    }

    /// <summary><c>null</c> cuando la aprobada no es revalidable en este trámite.</summary>
    private async Task<(AdminReenviarValidacionIdentidadResult? Result, string? Error, string? ErrorDetail, int? CooldownMinutos)?> RevalidarVencidaAsync(
        AdminReenviarValidacionIdentidadCommand command,
        ProcedureInstanceBiometricValidation aprobada,
        CancellationToken ct)
    {
        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(command.InstanceId, command.TenantId, ct)
            .ConfigureAwait(false);
        if (instance is null || !IdentidadVencidaRevalidacion.EstadoPermite(instance))
            return null;

        var parte = aprobada.PartyRole ?? BiometricRules.ParteComprador;
        var actor = instance.Actors.FirstOrDefault(a =>
        {
            if (!string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase))
                return false;
            var s = IdentitySubjectResolver.For(a);
            return BiometricRules.DocumentoCoincide(aprobada, s.TipoDocumento, s.NumeroDocumento);
        });
        if (actor is null
            || !await IdentidadVencidaRevalidacion
                .EsRevalidableAsync(repo, _vaultPolicy, instance, actor, DateTimeOffset.UtcNow, ct).ConfigureAwait(false))
            return null;

        return await HandleEnviarPrimeraVezAsync(
            command with { ValidationId = null, PartyRole = actor.ActorType, Ordinal = actor.Ordinal }, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Escribe <paramref name="email"/> donde el trámite guarda el correo del SUJETO de identidad
    /// (<see cref="IdentitySubjectResolver"/>): persona natural → <c>actor.Email</c>; persona jurídica → el
    /// correo del representante legal en <c>actor.metadata</c> (nunca el de la empresa). El actor se empareja
    /// por rol + documento del sujeto, sin caer al principal: con copropietarios, un emparejamiento flojo le
    /// cambiaría el correo a otra persona. Sin coincidencia exacta no toca nada.
    /// </summary>
    private async Task<bool> SincronizarCorreoDelActorAsync(
        AdminReenviarValidacionIdentidadCommand command,
        ProcedureInstanceBiometricValidation validation,
        string email,
        CancellationToken ct)
    {
        var conActores = await repo.GetByIdWithActorsAsync(command.InstanceId, command.TenantId, ct).ConfigureAwait(false);
        if (conActores is null || string.IsNullOrWhiteSpace(validation.DocumentNumber))
            return false;

        // Filas sin rol: legado de matrícula, donde la única parte que valida es el comprador.
        var parte = validation.PartyRole ?? BiometricRules.ParteComprador;
        var documento = validation.DocumentNumber.Trim();
        var actor = conActores.Actors.FirstOrDefault(a =>
            string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase)
            && string.Equals(IdentitySubjectResolver.For(a).NumeroDocumento?.Trim(), documento, StringComparison.OrdinalIgnoreCase));
        return actor is not null && AplicarEmailAlActor(actor, email);
    }

    /// <summary>Núcleo (sin I/O) de <see cref="SincronizarCorreoDelActorAsync"/>: persona natural → <c>actor.Email</c>;
    /// persona jurídica → el correo del representante legal embebido. Factor COMÚN con
    /// <see cref="HandleEnviarPrimeraVezAsync"/>, que ya tiene el actor en memoria y no necesita recargarlo.</summary>
    private static bool AplicarEmailAlActor(ProcedureInstanceActor actor, string email)
    {
        if (ActorPersonTypes.IsJuridical(actor.PersonType))
        {
            var (ciudad, direccion, rl, mandante) = ActorMetadataReader.Parse(actor.Metadata);
            if (rl is null)
                return false;
            actor.Metadata = ActorMetadataReader.Serialize(
                ciudad, direccion, rl with { Email = email }, mandante, ActorMetadataReader.GetOrigen(actor.Metadata));
            return true;
        }

        actor.Email = email;
        return true;
    }

    /// <summary>
    /// HU #14627 (Bug #14627, FLIT - SOPORTE) — "enviar la validación por primera vez" desde el mismo cuadro
    /// administrativo: el actor identificado por <see cref="AdminReenviarValidacionIdentidadCommand.PartyRole"/>
    /// + <see cref="AdminReenviarValidacionIdentidadCommand.Ordinal"/> nunca tuvo una fila
    /// <see cref="ProcedureInstanceBiometricValidation"/> propia (<see cref="ListValidacionesReenviablesHandler"/>
    /// lo lista con <see cref="ValidacionReenviableEstados.SinIniciar"/>). El gate AC3 (aprobado/anulado/
    /// revocado) ya se evaluó en <see cref="HandleAsync"/> antes de llegar aquí — se aplica SIEMPRE primero,
    /// sin importar el caso.
    /// </summary>
    private async Task<(AdminReenviarValidacionIdentidadResult? Result, string? Error, string? ErrorDetail, int? CooldownMinutos)> HandleEnviarPrimeraVezAsync(
        AdminReenviarValidacionIdentidadCommand command,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.PartyRole) || command.Ordinal is null)
            return (null, TramiteEstadoErrores.NoEncontrado, null, null);

        // Se recarga con actores + validaciones (la carga ligera de arriba solo trajo el trámite): el mismo
        // repo que usa ListValidacionesReenviablesHandler/IniciarKyverumVerifyHandler para esta operación.
        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(command.InstanceId, command.TenantId, ct)
            .ConfigureAwait(false);
        if (instance is null)
            return (null, TramiteEstadoErrores.NoEncontrado, null, null);

        var parte = command.PartyRole.Trim();
        var actor = instance.Actors.FirstOrDefault(a =>
            string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase) && a.Ordinal == command.Ordinal.Value);
        if (actor is null)
            return (null, TramiteEstadoErrores.NoEncontrado, null, null);

        var now = DateTimeOffset.UtcNow;
        var subject = IdentitySubjectResolver.For(actor);

        // Bug #15279 — el envío por persona no sale a quien no firma ni a quien ya cubre la firma del baúl.
        if (!PartesDeclaradas.Incluye(Estados.FirmaGate.PartesQueFirman(instance), actor.ActorType))
            return (null, "parte_no_valida_identidad", "Esta parte no firma en el trámite: no se envía validación.", null);
        if (FirmaBaulCobertura.Aplica(actor)
            && !string.IsNullOrWhiteSpace(subject.TipoDocumento) && !string.IsNullOrWhiteSpace(subject.NumeroDocumento)
            && await _vaultPolicy.ResolveAsync(
                    command.TenantId, subject.TipoDocumento.Trim(), subject.NumeroDocumento.Trim(), ct)
                .ConfigureAwait(false) is not null)
            return (null, IdentidadAprobada, null, null);

        // Mismo criterio que el guard "ya existe una activa" de IniciarKyverumVerifyHandler (ADR-0053: con
        // 2+ actores del mismo rol, además del rol se exige que el documento del sujeto coincida; sin la
        // parte de "vencida reinicia" — aquí no hay enlace previo que reutilizar/expirar, solo se decide si
        // bloquea). Devuelve el mismo código que usa el reenvío cuando colisiona con otra fila en vuelo.
        var actoresDelRol = instance.Actors.Count(a => string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase));
        var salida = IdentityApprovalResolver.TieneVencidaLocal(instance, now)
            ? await IdentityApprovalResolver.SalidaDeBorradorAsync(repo, instance, ct).ConfigureAwait(false)
            : null;
        var activa = instance.BiometricValidations.FirstOrDefault(v =>
            string.Equals(v.PartyRole, parte, StringComparison.OrdinalIgnoreCase)
            && (actoresDelRol <= 1 || BiometricRules.DocumentoCoincide(v, subject.TipoDocumento, subject.NumeroDocumento))
            && !BiometricRules.EsAprobadaDeOtraPersona(v, subject.TipoDocumento, subject.NumeroDocumento)
            && v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso
                or BiometricEstados.Aprobado or BiometricEstados.PendienteEnvio
            && !(v.ExpiredManuallyAt != null && !BiometricRules.EsAprobadaVigente(v, now))
            && !IdentidadVencidaRevalidacion.YaNoBloquea(v, instance, now, salida));
        if (activa is not null)
            return (null, "validacion_en_curso", null, null);

        // Bug #15279 — la fila propia vencida no basta: si el trámite la sigue acreditando por otra vía, no se duplica.
        if (!string.IsNullOrWhiteSpace(subject.TipoDocumento) && !string.IsNullOrWhiteSpace(subject.NumeroDocumento)
            && instance.BiometricValidations.Any(v => IdentidadVencidaRevalidacion.YaNoBloquea(v, instance, now, salida))
            && await IdentidadVencidaRevalidacion.ConservaOTieneOtraAsync(
                repo, instance, parte.ToLowerInvariant(), subject.TipoDocumento.Trim(), subject.NumeroDocumento.Trim(), now, ct)
                .ConfigureAwait(false))
            return (null, IdentidadAprobada, null, null);

        ProcedureInstanceBiometricValidation? vencidaAnterior = null;
        if (!string.IsNullOrWhiteSpace(subject.TipoDocumento) && !string.IsNullOrWhiteSpace(subject.NumeroDocumento))
        {
            var rol = parte.ToLowerInvariant();
            var tipo = subject.TipoDocumento.Trim();
            var documento = subject.NumeroDocumento.Trim();
            var ultima = IdentidadVencidaRevalidacion.UltimaAprobadaPropia(instance, rol, tipo, documento);
            if (ultima is not null && IdentidadVencidaRevalidacion.YaNoBloquea(ultima, instance, now, salida))
            {
                vencidaAnterior = ultima;
                // Con un intento posterior (rechazado/expirado) se reenvía ESA fila, con su tope de rondas.
                if (IdentidadVencidaRevalidacion.IntentoPosterior(instance, rol, tipo, documento, ultima) is { } intento)
                    return await HandleAsync(
                        command with { ValidationId = intento.Id, RevalidaValidationId = ultima.Id }, ct)
                        .ConfigureAwait(false);
            }
        }

        var emailSolicitado = string.IsNullOrWhiteSpace(command.Email) ? null : command.Email.Trim();
        var emailActual = (subject.Email ?? string.Empty).Trim();
        var emailActualizado = emailSolicitado is not null
            && !string.Equals(emailActual, emailSolicitado, StringComparison.OrdinalIgnoreCase);
        var emailDestino = emailActualizado ? emailSolicitado! : emailActual;

        if (string.IsNullOrWhiteSpace(subject.Nombre) || string.IsNullOrWhiteSpace(subject.TipoDocumento)
            || string.IsNullOrWhiteSpace(subject.NumeroDocumento) || string.IsNullOrWhiteSpace(emailDestino))
            return (null, "datos_incompletos", null, null);

        // Bug #15224 — con un flujo manual abierto para esta persona (en otro trámite o prevalidación) no sale un segundo enlace.
        if (await repo.FindFlujoManualAbiertoAsync(command.TenantId, subject.TipoDocumento!, subject.NumeroDocumento!,
                mandateSignerId: null, exceptoValidationId: null, ct).ConfigureAwait(false) is not null)
            return (null, "identidad_manual", null, null);

        // Bug #13885 — una validación en vuelo del mismo documento en otro trámite impediría guardar la nueva.
        if (await IdentityInFlightRelease.LiberarAsync(
                repo, audit, command.TenantId, subject.TipoDocumento!, subject.NumeroDocumento!, now, ct)
                .ConfigureAwait(false) is not null)
            return (null, "validacion_en_curso", null, null);

        // Núcleo COMPARTIDO con el wizard (llamada a Kyverum + creación/encolado de la fila): HU #14627 no
        // duplica esa integración, solo decide a quién y cuándo se le dispara.
        var (coreResult, coreError, _) = await kyverumVerify.EnviarYCrearValidacionAsync(
            instance, command.TenantId, parte, subject.Nombre!, subject.TipoDocumento!, subject.NumeroDocumento!,
            emailDestino, requestedBy: null, ct).ConfigureAwait(false);
        if (coreError is not null)
            return (null, coreError, null, null);

        // HU #13821 (Épica #13817) — mismo criterio que el reenvío: el correo corregido también queda en el
        // actor (o su representante legal). El actor ya está en memoria, no hace falta recargarlo.
        var actorActualizado = emailActualizado && AplicarEmailAlActor(actor, emailDestino);

        await audit.LogAsync(new IdentityValidationAuditEntry(
            IdentityValidationAuditStages.Resend,
            IdentityValidationAuditOutcomes.Ok,
            TenantId: command.TenantId,
            ProcedureInstanceId: instance.Id,
            ValidationId: coreResult!.Validation.Id,
            PartyRole: parte,
            Message: vencidaAnterior is null
                ? "Envío administrativo por primera vez (sin fila previa)."
                : $"Revalidación administrativa por identidad vencida (anterior {vencidaAnterior.Id}).",
            Detail: $"correo_destino={EditarPrevalidacionHandler.MaskEmail(emailDestino)}; encolado={coreResult.Queued}"
                + UsuarioDetail(command.ChangedByUserId)),
            ct).ConfigureAwait(false);

        await repo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = command.TenantId,
            ProcedureInstanceId = instance.Id,
            Tipo = EventoTipo,
            Payload = JsonSerializer.Serialize(new
            {
                validation_id = coreResult.Validation.Id,
                party_role = parte,
                ordinal = command.Ordinal,
                primera_vez = vencidaAnterior is null,
                revalidacion = vencidaAnterior is not null,
                validation_id_anterior = vencidaAnterior?.Id,
                email_actualizado = emailActualizado,
                correo_anterior = emailActualizado ? emailActual : null,
                correo_destino = emailDestino,
                actor_actualizado = actorActualizado,
                encolado = coreResult.Queued,
            }),
            CreatedAt = now,
            CreatedBy = command.ChangedByUserId,
        }, ct).ConfigureAwait(false);

        await repo.SaveChangesAsync(ct).ConfigureAwait(false);

        return (new AdminReenviarValidacionIdentidadResult(
            coreResult.Validation, coreResult.CaptureUrl, emailActualizado, coreResult.Queued), null, null, null);
    }
}

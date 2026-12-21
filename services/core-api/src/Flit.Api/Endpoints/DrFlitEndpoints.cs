using System.Security.Claims;
using Flit.Admin.Application.Auditing;
using Flit.Admin.Application.Plataforma.DrFlit;
using Flit.Api.Authorization;
using Flit.DrFlit.Application.Abstractions;
using Flit.DrFlit.Application.Chat;
using Flit.DrFlit.Application.Manual;
using Flit.DrFlit.Application.SupportCases;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// DR. FLIT — chat con LLM sobre el manual (HU #12922, Épica #12718, ADR-0060 §5.1).
/// <para>
/// Cualquier usuario autenticado de un producto de la suite con DR. FLIT (Épica #14791, ADR-0103): el producto sale
/// del token (<see cref="DrFlitCallerProduct"/>) y <see cref="DrFlitProductFilter"/> aplica su interruptor. El tope
/// diario se cuenta por tenant y usuario, así que el tenant NO sale del header para un usuario de compañía: sale del
/// token, igual que en <see cref="Middleware.TenantEnforcementMiddleware"/>. Si no, cambiar <c>X-Tenant-Id</c> daría
/// un cupo nuevo. El SuperAdmin usa la compañía del header si la manda y, si no, la suya del token.
/// </para>
/// <para>
/// LLM caído, fuera de contrato o tope alcanzado NO son errores HTTP: responden 200 con
/// <c>status</c> = <c>degraded</c> o <c>rate_limited</c> (§5.1). Solo la entrada inválida es 400, y en
/// ese caso no se consume tope ni se llama al modelo.
/// </para>
/// </summary>
public static class DrFlitEndpoints
{
    public const int MaxMessageLength = 2000;
    public const int MaxHistoryTurns = 12;
    public const int MaxSessionCapabilities = 50;
    public const int MaxCapabilityIdLength = 100;

    /// <summary>Único transporte de esta ronda (ADR-0103): el <c>POST /chat</c> actual.</summary>
    public const string TurnsMode = "turnos";

    public static IEndpointRouteBuilder MapDrFlitEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/v1/dr-flit").RequireAuthorization();

        // HU #14771 → Épica #14791 (HU #14924) — visibilidad por producto para el Shell. Solo lee: sin fila = false.
        // Sin el filtro del interruptor: es justo lo que dice si está apagado.
        group.MapGet("/ui", GetUiVisibilityAsync)
            .WithName("DrFlitGetUiVisibility")
            .WithSummary("Indica si DR. FLIT (FAB y panel) debe mostrarse en el producto del token")
            .Produces<DrFlitUiVisibilityResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // Épica #14791 · HU #15209 (ADR-0103) — sesión del asistente: modo de transporte y capacidades habilitadas.
        group.MapPost("/session", OpenSession)
            .AddEndpointFilter<DrFlitProductFilter>()
            .WithName("DrFlitOpenSession")
            .WithSummary("Abre la sesión del asistente: modo de transporte y capacidades habilitadas")
            .Produces<DrFlitSessionResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // HU #12931 — consentimiento de tratamiento de datos: consultar y aceptar la versión vigente.
        group.MapGet("/consent", GetConsentAsync)
            .AddEndpointFilter<DrFlitProductFilter>()
            .WithName("DrFlitGetConsent")
            .WithSummary("Versión vigente del tratamiento de datos de DR. FLIT y si el usuario ya la aceptó")
            .Produces<DrFlitConsentResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized);

        group.MapPost("/consent", AcceptConsentAsync)
            .AddEndpointFilter<DrFlitProductFilter>()
            .WithName("DrFlitAcceptConsent")
            .WithSummary("Registra que el usuario aceptó la versión vigente del tratamiento de datos")
            .Produces<DrFlitConsentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status401Unauthorized);

        group.MapPost("/chat", ChatAsync)
            .AddEndpointFilter<DrFlitProductFilter>() // antes que el consentimiento: apagado = 403, no 428
            .AddEndpointFilter<DrFlitConsentRequiredFilter>()
            .WithName("DrFlitChat")
            .WithSummary("Clasifica la intención del mensaje libre y responde dudas citando el manual")
            .Produces<DrFlitChatResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized);

        group.MapPost("/support-cases", CreateSupportCaseAsync)
            .AddEndpointFilter<DrFlitProductFilter>() // antes que el consentimiento: apagado = 403, no 428
            .AddEndpointFilter<DrFlitConsentRequiredFilter>()
            .WithName("DrFlitCreateSupportCase")
            .WithSummary("Crea un caso de soporte (Bug en FLIT - SOPORTE) a partir del formulario confirmado")
            .Produces<DrFlitSupportCaseCreatedResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        group.MapPost("/support-cases/attachments", UploadAttachmentAsync)
            .AddEndpointFilter<DrFlitProductFilter>() // antes que el consentimiento: apagado = 403, no 428
            .AddEndpointFilter<DrFlitConsentRequiredFilter>()
            .WithName("DrFlitUploadSupportAttachment")
            .WithSummary("Sube un adjunto temporal para un caso de soporte aún no creado")
            .DisableAntiforgery() // API con JWT en header, sin cookies: el antiforgery no aplica (igual que banners/branding)
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<DrFlitSupportAttachmentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }

    internal static async Task<IResult> ChatAsync(
        HttpContext httpContext,
        [FromHeader(Name = "X-Tenant-Id")] Guid? tenantHeader,
        [FromBody] DrFlitChatRequestBody? body,
        IDrFlitAssistant assistant,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCaller(httpContext, tenantHeader);
        if (caller.Error is not null)
            return caller.Error;
        var (tenantId, userId) = (caller.TenantId, caller.UserId);

        var validation = Validate(body)
            ?? DrFlitCallerProduct.ValidateBodyProduct(body!.Product, DrFlitCallerProduct.Current(httpContext));
        if (validation is not null)
            return BadRequest(validation);

        // Validate ya garantizó que no hay turnos null, con role conocido y con texto.
        var history = (body!.History ?? [])
            .OfType<DrFlitChatTurnBody>()
            .Select(t => new DrFlitTurn(
                string.Equals(t.Role, "user", StringComparison.Ordinal) ? DrFlitTurnRole.User : DrFlitTurnRole.Assistant,
                t.Text!))
            .ToList();

        var result = await assistant
            .AskAsync(
                new DrFlitChatRequest(
                    tenantId, userId, body.Message!.Trim(), history, ResolveManualProfile(httpContext.User),
                    DrFlitCallerProduct.Current(httpContext)),
                cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(ToResponse(result));
    }

    /// <summary>
    /// HU #12925 — radica el caso confirmado por el usuario. 201 con el número de caso (el enlace al work
    /// item solo para SuperAdmin); 400 si el formulario o los adjuntos no son válidos; 502 si el sistema de
    /// soporte no respondió tras el reintento, con <c>code = support_unavailable</c> para que el frontend
    /// ofrezca los canales de soporte estáticos.
    /// </summary>
    internal static async Task<IResult> CreateSupportCaseAsync(
        HttpContext httpContext,
        [FromHeader(Name = "X-Tenant-Id")] Guid? tenantHeader,
        [FromBody] DrFlitSupportCaseRequestBody? body,
        CreateSupportCaseHandler handler,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCaller(httpContext, tenantHeader);
        if (caller.Error is not null)
            return caller.Error;
        if (body is null)
            return BadRequest("Falta el formulario del caso.");

        // Épica #14791 (HU #14923) — el producto del caso sale del token; el del body solo se acepta si coincide.
        var product = DrFlitCallerProduct.Current(httpContext);
        if (DrFlitCallerProduct.ValidateBodyProduct(body.Product, product) is { } productError)
            return BadRequest(productError);

        var result = await handler.HandleAsync(
            new CreateSupportCaseCommand(
                caller.TenantId, caller.UserId, RequestTenantResolver.IsSuperAdmin(httpContext.User),
                body.Nombre, body.Email, body.Telefono, body.Compania, body.Detalle, body.ResultadoEsperado,
                body.Frecuencia, body.Titulo, body.Prioridad, body.AffectedModule, body.AttachmentIds)
            {
                ProductCode = product,
            },
            cancellationToken).ConfigureAwait(false);

        return result.Outcome switch
        {
            CreateSupportCaseOutcome.Created => Results.Created(
                (string?)null, new DrFlitSupportCaseCreatedResponse(result.CaseId!.Value, result.CaseUrl, result.AttachmentsFailed)),
            CreateSupportCaseOutcome.ProviderUnavailable => Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Soporte no disponible",
                detail: result.Error,
                extensions: new Dictionary<string, object?> { ["code"] = "support_unavailable" }),
            _ => BadRequest(result.Error ?? "Formulario inválido."),
        };
    }

    /// <summary>
    /// HU #12924 — adjunto de un caso aún no confirmado. 201 con el id que el formulario manda luego en
    /// <c>attachmentIds</c>; 400 si falta, no es de un tipo permitido o supera el tamaño configurado.
    /// </summary>
    internal static async Task<IResult> UploadAttachmentAsync(
        HttpContext httpContext,
        [FromHeader(Name = "X-Tenant-Id")] Guid? tenantHeader,
        IFormFile? file,
        UploadSupportAttachmentHandler handler,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCaller(httpContext, tenantHeader);
        if (caller.Error is not null)
            return caller.Error;

        await using var content = file?.OpenReadStream();
        var result = await handler.HandleAsync(
            new UploadSupportAttachmentCommand(
                caller.TenantId, caller.UserId, file?.FileName, file?.ContentType, file?.Length ?? 0, content),
            cancellationToken).ConfigureAwait(false);

        return result.Outcome == UploadSupportAttachmentOutcome.Uploaded
            ? Results.Created(
                (string?)null,
                new DrFlitSupportAttachmentResponse(result.Attachment!.Id, result.Attachment.FileName, result.Attachment.SizeBytes))
            : BadRequest(result.Error ?? "Adjunto inválido.");
    }

    /// <summary>
    /// HU #14771 → Épica #14791 (HU #14924) — si el Shell del producto debe montar FAB/panel de DR. FLIT. Solo lee
    /// (sin fila = <c>false</c>). <c>producto</c> es opcional para que el Shell de Trámites de hoy siga funcionando
    /// sin él; si viene, debe ser el del token (400 si no).
    /// </summary>
    internal static async Task<IResult> GetUiVisibilityAsync(
        HttpContext httpContext,
        [FromQuery(Name = "producto")] string? producto,
        [FromServices] IDrFlitProductSettingsService settings,
        CancellationToken cancellationToken)
    {
        var product = DrFlitCallerProduct.ResolveFor(httpContext);
        if (product is null)
            return DrFlitProductFilter.NotAllowed();
        if (DrFlitCallerProduct.ValidateBodyProduct(producto, product) is { } error)
            return BadRequest(error);

        var uiEnabled = await settings.IsUiEnabledAsync(product, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new DrFlitUiVisibilityResponse(uiEnabled));
    }

    /// <summary>
    /// Épica #14791 · HU #15209 (ADR-0103) — abre la sesión del asistente. En esta ronda el único transporte es
    /// <c>turnos</c> (<c>POST /chat</c>) y las capacidades son las que la app registró y pidió: todas son consultas de
    /// solo lectura que corren en el navegador con la sesión del usuario, así que no amplían permisos. El modo
    /// <c>externo</c> (Mía/Mateo/Exxo) es de la Feature D. 400 si el producto del body no es el del token.
    /// </summary>
    internal static IResult OpenSession(HttpContext httpContext, [FromBody] DrFlitSessionRequestBody? body)
    {
        if (ResolveUserId(httpContext.User) is null)
            return Results.Unauthorized();
        if (string.IsNullOrWhiteSpace(body?.Product))
            return BadRequest("Falta el producto.");
        if (DrFlitCallerProduct.ValidateBodyProduct(body.Product, DrFlitCallerProduct.Current(httpContext)) is { } productError)
            return BadRequest(productError);

        var requested = body.Capabilities ?? [];
        if (requested.Count > MaxSessionCapabilities)
            return BadRequest($"Se admiten máximo {MaxSessionCapabilities} capacidades.");

        var capabilities = new List<string>(requested.Count);
        foreach (var id in requested)
        {
            if (id is null || !IsCapabilityId(id))
                return BadRequest("Cada capacidad debe ser un identificador como «tramites.buscar-placa».");
            if (!capabilities.Contains(id, StringComparer.Ordinal))
                capabilities.Add(id);
        }

        return Results.Ok(new DrFlitSessionResponse(TurnsMode, capabilities, External: null));
    }

    /// <summary>Minúsculas, dígitos y separadores <c>. - _</c> entre ellos; máximo 100 caracteres.</summary>
    internal static bool IsCapabilityId(string id) =>
        id.Length is > 0 and <= MaxCapabilityIdLength
        && char.IsAsciiLetterLower(id[0])
        && char.IsAsciiLetterOrDigit(id[^1])
        && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_');

    /// <summary>HU #12931 — versión vigente y si el usuario ya la aceptó (una vez por usuario y versión).</summary>
    internal static async Task<IResult> GetConsentAsync(
        HttpContext httpContext,
        IDrFlitConsentStore store,
        IDrFlitConsentSettings settings,
        CancellationToken cancellationToken)
    {
        var userId = ResolveUserId(httpContext.User);
        if (userId is null)
            return Results.Unauthorized();

        var version = settings.CurrentVersion;
        var accepted = await store.HasAcceptedAsync(userId.Value, version, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new DrFlitConsentResponse(version, accepted));
    }

    /// <summary>
    /// HU #12931 — registra la aceptación con su evidencia (fecha, IP, user agent). Solo se acepta la
    /// versión vigente: si el cliente muestra un texto viejo, 409 con la versión que corresponde.
    /// </summary>
    internal static async Task<IResult> AcceptConsentAsync(
        HttpContext httpContext,
        [FromHeader(Name = "X-Tenant-Id")] Guid? tenantHeader,
        [FromBody] DrFlitConsentAcceptBody? body,
        IDrFlitConsentStore store,
        IDrFlitConsentSettings settings,
        IAuditContextAccessor auditContext,
        CancellationToken cancellationToken)
    {
        var caller = ResolveCaller(httpContext, tenantHeader);
        if (caller.Error is not null)
            return caller.Error;
        if (string.IsNullOrWhiteSpace(body?.Version))
            return BadRequest("Falta la versión aceptada.");

        var current = settings.CurrentVersion;
        if (!string.Equals(body.Version.Trim(), current, StringComparison.Ordinal))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Versión desactualizada",
                detail: "El texto de tratamiento de datos cambió. Léelo de nuevo antes de aceptarlo.",
                extensions: new Dictionary<string, object?> { ["code"] = "consent_version_mismatch", ["version"] = current });
        }

        var userAgent = httpContext.Request.Headers.UserAgent.ToString();
        await store.RecordAsync(
            new DrFlitConsentAcceptance(
                caller.TenantId, caller.UserId, current, auditContext.ClientIp, userAgent.Length > 0 ? userAgent : null),
            cancellationToken).ConfigureAwait(false);

        return Results.Created((string?)null, new DrFlitConsentResponse(current, true));
    }

    /// <summary>
    /// HU #13023 — perfil EFECTIVO del rol del JWT, con la MISMA precedencia que
    /// <c>roleFromPayload</c>/<c>isOtUser</c> del frontend (<c>dr-flit-context.ts</c>): SuperAdmin →
    /// OT (rol <c>ot_admin</c> o tenant de tipo TRANSIT_OFFICE) → AdminCompany → Gestor. Acota el
    /// manual del <c>system</c> a la audiencia de quien pregunta.
    /// </summary>
    internal static DrFlitManualProfile ResolveManualProfile(ClaimsPrincipal user)
    {
        if (RequestTenantResolver.IsSuperAdmin(user))
            return DrFlitManualProfile.SuperAdmin;
        if (RequestTenantResolver.HasRole(user, AdminAuthorization.OtAdminRole) || IsTransitOfficeTenant(user))
            return DrFlitManualProfile.OtAdmin;
        if (RequestTenantResolver.HasRole(user, AdminAuthorization.AdminCompanyRole))
            return DrFlitManualProfile.AdminCompany;
        return DrFlitManualProfile.Gestor;
    }

    private static bool IsTransitOfficeTenant(ClaimsPrincipal user) =>
        string.Equals(
            user.FindFirstValue(AdminAuthorization.EntityTypeClaimType),
            AdminAuthorization.TransitOfficeEntityType,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Tenant y usuario de la petición. El tenant del cupo y de los adjuntos sale del token para un usuario
    /// de compañía (el header no manda). El SuperAdmin usa la compañía del header si la manda (Trámites con una
    /// compañía activa) y, si no, la suya del token: fuera de Trámites no hay selector de compañía (Épica #14791).
    /// </summary>
    private static (Guid TenantId, Guid UserId, IResult? Error) ResolveCaller(HttpContext httpContext, Guid? tenantHeader)
    {
        var userId = ResolveUserId(httpContext.User);
        if (userId is null)
            return (default, default, Results.Unauthorized());

        if (RequestTenantResolver.IsSuperAdmin(httpContext.User))
        {
            if (tenantHeader is { } selected && selected != Guid.Empty)
                return (selected, userId.Value, null);
            return RequestTenantResolver.TryResolveNonEmptyTenantId(httpContext.User, out var ownTenant)
                ? (ownTenant, userId.Value, null)
                : (default, default, BadRequest("Falta header X-Tenant-Id"));
        }

        return RequestTenantResolver.TryResolveNonEmptyTenantId(httpContext.User, out var tenantId)
            ? (tenantId, userId.Value, null)
            : (default, default, Results.Problem(
                statusCode: StatusCodes.Status403Forbidden, title: "Forbidden",
                detail: "El usuario autenticado no tiene una compañía asignada."));
    }

    /// <summary>Validación de entrada (AC3). Devuelve el motivo o <c>null</c> si es válida.</summary>
    internal static string? Validate(DrFlitChatRequestBody? body)
    {
        if (body is null || string.IsNullOrWhiteSpace(body.Message))
            return "El mensaje no puede estar vacío.";
        if (body.Message.Length > MaxMessageLength)
            return $"El mensaje supera {MaxMessageLength} caracteres.";

        var history = body.History ?? [];
        if (history.Count > MaxHistoryTurns)
            return $"El historial admite máximo {MaxHistoryTurns} turnos.";

        foreach (var turn in history)
        {
            if (turn is null || (turn.Role is not ("user" or "assistant")))
                return "Cada turno del historial debe tener role 'user' o 'assistant'.";
            if (string.IsNullOrWhiteSpace(turn.Text))
                return "Cada turno del historial debe tener texto.";
            if (turn.Text.Length > MaxMessageLength)
                return $"Un turno del historial supera {MaxMessageLength} caracteres.";
        }

        return null;
    }

    internal static DrFlitChatResponse ToResponse(DrFlitChatResult result) => new(
        Status: result.Status.ToWire(),
        // Sin respuesta válida del LLM no hay intención: el contrato pide un valor y no_claro es el que
        // no dispara ninguna acción en el frontend.
        Intent: (result.Intent ?? DrFlitIntent.NoClaro).ToWire(),
        Reply: result.Reply,
        Citations: [.. result.Citations.Select(a => new DrFlitCitationResponse(
            a.Slug, a.Title, a.Href, a.SourceHref, a.PrimarySource))],
        SuggestGestionIntent: result.GestionTarget,
        Usage: new DrFlitUsageResponse(result.MessagesUsedToday, result.DailyLimit));

    private static IResult BadRequest(string detail) =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad Request", detail: detail);

    /// <summary>Id del usuario autenticado (claim <c>sub</c>/NameIdentifier), o null si no resuelve.</summary>
    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}

/// <summary>Body de <c>POST /api/v1/dr-flit/chat</c>.</summary>
public sealed class DrFlitChatRequestBody
{
    public string? Message { get; set; }

    /// <summary>Últimos turnos de la conversación (los guarda el cliente en sessionStorage).</summary>
    public IReadOnlyList<DrFlitChatTurnBody?>? History { get; set; }

    /// <summary>Módulo o ruta actual. Se acepta por contrato; hoy el chat no lo usa.</summary>
    public string? RouteScope { get; set; }

    /// <summary>Épica #14791 — opcional; si viene debe ser el producto del token (400 si no). No manda: manda el token.</summary>
    public string? Product { get; set; }
}

public sealed class DrFlitChatTurnBody
{
    public string? Role { get; set; }

    public string? Text { get; set; }
}

public sealed record DrFlitChatResponse(
    string Status,
    string Intent,
    string Reply,
    IReadOnlyList<DrFlitCitationResponse> Citations,
    string? SuggestGestionIntent,
    DrFlitUsageResponse Usage);

public sealed record DrFlitCitationResponse(
    string Slug,
    string Title,
    string Href,
    string? SourceHref,
    bool PrimarySource);

public sealed record DrFlitUsageResponse(int MessagesUsedToday, int DailyLimit);

/// <summary>Body de <c>POST /api/v1/dr-flit/support-cases</c> (nombres del contrato §5.2, en español).</summary>
public sealed class DrFlitSupportCaseRequestBody
{
    public string? Nombre { get; set; }

    public string? Email { get; set; }

    public string? Telefono { get; set; }

    public string? Compania { get; set; }

    public string? Detalle { get; set; }

    public string? ResultadoEsperado { get; set; }

    /// <summary><c>una_vez</c> | <c>a_veces</c> | <c>siempre</c>.</summary>
    public string? Frecuencia { get; set; }

    public string? Titulo { get; set; }

    /// <summary><c>Alta</c> | <c>Media</c> | <c>Baja</c>.</summary>
    public string? Prioridad { get; set; }

    /// <summary>Mejor esfuerzo del cliente (ruta actual); el backend lo valida contra el allow-list.</summary>
    public string? AffectedModule { get; set; }

    public IReadOnlyList<Guid>? AttachmentIds { get; set; }

    /// <summary>Épica #14791 — opcional; si viene debe ser el producto del token (400 si no). No manda: manda el token.</summary>
    public string? Product { get; set; }
}

/// <summary>Respuesta 201 de <c>POST /api/v1/dr-flit/support-cases</c>.</summary>
/// <param name="CaseUrl">Solo si el caller es SuperAdmin; para el resto, <c>null</c>.</param>
public sealed record DrFlitSupportCaseCreatedResponse(int CaseId, string? CaseUrl, int AttachmentsFailed);

/// <summary>HU #14771 — visibilidad de FAB/panel para el Shell.</summary>
public sealed record DrFlitUiVisibilityResponse(bool UiEnabled);

/// <summary>HU #12931 — estado del consentimiento del usuario.</summary>
public sealed record DrFlitConsentResponse(string Version, bool Accepted);

/// <summary>Body de <c>POST /api/v1/dr-flit/consent</c>: la versión del texto que el usuario leyó.</summary>
public sealed class DrFlitConsentAcceptBody
{
    public string? Version { get; set; }
}

/// <summary>Respuesta 201 de <c>POST /api/v1/dr-flit/support-cases/attachments</c>.</summary>
public sealed record DrFlitSupportAttachmentResponse(Guid Id, string Filename, long SizeBytes);

/// <summary>Body de <c>POST /api/v1/dr-flit/session</c> (<c>DrFlitSessionRequest</c> de <c>@flit/dr-flit</c>).</summary>
public sealed class DrFlitSessionRequestBody
{
    /// <summary>Debe coincidir con el producto del token.</summary>
    public string? Product { get; set; }

    /// <summary>Ids de las capacidades que la app registró, p. ej. <c>tramites.buscar-placa</c>.</summary>
    public IReadOnlyList<string?>? Capabilities { get; set; }
}

/// <summary>Respuesta de <c>POST /api/v1/dr-flit/session</c> (<c>DrFlitSessionResponse</c> de <c>@flit/dr-flit</c>).</summary>
/// <param name="Mode">Hoy siempre <c>turnos</c>.</param>
/// <param name="External">Solo con modo <c>externo</c> (Feature D); hoy siempre <c>null</c>.</param>
public sealed record DrFlitSessionResponse(string Mode, IReadOnlyList<string> Capabilities, DrFlitSessionExternal? External);

/// <summary>URL firmada del proveedor externo y su vencimiento (reservado para la Feature D).</summary>
public sealed record DrFlitSessionExternal(string SignedUrl, DateTimeOffset ExpiresAt);

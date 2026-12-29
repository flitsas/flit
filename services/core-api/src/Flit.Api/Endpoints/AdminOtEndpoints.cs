using System.Globalization;
using System.Security.Claims;
using Flit.Admin.Application.Auditing;
using Flit.Admin.Application.OtClientProcedures;
using Flit.Admin.Application.OtClientScopes;
using Flit.Admin.Application.OtClientProcedures.ApproveOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.GetOtBandejaCounters;
using Flit.Admin.Application.OtClientProcedures.GetOtBandejaHealth;
using Flit.Admin.Application.OtClientProcedures.GetOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.ListOtClientProcedures;
using Flit.Admin.Application.OtClientProcedures.RejectOtClientProcedure;
using Flit.Admin.Application.OtDocumentPrecedence;
using Flit.Queries.Domain;
using Flit.Admin.Application.OtDocumentPrecedence.ListOtDocumentPrecedence;
using Flit.Admin.Application.OtDocumentPrecedence.UpdateOtDocumentPrecedence;
using Flit.Admin.Application.OtDocumentTags;
using Flit.Admin.Application.OtDocumentTags.CreateOtDocumentTag;
using Flit.Admin.Application.OtDocumentTags.DeleteOtDocumentTag;
using Flit.Admin.Application.OtDocumentTags.ListOtDocumentTags;
using Flit.Admin.Application.OtRules;
using Flit.Admin.Application.OtRules.CreateOtRule;
using Flit.Admin.Application.OtRules.ListOtRules;
using Flit.Admin.Application.OtRules.UpdateOtRule;
using Flit.Admin.Application.OtProfile.GetOtProfile;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.UseCases.RevocationRequests;
using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Application.UseCases.ImprintSignatures;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.RevocationRequests;
using Flit.Admin.Application.OtProfile.UpdateOtFeatureFlag;
using Flit.Admin.Application.OtProfile.UpdateOtProfile;
using Flit.Admin.Application.OtRequirements.GetOtRequirements;
using Flit.Admin.Application.OtRequirements.UpdateOtRequirements;
using Flit.Admin.Application.OtWebhooks;
using Flit.Admin.Application.OtWebhooks.CreateOtWebhook;
using Flit.Admin.Application.OtWebhooks.ListOtApiLogs;
using Flit.Admin.Application.OtWebhooks.ListOtWebhooks;
using Flit.Admin.Application.OtWebhooks.UpdateOtWebhook;
using Flit.Api.Authorization;
using Flit.Api.Endpoints.Auditing;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.OtRequirements;
using Flit.Infrastructure.OtClientProcedures;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Modules.Security.Application.Auth.CancelInvitation;
using Flit.Modules.Security.Application.Auth.CreateInvitation;
using Flit.Modules.Security.Application.Auth.ReactivateInvitation;
using Flit.Modules.Security.Application.Auth.ResendInvitation;
using Flit.Modules.Security.Application.Auth.UpdateInvitationRoles;
using Flit.Modules.Security.Application.Auth.BulkInvitation;
using Flit.Modules.Security.Application.PermissionOverrides;
using Flit.Modules.Security.Application.UserManagement.DeleteUser;
using Flit.Modules.Security.Application.UserManagement.SuspendUser;
using Flit.Modules.Security.Application.UserManagement.UnsuspendUser;
using Flit.Modules.Security.Application.UserManagement.UpdateUser;
using Flit.Modules.Security.Domain.Auth;
using Flit.Modules.Security.Domain.UserManagement;
using Flit.Modules.Security.Domain.UserRoles;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Flit.Api.Endpoints;

/// <summary>
/// Endpoints de administración OT — perfil, modo Dashboard/QX, feature flags (HU #10215),
/// webhooks / bitácora API (HU #10216), trámites de clientes tenant admin (HU #10217),
/// motor de reglas (HU #10221) y prelación/etiquetas documentales (HU #10222).
/// El tenant se resuelve exclusivamente del claim JWT <c>tenant_id</c> (AC5).
/// </summary>
/// <remarks>
/// Épica #13216 (HU #13391) — patrón de autorización por PERMISO dentro del grupo: una ruta puede añadir
/// <c>.RequirePermission(slug)</c>, que se COMBINA EN AND con la <see cref="AdminAuthorization.OtModulePolicy"/>
/// del grupo (ambas se exigen; ninguna sustituye a la otra). El primero y único caso es
/// <c>POST /consolidados/lotes</c> con <c>consolidado-masivo.download</c> (ADR-0070 adenda v4 A4.4, D-FB4): el
/// <c>ot_admin</c> lo recibe por el seeder (#13369), los demás usuarios OT solo si RBAC se lo concede, y el Super
/// Admin pasa por el bypass de <see cref="PermissionAuthorizationHandler"/>. El test de arquitectura
/// <c>ConsolidadoLoteOtPermisoArchitectureTests</c> fija que ninguna otra ruta del grupo gane el requisito por
/// accidente.
/// </remarks>
public static partial class AdminOtEndpoints
{
    public static IEndpointRouteBuilder MapAdminOtEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/ot")
            .RequireAuthorization(AdminAuthorization.OtModulePolicy)
            // HU #14966 (A5): trámite de un cliente fuera del alcance del usuario OT -> 403 OT_PROCEDURE_OUT_OF_SCOPE.
            .AddEndpointFilter<OtProcedureOutOfScopeFilter>()
            .WithTags("Admin · OT");

        group.MapGet("/profile", GetProfileAsync)
            .WithName("AdminOtGetProfile")
            .WithSummary("Obtiene el perfil OT del tenant autenticado")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        // HU #12854/#12855 (Feature #12847, Épica #12751): PATCH /profile resuelve el tenant
        // objetivo con ResolveOtUserScopeAsync (SuperAdmin exige ?transitOfficeId, 400/404 igual
        // que Requisitos) y exige SuperAdminPolicy — GET /profile (arriba) NO cambia: lo siguen
        // usando Shell.goOtHub/OtHubLayout para resolver el organismo antes de saber el rol.
        // RNF01/RF05 (ADR-0024): audita como failure los intentos fallidos de escribir el
        // perfil OT (p. ej. campos oficiales RUNT o modo inválido) en scope independiente.
        group.MapPatch("/profile", UpdateProfileAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .AddEndpointFilter(new ConfigAuditFailureFilter("transit_office_profile", "update"))
            .WithName("AdminOtUpdateProfile")
            .WithSummary("Actualiza el perfil OT del tenant autenticado (solo SuperAdmin)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        // HU #12854/#12855: mismo scoping + SuperAdminPolicy que PATCH /profile.
        group.MapPatch("/feature-flags/{id:guid}", UpdateFeatureFlagAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .AddEndpointFilter(new ConfigAuditFailureFilter("ot_feature_flags", "update"))
            .WithName("AdminOtUpdateFeatureFlag")
            .WithSummary("Activa o desactiva un feature flag OT (solo SuperAdmin)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        // HU #12855: Requisitos ya resolvía el scope (HU #10546); ahora además exige SuperAdminPolicy.
        group.MapGet("/requirements", GetRequirementsAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtGetRequirements")
            .WithSummary("Obtiene los requisitos configurables del OT (RNMC, ruta de placa, identidad) — solo SuperAdmin")
            .Produces(StatusCodes.Status200OK)
            // SuperAdmin debe indicar transitOfficeId (400) y ese organismo debe tener tenant OT (404).
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/requirements", UpdateRequirementsAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .AddEndpointFilter(new ConfigAuditFailureFilter("ot_requirements", "update"))
            .WithName("AdminOtUpdateRequirements")
            .WithSummary("Configura los requisitos del OT (auditado por trigger de BD) — solo SuperAdmin")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/webhooks", CreateWebhookAsync)
            .WithName("AdminOtCreateWebhook")
            .WithSummary("Crea una suscripción webhook OT")
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/webhooks", ListWebhooksAsync)
            .WithName("AdminOtListWebhooks")
            .WithSummary("Lista suscripciones webhook OT del tenant")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPatch("/webhooks/{id:guid}", UpdateWebhookAsync)
            .WithName("AdminOtUpdateWebhook")
            .WithSummary("Actualiza una suscripción webhook OT (hot-update)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/api-logs", ListApiLogsAsync)
            .WithName("AdminOtListApiLogs")
            .WithSummary("Consulta la bitácora de llamadas API OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapGet("/client-procedures", ListClientProceduresAsync)
            .WithName("AdminOtListClientProcedures")
            .WithSummary("Lista trámites de clientes con grant vigente hacia el OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        // Filtros con la gramática de Consultas (HU #12217). Dos rutas, por lo mismo que en el
        // listado del gestor: el catálogo se pide por GET, pero las condiciones viajan por POST
        // porque placa, VIN y radicado admiten pegar una lista completa desde Excel y unos cientos
        // de valores no caben en una query string. El GET de arriba se deja INTACTO: lo siguen
        // usando las tarjetas de la cabecera y los enlaces profundos de los reportes.
        group.MapGet("/client-procedures/fields", GetClientProceduresFilterFieldsAsync)
            .WithName("AdminOtClientProceduresFilterFields")
            .WithSummary("Campos por los que el organismo puede filtrar su bandeja")
            .Produces<IReadOnlyList<QueryFieldDto>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPost("/client-procedures/search", SearchClientProceduresAsync)
            .WithName("AdminOtSearchClientProcedures")
            .WithSummary("Bandeja del organismo filtrada con la gramática de consultas")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapGet("/client-procedures/health", GetClientProceduresHealthAsync)
            .WithName("AdminOtClientProceduresHealth")
            .WithSummary("Diagnóstico de la bandeja OT: trámites entregados con/sin grant vigente (R09)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapGet("/client-procedures/counters", GetClientProceduresCountersAsync)
            .WithName("AdminOtGetClientProceduresCounters")
            .WithSummary("Contadores de la cabecera de la bandeja OT (carga por clase de trabajo)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        // Epic #12686 (HU #12803) — los contadores bajo los MISMOS filtros que la tabla. Gemelo POST
        // de /client-procedures/search por la misma razón que /instances/estado-counts del gestor:
        // las condiciones no caben en una query string, y el estado se ignora (cada tarjeta es uno).
        group.MapPost("/client-procedures/counters", SearchClientProceduresCountersAsync)
            .WithName("AdminOtSearchClientProceduresCounters")
            .WithSummary("Contadores de la bandeja OT bajo los filtros de la tabla")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        // Pestañas por familia de la bandeja (mejora sin HU, Épica #14676): mismo cuerpo que /counters, pero el
        // estado SÍ acota y la familia se ignora; una sola consulta agrupada con el predicado de la tabla.
        group.MapPost("/client-procedures/familia-counts", SearchClientProceduresFamiliaCountsAsync)
            .WithName("AdminOtClientProceduresFamiliaCounts")
            .WithSummary("Conteo por familia de la bandeja OT bajo los filtros de la tabla (pestañas)")
            .Produces<Flit.Api.UseCases.OtBandeja.OtBandejaFamiliaCountsResult>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapGet("/client-procedures/{id:guid}", GetClientProcedureAsync)
            .WithName("AdminOtGetClientProcedure")
            .WithSummary("Obtiene un trámite de cliente si el OT tiene grant vigente")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        // Épica #14781 — PDF del tracking del trámite para el OT: mismo alcance que el detalle de arriba
        // (grant vigente + organismo supervisado), mismas filas que pinta ClientProcedureDetailModal.
        group.MapGet("/client-procedures/{id:guid}/tracking/pdf", GetClientProcedureTrackingPdfAsync)
            .WithName("AdminOtGetClientProcedureTrackingPdf")
            .WithSummary("PDF del tracking de un trámite de cliente si el OT tiene grant vigente")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/client-procedures/{id:guid}/approve", ApproveClientProcedureAsync)
            .WithName("AdminOtApproveClientProcedure")
            .WithSummary("Aprueba un trámite pending_ot de un cliente OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapPost("/client-procedures/{id:guid}/reject", RejectClientProcedureAsync)
            .WithName("AdminOtRejectClientProcedure")
            .WithSummary("Rechaza un trámite pending_ot con motivo obligatorio")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        // Épica #15118 (HU #15121) — solicitud de devolución de estado: la radica SOLO el organismo de
        // tránsito sobre un trámite de un cliente (el tenant sale del trámite, no de X-Tenant-Id).
        group.MapPost("/client-procedures/{id:guid}/devolucion-estado", SubmitClientProcedureReturnRequestAsync)
            .WithName("AdminOtSubmitReturnRequest")
            .WithSummary("Solicita la devolución del estado de un trámite Aprobado o Asignado de un cliente OT")
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        // HU #12576 (Feature #12565) — decisión del OT sobre la solicitud de revocatoria ACTIVA del
        // trámite (sub-flujo ORTOGONAL de HU #12570/#12571/#12572, ADR-0022: no toca TramiteStateMachine).
        group.MapPost("/client-procedures/{id:guid}/revocation-requests/approve", ApproveRevocationRequestAsync)
            .WithName("AdminOtApproveRevocationRequest")
            .WithSummary("Aprueba la solicitud de revocatoria activa de un trámite Aprobado (HU #12576): ejecuta Aprobado→Revocado reutilizando el handler de HU #12166")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapPost("/client-procedures/{id:guid}/revocation-requests/reject", RejectRevocationRequestAsync)
            .WithName("AdminOtRejectRevocationRequest")
            .WithSummary("Rechaza la solicitud de revocatoria activa de un trámite Aprobado (HU #12576): el trámite permanece Aprobado y el gestor puede reintentar")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        // Feature #12565 — motivo + documento de soporte de la solicitud ACTIVA, para que el modal
        // "Decidir revocatoria" los muestre ANTES de aprobar/rechazar (hasta ahora el OT decidía sin
        // verlos: ninguna ruta OT los exponía).
        group.MapGet("/client-procedures/{id:guid}/revocation-requests/active", GetActiveRevocationRequestAsync)
            .WithName("AdminOtGetActiveRevocationRequest")
            .WithSummary("Motivo y documento de soporte de la solicitud de revocatoria activa de un trámite")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        // HU #12578 (Feature #12565) — listado dedicado "Revocatorias" del lado OT: TODOS los intentos
        // de solicitud de revocatoria de los trámites del organismo, en cualquier sub-estado (no solo
        // la ACTIVA que approve/reject de arriba deciden). Mismo scoping de organismo (?transitOfficeId=
        // para SuperAdmin, perfil propio para ot_admin) que el resto de la bandeja OT.
        group.MapGet("/revocation-requests", ListOtRevocationRequestsAsync)
            .WithName("AdminOtListRevocationRequests")
            .WithSummary("Lista las solicitudes de revocatoria de los trámites del organismo (vista dedicada 'Revocatorias')")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPost("/client-procedures/{id:guid}/consolidado", GenerateClientProcedureConsolidadoAsync)
            .WithName("AdminOtGenerateClientProcedureConsolidado")
            .WithSummary("Genera/regenera el expediente consolidado de un trámite de cliente OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapGet("/client-procedures/{id:guid}/consolidado", DownloadClientProcedureConsolidadoAsync)
            .WithName("AdminOtDownloadClientProcedureConsolidado")
            .WithSummary("Descarga el PDF del expediente consolidado de un trámite de cliente OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/client-procedures/{id:guid}/consolidado-maestro", GenerateClientProcedureConsolidadoMaestroAsync)
            .WithName("AdminOtGenerateClientProcedureConsolidadoMaestro")
            .WithSummary("Genera/regenera el expediente consolidado maestro desde la tabla maestra (sin gate FUR). ?force=true reconstruye saltándose la caché de vigencia")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // HU #12785 — ruta ÚNICA de entrega del consolidado (maestro por defecto; ?tipo=consolidado para el
        // del wizard): reconstruye SOLO si la bandera de vigencia está abajo; estado final, Source=user y
        // migrado V1 se sirven tal cual. ?soloLectura=true devuelve el adjunto sin mirar la bandera (vista
        // read-only del OT tras radicar ante Quipux, HU #12787 AC2). Devuelve metadatos: el binario se baja
        // por /documents/{attachmentId}/download o /preview-url.
        group.MapGet("/client-procedures/{id:guid}/consolidado/entrega", DeliverClientProcedureConsolidadoAsync)
            .WithName("AdminOtDeliverClientProcedureConsolidado")
            .WithSummary("Entrega el consolidado vigente (maestro o wizard) de un trámite de cliente OT; reconstruye solo si está desactualizado")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // Épica #13216 (HU #13391) — lote de descarga masiva de consolidados MAESTROS desde la bandeja. Primer
        // RequirePermission del archivo: AND con OtModulePolicy (ver <remarks> de la clase). Consulta, descarga y
        // cancelación siguen en /api/v1/consolidados/lotes/* (sin rutas OT nuevas).
        // Épica #14676 (HU #15066) — lote de licencias de tránsito del OT.
        MapLicenciasLotesOt(group);

        group.MapPost(RutaLotesOt, CrearLoteConsolidadosOtAsync)
            .RequirePermission(Flit.Tramites.Application.UseCases.ConsolidadoLotes.ConsolidadoLotePermisos.Descargar)
            .WithName("CrearLoteConsolidadosMaestrosOt")
            .WithSummary("Crea un lote de descarga masiva de consolidados maestros desde la bandeja del OT")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/client-procedures/{id:guid}/documents", ListClientProcedureDocumentsAsync)
            .WithName("AdminOtListClientProcedureDocuments")
            .WithSummary("Lista los adjuntos del trámite de un cliente OT (sin binarios, con flags de consolidado)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/client-procedures/{id:guid}/documents/{attachmentId:guid}/preview-url", GetClientProcedureDocumentPreviewUrlAsync)
            .WithName("AdminOtGetClientProcedureDocumentPreviewUrl")
            .WithSummary("Obtiene la URL de previsualización inline de un adjunto del trámite de un cliente OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/client-procedures/{id:guid}/documents/{attachmentId:guid}/download", DownloadClientProcedureDocumentAsync)
            .WithName("AdminOtDownloadClientProcedureDocument")
            .WithSummary("Descarga el binario de un adjunto del trámite de un cliente OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/client-procedures/{id:guid}/attachments", UploadClientProcedureLicenciaTransitoAsync)
            .WithName("AdminOtUploadClientProcedureLicenciaTransito")
            .WithSummary("Adjunta la Licencia de Tránsito (LT) al trámite de un cliente OT")
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .DisableAntiforgery();

        // HU #12854/#12855 (Feature #12847, Épica #12751): Reglas resuelve el tenant objetivo con
        // ResolveOtUserScopeAsync (mismo patrón que Requisitos) y exige SuperAdminPolicy.
        group.MapPost("/rules", CreateRuleAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtCreateRule")
            .WithSummary("Crea una regla OT con condiciones AND/OR (solo SuperAdmin)")
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/rules", ListRulesAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtListRules")
            .WithSummary("Lista reglas OT del tenant (solo SuperAdmin)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPatch("/rules/{id:guid}", UpdateRuleAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtUpdateRule")
            .WithSummary("Activa o desactiva una regla OT (hot-swap, solo SuperAdmin)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        // HU #12858/#12859 (Feature #12848, Épica #12751): document-precedence resuelve el tenant
        // objetivo con ResolveOtUserScopeAsync (mismo patrón que Requisitos/Reglas) y exige
        // OtAdminOrSuperAdminPolicy — SuperAdmin u ot_admin, SIN el bypass de
        // entity_type=TRANSIT_OFFICE de OtModulePolicy (el resto de roles OT reciben 403: el Admin
        // OT "solo ordena", ningún otro rol OT conserva ni siquiera eso).
        group.MapGet("/document-precedence", ListDocumentPrecedenceAsync)
            .RequireAuthorization(AdminAuthorization.OtAdminOrSuperAdminPolicy)
            .WithName("AdminOtListDocumentPrecedence")
            .WithSummary("Lista prelación documental por tipo de trámite (SuperAdmin u ot_admin)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapPatch("/document-precedence", UpdateDocumentPrecedenceAsync)
            .RequireAuthorization(AdminAuthorization.OtAdminOrSuperAdminPolicy)
            .WithName("AdminOtUpdateDocumentPrecedence")
            .WithSummary("Reordena prelación documental en batch atómico (SuperAdmin u ot_admin)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        // HU #12858/#12859: etiquetas documentales resuelven el tenant objetivo con el mismo
        // helper y quedan EXCLUSIVAS de SuperAdmin (ni siquiera ot_admin las conserva — a
        // diferencia de document-precedence).
        group.MapPost("/document-tags", CreateDocumentTagAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtCreateDocumentTag")
            .WithSummary("Crea una etiqueta documental OT (solo SuperAdmin)")
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/document-tags", ListDocumentTagsAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtListDocumentTags")
            .WithSummary("Lista etiquetas documentales del tenant (solo SuperAdmin)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapDelete("/document-tags/{id:guid}", DeleteDocumentTagAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtDeleteDocumentTag")
            .WithSummary("Elimina una etiqueta documental OT (solo SuperAdmin)")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        // ── Self-service de usuarios OT (refactor adminOT) ─────────────────────────
        // Mismo grupo/policy (OtModulePolicy: SuperAdmin + ot_admin). Sirve tanto para
        // que SuperAdmin invite al primer adminOT de un tenant recién creado
        // (?transitOfficeId=, resuelto contra admin.transit_office_profiles) como para
        // que un ot_admin autogestione sus propios colaboradores (siempre su tenant del
        // JWT, ignora el query param). HU #13655: el rol es obligatorio (400 ROLE_REQUIRED sin él).
        group.MapPost("/users/invite", InviteUserAsync)
            .WithName("AdminOtInviteUser")
            .WithSummary("Invita un usuario al tenant OT")
            .WithDescription("Crea una invitación por email con el rol elegido (obligatorio; 400 ROLE_REQUIRED sin él) en el tenant resuelto (propio "
                + "para ot_admin, o el indicado por ?transitOfficeId= para SuperAdmin). 409 si ya hay una "
                + "invitación pendiente o si el correo ya tiene cuenta.")
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // Feature #14420 (HU #14425, ADR-0077) — invitación masiva por Excel, espejo de /security/invitations/bulk*.
        // Exige además ot.usuarios.manage (OtPermissionMap). Ver AdminOtEndpoints.BulkInvitations.cs.
        group.MapGet("/users/invite/bulk/template", BulkInviteTemplateAsync)
            .WithName("AdminOtBulkInviteTemplate")
            .WithSummary("Descarga la plantilla Excel de invitación masiva del organismo, con el catálogo de roles asignables")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/users/invite/bulk", BulkInviteSubmitAsync)
            .DisableAntiforgery()
            .AddEndpointFilter(new CommitOnlyAuditFilter(new AdminAuditFilter(
                AuditVocabulary.Modules.Users, AuditVocabulary.Operations.BulkInvite, "invitation", "INVITATION")))
            .WithName("AdminOtBulkInviteSubmit")
            .WithSummary("Valida (dryRun=true, por defecto) o ejecuta (dryRun=false) la invitación masiva por Excel del organismo")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status429TooManyRequests);

        group.MapGet("/users", ListUsersAsync)
            .WithName("AdminOtListUsers")
            .WithSummary("Lista los usuarios del tenant OT")
            .WithDescription("Usuarios activos, sin rol e invitaciones pendientes del tenant resuelto (propio "
                + "para ot_admin, o el indicado por ?transitOfficeId= para SuperAdmin). Con ?onlyDeleted=true "
                + "(HU #10624, EXCLUSIVO de SuperAdmin — 403 en otro caso) lista en su lugar los usuarios "
                + "eliminados (soft-delete) de ese mismo tenant OT resuelto.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        // Alcance de compañías cliente por usuario del OT (mejora sin HU). Rutas fuera de OtPermissionMap: solo
        // ot_admin y Super Admin las alcanzan; el Gestor OT con «Usuarios» delegado no cambia alcances.
        group.MapGet("/client-companies", ListClientCompaniesAsync)
            .WithName("AdminOtListClientCompanies")
            .WithSummary("Compañías cliente visibles del OT (selector del alcance de usuarios)")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/users/{userId:guid}/client-scope", GetUserClientScopeAsync)
            .WithName("AdminOtGetUserClientScope")
            .WithSummary("Alcance de compañías cliente de un usuario del OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPut("/users/{userId:guid}/client-scope", SetUserClientScopeAsync)
            .WithName("AdminOtSetUserClientScope")
            .WithSummary("Define el alcance de compañías cliente de un usuario del OT")
            .WithDescription("Solo Admin OT y Super Admin; nadie cambia su propio alcance. 400 CLIENT_SCOPE_EMPTY | "
                + "CLIENT_SCOPE_INVALID_CLIENT, 403 CLIENT_SCOPE_SELF, 404 si el usuario no es del OT. 'todos' borra la lista.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPatch("/users/{userId:guid}", UpdateUserAsync)
            .WithName("AdminOtUpdateUser")
            .WithSummary("Edita nombre y/o correo de un usuario del tenant OT")
            .WithDescription("HU #10621: rowVersion es obligatorio (concurrencia optimista). 409 si el correo ya "
                + "tiene cuenta activa, si pertenece a una cuenta eliminada, o si rowVersion quedó desactualizado.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // Bloquear/desactivar es EXCLUSIVO de SuperAdmin: se refuerza SuperAdminPolicy sobre el
        // OtModulePolicy del grupo (combinación AND → solo SuperAdmin, el ot_admin recibe 403).
        group.MapPost("/users/{userId:guid}/suspend", SuspendUserAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtSuspendUser")
            .WithSummary("Suspende temporalmente a un usuario del tenant OT (solo SuperAdmin)")
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        // Reactivar es EXCLUSIVO de SuperAdmin (contraparte de suspender).
        group.MapDelete("/users/{userId:guid}/suspend", UnsuspendUserAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtUnsuspendUser")
            .WithSummary("Levanta la suspensión activa de un usuario del tenant OT (solo SuperAdmin)")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        // HU #10623 — DELETE /users/{userId} — elimina (soft-delete reversible) a un usuario del
        // tenant OT resuelto. Eliminar es EXCLUSIVO de SuperAdmin (el ot_admin recibe 403).
        // Restaurar también es EXCLUSIVO de SuperAdmin — ver
        // POST /api/v1/superadmin/users/{userId}/restore.
        group.MapDelete("/users/{userId:guid}", DeleteUserAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithName("AdminOtDeleteUser")
            .WithSummary("Elimina (soft-delete reversible) a un usuario del tenant OT (solo SuperAdmin)")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // HU #10625 — reenviar invitación pendiente del tenant OT: SIEMPRE regenera el token
        // de activación (el enlace anterior queda invalidado) y reenvía el correo. Mismo alcance
        // que /users/invite: ot_admin solo su propio tenant, SuperAdmin vía ?transitOfficeId=.
        group.MapPost("/invitations/{invitationId:guid}/resend", ResendInvitationAsync)
            .WithName("AdminOtResendInvitation")
            .WithSummary("Reenvía una invitación pendiente del tenant OT")
            .WithDescription("Regenera el token de activación (el enlace anterior deja de ser válido) y reenvía el "
                + "correo. 409 si la invitación ya no está pendiente, 429 si no ha pasado el cooldown anti-abuso "
                + "desde el último envío.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status429TooManyRequests);

        // HU #14955 — corregir los roles de una invitación pendiente del tenant OT (reemplazo completo; no cambia
        // token ni estado). Mismo permiso (ot.usuarios.manage) y alcance que reenviar/cancelar.
        group.MapPut("/invitations/{invitationId:guid}/roles", UpdateInvitationRolesAsync)
            .WithName("AdminOtUpdateInvitationRoles")
            .WithSummary("Corrige los roles de una invitación pendiente del tenant OT")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        // HU #10627 — cancelar invitación pendiente del tenant OT resuelto (propio para
        // ot_admin, o el indicado por ?transitOfficeId= para SuperAdmin).
        group.MapDelete("/invitations/{invitationId:guid}", CancelInvitationAsync)
            .WithName("AdminOtCancelInvitation")
            .WithSummary("Cancela una invitación pendiente del tenant OT")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        // HU #11552 / ADR-0048 — reactiva una invitación cancelada del tenant OT resuelto (propio
        // para ot_admin, o el indicado por ?transitOfficeId= para SuperAdmin). Necesaria además de
        // la de SecurityEndpoints porque AdminCompanyPolicy no incluye ot_admin: con solo esa, el
        // OT podría cancelar pero no reactivar. Reactivar es UNA sola acción: pending + token
        // nuevo + reenvío del correo, no idempotente (segunda llamada → 409).
        group.MapPost("/invitations/{invitationId:guid}/reactivate", ReactivateInvitationAsync)
            .WithName("AdminOtReactivateInvitation")
            .WithSummary("Reactiva una invitación cancelada del tenant OT")
            .WithDescription("Vuelve la invitación a 'pending' con un token SIEMPRE nuevo (el enlace anterior deja "
                + "de ser válido) y reenvía el correo. 409 si no está cancelada, si el correo ya está en uso o si "
                + "algún rol de la invitación ya no está activo; 429 si no ha pasado el cooldown anti-abuso.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status429TooManyRequests);

        group.MapGet("/imprint-signatures", ListImprintSignaturesAsync)
            .WithName("AdminOtListImprintSignatures")
            .WithSummary("Lista improntas firmadas por placa (HU #12148)")
            .WithDescription("Consulta las auditorías de firma digital de impronta manual asociadas a la placa. "
                + "No expone private_key.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPost("/imprint-signatures/{id:guid}/validate", ValidateImprintSignatureAsync)
            .WithName("AdminOtValidateImprintSignature")
            .WithSummary("Valida la firma digital de una impronta manual (HU #12148)")
            .WithDescription("Verifica RSA-SHA256 del hash registrado y persiste el resultado en bitácora append-only.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/imprint-signatures/{id:guid}/preview-url", GetImprintSignaturePreviewUrlAsync)
            .WithName("AdminOtGetImprintSignaturePreviewUrl")
            .WithSummary("URL de previsualización del PDF firmado de una impronta (HU #12173)")
            .WithDescription("Presigned GET inline desde signed_storage_path o el adjunto vigente. No expone private_key.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/imprint-signatures/{id:guid}/validations", ListImprintSignatureValidationsAsync)
            .WithName("AdminOtListImprintSignatureValidations")
            .WithSummary("Historial de validaciones de firma de una impronta (HU #12176)")
            .WithDescription("Bitácora append-only ordenada por validated_at DESC.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> GetProfileAsync(
        HttpContext httpContext,
        GetOtProfileHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var scopedOfficeId = default(Guid?);
        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var response = await handler.HandleAsync(
            new GetOtProfileQuery
            {
                TenantId = tenantId,
                TransitOfficeId = scopedOfficeId,
            },
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(response);
    }

    private static async Task<IResult> UpdateProfileAsync(
        HttpContext httpContext,
        UpdateOtProfileRequest request,
        UpdateOtProfileHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12854 (Feature #12847, Épica #12751): mismo scoping que Requisitos —
        // SuperAdmin exige ?transitOfficeId (400 si falta, 404 si el OT no tiene tenant);
        // ot_admin sigue usando su propio tenant del JWT.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(new UpdateOtProfileCommand
        {
            TenantId = tenantId,
            ChangedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        if (!result.IsValid)
        {
            // Código estable para la auditoría de fallo (ADR-0024): el campo del primer error
            // (p. ej. campos_oficiales_no_editables u operation_mode), nunca el valor enviado.
            if (result.Errors.Count > 0)
            {
                ConfigAuditFailureContext.SetErrorCode(httpContext, result.Errors[0].Field);
            }

            return Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        return Results.Ok(result.Profile);
    }

    private static async Task<IResult> GetRequirementsAsync(
        HttpContext httpContext,
        GetOtRequirementsHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // El scope se resuelve con el MISMO helper que el resto del hub (usuarios, bandeja…):
        // para ot_admin es su propio tenant; para SuperAdmin, el tenant OT DUEÑO del organismo
        // pedido. Antes se usaba el tenant del token y el transitOfficeId se perdía en el handler,
        // de modo que el SuperAdmin leía SIEMPRE el OT de su propio tenant (en QA, Barranquilla)
        // con el titulo de otro organismo.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var response = await handler.HandleAsync(
            new GetOtRequirementsQuery
            {
                TenantId = tenantId,
                TransitOfficeId = transitOfficeId,
            },
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(response);
    }

    private static async Task<IResult> UpdateRequirementsAsync(
        HttpContext httpContext,
        UpdateOtRequirementsRequest request,
        UpdateOtRequirementsHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // El frontend ya mandaba ?transitOfficeId= en el PUT (admin-ot.ts), pero este método NO lo
        // declaraba: ASP.NET lo descartaba y se escribía contra el tenant del token. Resultado: el
        // SuperAdmin pisaba los requisitos de SU OT (en QA, Barranquilla) creyendo configurar otro.
        // Se resuelve el tenant OT dueño y se escribe con él, que además es el único que satisface
        // la política RLS ot_requirements_write y el UNIQUE de tenant_id.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        try
        {
            var result = await handler.HandleAsync(new UpdateOtRequirementsCommand
            {
                TenantId = tenantId,
                ChangedBy = ResolveUserId(httpContext.User),
                Request = request,
            }, cancellationToken).ConfigureAwait(false);

            return Results.Ok(result.Requirements);
        }
        catch (OtRequirementsScopeException ex)
        {
            // El tenant no es un OT aprovisionado (o la oficina es de otro OT): 422, no 500 (ADR-0022).
            return Results.Problem(
                title: "ot_requirements_scope",
                detail: ex.Message,
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }

    private static async Task<IResult> UpdateFeatureFlagAsync(
        Guid id,
        HttpContext httpContext,
        UpdateOtFeatureFlagRequest request,
        UpdateOtFeatureFlagHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12854 (Feature #12847, Épica #12751): mismo scoping que Requisitos/Perfil.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(new UpdateOtFeatureFlagCommand
        {
            TenantId = tenantId,
            FlagId = id,
            ChangedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            UpdateOtFeatureFlagStatus.NotFound => Results.NotFound(new { error = "Feature flag no encontrado" }),
            _ => Results.Ok(result.Flag),
        };
    }


    private static bool IsSuperAdmin(ClaimsPrincipal user) =>
        user.IsInRole(AdminAuthorization.SuperAdminRole);

    /// <summary>
    /// SuperAdmin puede fijar la OT del hub vía query; ot_admin ignora el parámetro
    /// y usa su perfil persistido.
    /// </summary>
    private static bool TryResolveScopedTransitOfficeId(
        ClaimsPrincipal user,
        Guid? transitOfficeId,
        ITransitOfficeCatalog transitOfficeCatalog,
        out Guid? scopedOfficeId,
        out IResult? errorResult)
    {
        scopedOfficeId = null;
        errorResult = null;

        if (!IsSuperAdmin(user) || transitOfficeId is null || transitOfficeId == Guid.Empty)
        {
            return true;
        }

        if (!transitOfficeCatalog.Exists(transitOfficeId.Value))
        {
            errorResult = Results.BadRequest(new { error = "transitOfficeId no existe en el catálogo OT" });
            return false;
        }

        scopedOfficeId = transitOfficeId.Value;
        return true;
    }

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue("sub");
        return Guid.TryParse(sub, out var userId) ? userId : null;
    }

    private static async Task<IResult> ListImprintSignaturesAsync(
        HttpContext httpContext,
        ListImprintSignaturesByPlacaHandler handler,
        FlitDbContext db,
        [FromQuery] string? placa,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // SuperAdmin opera el hub OT con tenant de compañía en el JWT; el scope real es el
        // tenant OT dueño del organismo (?transitOfficeId=), igual que requisitos/usuarios.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        if (string.IsNullOrWhiteSpace(placa))
        {
            return Results.BadRequest(new { error = "placa es obligatoria" });
        }

        var result = await handler.HandleAsync(
            new ListImprintSignaturesByPlacaQuery
            {
                TenantId = tenantId,
                Placa = placa,
            },
            cancellationToken).ConfigureAwait(false);

        var data = await EnrichImprintListLastValidationsAsync(
            db, tenantId, result.Data, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new { data });
    }

    private static async Task<IResult> ValidateImprintSignatureAsync(
        HttpContext httpContext,
        Guid id,
        ValidateImprintSignatureHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        [FromBody] ValidateImprintSignatureRequest? body,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var validatedBy = ResolveUserId(httpContext.User);
        if (validatedBy is null)
        {
            return Results.Json(
                new { error = "Token inválido: falta claim sub" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (body is null || string.IsNullOrWhiteSpace(body.Signature))
        {
            return Results.BadRequest(new { error = "signature es obligatoria (firma digital pegada desde el PDF)." });
        }

        var result = await handler.HandleAsync(
            new ValidateImprintSignatureCommand
            {
                TenantId = tenantId,
                VehicleSignatureImprintId = id,
                ValidatedBy = validatedBy.Value,
                ProvidedSignature = body.Signature,
            },
            cancellationToken).ConfigureAwait(false);

        if (!result.Found)
        {
            return Results.NotFound(new
            {
                vehicleSignatureImprintId = result.VehicleSignatureImprintId,
                result = result.Result,
                failureReason = result.FailureReason,
                validatedAt = result.ValidatedAt,
            });
        }

        return Results.Ok(new
        {
            validationId = result.ValidationId,
            vehicleSignatureImprintId = result.VehicleSignatureImprintId,
            result = result.Result,
            failureReason = result.FailureReason,
            validatedAt = result.ValidatedAt,
        });
    }

    private static async Task<IResult> GetImprintSignaturePreviewUrlAsync(
        HttpContext httpContext,
        Guid id,
        GetImprintSignaturePreviewUrlHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (_, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var (preview, error) = await handler.HandleAsync(id, cancellationToken).ConfigureAwait(false);

        return error switch
        {
            "not_found" => Results.NotFound(new { error = "Impronta firmada no encontrada" }),
            "file_missing" => Results.NotFound(new { error = "PDF de impronta no disponible" }),
            "storage_unavailable" => Results.Json(
                new { error = "storage_unavailable" },
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Results.Ok(new { url = preview!.Url, expiresAt = preview.ExpiresAt }),
        };
    }

    private static async Task<IResult> ListImprintSignatureValidationsAsync(
        HttpContext httpContext,
        Guid id,
        ListImprintSignatureValidationsHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(
            new ListImprintSignatureValidationsQuery { VehicleSignatureImprintId = id },
            cancellationToken).ConfigureAwait(false);

        if (!result.Found)
        {
            return Results.NotFound(new { error = "Impronta firmada no encontrada" });
        }

        var data = await EnrichValidationSummariesAsync(
            db, tenantId, result.Data, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new { data });
    }

    /// <summary>
    /// Resuelve email y rol visible del validador para la bitácora OT (HU #12177).
    /// Prefiere el rol del tenant OT del hub; si no hay, cualquier rol activo (p. ej. SuperAdmin).
    /// </summary>
    private static async Task<IReadOnlyList<ImprintSignatureValidationSummaryDto>> EnrichValidationSummariesAsync(
        FlitDbContext db,
        Guid scopeTenantId,
        IReadOnlyList<ImprintSignatureValidationSummaryDto> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
            return rows;

        var userIds = rows.Select(r => r.ValidatedBy).Where(id => id != Guid.Empty).Distinct().ToArray();
        if (userIds.Length == 0)
            return rows;

        var emails = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var emailById = emails.ToDictionary(u => u.Id, u => u.Email);

        var roleRows = await (
            from a in db.UserRoleAssignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where a.DeletedAt == null && userIds.Contains(a.UserId)
            select new { a.UserId, a.TenantId, RoleLabel = r.Name ?? r.Code, r.Code }
        ).ToListAsync(cancellationToken).ConfigureAwait(false);

        var roleByUser = new Dictionary<Guid, string>();
        foreach (var group in roleRows.GroupBy(x => x.UserId))
        {
            var preferred = group.FirstOrDefault(x => x.TenantId == scopeTenantId)
                ?? group.FirstOrDefault(x => string.Equals(x.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
                ?? group.FirstOrDefault(x => string.Equals(x.Code, "ot_admin", StringComparison.OrdinalIgnoreCase))
                ?? group.FirstOrDefault();
            if (preferred is not null)
                roleByUser[group.Key] = preferred.RoleLabel;
        }

        return rows.Select(row => row with
        {
            ValidatedByEmail = emailById.TryGetValue(row.ValidatedBy, out var email) ? email : null,
            ValidatedByRole = roleByUser.TryGetValue(row.ValidatedBy, out var role) ? role : null,
        }).ToList();
    }

    private static async Task<IReadOnlyList<ImprintSignatureDto>> EnrichImprintListLastValidationsAsync(
        FlitDbContext db,
        Guid scopeTenantId,
        IReadOnlyList<ImprintSignatureDto> rows,
        CancellationToken cancellationToken)
    {
        var summaries = rows
            .Select(r => r.LastValidation)
            .Where(v => v is not null)
            .Cast<ImprintSignatureValidationSummaryDto>()
            .ToList();
        if (summaries.Count == 0)
            return rows;

        var enriched = await EnrichValidationSummariesAsync(db, scopeTenantId, summaries, cancellationToken)
            .ConfigureAwait(false);
        var byId = enriched.ToDictionary(v => v.Id);

        return rows.Select(row =>
        {
            if (row.LastValidation is null)
                return row;
            return byId.TryGetValue(row.LastValidation.Id, out var last)
                ? row with { LastValidation = last }
                : row;
        }).ToList();
    }

    private static async Task<IResult> ListWebhooksAsync(
        HttpContext httpContext,
        ListOtWebhooksHandler handler,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await handler.HandleAsync(
            new ListOtWebhooksQuery { TenantId = tenantId },
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(new { data = result.Data });
    }

    private static async Task<IResult> CreateWebhookAsync(
        HttpContext httpContext,
        CreateOtWebhookRequest request,
        CreateOtWebhookHandler handler,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await handler.HandleAsync(new CreateOtWebhookCommand
        {
            TenantId = tenantId,
            CreatedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            CreateOtWebhookStatus.ValidationFailed => Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Created($"/api/v1/admin/ot/webhooks/{result.Webhook!.Id}", result.Webhook),
        };
    }

    private static async Task<IResult> UpdateWebhookAsync(
        Guid id,
        HttpContext httpContext,
        UpdateOtWebhookRequest request,
        UpdateOtWebhookHandler handler,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await handler.HandleAsync(new UpdateOtWebhookCommand
        {
            TenantId = tenantId,
            SubscriptionId = id,
            ChangedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            UpdateOtWebhookStatus.NotFound => Results.NotFound(new { error = "Webhook no encontrado" }),
            UpdateOtWebhookStatus.ValidationFailed => Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Ok(result.Webhook),
        };
    }

    private static async Task<IResult> ListApiLogsAsync(
        HttpContext httpContext,
        ListOtApiLogsHandler handler,
        string? direction,
        DateTimeOffset? from,
        DateTimeOffset? to,
        short? minResponseCode,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await handler.HandleAsync(new ListOtApiLogsQuery
        {
            TenantId = tenantId,
            Direction = direction,
            From = from,
            To = to,
            MinResponseCode = minResponseCode,
            Page = page,
            PageSize = pageSize,
        }, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new
        {
            data = result.Data,
            totalCount = result.TotalCount,
            page = result.Page,
            pageSize = result.PageSize,
        });
    }

    private static async Task<IResult> GetClientProceduresFilterFieldsAsync(
        HttpContext httpContext,
        GetOtBandejaFilterFieldsHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var campos = await handler
            .HandleAsync(tenantId, scopedOfficeId, cancellationToken)
            .ConfigureAwait(false);

        // Sin organismo resoluble no hay catálogo, pero tampoco es un error del cliente: la barra de
        // filtros degrada con elegancia y la bandeja se pinta igual.
        return Results.Ok(campos ?? []);
    }

    /// <summary>
    /// La MISMA bandeja que el GET, aceptando además condiciones de la gramática de Consultas.
    /// </summary>
    private static async Task<IResult> SearchClientProceduresAsync(
        HttpContext httpContext,
        ListOtClientProceduresHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromBody] OtBandejaSearchRequest body,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        // Un campo o un operador fuera del catálogo se RECHAZA. Ignorarlo devolvería una bandeja más
        // amplia de la pedida con apariencia de estar filtrada, y nadie revisa un resultado que
        // parece correcto.
        if (OtBandejaQueryConditions.Validate(body.Condiciones) is { } problema)
        {
            return Results.BadRequest(new { error = problema });
        }

        if (body.ValidarFamilia() is { } familiaInvalida)
        {
            return Results.BadRequest(new { error = familiaInvalida });
        }

        var result = await handler
            .HandleAsync(body.ToQuery(tenantId, scopedOfficeId), cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(new
        {
            data = result.Data,
            totalCount = result.TotalCount,
            page = result.Page,
            pageSize = result.PageSize,
        });
    }

    private static async Task<IResult> ListClientProceduresAsync(
        HttpContext httpContext,
        ListOtClientProceduresHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        string? status,
        bool? hasActiveRevocationRequest,
        Guid? procedureTypeId,
        string? vin,
        string? placa,
        string? vendedor,
        string? comprador,
        string? gestor,
        string? sortBy,
        string? sortDir,
        int? page,
        int? pageSize,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var scopedOfficeId = default(Guid?);
        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(new ListOtClientProceduresQuery
        {
            OtTenantId = tenantId,
            TransitOfficeId = scopedOfficeId,
            Status = status,
            HasActiveRevocationRequest = hasActiveRevocationRequest,
            ProcedureTypeId = procedureTypeId,
            Vin = vin,
            Placa = placa,
            Vendedor = vendedor,
            Comprador = comprador,
            Gestor = gestor,
            SortBy = sortBy,
            SortDir = sortDir,
            Page = page,
            PageSize = pageSize,
        }, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new
        {
            data = result.Data,
            totalCount = result.TotalCount,
            page = result.Page,
            pageSize = result.PageSize,
        });
    }

    private static async Task<IResult> GetClientProceduresHealthAsync(
        HttpContext httpContext,
        GetOtBandejaHealthHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(new GetOtBandejaHealthQuery
        {
            OtTenantId = tenantId,
            TransitOfficeId = scopedOfficeId,
        }, cancellationToken).ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> GetClientProceduresCountersAsync(
        HttpContext httpContext,
        GetOtBandejaCountersHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(new GetOtBandejaCountersQuery
        {
            OtTenantId = tenantId,
            TransitOfficeId = scopedOfficeId,
        }, cancellationToken).ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> SearchClientProceduresCountersAsync(
        HttpContext httpContext,
        GetOtBandejaCountersHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromBody] OtBandejaSearchRequest body,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        if (OtBandejaQueryConditions.Validate(body.Condiciones) is { } problema)
        {
            return Results.BadRequest(new { error = problema });
        }

        if (body.ValidarFamilia() is { } familiaInvalida)
        {
            return Results.BadRequest(new { error = familiaInvalida });
        }

        var result = await handler.HandleAsync(new GetOtBandejaCountersQuery
        {
            OtTenantId = tenantId,
            TransitOfficeId = scopedOfficeId,
            Filtro = body.ToFiltroDeConteo(),
        }, cancellationToken).ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> SearchClientProceduresFamiliaCountsAsync(
        HttpContext httpContext,
        Flit.Api.UseCases.OtBandeja.GetOtBandejaFamiliaCountsHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromBody] OtBandejaSearchRequest body,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        if (OtBandejaQueryConditions.Validate(body.Condiciones) is { } problema)
        {
            return Results.BadRequest(new { error = problema });
        }

        // La familia del cuerpo se ignora (es lo que reparten las pestañas), pero un valor fuera de catálogo
        // se rechaza igual que en /search y /counters: mismo contrato de cuerpo.
        if (body.ValidarFamilia() is { } familiaInvalida)
        {
            return Results.BadRequest(new { error = familiaInvalida });
        }

        var result = await handler.HandleAsync(new Flit.Api.UseCases.OtBandeja.GetOtBandejaFamiliaCountsQuery
        {
            OtTenantId = tenantId,
            TransitOfficeId = scopedOfficeId,
            Filtro = body.ToFiltroDeFamilias(),
        }, cancellationToken).ConfigureAwait(false);

        return Results.Ok(result);
    }

    private static async Task<IResult> GetClientProcedureAsync(
        Guid id,
        HttpContext httpContext,
        GetOtClientProcedureHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        // El detalle era el ÚNICO de la familia que no aceptaba el organismo supervisado: la lista,
        // el diagnóstico, los contadores, aprobar, rechazar y la placa sí. El resultado era que al
        // SuperAdmin le salía la fila en la bandeja y un 404 al abrirla, así que su detalle se
        // quedaba sin actores ni especificaciones del vehículo. Para el ot_admin no cambia nada:
        // el resolutor descarta el override de quien no es SuperAdmin.
        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(new GetOtClientProcedureQuery
        {
            OtTenantId = tenantId,
            ProcedureInstanceId = id,
            TransitOfficeId = scopedOfficeId,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            GetOtClientProcedureStatus.NotFound => Results.NotFound(new { error = "Trámite no encontrado" }),
            _ => Results.Ok(result.Procedure),
        };
    }

    private static async Task<IResult> GetClientProcedureTrackingPdfAsync(
        Guid id,
        HttpContext httpContext,
        GetOtClientProcedureHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        Flit.Infrastructure.Documents.Tracking.ITrackingPdfGenerator generator,
        ILoggerFactory loggerFactory,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking.TrackingPdfContent content;
        try
        {
            var result = await handler.HandleAsync(new GetOtClientProcedureQuery
            {
                OtTenantId = tenantId,
                ProcedureInstanceId = id,
                TransitOfficeId = scopedOfficeId,
            }, cancellationToken).ConfigureAwait(false);

            if (result.Status == GetOtClientProcedureStatus.NotFound || result.Procedure is null)
                return Flit.Api.Endpoints.Tramites.TrackingPdfResults.FueraDeAlcance();

            var organismoId = result.Procedure.TransitOfficeId ?? scopedOfficeId;
            var organismo = organismoId is { } oid ? transitOfficeCatalog.GetById(oid)?.Name : null;
            content = Flit.Infrastructure.Documents.Tracking.OtTrackingPdfMapper.Map(result.Procedure, organismo);
        }
        catch (OtProcedureOutOfClientScopeException)
        {
            // HU #14966 (A5): el tracking conserva su contrato propio (Épica #14781): fuera de alcance = 404 con su texto,
            // no el 403 genérico ni el 500 de generación.
            return Flit.Api.Endpoints.Tramites.TrackingPdfResults.FueraDeAlcance();
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Flit.Api.Endpoints.Tramites.TrackingPdfResults.FalloGeneracion();
        }

        return Flit.Api.Endpoints.Tramites.TrackingPdfResults.Archivo(
            generator, content, "tracking", loggerFactory.CreateLogger("TrackingPdf"));
    }

    private static async Task<IResult> ApproveClientProcedureAsync(
        Guid id,
        HttpContext httpContext,
        ApproveOtClientProcedureRequest? request,
        ApproveOtClientProcedureHandler handler,
        IOtClientProcedureRepository otRepository,
        MandatoApprovalHandler mandatoApproval,
        RegenerarDocumentosTrazadoHandler regeneracionTrazada,
        ILoggerFactory loggerFactory,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var approvingUserId = ResolveUserId(httpContext.User);

        // ADR-0036 §D9 (HU #10916) — la aprobación del OT NO pasa por TramiteLifecycleService, así que la
        // resolución del mandatario se orquesta aquí (el API referencia Admin y Trámites; el módulo Admin
        // no puede referenciar Trámites). 1) Validar acceso y obtener el tenant cliente. 2) Resolver el
        // firmante en el scope RLS del cliente. 3) 409 si hay que elegir. 4) Aprobar (persiste el
        // firmante en el mismo save). 5) Regenerar el mandato con el firmante (best-effort).
        var procedure = await otRepository
            .GetByIdAsync(tenantId, id, scopedOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (procedure is null)
        {
            return Results.NotFound(new { error = "Trámite no encontrado" });
        }

        var decision = await otRepository
            .ExecuteInClientTenantScopeAsync(
                procedure.ClientTenantId,
                () => mandatoApproval.CheckAsync(
                    id, procedure.ClientTenantId, approvingUserId, request?.MandateSignerId, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        if (decision.Outcome == MandatoApprovalOutcome.RequiereSeleccion)
        {
            // El aprobador debe elegir uno y reintentar con mandateSignerId. HU #13145 (AC6, ADR-0066): la
            // respuesta trae los candidatos VÁLIDOS calculados por el backend (id, nombre y forma de firma,
            // sin documento ni ruta de firma): el cliente ya no filtra por isActive ni companyTenantIds.
            // HU #13137 — sin candidatos válidos el mensaje explica que NO hay mandatario activo (no «hay varios»).
            var candidatos = decision.Candidatos ?? [];
            return Results.Json(
                new
                {
                    error = "mandatario_requerido",
                    candidatos,
                    sinCandidatos = candidatos.Count == 0,
                    message = candidatos.Count == 0
                        ? Flit.Tramites.Application.UseCases.ProcedureInstances.MandateSignerEstados.MensajeSinMandatarioAlAprobar
                        : Flit.Tramites.Application.UseCases.ProcedureInstances.MandateSignerEstados.MensajeEleccionRequerida,
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        var result = await handler.HandleAsync(new ApproveOtClientProcedureCommand
        {
            OtTenantId = tenantId,
            ProcedureInstanceId = id,
            ApprovedBy = approvingUserId,
            MandateSignerId = decision.MandateSignerId,
            TransitOfficeId = scopedOfficeId,
        }, cancellationToken).ConfigureAwait(false);

        // HU #10996 — regenerar los documentos en caliente (FUR, mandato, trámite virtual y certificados)
        // SIEMPRE que se apruebe, no solo cuando hubo un mandatario que resolver: así el consolidado y los
        // formularios reflejan las firmas y la documentación actualizada al aprobar. La regeneración del FUR
        // invalida además los consolidados (se rehacen en la próxima consulta). Best-effort: un fallo aquí
        // NO revierte la aprobación ya persistida.
        if (result.Status == ApproveOtClientProcedureStatus.Approved)
        {
            // Bug #11613 — el retorno del generador es una tupla (Result, Error) y un error de negocio
            // NO lanza excepción: descartarlo dejaba el trámite sin documentos regenerados, sin log y
            // con 200 OK. El handler trazado inspecciona ese retorno, loguea a Error y persiste un
            // evento consultable en la instancia. Sigue siendo best-effort: la aprobación NO se revierte.
            try
            {
                // El retorno NO se descarta (es la forma exacta del defecto que originó este bug): si
                // la regeneración falló y además no se pudo dejar la traza en la instancia, el único
                // rastro posible es este log — sin él el fallo desaparecería por completo.
                var regeneracion = await otRepository
                    .ExecuteInClientTenantScopeAsync(
                        procedure.ClientTenantId,
                        () => regeneracionTrazada.HandleAsync(
                            id,
                            procedure.ClientTenantId,
                            RegeneracionDocumentalOrigen.AprobacionOt,
                            cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!regeneracion.Ok && !regeneracion.TrazaPersistida)
                {
                    AdminOtMandatoLog.RegeneracionSinTraza(
                        loggerFactory.CreateLogger("AdminOt.ApproveMandato"), id, regeneracion.Error ?? "desconocido");
                }
            }
            catch (Exception ex)
            {
                // Red de seguridad: el handler trazado ya absorbe los fallos del generador; aquí solo
                // caen los del propio scope RLS / conexión, que no tienen dónde persistirse.
                AdminOtMandatoLog.RegeneracionMandatoOmitida(
                    loggerFactory.CreateLogger("AdminOt.ApproveMandato"), ex, id);
            }
        }

        return result.Status switch
        {
            ApproveOtClientProcedureStatus.NotFound => Results.NotFound(new { error = "Trámite no encontrado" }),
            ApproveOtClientProcedureStatus.InvalidState => Results.Conflict(new { error = "INVALID_STATE" }),
            ApproveOtClientProcedureStatus.QuipuxReadOnly => Results.Json(
                new { error = "QUIPUX_READONLY" },
                statusCode: StatusCodes.Status403Forbidden),
            _ => Results.Ok(result.Procedure),
        };
    }

    private static async Task<IResult> RejectClientProcedureAsync(
        Guid id,
        HttpContext httpContext,
        RejectOtClientProcedureRequest request,
        RejectOtClientProcedureHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(new RejectOtClientProcedureCommand
        {
            OtTenantId = tenantId,
            ProcedureInstanceId = id,
            RejectedBy = ResolveUserId(httpContext.User),
            TransitOfficeId = scopedOfficeId,
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            RejectOtClientProcedureStatus.NotFound => Results.NotFound(new { error = "Trámite no encontrado" }),
            RejectOtClientProcedureStatus.InvalidState => Results.Conflict(new { error = "INVALID_STATE" }),
            RejectOtClientProcedureStatus.QuipuxReadOnly => Results.Json(
                new { error = "QUIPUX_READONLY" },
                statusCode: StatusCodes.Status403Forbidden),
            RejectOtClientProcedureStatus.ValidationFailed => Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Ok(result.Procedure),
        };
    }

    private static Task<IResult> ApproveRevocationRequestAsync(
        Guid id,
        HttpContext httpContext,
        DecideRevocationRequestApiRequest? request,
        DecideRevocationRequestHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken) =>
        DecideRevocationRequestAsync(
            id, httpContext, request, handler, transitOfficeCatalog, transitOfficeId, approve: true, cancellationToken);

    private static Task<IResult> RejectRevocationRequestAsync(
        Guid id,
        HttpContext httpContext,
        DecideRevocationRequestApiRequest? request,
        DecideRevocationRequestHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken) =>
        DecideRevocationRequestAsync(
            id, httpContext, request, handler, transitOfficeCatalog, transitOfficeId, approve: false, cancellationToken);

    /// <summary>
    /// Feature #12565 — GET .../revocation-requests/active: mismo resolver de tenant/organismo que
    /// approve/reject, pero de SOLO LECTURA. 404 si el trámite no es accesible para este OT o si no
    /// tiene una solicitud de revocatoria activa (el frontend no debería llamarla en ese caso, pero la
    /// respuesta es la misma que "no hay nada que decidir").
    /// </summary>
    private static async Task<IResult> GetActiveRevocationRequestAsync(
        Guid id,
        HttpContext httpContext,
        GetActiveRevocationRequestHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(
            new GetActiveRevocationRequestQuery(tenantId, id, scopedOfficeId), cancellationToken)
            .ConfigureAwait(false);

        return result.Status switch
        {
            GetActiveRevocationRequestStatus.ProcedureNotFound => Results.NotFound(new { error = "Trámite no encontrado" }),
            GetActiveRevocationRequestStatus.RequestNotFound => Results.NotFound(
                new { error = "No hay una solicitud de revocatoria activa para este trámite" }),
            _ => Results.Ok(new
            {
                revocationRequestId = result.Detail!.RevocationRequestId,
                attemptNumber = result.Detail.AttemptNumber,
                reason = result.Detail.Reason,
                supportDocumentId = result.Detail.SupportDocumentId,
                requestedAt = result.Detail.RequestedAt,
            }),
        };
    }

    /// <summary>
    /// HU #12576 (Feature #12565) — común a approve/reject: resuelve tenant/organismo (mismo patrón que
    /// approve/reject/revoke de client-procedures) y traduce el resultado del handler a HTTP.
    /// </summary>
    private static async Task<IResult> DecideRevocationRequestAsync(
        Guid id,
        HttpContext httpContext,
        DecideRevocationRequestApiRequest? request,
        DecideRevocationRequestHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        Guid? transitOfficeId,
        bool approve,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(new DecideRevocationRequestCommand(
            tenantId,
            id,
            approve,
            request?.Reason,
            ResolveUserId(httpContext.User),
            scopedOfficeId), cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            DecideRevocationRequestStatus.ProcedureNotFound => Results.NotFound(new { error = "Trámite no encontrado" }),
            DecideRevocationRequestStatus.RequestNotFound => Results.NotFound(
                new { error = "No hay una solicitud de revocatoria activa para este trámite" }),
            DecideRevocationRequestStatus.InvalidState => Results.Conflict(new { error = "INVALID_STATE" }),
            DecideRevocationRequestStatus.QuipuxReadOnly => Results.Json(
                new { error = "QUIPUX_READONLY" },
                statusCode: StatusCodes.Status403Forbidden),
            DecideRevocationRequestStatus.MotivoRequerido => Results.Json(
                new { error = TramiteEstadoErrores.MotivoRequerido, message = "Debe indicar el motivo del rechazo." },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Ok(new
            {
                procedure = result.Procedure,
                revocationRequestId = result.RevocationRequestId,
                attemptNumber = result.AttemptNumber,
                status = result.RequestStatus,
            }),
        };
    }

    /// <summary>
    /// HU #12578 (Feature #12565) — GET /api/v1/admin/ot/revocation-requests: MISMO scoping de
    /// organismo que approve/reject de arriba (<see cref="TryResolveScopedTransitOfficeId"/>), pero de
    /// SOLO LECTURA — a diferencia de <see cref="DecideRevocationRequestAsync"/>, esta ruta no exige una
    /// solicitud ACTIVA: lista TODOS los intentos, en cualquier sub-estado.
    /// </summary>
    private static async Task<IResult> ListOtRevocationRequestsAsync(
        HttpContext httpContext,
        ListOtRevocationRequestsHandler handler,
        ITransitOfficeCatalog transitOfficeCatalog,
        [FromQuery] string? estado,
        [FromQuery] DateTimeOffset? requestedFrom,
        [FromQuery] DateTimeOffset? requestedTo,
        [FromQuery] int? skip,
        [FromQuery] int? take,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return officeError!;
        }

        var result = await handler.HandleAsync(new ListOtRevocationRequestsQuery(
            tenantId,
            scopedOfficeId,
            ParseRevocationStatuses(estado),
            requestedFrom,
            requestedTo,
            skip,
            take), cancellationToken).ConfigureAwait(false);

        return Results.Ok(new
        {
            items = result.Items,
            total = result.Total,
            skip = result.Skip,
            take = result.Take,
        });
    }

    /// <summary>
    /// Sub-estados de revocatoria pedidos, separados por coma — MISMO criterio tolerante que
    /// <c>RevocationRequestEndpoints.ParseStatuses</c> (lado gestor, HU #12578): un token fuera de
    /// <see cref="ProcedureRevocationRequestStatus"/> se descarta sin lanzar; sin ninguno válido el
    /// filtro se ignora (equivale a "todos").
    /// </summary>
    private static List<string>? ParseRevocationStatuses(string? estado)
    {
        if (string.IsNullOrWhiteSpace(estado))
            return null;

        var validos = estado
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.ToLowerInvariant())
            .Where(e => ProcedureRevocationRequestStatus.Activos.Contains(e, StringComparer.Ordinal)
                || string.Equals(e, ProcedureRevocationRequestStatus.Aprobada, StringComparison.Ordinal)
                || string.Equals(e, ProcedureRevocationRequestStatus.Rechazada, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return validos.Count > 0 ? validos : null;
    }

    // ── Expediente consolidado + Licencia de Tránsito desde el perfil OT ───────────
    // Composición API-layer de módulos (patrón InviteUserAsync): el acceso cross-tenant se
    // valida con IOtClientProcedureRepository (grant + organismo, con override SuperAdmin) y
    // el caso de uso de Trámites se ejecuta dentro del scope RLS del tenant CLIENTE.

    /// <summary>
    /// Resuelve el acceso del OT (o SuperAdmin vía <paramref name="transitOfficeId"/>) al
    /// trámite de un cliente. Devuelve el trámite accesible o el IResult de error.
    /// <para>HU #13389 — envoltorio HTTP: el tenant del JWT y el organismo del Super Admin se resuelven
    /// aquí; el acceso de dominio es <see cref="OtClientProcedureConsolidadoContext.ResolverAccesoAsync"/>,
    /// el mismo que usa el lote de la bandeja.</para>
    /// </summary>
    private static async Task<(Flit.Admin.Domain.OtClientProcedures.OtClientProcedure? Access, Guid TenantId, IResult? Error)> ResolveClientProcedureAccessAsync(
        Guid id,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        ITransitOfficeCatalog transitOfficeCatalog,
        Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var tenantId))
        {
            return (null, Guid.Empty, Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized));
        }

        if (!TryResolveScopedTransitOfficeId(
                httpContext.User,
                transitOfficeId,
                transitOfficeCatalog,
                out var scopedOfficeId,
                out var officeError))
        {
            return (null, tenantId, officeError);
        }

        // La firma conserva `repository` para no tocar a los 8 llamadores (RFB-2); el servicio usa el
        // mismo repositorio scoped del request.
        _ = repository;
        var access = await httpContext.RequestServices
            .GetRequiredService<IOtClientProcedureConsolidadoContext>()
            .ResolverAccesoAsync(tenantId, id, scopedOfficeId, cancellationToken)
            .ConfigureAwait(false);

        return access is null
            ? (null, tenantId, Results.NotFound(new { error = "Trámite no encontrado" }))
            : (access, tenantId, null);
    }

    private static async Task<IResult> SubmitClientProcedureReturnRequestAsync(
        Guid id,
        Flit.Api.Endpoints.Tramites.ReturnRequestBody? body,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        ITransitOfficeCatalog transitOfficeCatalog,
        SubmitReturnRequestHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (access, _, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
        {
            return accessError is IStatusCodeHttpResult { StatusCode: StatusCodes.Status404NotFound }
                ? ReturnRequestNotFound()
                : accessError;
        }

        var user = httpContext.User;
        var command = new SubmitReturnRequestCommand(
            id,
            access!.ClientTenantId,
            body?.Observaciones,
            ResolveUserId(user),
            user.FindFirst("name")?.Value
                ?? user.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value
                ?? "Usuario del organismo");

        var (result, error, errorDetail) = await handler.HandleAsync(
            command,
            (work, ct) => repository.ExecuteInClientTenantScopeAsync(
                access.ClientTenantId,
                async () =>
                {
                    await work().ConfigureAwait(false);
                    return true;
                },
                ct),
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            null => Results.Created($"/api/v1/tramites/instances/{id}/devolucion-estado", result),
            Flit.Tramites.Domain.Tramites.Estados.TramiteEstadoErrores.NoEncontrado => ReturnRequestNotFound(),
            SubmitReturnRequestHandler.RuntYaConfirmado or SubmitReturnRequestHandler.SolicitudYaExiste =>
                Results.Problem(statusCode: StatusCodes.Status409Conflict, title: error, detail: errorDetail),
            SubmitReturnRequestHandler.ConsultaRuntFallida =>
                Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: error, detail: errorDetail),
            _ => Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: error, detail: errorDetail),
        };

        static IResult ReturnRequestNotFound() => Results.Problem(
            statusCode: StatusCodes.Status404NotFound, title: "Not Found", detail: "Trámite no encontrado.");
    }

    private static async Task<IResult> GenerateClientProcedureConsolidadoAsync(
        Guid id,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        Flit.Admin.Domain.OtProfile.IQuipuxReadOnlyGuard quipuxReadOnlyGuard,
        ITransitOfficeCatalog transitOfficeCatalog,
        Flit.Tramites.Application.UseCases.ProcedureInstances.GenerarConsolidadoHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (access, tenantId, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
        {
            return accessError;
        }

        var guardResult = await quipuxReadOnlyGuard
            .ValidateActionAsync(tenantId, "generar_consolidado", cancellationToken)
            .ConfigureAwait(false);
        if (!guardResult.IsAllowed)
        {
            return Results.Json(new { error = "QUIPUX_READONLY" }, statusCode: StatusCodes.Status403Forbidden);
        }

        var (result, error) = await repository.ExecuteInClientTenantScopeAsync(
            access!.ClientTenantId,
            () => handler.HandleAsync(id, access.ClientTenantId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            "not_found" => Results.NotFound(new { error = "Trámite no encontrado" }),
            "modalidad_no_soportada" => Results.Conflict(new { error = "modalidad_no_soportada" }),
            // HU #11017 — el consolidado ya no rechaza por documentos obligatorios faltantes (se genera
            // marcado como incompleto), así que ese código dejó de emitirse. `fur_requerido` solo llega
            // cuando la regeneración en cascada tampoco pudo producirlo y no dio un motivo propio.
            Flit.Tramites.Application.UseCases.ProcedureInstances.SubmitGate.FurRequerido =>
                Results.Conflict(new { error = "fur_requerido" }),
            "sin_adjuntos" => Results.Conflict(new { error = "sin_adjuntos" }),
            "adjunto_no_disponible" => Results.Conflict(new { error = "adjunto_no_disponible" }),
            "mimetype_no_soportado" => Results.Conflict(new { error = "mimetype_no_soportado" }),
            _ => Results.Ok(result),
        };
    }

    private static async Task<IResult> DownloadClientProcedureConsolidadoAsync(
        Guid id,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        ITransitOfficeCatalog transitOfficeCatalog,
        Flit.Tramites.Application.UseCases.ProcedureInstances.DescargarConsolidadoHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (access, _, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
        {
            return accessError;
        }

        var (download, error) = await repository.ExecuteInClientTenantScopeAsync(
            access!.ClientTenantId,
            () => handler.HandleAsync(id, access.ClientTenantId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            "not_found" => Results.NotFound(new { error = "Trámite no encontrado" }),
            "consolidado_no_generado" => Results.NotFound(new { error = "consolidado_no_generado" }),
            "file_missing" => Results.NotFound(new { error = "file_missing" }),
            _ => Results.File(download!.Content, download.Mimetype, download.Filename),
        };
    }

    private static async Task<IResult> UploadClientProcedureLicenciaTransitoAsync(
        Guid id,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        Flit.Admin.Domain.OtProfile.IQuipuxReadOnlyGuard quipuxReadOnlyGuard,
        ITransitOfficeCatalog transitOfficeCatalog,
        Flit.Tramites.Application.UseCases.ProcedureInstances.AdjuntarLicenciaTransitoHandler handler,
        IFormFile? file,
        // HU #12042 — el frontend analiza el documento al seleccionarlo, para enseñarle el veredicto al
        // OT antes de que decida, y manda aquí ESE resultado. Si llega, no se vuelve a analizar.
        [FromForm(Name = "ocr")] string? ocrJson,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return Results.BadRequest(new { error = "missing_file", message = "Falta el archivo (file)." });
        }

        // Un JSON corrupto no puede tumbar la carga: se ignora y el backend analiza por su cuenta.
        System.Text.Json.Nodes.JsonObject? ocrPrecomputado = null;
        if (!string.IsNullOrWhiteSpace(ocrJson))
        {
            try { ocrPrecomputado = System.Text.Json.Nodes.JsonNode.Parse(ocrJson) as System.Text.Json.Nodes.JsonObject; }
            catch (System.Text.Json.JsonException) { ocrPrecomputado = null; }
        }

        var (access, tenantId, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
        {
            return accessError;
        }

        var guardResult = await quipuxReadOnlyGuard
            .ValidateActionAsync(tenantId, "adjuntar_lt", cancellationToken)
            .ConfigureAwait(false);
        if (!guardResult.IsAllowed)
        {
            return Results.Json(new { error = "QUIPUX_READONLY" }, statusCode: StatusCodes.Status403Forbidden);
        }

        await using var stream = file.OpenReadStream();
        var input = new Flit.Tramites.Application.UseCases.ProcedureInstances.UploadAttachmentInput(
            Flit.Tramites.Application.UseCases.ProcedureInstances.AdjuntarLicenciaTransitoHandler.Tipo,
            file.FileName,
            file.ContentType,
            file.Length,
            stream);

        var (result, error, ocr) = await repository.ExecuteInClientTenantScopeAsync(
            access!.ClientTenantId,
            () => handler.HandleAsync(id, access.ClientTenantId, input, ResolveUserId(httpContext.User), ocrPrecomputado, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            "missing_file" => Results.BadRequest(new { error = "missing_file", message = "Falta el archivo (file)." }),
            "invalid_mime" => Results.BadRequest(new { error = "invalid_mime", message = "La Licencia de Tránsito debe ser un archivo PDF." }),
            "file_too_large" => Results.BadRequest(new { error = "file_too_large", message = "El archivo excede el tamaño máximo permitido para este documento." }),
            "not_found" => Results.NotFound(new { error = "Trámite no encontrado" }),
            "estado_invalido" => Results.Conflict(new { error = "INVALID_STATE", message = "La Licencia de Tránsito solo se adjunta con el trámite entregado o aprobado." }),
            Flit.Tramites.Application.UseCases.ProcedureInstances.AttachmentRules.ProtegidoSuperAdmin => Results.Conflict(new
            {
                error = error,
                message = "La Licencia de Tránsito la cargó un administrador de FLIT y no se puede reemplazar.",
            }),
            // HU #11996 — el adjunto se crea SIEMPRE; `ocr` es informativo y puede venir null cuando el
            // análisis no se pudo hacer (proveedor caído, sin key, archivo >10 MB). La pantalla lo
            // presenta como «no analizado», nunca como un fallo del cargue.
            _ => Results.Created(
                $"/api/v1/admin/ot/client-procedures/{id}/attachments/{result!.Id}",
                new { attachment = result, ocr }),
        };
    }

    // ── Consolidado Maestro OT (Feature #10701 / HU #10706) ─────────────────────────────────────

    private static async Task<IResult> GenerateClientProcedureConsolidadoMaestroAsync(
        Guid id,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        Flit.Admin.Domain.OtProfile.IQuipuxReadOnlyGuard quipuxReadOnlyGuard,
        ITransitOfficeCatalog transitOfficeCatalog,
        IOtClientProcedureConsolidadoContext consolidadoContext,
        Flit.Tramites.Application.UseCases.ProcedureInstances.GenerarConsolidadoMaestroHandler handler,
        [FromQuery] Guid? transitOfficeId,
        // NULLABLE a propósito, por lo mismo que documenta ConsolidadoEndpoints (Bug #11139): un
        // `bool` de query sin `?` es OBLIGATORIO en Minimal APIs y omitirlo devolvería 400. El camino
        // normal del OT ("Ver consolidado") no lo manda; solo lo hace "Regenerar".
        [FromQuery] bool? force,
        CancellationToken cancellationToken)
    {
        var (access, tenantId, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
            return accessError;

        var guardResult = await quipuxReadOnlyGuard
            .ValidateActionAsync(tenantId, "generar_consolidado_maestro", cancellationToken)
            .ConfigureAwait(false);
        if (!guardResult.IsAllowed)
            return Results.Json(new { error = "QUIPUX_READONLY" }, statusCode: StatusCodes.Status403Forbidden);

        // HU #13389 — scope del tenant cliente + precedencia de la matriz resuelta dentro de él, en el
        // servicio que comparte con el lote de la bandeja.
        var (result, error) = await consolidadoContext.EjecutarEnContextoClienteAsync(
            access!,
            // HU #12787 (AC2) — radicado ante Quipux ⇒ el maestro radicado tal cual (modo
            // radicado_fijo), ni con `force` se regenera.
            precedencia => handler
                .HandleRespetandoRadicacionAsync(id, access!.ClientTenantId, precedencia, force ?? false, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            "not_found" => Results.NotFound(new { error = "Trámite no encontrado" }),
            Flit.Tramites.Application.UseCases.ProcedureInstances.EntregarConsolidadoHandler.ConsolidadoNoGenerado =>
                Results.NotFound(new { error = "consolidado_no_generado" }),
            "sin_adjuntos" => Results.Conflict(new { error = "sin_adjuntos" }),
            "adjunto_no_disponible" => Results.Conflict(new { error = "adjunto_no_disponible" }),
            "mimetype_no_soportado" => Results.Conflict(new { error = "mimetype_no_soportado" }),
            _ => Results.Ok(result),
        };
    }

    // ── Entrega del consolidado vigente (HU #12785, épica #12760) ────────────────────────────────

    private static async Task<IResult> DeliverClientProcedureConsolidadoAsync(
        Guid id,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        Flit.Admin.Domain.OtProfile.IQuipuxReadOnlyGuard quipuxReadOnlyGuard,
        ITransitOfficeCatalog transitOfficeCatalog,
        IOtClientProcedureConsolidadoContext consolidadoContext,
        Flit.Tramites.Application.UseCases.ProcedureInstances.EntregarConsolidadoHandler handler,
        [FromQuery] Guid? transitOfficeId,
        // `consolidado_maestro` (default) | `consolidado`.
        [FromQuery] string? tipo,
        // Nullable a propósito (Bug #11139): omitirlos = comportamiento normal.
        [FromQuery] bool? force,
        [FromQuery] bool? soloLectura,
        CancellationToken cancellationToken)
    {
        if (!Flit.Api.Endpoints.Tramites.ConsolidadoEndpoints.TryParseTipo(
                tipo,
                Flit.Tramites.Application.UseCases.ProcedureInstances.ConsolidadoEntregaTipo.Maestro,
                out var tipoEntrega))
        {
            return Results.BadRequest(new { error = "tipo_invalido", message = "tipo debe ser 'consolidado' o 'consolidado_maestro'." });
        }

        // Épica #12760 (security M1) — un GET no fuerza escrituras: `force` queda para el POST
        // `consolidado-maestro` («Regenerar»). Ningún cliente del frontend lo manda por esta ruta.
        if (force == true)
        {
            return Results.BadRequest(new
            {
                error = Flit.Api.Endpoints.Tramites.ConsolidadoEndpoints.ForceNoPermitidoEnGetError,
                message = "force no se admite en GET: para reconstruir use POST consolidado-maestro.",
            });
        }

        var (access, tenantId, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
            return accessError;

        // Un OT en modo Quipux read-only no puede generar (HU #10215 AC4): en vez de 403, la entrega le
        // sirve el adjunto tal cual — ver no es generar.
        var esMaestro = tipoEntrega == Flit.Tramites.Application.UseCases.ProcedureInstances.ConsolidadoEntregaTipo.Maestro;
        var guardResult = await quipuxReadOnlyGuard
            .ValidateActionAsync(tenantId, esMaestro ? "generar_consolidado_maestro" : "generar_consolidado", cancellationToken)
            .ConfigureAwait(false);
        var sinGenerar = (soloLectura ?? false) || !guardResult.IsAllowed;

        // HU #13389 — la matriz solo se resuelve si es el maestro y se va a generar (sin cambio).
        var (result, error) = await consolidadoContext.EjecutarEnContextoClienteAsync(
            access!,
            resolverPrecedencia: esMaestro && !sinGenerar,
            async precedencia =>
            {
                return await handler
                    .HandleAsync(
                        new Flit.Tramites.Application.UseCases.ProcedureInstances.EntregarConsolidadoRequest(
                            id,
                            access!.ClientTenantId,
                            tipoEntrega,
                            ResolveUserId(httpContext.User),
                            Force: false,
                            sinGenerar,
                            precedencia),
                        cancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            null => Results.Ok(result),
            "not_found" => Results.NotFound(new { error = "Trámite no encontrado" }),
            Flit.Tramites.Application.UseCases.ProcedureInstances.EntregarConsolidadoHandler.ConsolidadoNoGenerado =>
                Results.NotFound(new { error = "consolidado_no_generado" }),
            Flit.Tramites.Application.UseCases.ProcedureInstances.SubmitGate.FurRequerido =>
                Results.Conflict(new { error = "fur_requerido" }),
            "storage_unavailable" => Results.Json(
                new { error = "storage_unavailable" },
                statusCode: StatusCodes.Status503ServiceUnavailable),
            // migrado_solo_lectura, sin_adjuntos, adjunto_no_disponible, mimetype_no_soportado,
            // organismo_requerido: mismo formato { error } que el resto de la consola OT.
            _ => Results.Conflict(new { error }),
        };
    }

    // ── Documentos y preview inline del trámite de cliente OT (Feature #10701 / HU #10704) ────────

    private static async Task<IResult> ListClientProcedureDocumentsAsync(
        Guid id,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        ITransitOfficeCatalog transitOfficeCatalog,
        Flit.Tramites.Application.UseCases.ProcedureInstances.ListAttachmentsHandler listHandler,
        Flit.Tramites.Application.UseCases.ProcedureInstances.IMaestroRadicadoLookup maestroRadicado,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (access, _, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
            return accessError;

        var (attachments, radicadoId, error) = await repository.ExecuteInClientTenantScopeAsync(
            access!.ClientTenantId,
            async () =>
            {
                var (listado, err) = await listHandler
                    .HandleAsync(id, access.ClientTenantId, cancellationToken).ConfigureAwait(false);
                var radicado = listado is null
                    ? null
                    : await maestroRadicado
                        .AttachmentRadicadoAsync(access.ClientTenantId, id, cancellationToken).ConfigureAwait(false);
                return (listado, radicado, err);
            },
            cancellationToken).ConfigureAwait(false);

        if (error is "not_found")
            return Results.NotFound(new { error = "Trámite no encontrado" });

        // Re-review #12760 (N5) — una fila por tipo de consolidado: la que sirve la entrega (el maestro
        // radicado fijo si aplica; si no, el más reciente). Mismo contrato { data, consolidado, … }.
        var docs = Flit.Tramites.Application.UseCases.ProcedureInstances.ConsolidadoListado
            .UnoPorTipo(attachments!.Attachments, radicadoId);
        var hasConsolidado = docs.Any(a => string.Equals(a.Tipo, "consolidado", StringComparison.OrdinalIgnoreCase));
        var hasConsolidadoMaestro = docs.Any(a => string.Equals(a.Tipo, "consolidado_maestro", StringComparison.OrdinalIgnoreCase));

        return Results.Ok(new
        {
            data = docs,
            consolidado = hasConsolidado,
            consolidado_maestro = hasConsolidadoMaestro,
        });
    }

    private static async Task<IResult> GetClientProcedureDocumentPreviewUrlAsync(
        Guid id,
        Guid attachmentId,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        ITransitOfficeCatalog transitOfficeCatalog,
        Flit.Tramites.Application.UseCases.ProcedureInstances.GetAttachmentPreviewUrlHandler previewHandler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (access, _, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
            return accessError;

        var (previewResult, error) = await repository.ExecuteInClientTenantScopeAsync(
            access!.ClientTenantId,
            () => previewHandler.HandleAsync(id, access.ClientTenantId, attachmentId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            "not_found" => Results.NotFound(new { error = "Adjunto no encontrado" }),
            "storage_unavailable" => Results.Json(
                new { error = "storage_unavailable" },
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Results.Ok(new { url = previewResult!.Url, expiresAt = previewResult.ExpiresAt, filename = previewResult.Filename, visorUrl = previewResult.VisorUrl }),
        };
    }

    private static async Task<IResult> DownloadClientProcedureDocumentAsync(
        Guid id,
        Guid attachmentId,
        HttpContext httpContext,
        Flit.Admin.Domain.OtClientProcedures.IOtClientProcedureRepository repository,
        ITransitOfficeCatalog transitOfficeCatalog,
        Flit.Tramites.Application.UseCases.ProcedureInstances.DownloadAttachmentHandler downloadHandler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (access, _, accessError) = await ResolveClientProcedureAccessAsync(
            id, httpContext, repository, transitOfficeCatalog, transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (accessError is not null)
            return accessError;

        var (download, error) = await repository.ExecuteInClientTenantScopeAsync(
            access!.ClientTenantId,
            () => downloadHandler.HandleAsync(id, access.ClientTenantId, attachmentId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        return error switch
        {
            "not_found" => Results.NotFound(new { error = "Adjunto no encontrado" }),
            "file_missing" => Results.NotFound(new { error = "file_missing" }),
            _ => Results.File(download!.Content, download.Mimetype, download.Filename),
        };
    }

    private static async Task<IResult> CreateRuleAsync(
        HttpContext httpContext,
        CreateOtRuleRequest request,
        CreateOtRuleHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12854 (Feature #12847, Épica #12751): mismo scoping que Requisitos — SuperAdmin
        // resuelve el tenant del organismo pedido, no el de su propio JWT.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(new CreateOtRuleCommand
        {
            TenantId = tenantId,
            CreatedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            CreateOtRuleStatus.ValidationFailed => Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Created($"/api/v1/admin/ot/rules/{result.Rule!.Id}", result.Rule),
        };
    }

    private static async Task<IResult> ListRulesAsync(
        HttpContext httpContext,
        ListOtRulesHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12854 (Feature #12847, Épica #12751): mismo scoping que Requisitos.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(
            new ListOtRulesQuery { TenantId = tenantId },
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(new { data = result.Data });
    }

    private static async Task<IResult> UpdateRuleAsync(
        Guid id,
        HttpContext httpContext,
        UpdateOtRuleRequest request,
        UpdateOtRuleHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12854 (Feature #12847, Épica #12751): mismo scoping que Requisitos.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(new UpdateOtRuleCommand
        {
            TenantId = tenantId,
            RuleId = id,
            ChangedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            UpdateOtRuleStatus.NotFound => Results.NotFound(new { error = "Regla no encontrada" }),
            UpdateOtRuleStatus.ValidationFailed => Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Ok(result.Rule),
        };
    }

    private static async Task<IResult> ListDocumentPrecedenceAsync(
        HttpContext httpContext,
        ListOtDocumentPrecedenceHandler handler,
        FlitDbContext db,
        Guid? procedureTypeId,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12858 (Feature #12848, Épica #12751): mismo scoping que Requisitos/Reglas —
        // SuperAdmin exige ?transitOfficeId (400 si falta, 404 si el OT no tiene tenant); ot_admin
        // sigue usando su propio tenant del JWT.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        if (procedureTypeId is null || procedureTypeId == Guid.Empty)
        {
            return Results.Json(
                new { errors = new[] { new { field = "procedureTypeId", message = "PROCEDURE_TYPE_REQUIRED" } } },
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var result = await handler.HandleAsync(new ListOtDocumentPrecedenceQuery
        {
            TenantId = tenantId,
            ProcedureTypeId = procedureTypeId.Value,
        }, cancellationToken).ConfigureAwait(false);

        return Results.Ok(new { data = result.Data });
    }

    private static async Task<IResult> UpdateDocumentPrecedenceAsync(
        HttpContext httpContext,
        UpdateOtDocumentPrecedenceRequest request,
        UpdateOtDocumentPrecedenceHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12858: mismo scoping que Requisitos/Reglas. El tenant resuelto es el que se pasa a
        // UpdateOtDocumentPrecedenceHandler, así que la invalidación de consolidados (HU #12789)
        // sigue operando sobre el organismo pedido, no sobre el tenant del JWT del SuperAdmin.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(new UpdateOtDocumentPrecedenceCommand
        {
            TenantId = tenantId,
            ChangedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            UpdateOtDocumentPrecedenceStatus.ValidationFailed => Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Ok(new { data = result.Data }),
        };
    }

    private static async Task<IResult> CreateDocumentTagAsync(
        HttpContext httpContext,
        CreateOtDocumentTagRequest request,
        CreateOtDocumentTagHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12858: mismo scoping que Requisitos/Reglas/Prelación.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(new CreateOtDocumentTagCommand
        {
            TenantId = tenantId,
            CreatedBy = ResolveUserId(httpContext.User),
            Request = request,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            CreateOtDocumentTagStatus.DuplicateCode => Results.Conflict(new { error = "TAG_CODE_DUPLICATE" }),
            CreateOtDocumentTagStatus.ValidationFailed => Results.Json(
                new { errors = result.Errors.Select(e => new { field = e.Field, message = e.Message }) },
                statusCode: StatusCodes.Status422UnprocessableEntity),
            _ => Results.Created($"/api/v1/admin/ot/document-tags/{result.Tag!.Id}", result.Tag),
        };
    }

    private static async Task<IResult> ListDocumentTagsAsync(
        HttpContext httpContext,
        ListOtDocumentTagsHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12858: mismo scoping que Requisitos/Reglas/Prelación.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(
            new ListOtDocumentTagsQuery { TenantId = tenantId },
            cancellationToken).ConfigureAwait(false);

        return Results.Ok(new { data = result.Data });
    }

    private static async Task<IResult> DeleteDocumentTagAsync(
        Guid id,
        HttpContext httpContext,
        DeleteOtDocumentTagHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        // HU #12858: mismo scoping que Requisitos/Reglas/Prelación.
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var result = await handler.HandleAsync(new DeleteOtDocumentTagCommand
        {
            TenantId = tenantId,
            TagId = id,
        }, cancellationToken).ConfigureAwait(false);

        return result.Status switch
        {
            DeleteOtDocumentTagStatus.NotFound => Results.NotFound(new { error = "Etiqueta no encontrada" }),
            _ => Results.NoContent(),
        };
    }

    // ── Self-service de usuarios OT (refactor adminOT) ─────────────────────────────

    private static async Task<IResult> InviteUserAsync(
        HttpContext httpContext,
        InviteOtUserRequest request,
        FlitDbContext db,
        CreateInvitationHandler handler,
        ValidateOtInvitationClientScopeHandler clientScopeValidator,
        IOtUserClientScopeRepository clientScopes,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var invitedBy = ResolveUserId(httpContext.User);
        if (invitedBy is null)
        {
            return Results.Unauthorized();
        }

        // El alta OT recibe el rol que elige quien invita, del catálogo TRANSIT_OFFICE.
        // HU #10505 / ADR-0023: security.roles es un catálogo GLOBAL (sin tenant_id).
        var requestedRoleIds = (request.RoleIds ?? []).Distinct().ToList();

        // Un usuario tiene UN rol: lo que define lo que puede hacer son los permisos de ese rol.
        if (requestedRoleIds.Count > 1)
        {
            return Results.Json(
                new { error = "SINGLE_ROLE_ONLY", message = "Un usuario solo puede tener un rol. Selecciona uno." },
                statusCode: StatusCodes.Status400BadRequest);
        }

        // HU #13655: el rol es obligatorio para todos (Admin OT, Super Admin y Gestor OT con Usuarios delegado). Antes,
        // sin rol se asignaba Administrador OT en silencio; ahora quien invita lo elige siempre.
        if (requestedRoleIds.Count == 0)
        {
            return Results.Json(
                new { error = "ROLE_REQUIRED", message = "Elige el rol de la persona." },
                statusCode: StatusCodes.Status400BadRequest);
        }

        // Solo el Admin OT y el Super Admin reparten el rol de administrador.
        var invitaAdministrador = IsSuperAdmin(httpContext.User)
            || RequestTenantResolver.HasRole(httpContext.User, AdminAuthorization.OtAdminRole);

        var selectedRoles = await db.Roles.AsNoTracking()
            .Where(r => requestedRoleIds.Contains(r.Id) && r.IsActive && r.DeletedAt == null
                && (r.TenantId == null || r.TenantId == tenantId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (selectedRoles.Count != requestedRoleIds.Count)
        {
            return Results.Json(
                new { error = "ROLE_NOT_FOUND", message = "Alguno de los roles seleccionados no existe o está inactivo." },
                statusCode: StatusCodes.Status404NotFound);
        }

        if (selectedRoles.Exists(r => r.TargetEntityType != TenantTypes.TransitOffice))
        {
            return Results.Json(
                new
                {
                    error = "ROLE_TARGET_ENTITY_TYPE_MISMATCH",
                    message = "Alguno de los roles seleccionados no aplica a un organismo de tránsito.",
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        if (!invitaAdministrador && AdministratorRoles.Any(selectedRoles.Select(r => r.Code)))
        {
            return Results.Json(
                new { error = "ADMIN_ROLE_NOT_ASSIGNABLE", message = "Solo un administrador puede invitar a otro administrador." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        // HU #14454 (ADR-0082): el rol de caja se reparte solo desde «Usuarios de caja».
        if (selectedRoles.Exists(r => r.Code == AdminAuthorization.OtCajaRole))
        {
            return Results.Json(
                new { error = CajaRoleExclusivity.Code, message = CajaRoleExclusivity.Message },
                statusCode: StatusCodes.Status400BadRequest);
        }

        var roleIds = requestedRoleIds;

        // Alcance de compañías cliente del invitado (opcional; ausente = todos). Solo Admin OT y Super Admin lo fijan.
        IReadOnlyList<Guid> invitedClientScope = [];
        var invitedExceptReserved = false;
        if (request.ClientScope is { } requestedScope)
        {
            // Quien invita y está restringido ('especificos') no puede dar 'todos' ni compañías fuera de las suyas.
            var (scopeStatus, scopeIds) = await clientScopeValidator.HandleAsync(
                tenantId, null, requestedScope.Mode, requestedScope.ClientTenantIds, invitedBy.Value, cancellationToken)
                .ConfigureAwait(false);
            if (scopeStatus != SetOtUserClientScopeStatus.Ok)
            {
                return ClientScopeError(scopeStatus);
            }

            var invitesExceptReserved = requestedScope.Mode == OtClientScopeModes.ExceptoReservados;
            if ((scopeIds.Count > 0 || invitesExceptReserved) && !CanManageClientScopes(httpContext.User))
            {
                return ClientScopeForbidden();
            }

            invitedClientScope = scopeIds;
            invitedExceptReserved = invitesExceptReserved;
        }
        else
        {
            // Sin clientScope: un invitador restringido (Gestor OT con «Usuarios» delegado o Admin OT restringido) no puede
            // dejar al invitado en 'todos'; hereda exactamente su alcance. Con alcance huérfano (sin compañías) no hay qué
            // heredar y se rechaza, porque guardar una lista vacía equivaldría a 'todos'.
            var inherited = await clientScopeValidator
                .InheritFromActorAsync(tenantId, invitedBy.Value, cancellationToken).ConfigureAwait(false);
            if (inherited.Restricted)
            {
                if (!inherited.IsDeliverable)
                {
                    return ClientScopeError(SetOtUserClientScopeStatus.ExceedsActor);
                }

                // Actor 'excepto_reservados': el invitado hereda el MODO (no una foto de ids).
                invitedExceptReserved = inherited.Mode == OtClientScopeModes.ExceptoReservados;
                invitedClientScope = inherited.ClientTenantIds;
            }
        }

        try
        {
            var command = new CreateInvitationCommand(
                tenantId, request.Email, request.FullName ?? string.Empty, roleIds, invitedBy.Value);

            // Con alcance de compañías, invitación y alcance se guardan en UNA transacción (el usuario aún no existe: las
            // compañías quedan ligadas a la invitación y se materializan al activarse la cuenta). Si guardar el alcance falla se
            // revierte también la invitación: nunca queda una invitación vigente sin su restricción (falla cerrada).
            var result = invitedClientScope.Count == 0 && !invitedExceptReserved
                ? await handler.HandleAsync(command, cancellationToken).ConfigureAwait(false)
                : await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                    await using (tx.ConfigureAwait(false))
                    {
                        var created = await handler.HandleAsync(command, cancellationToken).ConfigureAwait(false);
                        if (invitedExceptReserved)
                        {
                            await clientScopes.SetInvitationExceptReservedAsync(
                                created.InvitationId, invitedBy.Value, cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            await clientScopes.SetInvitationScopeAsync(
                                created.InvitationId, invitedClientScope, invitedBy.Value, cancellationToken).ConfigureAwait(false);
                        }

                        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                        return created;
                    }
                }).ConfigureAwait(false);

            return Results.Created(
                $"/api/v1/admin/ot/users/invite/{result.InvitationId}",
                new { invitationId = result.InvitationId, email = result.Email, emailSent = result.EmailSent });
        }
        catch (RoleNotFoundException)
        {
            return Results.Json(
                new { error = "ROLE_NOT_FOUND", message = "El rol ot_admin no existe en el tenant." },
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (InvitationAlreadyPendingException)
        {
            // HU #11580 — código único de cara al cliente (indistinguibilidad); la causa
            // concreta queda en auditoría vía ConfigAuditFailureContext, no en la respuesta.
            // NOTA: esta ruta (/users/invite) no tiene AdminAuditFilter ni ConfigAuditFailureFilter
            // enganchado — SetErrorCode aquí no tiene efecto hasta que se instrumente el filtro.
            ConfigAuditFailureContext.SetErrorCode(httpContext, "invitation_already_pending");
            return Results.Json(
                new { error = UserEmailConflictMessages.EmailAlreadyInUseCode, message = UserEmailConflictMessages.EmailAlreadyInUse },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (UserAlreadyExistsException)
        {
            ConfigAuditFailureContext.SetErrorCode(httpContext, "user_already_exists");
            return Results.Json(
                new { error = UserEmailConflictMessages.EmailAlreadyInUseCode, message = UserEmailConflictMessages.EmailAlreadyInUse },
                statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static async Task<IResult> ListUsersAsync(
        HttpContext httpContext,
        FlitDbContext db,
        IOtUserClientScopeRepository clientScopes,
        [FromQuery] Guid? transitOfficeId,
        [FromQuery] bool? onlyDeleted,
        CancellationToken cancellationToken)
    {
        // HU #10624 AC3/AC4 — onlyDeleted=true: vista de usuarios eliminados del tenant OT
        // resuelto (mismo criterio de alcance que el listado normal — propio tenant para
        // ot_admin, o el indicado por transitOfficeId para SuperAdmin), EXCLUSIVA de SuperAdmin
        // (único rol que puede restaurar — ver POST /api/v1/superadmin/users/{userId}/restore).
        if (onlyDeleted == true && !IsSuperAdmin(httpContext.User))
        {
            return Results.Json(
                new { error = "FORBIDDEN_SCOPE", message = "Solo SuperAdmin puede ver usuarios eliminados." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var now = DateTimeOffset.UtcNow;

        if (onlyDeleted == true)
        {
            var deletedWithRole = await (
                from a in db.UserRoleAssignments.AsNoTracking()
                join u in db.Users.AsNoTracking() on a.UserId equals u.Id
                join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
                where a.TenantId == tenantId && a.DeletedAt == null && u.DeletedAt != null
                select new OtUserDto(
                    u.Id.ToString(),
                    u.DisplayName,
                    u.Email,
                    r.Name,
                    r.Code,
                    a.RoleId,
                    u.Status == "active" ? "active" : "inactive",
                    null,
                    false,
                    u.RowVersion,
                    u.DeletedAt)
            ).ToListAsync(cancellationToken).ConfigureAwait(false);

            var deletedWithoutRole = await (
                from u in db.Users.AsNoTracking()
                where u.HomeTenantId == tenantId
                      && u.DeletedAt != null
                      && !db.UserRoleAssignments.Any(a => a.UserId == u.Id && a.TenantId == tenantId && a.DeletedAt == null)
                select new OtUserDto(
                    u.Id.ToString(),
                    u.DisplayName,
                    u.Email,
                    null,
                    null,
                    null,
                    u.Status == "active" ? "active" : "inactive",
                    null,
                    false,
                    u.RowVersion,
                    u.DeletedAt)
            ).ToListAsync(cancellationToken).ConfigureAwait(false);

            return Results.Ok(new
            {
                data = deletedWithRole.Concat(deletedWithoutRole)
                    .OrderByDescending(x => x.DeletedAt)
                    .ToList(),
            });
        }

        var activeUsers = await (
            from a in db.UserRoleAssignments.AsNoTracking()
            join u in db.Users.AsNoTracking() on a.UserId equals u.Id
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where a.TenantId == tenantId && a.DeletedAt == null && u.DeletedAt == null
            select new OtUserDto(
                u.Id.ToString(),
                u.DisplayName,
                u.Email,
                r.Name,
                r.Code,
                a.RoleId,
                u.Status == "active" ? "active" : "inactive",
                null,
                db.UserTempSuspensions.Any(s => s.UserId == u.Id && s.TenantId == tenantId
                    && s.DeletedAt == null && s.StartsAt <= now && (s.EndsAt == null || s.EndsAt >= now)),
                u.RowVersion)
        ).ToListAsync(cancellationToken).ConfigureAwait(false);

        var usersWithoutRole = await (
            from u in db.Users.AsNoTracking()
            where u.HomeTenantId == tenantId
                  && u.DeletedAt == null
                  && !db.UserRoleAssignments.Any(a => a.UserId == u.Id && a.TenantId == tenantId && a.DeletedAt == null)
            select new OtUserDto(
                u.Id.ToString(),
                u.DisplayName,
                u.Email,
                null,
                null,
                null,
                u.Status == "active" ? "active" : "inactive",
                null,
                db.UserTempSuspensions.Any(s => s.UserId == u.Id && s.TenantId == tenantId
                    && s.DeletedAt == null && s.StartsAt <= now && (s.EndsAt == null || s.EndsAt >= now)),
                u.RowVersion)
        ).ToListAsync(cancellationToken).ConfigureAwait(false);

        var pending = await db.UserInvitations
            .AsNoTracking()
            .Where(x => x.TenantId == tenantId && InvitationListingStatuses.Visible.Contains(x.Status))
            .OrderByDescending(x => x.CreatedAt)
            // El rol de la invitación pendiente/cancelada ya está decidido: se muestra para que
            // la columna Perfil / Rol no quede en "—" hasta que el usuario active su cuenta.
            .Select(x => new OtUserDto(
                x.Id.ToString(),
                x.FullName,
                x.Email,
                db.Roles.Where(r => r.Id == x.RoleId).Select(r => r.Name).FirstOrDefault(),
                db.Roles.Where(r => r.Id == x.RoleId).Select(r => r.Code).FirstOrDefault(),
                x.RoleId,
                // HU #11552 / ADR-0048: estado real, no el literal "pending" hardcodeado.
                x.Status,
                x.CreatedAt,
                false,
                0L))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        // Alcance de compañías cliente: 'todos' salvo quien tiene fila 'especificos' (usuarios) o compañías guardadas en
        // la invitación (pendientes). Dos consultas agrupadas, sin N+1.
        var userScopes = await clientScopes.GetSummariesAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var invitationScopes = await clientScopes.GetInvitationSummariesAsync(tenantId, cancellationToken).ConfigureAwait(false);

        OtClientScopeSummaryDto ScopeOf(string id, IReadOnlyDictionary<Guid, OtUserClientScopeSummary> source) =>
            Guid.TryParse(id, out var key) && source.TryGetValue(key, out var s)
                ? new OtClientScopeSummaryDto(s.Mode, s.ClientCount)
                : new OtClientScopeSummaryDto(OtClientScopeModes.Todos, 0);

        var data = activeUsers.Concat(usersWithoutRole).Select(u => u with { ClientScope = ScopeOf(u.Id, userScopes) })
            .Concat(pending.Select(u => u with { ClientScope = ScopeOf(u.Id, invitationScopes) }))
            .ToList();

        return Results.Ok(new { data });
    }

    private static bool CanManageClientScopes(ClaimsPrincipal user) =>
        IsSuperAdmin(user) || RequestTenantResolver.HasRole(user, AdminAuthorization.OtAdminRole);

    private static IResult ClientScopeForbidden() =>
        Results.Json(
            new { error = "FORBIDDEN_SCOPE", message = "Solo el Admin OT y el Super Admin definen el alcance de clientes." },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult ClientScopeError(SetOtUserClientScopeStatus status) => status switch
    {
        SetOtUserClientScopeStatus.Empty => Results.Json(
            new { error = "CLIENT_SCOPE_EMPTY", message = "Elige al menos una compañía cliente." },
            statusCode: StatusCodes.Status400BadRequest),
        SetOtUserClientScopeStatus.InvalidClient => Results.Json(
            new { error = "CLIENT_SCOPE_INVALID_CLIENT", message = "Alguna compañía no es cliente de este organismo." },
            statusCode: StatusCodes.Status400BadRequest),
        SetOtUserClientScopeStatus.InvalidMode => Results.Json(
            new { error = "CLIENT_SCOPE_INVALID_MODE", message = "El alcance debe ser 'todos', 'especificos' o 'excepto_reservados'." },
            statusCode: StatusCodes.Status400BadRequest),
        SetOtUserClientScopeStatus.Self => Results.Json(
            new { error = "CLIENT_SCOPE_SELF", message = "No puedes cambiar tu propio alcance de clientes." },
            statusCode: StatusCodes.Status403Forbidden),
        SetOtUserClientScopeStatus.ExceedsActor => Results.Json(
            new { error = OtClientScopeExceedsActorException.Code, message = OtClientScopeExceedsActorException.DefaultMessage },
            statusCode: StatusCodes.Status403Forbidden),
        SetOtUserClientScopeStatus.UserNotFound => Results.NotFound(
            new { error = "USER_NOT_FOUND", message = "El usuario no pertenece a este organismo." }),
        _ => Results.NoContent(),
    };

    private static async Task<IResult> ListClientCompaniesAsync(
        HttpContext httpContext,
        FlitDbContext db,
        ListOtClientCompaniesHandler handler,
        [FromQuery] Guid? transitOfficeId,
        [FromQuery] Guid? excludeUserId,
        CancellationToken cancellationToken)
    {
        if (!CanManageClientScopes(httpContext.User))
        {
            return ClientScopeForbidden();
        }

        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        // Con alcance restringido el llamador solo puede repartir SUS compañías: items ya viene recortado a su alcance.
        var actor = ResolveUserId(httpContext.User) ?? Guid.Empty;
        var result = await handler.HandleAsync(tenantId, null, actor, excludeUserId, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new
        {
            items = result.Items.Select(c => new
            {
                tenantId = c.TenantId,
                name = c.Name,
                nit = c.Nit,
                reservedBy = (result.ReservedBy is not null && result.ReservedBy.TryGetValue(c.TenantId, out var by)
                    ? by
                    : [])
                    .Select(r => new { userId = r.UserId, name = r.Name }),
            }),
            actorRestricted = result.ActorRestricted,
            actorScopeMode = result.ActorScopeMode,
        });
    }

    private static async Task<IResult> GetUserClientScopeAsync(
        HttpContext httpContext,
        Guid userId,
        FlitDbContext db,
        GetOtUserClientScopeHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!CanManageClientScopes(httpContext.User))
        {
            return ClientScopeForbidden();
        }

        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var view = await handler.HandleAsync(tenantId, userId, cancellationToken).ConfigureAwait(false);
        return view is null
            ? Results.NotFound(new { error = "USER_NOT_FOUND", message = "El usuario no pertenece a este organismo." })
            : Results.Ok(new
            {
                mode = view.Mode,
                clients = view.Clients.Select(c => new { tenantId = c.TenantId, name = c.Name }),
            });
    }

    private static async Task<IResult> SetUserClientScopeAsync(
        HttpContext httpContext,
        Guid userId,
        OtClientScopeBody? body,
        FlitDbContext db,
        SetOtUserClientScopeHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        if (!CanManageClientScopes(httpContext.User))
        {
            return ClientScopeForbidden();
        }

        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var actor = ResolveUserId(httpContext.User);
        if (actor is null)
        {
            return Results.Unauthorized();
        }

        var status = await handler.HandleAsync(
            new SetOtUserClientScopeCommand(tenantId, null, userId, actor.Value, body?.Mode, body?.ClientTenantIds),
            cancellationToken).ConfigureAwait(false);

        return ClientScopeError(status);
    }

    private static async Task<IResult> UpdateUserAsync(
        Guid userId,
        HttpContext httpContext,
        UpdateOtUserRequest request,
        UpdateUserHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var callerId = ResolveUserId(httpContext.User);
        if (callerId is null)
        {
            return Results.Unauthorized();
        }

        // HU #13655: un Gestor OT con Usuarios delegado no edita a un administrador (cambiarle el correo le daría su
        // cuenta). Misma regla que FB-9 en los permisos individuales.
        if (!IsSuperAdmin(httpContext.User) && !RequestTenantResolver.HasRole(httpContext.User, AdminAuthorization.OtAdminRole))
        {
            var targetRoleCodes = await (
                from a in db.UserRoleAssignments.AsNoTracking()
                join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
                where a.UserId == userId && a.TenantId == tenantId && a.DeletedAt == null
                select r.Code).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (AdministratorRoles.Any(targetRoleCodes))
            {
                return Results.Json(
                    new { error = "TARGET_IS_ADMIN", message = "Solo un administrador puede editar a otro administrador." },
                    statusCode: StatusCodes.Status403Forbidden);
            }
        }

        try
        {
            await handler.HandleAsync(
                new UpdateUserCommand(
                    tenantId, userId, request.DisplayName, request.Email, request.RowVersion,
                    callerId.Value, IsSuperAdmin(httpContext.User)),
                cancellationToken).ConfigureAwait(false);
            return Results.Ok();
        }
        catch (TargetUserNotFoundException)
        {
            return Results.NotFound(new { error = "USER_NOT_FOUND", message = "El usuario no existe." });
        }
        catch (UserOutOfScopeException)
        {
            return Results.Json(
                new { error = "OUT_OF_SCOPE", message = "El usuario no pertenece al tenant OT." },
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (UserAlreadyExistsException)
        {
            // NOTA: esta ruta (PATCH /users/{userId}) no tiene AdminAuditFilter ni
            // ConfigAuditFailureFilter enganchado — SetErrorCode aquí no tiene efecto hasta
            // que se instrumente el filtro.
            ConfigAuditFailureContext.SetErrorCode(httpContext, "user_already_exists");
            return Results.Json(
                new { error = UserEmailConflictMessages.EmailAlreadyInUseCode, message = UserEmailConflictMessages.EmailAlreadyInUse },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (UserProfileConcurrencyException ex)
        {
            return Results.Json(
                new { error = "CONCURRENCY_CONFLICT", message = ex.Message },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (ArgumentException ex)
        {
            return Results.Json(
                new { error = "VALIDATION_ERROR", message = ex.Message },
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static async Task<IResult> SuspendUserAsync(
        Guid userId,
        HttpContext httpContext,
        SuspendOtUserRequest request,
        FlitDbContext db,
        SuspendUserHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var callerId = ResolveUserId(httpContext.User) ?? Guid.Empty;
        var callerIsSuperAdmin = IsSuperAdmin(httpContext.User);

        try
        {
            var suspensionId = await handler.HandleAsync(
                new SuspendUserCommand(tenantId, userId, request.Reason, request.EndsAt, callerId, callerIsSuperAdmin),
                cancellationToken).ConfigureAwait(false);

            return Results.Created($"/api/v1/admin/ot/users/{userId}/suspend", new { id = suspensionId });
        }
        catch (TargetUserNotFoundException)
        {
            return Results.NotFound(new { error = "USER_NOT_FOUND", message = "El usuario no existe en este tenant OT." });
        }
        catch (UserOutOfScopeException)
        {
            return Results.Json(
                new { error = "FORBIDDEN_SCOPE", message = "No tiene ámbito sobre este usuario." },
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (SelfSuspensionException)
        {
            return Results.BadRequest(new { error = "SELF_SUSPEND", message = "No puedes suspenderte a ti mismo." });
        }
        catch (LastActiveAdminException)
        {
            return Results.Conflict(new
            {
                error = "LAST_ACTIVE_ADMIN",
                message = "No es posible suspender/desactivar al último administrador activo.",
            });
        }
    }

    private static async Task<IResult> UnsuspendUserAsync(
        Guid userId,
        HttpContext httpContext,
        FlitDbContext db,
        UnsuspendUserHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var callerId = ResolveUserId(httpContext.User) ?? Guid.Empty;
        var callerIsSuperAdmin = IsSuperAdmin(httpContext.User);

        try
        {
            await handler.HandleAsync(
                new UnsuspendUserCommand(tenantId, userId, callerId, callerIsSuperAdmin),
                cancellationToken).ConfigureAwait(false);

            return Results.NoContent();
        }
        catch (TargetUserNotFoundException)
        {
            return Results.NotFound(new { error = "USER_NOT_FOUND", message = "El usuario no existe en este tenant OT." });
        }
        catch (UserOutOfScopeException)
        {
            return Results.Json(
                new { error = "FORBIDDEN_SCOPE", message = "No tiene ámbito sobre este usuario." },
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (NoActiveSuspensionException)
        {
            return Results.NotFound(new { error = "NO_ACTIVE_SUSPENSION", message = "El usuario no tiene una suspensión activa." });
        }
    }

    private static async Task<IResult> DeleteUserAsync(
        Guid userId,
        HttpContext httpContext,
        [FromBody] DeleteOtUserRequest request,
        DeleteUserHandler handler,
        FlitDbContext db,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var callerId = ResolveUserId(httpContext.User) ?? Guid.Empty;
        var callerIsSuperAdmin = IsSuperAdmin(httpContext.User);

        try
        {
            await handler.HandleAsync(
                new DeleteUserCommand(tenantId, userId, request.RowVersion, callerId, callerIsSuperAdmin),
                cancellationToken).ConfigureAwait(false);

            return Results.NoContent();
        }
        catch (TargetUserNotFoundException)
        {
            return Results.NotFound(new { error = "USER_NOT_FOUND", message = "El usuario no existe en este tenant OT." });
        }
        catch (UserOutOfScopeException)
        {
            return Results.Json(
                new { error = "FORBIDDEN_SCOPE", message = "No tiene ámbito sobre este usuario." },
                statusCode: StatusCodes.Status403Forbidden);
        }
        catch (SelfDeletionException)
        {
            return Results.BadRequest(new { error = "SELF_DELETE", message = "No puedes eliminarte a ti mismo." });
        }
        catch (LastActiveAdminException)
        {
            return Results.Conflict(new
            {
                error = "LAST_ACTIVE_ADMIN",
                message = "No es posible eliminar al último administrador activo.",
            });
        }
        catch (UserProfileConcurrencyException ex)
        {
            return Results.Json(
                new { error = "CONCURRENCY_CONFLICT", message = ex.Message },
                statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static async Task<IResult> ResendInvitationAsync(
        Guid invitationId,
        HttpContext httpContext,
        FlitDbContext db,
        ResendInvitationHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var resentBy = ResolveUserId(httpContext.User);
        if (resentBy is null)
        {
            return Results.Unauthorized();
        }

        try
        {
            var result = await handler.HandleAsync(
                new ResendInvitationCommand(invitationId, tenantId, resentBy.Value),
                cancellationToken).ConfigureAwait(false);

            return Results.Ok(new { invitationId = result.InvitationId, email = result.Email, emailSent = result.EmailSent });
        }
        catch (InvitationNotFoundException)
        {
            return Results.Json(
                new { error = "INVITATION_NOT_FOUND", message = "La invitación no existe o no pertenece al tenant OT resuelto." },
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (InvitationNotPendingException)
        {
            return Results.Json(
                new { error = "INVITATION_NOT_PENDING", message = "La invitación ya no está pendiente (fue aceptada o cancelada)." },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (ResendCooldownActiveException ex)
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(ex.RetryAfter.TotalSeconds));
            httpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return Results.Json(
                new
                {
                    error = "RESEND_COOLDOWN_ACTIVE",
                    message = $"Debes esperar antes de reenviar esta invitación de nuevo. Intenta en {retryAfterSeconds} segundos.",
                    retryAfterSeconds,
                },
                statusCode: StatusCodes.Status429TooManyRequests);
        }
    }

    private static async Task<IResult> UpdateInvitationRolesAsync(
        Guid invitationId,
        UpdateInvitationRolesRequest request,
        HttpContext httpContext,
        FlitDbContext db,
        UpdateInvitationRolesHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var updatedBy = ResolveUserId(httpContext.User);
        if (updatedBy is null)
        {
            return Results.Unauthorized();
        }

        if (!RequestTenantResolver.TryResolveTenantId(httpContext.User, out var callerTenantId))
        {
            return Results.Unauthorized();
        }

        var requestedRoleIds = (request?.RoleIds ?? []).Distinct().ToList();

        // HU #14955 (ADR-0082): corregir roles no puede dar el rol de caja (igual que al invitar).
        if (await CajaRoleExclusivity.ContainsCajaRoleAsync(db, requestedRoleIds, cancellationToken).ConfigureAwait(false))
        {
            return Results.Json(
                new { error = CajaRoleExclusivity.Code, message = CajaRoleExclusivity.Message },
                statusCode: StatusCodes.Status400BadRequest);
        }

        return await InvitationRolesEditSupport.ExecuteAsync(
            handler,
            new UpdateInvitationRolesCommand(
                invitationId,
                tenantId,
                requestedRoleIds,
                updatedBy.Value,
                new InvitationRoleEditor(
                    updatedBy.Value,
                    callerTenantId,
                    [.. RequestTenantResolver.RoleValues(httpContext.User)],
                    InvitationChannel.Ot)),
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult> CancelInvitationAsync(
        Guid invitationId,
        HttpContext httpContext,
        FlitDbContext db,
        CancelInvitationHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var cancelledBy = ResolveUserId(httpContext.User);
        if (cancelledBy is null)
        {
            return Results.Unauthorized();
        }

        try
        {
            await handler.HandleAsync(
                new CancelInvitationCommand(invitationId, tenantId, cancelledBy.Value),
                cancellationToken).ConfigureAwait(false);

            return Results.NoContent();
        }
        catch (InvitationNotFoundException)
        {
            return Results.Json(
                new { error = "INVITATION_NOT_FOUND", message = "La invitación no existe o no pertenece a este tenant OT." },
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (InvitationNotPendingException)
        {
            return Results.Json(
                new { error = "INVITATION_NOT_PENDING", message = "La invitación ya no está pendiente (fue aceptada o cancelada previamente)." },
                statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static async Task<IResult> ReactivateInvitationAsync(
        Guid invitationId,
        HttpContext httpContext,
        FlitDbContext db,
        ReactivateInvitationHandler handler,
        [FromQuery] Guid? transitOfficeId,
        CancellationToken cancellationToken)
    {
        var (tenantId, scopeError) = await ResolveOtUserScopeAsync(
            httpContext.User, transitOfficeId, db, cancellationToken).ConfigureAwait(false);
        if (scopeError is not null)
        {
            return scopeError;
        }

        var reactivatedBy = ResolveUserId(httpContext.User);
        if (reactivatedBy is null)
        {
            return Results.Unauthorized();
        }

        try
        {
            var result = await handler.HandleAsync(
                new ReactivateInvitationCommand(invitationId, tenantId, reactivatedBy.Value),
                cancellationToken).ConfigureAwait(false);

            return Results.Ok(new { invitationId = result.InvitationId, email = result.Email, emailSent = result.EmailSent });
        }
        catch (InvitationNotFoundException)
        {
            return Results.Json(
                new { error = "INVITATION_NOT_FOUND", message = "La invitación no existe o no pertenece al tenant OT resuelto." },
                statusCode: StatusCodes.Status404NotFound);
        }
        catch (InvitationNotCancelledException)
        {
            return Results.Json(
                new { error = "INVITATION_NOT_CANCELLED", message = "La invitación no está cancelada, así que no se puede reactivar." },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvitationAlreadyPendingException)
        {
            // NOTA: esta ruta (/invitations/{invitationId}/reactivate) no tiene AdminAuditFilter
            // ni ConfigAuditFailureFilter enganchado — SetErrorCode aquí no tiene efecto hasta
            // que se instrumente el filtro.
            ConfigAuditFailureContext.SetErrorCode(httpContext, "invitation_already_pending");
            return Results.Json(
                new { error = UserEmailConflictMessages.EmailAlreadyInUseCode, message = UserEmailConflictMessages.EmailAlreadyInUse },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (UserAlreadyExistsException)
        {
            ConfigAuditFailureContext.SetErrorCode(httpContext, "user_already_exists");
            return Results.Json(
                new { error = UserEmailConflictMessages.EmailAlreadyInUseCode, message = UserEmailConflictMessages.EmailAlreadyInUse },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (RoleNotFoundException)
        {
            return Results.Json(
                new { error = "ROLE_NOT_FOUND", message = "Alguno de los roles de la invitación ya no existe o está inactivo." },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (ResendCooldownActiveException ex)
        {
            var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(ex.RetryAfter.TotalSeconds));
            httpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return Results.Json(
                new
                {
                    error = "RESEND_COOLDOWN_ACTIVE",
                    message = $"Debes esperar antes de reactivar esta invitación de nuevo. Intenta en {retryAfterSeconds} segundos.",
                    retryAfterSeconds,
                },
                statusCode: StatusCodes.Status429TooManyRequests);
        }
    }

    /// <summary>
    /// Resuelve el tenant OT destino del self-service de usuarios: <c>ot_admin</c>
    /// siempre usa su propio tenant (claim JWT, ignora <paramref name="transitOfficeId"/>);
    /// SuperAdmin debe indicar <paramref name="transitOfficeId"/> (oficina del catálogo)
    /// y se resuelve el tenant OT que la tiene vinculada vía
    /// <c>admin.transit_office_profiles</c>.
    ///
    /// <c>internal</c> (no <c>private</c>) para que
    /// <see cref="Flit.Admin.Tests.OtProfile.AdminOtUserScopeResolutionTests"/> lo invoque
    /// DIRECTO, sin reflexión (<c>InternalsVisibleTo Flit.Admin.Tests</c> en Flit.Api.csproj) —
    /// mismo patrón que <c>FlitPdfStamper.ComputeStampGeometry</c>: aislar el helper de scoping
    /// que HU #12854 puso a compartir Reglas/Perfil/Feature Flags con Requisitos, sin exponerlo
    /// como API pública del endpoint.
    /// </summary>
    internal static async Task<(Guid TenantId, IResult? Error)> ResolveOtUserScopeAsync(
        ClaimsPrincipal user,
        Guid? transitOfficeId,
        FlitDbContext db,
        CancellationToken cancellationToken)
    {
        if (!RequestTenantResolver.TryResolveTenantId(user, out var callerTenantId))
        {
            return (Guid.Empty, Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized));
        }

        if (!IsSuperAdmin(user))
        {
            return (callerTenantId, null);
        }

        if (transitOfficeId is null || transitOfficeId == Guid.Empty)
        {
            return (Guid.Empty, Results.Json(
                new { error = "transitOfficeId es obligatorio para SuperAdmin." },
                statusCode: StatusCodes.Status400BadRequest));
        }

        var targetTenantId = await db.TransitOfficeProfiles
            .AsNoTracking()
            .Where(p => p.TransitOfficeId == transitOfficeId.Value)
            .Select(p => p.TenantId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (targetTenantId == Guid.Empty)
        {
            return (Guid.Empty, Results.NotFound(
                new { error = "No existe un tenant OT vinculado a ese transitOfficeId." }));
        }

        return (targetTenantId, null);
    }

    private sealed record ValidateImprintSignatureRequest(string Signature);

    // HU #13655: RoleIds es obligatorio (400 ROLE_REQUIRED si llega vacío); un solo rol del catálogo TRANSIT_OFFICE.
    private sealed record InviteOtUserRequest(
        string Email, string? FullName, Guid[]? RoleIds = null, OtClientScopeBody? ClientScope = null);

    /// <summary>Alcance de compañías cliente (<c>todos</c> | <c>especificos</c> + compañías). Ausente = todos.</summary>
    private sealed record OtClientScopeBody(string? Mode, Guid[]? ClientTenantIds);

    // HU #10621 — DisplayName/Email opcionales ("no tocar ese campo"); RowVersion obligatorio
    // (concurrencia optimista, AC4 — el valor que el frontend leyó de OtUserDto.RowVersion).
    private sealed record UpdateOtUserRequest(string? DisplayName, string? Email, long RowVersion);

    // HU #10619 AC1: EndsAt nulo = desactivación indefinida (sin fecha de fin).
    private sealed record SuspendOtUserRequest(string Reason, DateTimeOffset? EndsAt);

    // HU #10623 — RowVersion obligatorio (concurrencia optimista, igual que UpdateOtUserRequest —
    // el valor leído de OtUserDto.RowVersion).
    private sealed record DeleteOtUserRequest(long RowVersion);

    // HU #10624 AC3 — DeletedAt opcional (default null): usado por la vista "Ver eliminados" de
    // SuperAdmin (?onlyDeleted=true); el listado normal no lo popula (siempre null).
    private sealed record OtUserDto(
        string Id,
        string FullName,
        string Email,
        string? Role,
        string? RoleCode,
        Guid? RoleId,
        string Status,
        DateTimeOffset? CreatedAt,
        bool IsSuspended,
        long RowVersion,
        DateTimeOffset? DeletedAt = null,
        OtClientScopeSummaryDto? ClientScope = null);

    /// <summary>Resumen del alcance de compañías del usuario en el listado (<c>todos</c> si no tiene restricción).</summary>
    private sealed record OtClientScopeSummaryDto(string Mode, int ClientCount);
}

/// <summary>
/// Cuerpo de <c>POST /client-procedures/search</c> (HU #12217).
///
/// <para>Conserva los filtros sueltos del GET además de <see cref="Condiciones"/>: <c>status</c> lo
/// sigue mandando la tira de tarjetas de la cabecera (ADR-0059: cada tarjeta es un estado real), que
/// no es un filtro que el usuario escriba sino un atajo a un recuento ya hecho, y los enlaces
/// profundos de los reportes entran por ahí también.</para>
/// </summary>
internal sealed record OtBandejaSearchRequest
{
    public IReadOnlyList<QueryCondition>? Condiciones { get; init; }

    /// <summary>Texto libre de la barra de búsqueda (HU #12218).</summary>
    public string? Busqueda { get; init; }

    public string? Status { get; init; }
    public bool? HasActiveRevocationRequest { get; init; }
    public Guid? ProcedureTypeId { get; init; }

    /// <summary>Epic #12686 — pestaña de familia (<c>MATRICULAS</c>/<c>TRASPASO</c>/<c>OTROS</c>).</summary>
    public string? Familia { get; init; }

    public string? Vin { get; init; }
    public string? Placa { get; init; }
    public string? Vendedor { get; init; }
    public string? Comprador { get; init; }
    public string? Gestor { get; init; }

    public DateTimeOffset? CreatedFrom { get; init; }
    public DateTimeOffset? CreatedTo { get; init; }
    public DateTimeOffset? UpdatedFrom { get; init; }
    public DateTimeOffset? UpdatedTo { get; init; }

    public string? SortBy { get; init; }
    public string? SortDir { get; init; }
    public int? Page { get; init; }
    public int? PageSize { get; init; }

    public ListOtClientProceduresQuery ToQuery(Guid otTenantId, Guid? transitOfficeId) => new()
    {
        OtTenantId = otTenantId,
        TransitOfficeId = transitOfficeId,
        Condiciones = Condiciones,
        Busqueda = Busqueda,
        Status = Status,
        HasActiveRevocationRequest = HasActiveRevocationRequest,
        ProcedureTypeId = ProcedureTypeId,
        Familia = Familia,
        Vin = Vin,
        Placa = Placa,
        Vendedor = Vendedor,
        Comprador = Comprador,
        Gestor = Gestor,
        CreatedFrom = CreatedFrom,
        CreatedTo = CreatedTo,
        UpdatedFrom = UpdatedFrom,
        UpdatedTo = UpdatedTo,
        SortBy = SortBy,
        SortDir = SortDir,
        Page = Page,
        PageSize = PageSize,
    };

    /// <summary>
    /// Épica #13216 (HU #13390) — el MISMO filtro de la tabla (criterios, estado, revocatoria y orden) para
    /// «Seleccionar todos» del lote de consolidados (<c>OtBandejaLoteFiltro</c>). Sin página: la selección
    /// toma todo lo que la bandeja muestra con este filtro, no la página visible.
    /// </summary>
    public OtClientProcedureFilter ToFilter() => new()
    {
        Status = Status,
        HasActiveRevocationRequest = HasActiveRevocationRequest,
        ProcedureTypeId = ProcedureTypeId,
        Familia = Familia,
        Vin = Vin,
        Placa = Placa,
        Vendedor = Vendedor,
        Comprador = Comprador,
        Gestor = Gestor,
        Busqueda = Busqueda,
        Condiciones = Condiciones,
        CreatedFrom = CreatedFrom,
        CreatedTo = CreatedTo,
        UpdatedFrom = UpdatedFrom,
        UpdatedTo = UpdatedTo,
        SortBy = SortBy,
        SortDir = SortDir,
    };

    /// <summary>
    /// Filtros de la tabla para los contadores (Epic #12686). Sin estado, revocatoria, orden ni
    /// página: las tarjetas cuentan cada clase bajo el resto de criterios.
    /// </summary>
    public OtClientProcedureFilter ToFiltroDeConteo() => new()
    {
        ProcedureTypeId = ProcedureTypeId,
        Familia = Familia,
        Vin = Vin,
        Placa = Placa,
        Vendedor = Vendedor,
        Comprador = Comprador,
        Gestor = Gestor,
        Busqueda = Busqueda,
        Condiciones = Condiciones,
        CreatedFrom = CreatedFrom,
        CreatedTo = CreatedTo,
        UpdatedFrom = UpdatedFrom,
        UpdatedTo = UpdatedTo,
    };

    /// <summary>
    /// Filtros para el conteo por familia (pestañas): los de la tabla con el ESTADO y la revocatoria incluidos, sin
    /// familia, orden ni página.
    /// </summary>
    public OtClientProcedureFilter ToFiltroDeFamilias() => new()
    {
        Status = Status,
        HasActiveRevocationRequest = HasActiveRevocationRequest,
        ProcedureTypeId = ProcedureTypeId,
        Vin = Vin,
        Placa = Placa,
        Vendedor = Vendedor,
        Comprador = Comprador,
        Gestor = Gestor,
        Busqueda = Busqueda,
        Condiciones = Condiciones,
        CreatedFrom = CreatedFrom,
        CreatedTo = CreatedTo,
        UpdatedFrom = UpdatedFrom,
        UpdatedTo = UpdatedTo,
    };

    /// <summary>Mensaje de error si <see cref="Familia"/> viene y no es una familia válida.</summary>
    public string? ValidarFamilia() =>
        string.IsNullOrWhiteSpace(Familia) || ProcedureFamilyCodes.IsValid(Familia)
            ? null
            : $"Familia no válida: '{Familia}'. Valores permitidos: {string.Join(", ", ProcedureFamilyCodes.All)}.";
}

/// <summary>Logging source-generated (CA1848) de la aprobación OT. Sin PII.</summary>
internal static partial class AdminOtMandatoLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No se pudo regenerar el mandato al aprobar el trámite {InstanceId}; se conserva el mandato previo.")]
    public static partial void RegeneracionMandatoOmitida(ILogger logger, Exception ex, Guid instanceId);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "La regeneración documental al aprobar el trámite {InstanceId} falló con {CodigoError} y la traza NO quedó persistida; el diagnóstico solo existe en estos logs.")]
    public static partial void RegeneracionSinTraza(ILogger logger, Guid instanceId, string codigoError);
}

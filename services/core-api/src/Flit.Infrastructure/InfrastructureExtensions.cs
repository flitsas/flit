using Flit.Admin.Domain.Companies.Settings;
using Flit.Analytics.Application.Abstractions;
using Flit.DrFlit.Application.Abstractions;
using Flit.Infrastructure.Consultations;
using Flit.Infrastructure.Documents;
using Flit.Infrastructure.Documents.Fur;
using Flit.Infrastructure.DrFlit;
using Flit.Infrastructure.Email;
using Flit.Infrastructure.Ict;
using Flit.Infrastructure.Improntas;
using Flit.Infrastructure.KyverumRunt;
using Flit.Infrastructure.Rues;
using Flit.Infrastructure.Kyverum;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Notifications.Renting;
using Flit.Infrastructure.Notifications.Routing;
using Flit.Infrastructure.Notifications;
using Flit.Infrastructure.Notifications.Tramites;
using Flit.Infrastructure.Ai.Providers;
using Flit.Infrastructure.Ai.Routing;
using Flit.Infrastructure.Ocr;
using Flit.Infrastructure.Persistence;
using Flit.Modules.Notificaciones;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.Platform;
using Flit.Platform.Sdk.IaConsumo;
using Flit.Infrastructure.Security;
using Flit.Infrastructure.Storage;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Ocr;
using Flit.Modules.Improntas.Domain;
using Flit.Modules.Security.Application;
using Flit.Modules.Security.Application.Auth;
using Flit.Modules.Security.Application.Auth.BulkInvitation;
using Flit.Modules.Security.Application.Auth.CreateInvitation;
using Flit.Modules.Security.Domain.Auth;
using Flit.Modules.Security.Domain.Modules;
using Flit.Modules.Security.Domain.PermissionOverrides;
using Flit.Modules.Security.Domain.Permissions;
using Flit.Modules.Security.Domain.Roles;
using Flit.Modules.Security.Domain.UiPreferences;
using Flit.Modules.Security.Domain.UserManagement;
using Flit.Modules.Security.Domain.UserRoles;
using Flit.Infrastructure.Quipux;
using Flit.Modules.Quipux.Application;
using Flit.Modules.Quipux.Application.UseCases.EncolarEnvio;
using Flit.Modules.Quipux.Domain.Configuracion;
using Flit.Modules.Quipux.Domain.Consola;
using Flit.Modules.Quipux.Domain.Envios;
using Flit.Modules.Quipux.Domain.LogQx;
using Flit.Modules.Quipux.Domain.Puertos;
using Flit.Modules.Quipux.Domain.Trazabilidad;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddPostgresInfrastructure(
        this IServiceCollection services,
        string connectionString,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // Mismas convenciones que el contexto de core-identity (HU #13231): NpgsqlConventions.
        services.AddDbContext<FlitDbContext>((serviceProvider, opts) =>
            NpgsqlConventions.Apply(opts, connectionString));
        // Epic #13217 (HU #13231): los repositorios de identidad dependen de IIdentityDb; en core-api es el mismo contexto.
        services.AddScoped<IIdentityDb>(sp => sp.GetRequiredService<FlitDbContext>());
        services.AddScoped<IOtClientScopeDb>(sp => sp.GetRequiredService<FlitDbContext>());

        // ── Runtime de trámites (rework #10128) ──────────────────────────────
        services.AddScoped<IProcedureTypeRepository, ProcedureTypeRepository>();
        // FEATURE-08 / HU-BE-01 (CFD-01/AC#5) — snapshot inmutable del tipo por instancia.
        services.AddScoped<IProcedureTypeSnapshotRepository, ProcedureTypeSnapshotRepository>();
        // FEATURE-08 / HU-BE-03 (CFD-04) — fuentes externas por tipo (catálogo global).
        services.AddScoped<IProcedureTypeSourceRepository, ProcedureTypeSourceRepository>();
        // FEATURE-08 / HU-BE-04 (CFD-06) — requisitos documentales por tipo (configurador dinámico).
        services.AddScoped<IProcedureTypeDocumentRepository, ProcedureTypeDocumentRepository>();
        // HU #14043/#14079 (Épica #14021) — catálogo, elegibilidad y tarifas del portal de Persona Natural (solo lectura).
        services.AddScoped<PersonaNatural.PersonaNaturalTiposReader>();
        services.AddScoped(sp => new PersonaNatural.PersonaNaturalPortalReader(
            sp.GetRequiredService<Persistence.FlitDbContext>(), sp.GetService<TimeProvider>(),
            sp.GetService<Flit.Admin.Domain.Companies.TransitOffices.IEffectiveTransitOfficeListResolver>()));
        // HU #14073 — contenido publicado y parámetros públicos del portal (solo lectura).
        services.AddScoped(sp => new PersonaNatural.PersonaNaturalConfiguracionPublicaReader(
            sp.GetRequiredService<Persistence.FlitDbContext>(), sp.GetService<TimeProvider>()));
        // FEATURE-08 / HU-BE-06 (CFD-09) — feature flag F08_DynamicProcedures (por tenant, ot_feature_flags).
        services.AddScoped<Flit.Tramites.Application.UseCases.ProcedureInstances.IDynamicProceduresPolicy,
            OtRules.DynamicProceduresPolicy>();
        // Validación del SOAT contra el RUNT al procesar, activable por compañía.
        services.AddScoped<Flit.Tramites.Application.UseCases.ProcedureInstances.ISoatRuntValidationPolicy,
            OtRules.SoatRuntValidationPolicy>();
        services.AddScoped<IProcedureInstanceRepository, ProcedureInstanceRepository>();
        // HU #15253 — auditoría del cambio de documento, en la misma transacción.
        services.AddScoped<Flit.Tramites.Application.UseCases.ProcedureInstances.IRegistroCambioDocumento,
            Auditing.RegistroCambioDocumento>();
        // Bug #15020 — bloqueo de fila de la validación (activar flujo manual vs. recuperar aprobación de Kyverum).
        services.AddScoped<Flit.Tramites.Application.Identity.IBiometricRowLock, Flit.Infrastructure.Persistence.BiometricRowLock>();
        // HU #13296 — lectura cross-tenant de validaciones manuales (solo Super Admin; el endpoint lo exige).
        services.AddScoped<IManualIdentityReviewReadRepository, ManualIdentityReviewReadRepository>();
        services.AddScoped<IReviewerDirectory, ReviewerDirectory>();
        // Bug #13194 (review PR #510, MAYOR-2) — savepoint por trámite en el lote del outbox de identidad.
        services.AddScoped<ISavepointScope, Persistence.EfSavepointScope>();
        // HU #12358 — dueño de un trámite por id, solo para el guard de escritura de la red (TenantWriteGuard).
        services.AddScoped<IProcedureInstanceOwnerLookup, ProcedureInstanceOwnerLookup>();
        // HU #13664 — familia del trámite por id, para el guard de «Ver por familia» (FamilyReadEnforcementMiddleware).
        services.AddScoped<IProcedureInstanceFamilyLookup, ProcedureInstanceFamilyLookup>();
        // HU #12361 - auditoria del acceso consolidado (tramites.network_access_audit): escritura
        // best-effort con scope propio y lectura para el hijo / SuperAdmin.
        services.AddScoped<Flit.Tramites.Application.Auditing.INetworkAccessAuditWriter, Auditing.NetworkAccessAuditWriter>();
        services.AddScoped<Flit.Tramites.Application.Auditing.INetworkAccessAuditReader, Auditing.NetworkAccessAuditReader>();
        // HU #11196 — marcas de firma a posteriori (el lote que se firma cuando el representante valida).
        services.AddScoped<Flit.Tramites.Domain.Repositories.IDeferredSignatureMarkRepository,
            DeferredSignatureMarkRepository>();
        services.AddScoped<Flit.Tramites.Domain.Repositories.IVehicleSignatureImprintRepository,
            VehicleSignatureImprintRepository>();
        services.AddScoped<Flit.Tramites.Domain.Repositories.IImprintSignatureValidationRepository,
            ImprintSignatureValidationRepository>();
        // IT-3 (Feature #10585) — persistencia del agregado de prenda.
        services.AddScoped<IProcedureInstancePrendaRepository, ProcedureInstancePrendaRepository>();
        // HU #12571 (Feature #12565) — persistencia de solicitudes de revocatoria de trámite Aprobado.
        services.AddScoped<IProcedureRevocationRequestRepository, ProcedureRevocationRequestRepository>();
        // HU #15120 — persistencia de solicitud de devolución de estado de un trámite.
        services.AddScoped<IProcedureReturnRequestRepository, ProcedureReturnRequestRepository>();
        // HU #12572/#12576/#12579 (Feature #12565) — sink del sub-flujo de revocatoria: bitácora +
        // cola real de correo (ver XML doc de la clase).
        services.AddScoped<Flit.Tramites.Domain.Integration.IRevocationRequestNotifier,
            RevocationRequestNotificationEnqueuer>();
        // HU #15121–#15123 (Feature "devolver estado") — consulta RUNT y aviso del sub-flujo.
        services.AddScoped<Flit.Tramites.Application.UseCases.ReturnRequests.IRuntReturnRequestChecker,
            Flit.Infrastructure.Runt.RuntReturnRequestChecker>();
        services.AddScoped<Flit.Tramites.Domain.Integration.IReturnRequestNotifier,
            Flit.Infrastructure.Messaging.ReturnRequestNotificationEnqueuer>();
        services.Configure<Flit.Infrastructure.Messaging.TramitesNotificacionesSettings>(
            configuration.GetSection("Tramites:Notificaciones"));
        services.AddScoped<IIdentityValidationOutboxRepository, IdentityValidationOutboxRepository>();
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        // HU #12520 (Feature #12519) — plantillas XLSX de carga masiva de trámites.
        services.AddScoped<
            Flit.Tramites.Application.BulkTramites.IBulkTramitesXlsxTemplate,
            Flit.Infrastructure.Documents.BulkTramites.BulkTramitesXlsxTemplate>();
        // HU #12522 — persistencia del lote de carga masiva y su parser XLSX.
        services.AddScoped<
            Flit.Tramites.Domain.Repositories.IBulkTramitesBatchRepository,
            Flit.Infrastructure.Persistence.Repositories.BulkTramitesBatchRepository>();
        // HU #14910 — persistencia del cambio masivo asignado → entregado.
        services.AddScoped<
            Flit.Tramites.Domain.Repositories.IEnvioOtMasivoRepository,
            Flit.Infrastructure.Persistence.Repositories.EnvioOtMasivoRepository>();
        services.AddScoped<
            Flit.Tramites.Application.BulkTramites.IBulkTramitesXlsxParser,
            Flit.Infrastructure.Documents.BulkTramites.BulkTramitesXlsxParser>();
        // HU #10878 (Feature #10862, CF-04) — caché cross-trámite de consultas externas (ADR-0030)
        // + gate de consentimiento Habeas Data para el reúso de datos de persona (ADR-0031).
        services.AddScoped<Flit.Tramites.Domain.Repositories.IExternalQueryCacheRepository, ExternalQueryCacheRepository>();
        services.AddScoped<Flit.Tramites.Domain.Repositories.IPersonDataConsentRepository, PersonDataConsentRepository>();
        // HU #11302 (Feature #11301, ADR-0041) — almacén propio de certificaciones externas
        // (SOAT, RTM y registro mercantil) en modelo canónico, con payload crudo para reprocesar.
        services.AddScoped<Flit.Tramites.Application.UseCases.Certifications.ICertificationRepository,
            CertificationRepository>();
        // Feature #12276 — Confirmación RUNT: configuración global (HU #12277) y su auditoría sobre el
        // rastro administrativo unificado (IAdminAuditWriter), sin tabla de auditoría nueva.
        services.AddScoped<Flit.Tramites.Application.UseCases.RuntConfirmation.IRuntConfirmationSettingsRepository,
            RuntConfirmation.RuntConfirmationSettingsRepository>();
        services.AddScoped<Flit.Tramites.Application.UseCases.RuntConfirmation.IRuntConfirmationAuditWriter,
            RuntConfirmation.RuntConfirmationAuditWriter>();
        // Epic #12543 — aceptación de T&C antes de crear trámite: fila de evidencia (hard-fail) +
        // reflejo en el rastro administrativo unificado. La URL del documento sale de ProcedureTerms:Url.
        services.AddSingleton(new Flit.Tramites.Application.UseCases.TermsAcceptance.ProcedureTermsOptions
        {
            Url = string.IsNullOrWhiteSpace(configuration["ProcedureTerms:Url"])
                ? Flit.Tramites.Application.UseCases.TermsAcceptance.ProcedureTermsOptions.DefaultUrl
                : configuration["ProcedureTerms:Url"]!.Trim(),
        });
        services.AddScoped<Flit.Tramites.Application.UseCases.TermsAcceptance.IProcedureTermsAcceptanceRepository,
            TermsAcceptance.ProcedureTermsAcceptanceRepository>();
        services.AddScoped<Flit.Tramites.Application.UseCases.TermsAcceptance.IProcedureTermsAcceptanceAuditWriter,
            TermsAcceptance.ProcedureTermsAcceptanceAuditWriter>();
        // HU #12309 — almacén con scope propio por operación (la corrida graba en paralelo), consumidor
        // propio del RUNT según providerKey (sin pasar por la cadena de proveedores del wizard) y el
        // programador diario. Registrado siempre; el gate es la fila de configuración en BD.
        services.AddSingleton<Flit.Tramites.Application.UseCases.RuntConfirmation.IRuntConfirmationStore,
            RuntConfirmation.RuntConfirmationStore>();
        services.AddSingleton(new Flit.Tramites.Application.UseCases.RuntConfirmation.RuntConfirmationRunnerOptions
        {
            MaxConcurrency = int.TryParse(configuration["RuntConfirmation:MaxConcurrency"], out var rcMax) && rcMax > 0 ? rcMax : 4,
            StaleRunAfterHours = int.TryParse(configuration["RuntConfirmation:StaleRunAfterHours"], out var rcStale) && rcStale > 0 ? rcStale : 6,
            MaxCandidatesPerRun = int.TryParse(configuration["RuntConfirmation:MaxCandidatesPerRun"], out var rcCap) && rcCap > 0 ? rcCap : 5000,
        });
        services.AddHostedService<RuntConfirmation.RuntConfirmationSchedulerProcessor>();
        // HU #14790 (Feature #14787) — avisos diarios de vencimiento de la identidad del mandatario (hora y bandera por ambiente).
        services.Configure<MandatarioIdentidadAvisos.MandatarioIdentidadAvisosOptions>(
            configuration.GetSection(MandatarioIdentidadAvisos.MandatarioIdentidadAvisosOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<MandatarioIdentidadAvisos.IMandatarioIdentidadAvisoStore, MandatarioIdentidadAvisos.MandatarioIdentidadAvisoStore>();
        services.AddScoped<MandatarioIdentidadAvisos.MandatarioIdentidadAvisosRunner>();
        services.AddHostedService<MandatarioIdentidadAvisos.MandatarioIdentidadAvisosProcessor>();
        // Épica #14777 — solicitud de ayuda del cliente en la captura manual de identidad: registro (petición pública) y despacho en
        // segundo plano (correo a soporte + ticket en el proyecto de soporte; reutiliza el PAT y la organización de DR. FLIT).
        services.Configure<IdentityHelp.IdentityHelpOptions>(configuration.GetSection(IdentityHelp.IdentityHelpOptions.SectionName));
        // Épica #14777 — remitente configurable de los 3 correos FLIT de identidad (vacío = remitente del canal; sin valor por defecto, H-2).
        services.Configure<Notifications.Identity.IdentitySenderOptions>(
            configuration.GetSection(Notifications.Identity.IdentitySenderOptions.SectionName));
        services.AddScoped<Flit.Tramites.Domain.Repositories.IIdentityHelpRequestStore, IdentityHelp.IdentityHelpRequestStore>();
        services.AddScoped<IdentityHelp.IIdentityHelpDispatchStore, IdentityHelp.IdentityHelpDispatchStore>();
        services.AddScoped<IdentityHelp.IdentityHelpDispatcher>();
        services.AddHostedService<IdentityHelp.IdentityHelpDispatchProcessor>();
        // Épica #14775 (HU 2.2, ADR-0091) — worker de despacho de correos del muro de mensajes por trámite (OT ↔ SuperAdmin).
        services.Configure<ProcedureMessages.ProcedureMessageEmailOptions>(
            configuration.GetSection(ProcedureMessages.ProcedureMessageEmailOptions.SectionName));
        services.AddScoped<ProcedureMessages.ProcedureMessageEmailDispatcher>();
        services.AddHostedService<ProcedureMessages.ProcedureMessageEmailDispatchProcessor>();
        // HU #15075/#15080 (F#15070/F#15071) — lado destinatario y correos del despacho por hilo (gestor ↔ organismo/plataforma).
        services.AddScoped<ProcedureMessages.ITenantContactEmailReader, ProcedureMessages.TenantProfileContactEmailReader>();
        services.AddScoped<Flit.Tramites.Domain.ProcedureMessages.IProcedureMessageRecipientResolver,
            ProcedureMessages.ProcedureMessageRecipientResolver>();
        // HU #12310 — lecturas del Historial (cross-tenant, pantalla de plataforma).
        services.AddScoped<Flit.Tramites.Application.UseCases.RuntConfirmation.IRuntConfirmationHistoryReader,
            RuntConfirmation.RuntConfirmationHistoryReader>();
        // HU #10865 — entidad persona/sujeto a nivel tenant (Feature #10864, CF-00, ADR-0030).
        services.AddScoped<Flit.Tramites.Domain.Repositories.IPersonRepository, PersonRepository>();
        // HU #10520 — catálogo de tipos de documento para validación de carga por tipo (MIME/tamaño).
        services.AddScoped<Flit.Tramites.Domain.Tramites.Catalog.IDocumentTypeCatalog, DocumentTypeCatalog>();
        // Catálogo RUNT de colores de vehículo (transformaciones FUR) — búsqueda paginada.
        services.AddScoped<Flit.Tramites.Domain.Tramites.Catalog.IVehicleColorCatalog, DbVehicleColorCatalog>();
        services.AddScoped<Flit.Tramites.Domain.Tramites.Catalog.IVehicleBodyworkCatalog, DbVehicleBodyworkCatalog>();
        // Catálogo global de tipos de servicio del vehículo (sección 18 del FUR, ADR-0019) — cerrado, 6 valores.
        services.AddScoped<Flit.Tramites.Domain.Tramites.Catalog.IVehicleServiceTypeCatalog, DbVehicleServiceTypeCatalog>();
        // HU #10522 (RF17/RF22) — puente de la matriz documental resuelta del gestor hacia el checklist (matriz viva).
        services.AddScoped<Flit.Tramites.Domain.Repositories.IResolvedChecklistMatrixProvider, Services.ResolvedChecklistMatrixProvider>();
        // HU #11184 — orden del expediente configurado por el OT (admin.ot_document_precedence).
        // Vacío = el OT no configuró nada ⇒ el consolidado conserva el orden por modalidad.
        services.AddScoped<Flit.Tramites.Domain.Repositories.IOtConfiguredDocumentOrderProvider, Services.OtConfiguredDocumentOrderProvider>();
        // CF-06 (HU #10881) — override OT del documento de prenda (independiente del semáforo de gravámenes),
        // SNAPSHOT: solo overrides activos antes de crear el trámite.
        services.AddScoped<Flit.Tramites.Domain.Repositories.IPrendaDocumentRequirementPolicy, Services.PrendaDocumentRequirementPolicy>();
        // HU #10522 (RF40) — política de validación por IA de improntas (por defecto: advertir).
        services.Configure<Flit.Tramites.Application.UseCases.ProcedureInstances.ImprontaValidationPolicyOptions>(
            configuration.GetSection(
                Flit.Tramites.Application.UseCases.ProcedureInstances.ImprontaValidationPolicyOptions.SectionName));
        // Se expone el POCO resuelto para que Application (IdentityValidationResultApplier) lo consuma
        // sin depender de Microsoft.Extensions.Options.
        services.AddSingleton(sp =>
            sp.GetRequiredService<IOptions<Flit.Tramites.Application.UseCases.ProcedureInstances.ImprontaValidationPolicyOptions>>().Value);

        // HU #10970 — modo por ambiente de CF-01 (duplicidad) y CF-03 (precondición registral):
        // block (default fail-safe) / warn / off. Se configura por el .env de cada VPS
        // (TramiteValidations__<Validación>__Mode) porque DEV, QA y PDN corren TODOS con
        // ASPNETCORE_ENVIRONMENT=Development y appsettings.{Environment}.json no los distingue.
        services.AddTramiteValidationPolicy(configuration);

        // ── Dashboard analítico (Feature #10139, HU #10243/#10245) ───────────
        services.AddScoped<IAnalyticsReadRepository, AnalyticsReadRepository>();
        services.AddScoped<IGestorDashboardReadRepository, GestorDashboardReadRepository>(); // Inicio del Gestor (rediseño de los 3 dashboards)
        // HU #13076 (Épica #12737) — lectura entre compañías del feed de sincronización externa (ámbito exclusivo).
        services.AddScoped<Flit.Tramites.Domain.ExternalSync.IProcedureSyncReadRepository, ProcedureSyncReadRepository>();
        // HU #13263 (Épica #12741) — escritura del envío de adjuntos del cliente externo (fila del trámite bloqueada).
        services.AddScoped<Flit.Tramites.Domain.ExternalSync.IExternalAttachmentRepository, ExternalAttachmentRepository>();
        services.AddScoped<INetworkAnalyticsReadRepository, AnalyticsNetworkReadRepository>(); // HU #12359 - estadisticas de red
        services.AddScoped<IAnalyticsMetricsReadRepository, AnalyticsMetricsReadRepository>(); // Reportes2 HU-B
        services.AddScoped<Flit.Analytics.Application.Queries.SuperAdminDashboard.ISuperAdminDashboardReadRepository, SuperAdminDashboardReadRepository>(); // Inicio del SuperAdmin (entre tenants)
        services.AddScoped<Flit.Analytics.Application.Abstractions.IDetailedReportReadRepository, DetailedReportReadRepository>(); // Feature #10813
        services.AddScoped<Flit.Analytics.Application.Queries.IDetailedReportExcelExporter, Documents.DetailedReportExcelExporter>(); // Feature #10813 HU #10816
        services.AddScoped<Flit.Analytics.Application.Abstractions.INetworkDetailedReportReadRepository, DetailedReportNetworkReadRepository>(); // HU #12360 - reporte de red
        services.AddScoped<Flit.Analytics.Application.CompanyQueries.ICompanyQueryRepository, CompanyQueryRepository>();
        services.AddScoped<Flit.Analytics.Application.CompanyQueries.ISuperAdminSavedQueryRepository, SuperAdminSavedQueryRepository>();
        services.AddScoped<Flit.Analytics.Application.IctQueries.IIctQueryRepository, IctQueryRepository>();
        services.AddScoped<IProcedureExcelExporter, Documents.ProcedureExcelExporter>();
        services.AddSingleton<IExecutiveSummaryPdfGenerator, Documents.ExecutiveSummaryPdfGenerator>();
        services.AddSingleton<Documents.Tracking.ITrackingPdfGenerator, Documents.Tracking.TrackingPdfGenerator>(); // Épica #14781
        services.AddSingleton<Documents.Tracking.ITrackingDocumentoPdfGenerator, Documents.Tracking.TrackingDocumentoPdfGenerator>(); // Feature B
        services.AddScoped<Analytics.Scheduling.UsageReportDocumentBuilder>(); // Reportes2 HU-D
        services.AddScoped<Analytics.Scheduling.OtReportDocumentBuilder>(); // Reportes2 HU-D
        services.AddScoped<Analytics.Scheduling.OtOwnReportDocumentBuilder>(); // Reportes2 HU-D, alcance OT
        services.AddScoped<Analytics.Scheduling.OtQueryReportDocumentBuilder>(); // Reportes2 HU-D, alcance OT
        services.AddScoped<Analytics.Scheduling.CompanyQueryReportDocumentBuilder>(); // Reportes2 HU-D 2da ola
        services.AddScoped<Analytics.Scheduling.IctOwnReportDocumentBuilder>(); // Reportes2 HU-D, alcance ICT
        services.AddScoped<Analytics.Scheduling.IctQueryReportDocumentBuilder>(); // Reportes2 HU-D, consulta alcance ICT

        // Reportes2 HU-D — informes programados + alertas por umbral (scheduler y repos).
        services.AddScoped<Flit.Analytics.Application.Scheduling.IReportScheduleRepository, ReportScheduleRepository>(); // Reportes2 HU-D
        services.AddScoped<Flit.Analytics.Application.Scheduling.IAlertRuleRepository, AlertRuleRepository>(); // Reportes2 HU-D
        services.AddScoped<Flit.Analytics.Application.Scheduling.IAlertMetricsReadRepository, Analytics.Scheduling.AlertMetricsReadRepository>(); // Reportes2 HU-D
        services.AddHostedService<Analytics.Scheduling.AnalyticsSchedulerProcessor>(); // Reportes2 HU-D

        services.Configure<Telemetry.AnalyticsTelemetryOptions>(configuration.GetSection(Telemetry.AnalyticsTelemetryOptions.SectionName)); // Reportes2 HU-A
        services.AddSingleton<Telemetry.ChannelUsageEventQueue>(); // Reportes2 HU-A
        services.AddSingleton<Telemetry.IUsageEventQueue>(sp => sp.GetRequiredService<Telemetry.ChannelUsageEventQueue>()); // Reportes2 HU-A
        services.AddHostedService<Telemetry.UsageEventWriterProcessor>(); // Reportes2 HU-A
        services.AddScoped<IUsageMetricsReadRepository, UsageMetricsReadRepository>(); // Reportes2 HU-A

        AddAttachmentStorage(services, configuration);

        // HU #10256 — FUR por overlay PdfSharpCore sobre plantillas blank.
        services.AddSingleton<IFurDocumentGenerator, FurOverlayDocumentGenerator>();
        // HU #10919 (Feature #10918) — plantilla de FUR según la clasificación del vehículo (catálogo
        // tramites.vehicle_classification_fur). Singleton: cachea el catálogo una sola vez.
        services.AddSingleton<IFurTemplateResolver, Documents.Fur.VehicleClassificationFurResolver>();
        // HU9 (Caso C 2026-11-09) — grupo de placa del preview del paso 1, misma regla que la bandeja OT (HU8).
        services.AddSingleton<Flit.Tramites.Application.UseCases.ProcedureInstances.IVehiclePlateGroupResolver, OtClientProcedures.VehiclePlateGroupResolver>();
        services.AddSingleton<IExpedienteConsolidadoMerger, PdfExpedienteConsolidadoMerger>();
        services.AddSingleton<IImprontaManualStamper, Documents.Improntas.ImprontaManualStamper>();
        services.AddSingleton<Flit.Tramites.Application.Documents.IImprontaManualSignatureVerifier,
            Documents.Improntas.ImprontaManualSignatureVerifier>();
        // HU #10458 — certificado de identidad en PDF real (QuestPDF). Reemplaza el mock text/plain
        // para que pase IsMergeableMime y se fusione en el Expediente Consolidado.
        services.AddSingleton<IIdentityCertificateGenerator, Documents.IdentityCertificatePdfGenerator>();
        // HU #14301 — carta de identidad de FLIT (validación manual aprobada) en PDF con la marca FLIT.
        services.AddSingleton<Flit.Tramites.Application.Identity.IIdentityLetterPdfGenerator, Documents.IdentityLetterPdfGenerator>();
        services.AddSingleton<IRuesCertificateGenerator, Documents.RuesCertificatePdfGenerator>();
        // HU #10926 (ADR-0033) — resolutor de escrituras vigentes por actor NIT para adjuntarlas al
        // consolidado. Scoped: depende de los readers de escrituras/directorio (DbContext) + storage.
        services.AddScoped<Flit.Tramites.Application.Documents.IProcedureDeedResolver, Documents.ProcedureDeedResolver>();
        // HU #11316 (Feature #11309, ADR-0042) — ÚNICO punto de sustitución por documento personalizado
        // de compañía. Lista de tipos habilitados VACÍA hasta las HUs #11317/#11318 (ver la clase).
        services.AddScoped<Flit.Tramites.Application.Documents.IPersonalizedDocumentResolver, Documents.PersonalizedDocumentResolver>();
        // HU #10762 — certificado RNMC suelto (PDF real) con el resultado de medidas correctivas por parte.
        services.AddSingleton<IRnmcCertificateGenerator, Documents.RnmcCertificatePdfGenerator>();
        // ADR-0036 (HU #10914) — Solicitud de trámite de forma virtual (PDF real, siempre).
        services.AddSingleton<ISolicitudVirtualGenerator, Documents.SolicitudVirtualPdfGenerator>();
        // ADR-0036 (HU #10915) — Contrato Privado de Mandato (PDF real, condicional por OT/persona).
        services.AddSingleton<IMandatoGenerator, Documents.MandatoPdfGenerator>();
        // HU #10856 — certificados de vigencia SOAT/RTM (PDF real con membrete FLIT) desde el RUNT.
        services.AddSingleton<ISoatRtmCertificateGenerator, Documents.SoatRtmCertificatePdfGenerator>();

        AddConsultationProviders(services);
        AddIdentityValidation(services, configuration);
        AddOcr(services, configuration);
        AddDrFlit(services, configuration, environment);
        AddQuipux(services);

        // ── Seguridad / login (HU #10168, #10169) — Epic #13217 (HU #13232): lo que comparte con core-identity vive en
        // Flit.Identity.Infrastructure (IdentityInfrastructureExtensions); aquí quedan los CRUD de seguridad de core-api.
        services.AddIdentityLoginServices(configuration, environment);

        // HU #13087 — pase de los clientes de integración externos (llave, emisor y audiencia propios). Solo core-api.
        services.AddExternalClientAuth(configuration);

        // HU #10161 — CRUD módulos dinámicos Super Admin
        services.AddScoped<ISecurityModuleRepository, SecurityModuleRepository>();
        // HU #10162 — CRUD permisos granulares Super Admin
        services.AddScoped<IPermissionRepository, PermissionRepository>();
        // HU #10163 — CRUD roles y asociación de permisos Super Admin
        services.AddScoped<IRoleRepository, RoleRepository>();
        // HU #10621 — Editar nombre/correo de un usuario; HU #10619 — repositorio compartido de
        // suspensión/desactivación/reactivación de usuarios (mismo repositorio, IUserManagementRepository).
        services.AddScoped<IUserManagementRepository, UserManagementRepository>();
        // Preferencias de UI por usuario (base compartida: elegir columnas visibles en tablas).
        services.AddScoped<IUserUiPreferenceRepository, UserUiPreferenceRepository>();
        services.AddScoped<IUserPermissionOverrideRepository, UserPermissionOverrideRepository>(); // HU #13642
        services.AddScoped<IOverrideTargetDirectory, OverrideTargetDirectory>(); // HU #13645
        services.AddScoped<IRoleChangeOverridesPurger, RoleChangeOverridesPurger>(); // HU #13646
        services.AddScoped<Flit.Modules.Security.Domain.Sessions.IEffectivePermissionsReader, SessionCutoffRepository>(); // HU #14827
        services.AddScoped<Flit.Modules.Security.Domain.Sessions.IUserSessionCutoff, SessionCutoffRepository>();
        services.AddScoped<IPermissionAuditReader, PermissionAuditReader>(); // HU #13647

        // Feature #14420 / ADR-0077 — invitación masiva por Excel: topes (BulkInvitations:*), lectura del destino y
        // roles visibles, y plantilla/parser XLSX. La política y el servicio viven en AddSecurityApplication().
        services.AddSingleton(
            configuration.GetSection(BulkInvitationOptions.SectionName).Get<BulkInvitationOptions>()
            ?? new BulkInvitationOptions());
        services.AddScoped<IInvitationTargetDirectory, InvitationTargetDirectory>(); // HU #14421
        services.AddScoped<IBulkInvitationXlsxTemplate, Documents.BulkInvitations.BulkInvitationXlsxTemplate>(); // HU #14422
        services.AddScoped<IBulkInvitationXlsxParser, Documents.BulkInvitations.BulkInvitationXlsxParser>(); // HU #14422

        services.AddSecurityApplication();

        // Épica #13216 — HU13389: acceso del OT + scope del tenant cliente + precedencia de la matriz del
        // consolidado maestro, compartido por AdminOtEndpoints y el lote de la bandeja OT.
        services.AddScoped<OtClientProcedures.IOtClientProcedureConsolidadoContext,
            OtClientProcedures.OtClientProcedureConsolidadoContext>();
        // HU #14547 — misma matriz para el maestro que rearma «Regenerar mandato y consolidado» (admin).
        services.AddScoped<Flit.Tramites.Application.UseCases.ProcedureInstances.IConsolidadoMaestroPrecedenciaProvider,
            OtClientProcedures.ConsolidadoMaestroPrecedenciaProvider>();

        // Épica #13216 — HU13390: selección del lote desde la bandeja del OT (origen ot_bandeja), con el
        // universo, los filtros y el orden de la bandeja (lo elige LoteSeleccionResolverPorOrigen).
        services.AddScoped<Flit.Tramites.Application.UseCases.ConsolidadoLotes.ILoteSeleccionResolver,
            ConsolidadoLotes.Ot.OtBandejaSeleccionResolver>();

        // Épica #14676 (HU #14994) — lectura lean del estado de los trámites de la carga masiva de documentos.
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosEstadoReader,
            CargaDocumentos.CargaDocumentosEstadoReader>();
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosFaltantesReader,
            CargaDocumentos.CargaDocumentosFaltantesReader>();
        // Épica #14676 (HU #14997) — lote de carga masiva: persistencia, lectura de trámites y temporales cifrados.
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosLoteRepository,
            Persistence.Repositories.CargaDocumentosLoteRepository>();
        // HU #15001 — puerto del worker de análisis (mismo repositorio) y su BackgroundService.
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosProcesoRepository,
            Persistence.Repositories.CargaDocumentosLoteRepository>();
        services.AddHostedService<CargaDocumentosProcessor>();
        // HU #15003 — lectura y decisiones de la revisión del lote (mismo repositorio).
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosRevisionRepository,
            Persistence.Repositories.CargaDocumentosLoteRepository>();
        // Ruta «ver archivo» de la revisión (mismo repositorio).
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosArchivoLector,
            Persistence.Repositories.CargaDocumentosLoteRepository>();
        // Ruta «ver archivo»: tope de aperturas simultáneas (por proceso y por persona) y barrido de temporales en claro al arrancar.
        services.AddSingleton<Flit.Tramites.Application.UseCases.CargaDocumentos.Revision.IAperturasArchivoGate>(_ =>
            new Flit.Tramites.Application.UseCases.CargaDocumentos.Revision.AperturasArchivoGate(
                configuration.GetValue("CargaDocumentos:Aperturas:MaxGlobal", 4),
                configuration.GetValue("CargaDocumentos:Aperturas:MaxPorUsuario", 2)));
        services.AddHostedService<CargaDocumentosVerTemporalesLimpieza>();

        // HU #15004 — confirmación del lote: cola de adjuntado del worker y revalidación del acceso del dueño.
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosConfirmacionRepository,
            Persistence.Repositories.CargaDocumentosLoteRepository>();
        // HU #15004 (AC «Fallo parcial») — reintento manual de los archivos con fallo técnico.
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosReintentoRepository,
            Persistence.Repositories.CargaDocumentosLoteRepository>();
        services.AddScoped<Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion.ICargaDocumentosAccesoDueno,
            CargaDocumentos.CargaDocumentosAccesoDueno>();
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosTramiteReader,
            CargaDocumentos.CargaDocumentosTramiteReader>();
        services.AddScoped<Flit.Tramites.Application.Storage.ICargaDocumentosTemporales,
            CargaDocumentos.CargaDocumentosTemporales>();
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaDocumentosReferenciaReader,
            CargaDocumentos.CargaDocumentosReferenciaReader>();
        // HU #15066 — lote de licencias del OT: lectura cruzada de estado y licencia vigente, y el puerto hacia Quipux y la LT individual.
        services.AddScoped<Flit.Tramites.Domain.Repositories.ICargaLicenciasOtLector,
            CargaDocumentos.CargaLicenciasOtLector>();
        services.AddScoped<Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt.ICargaLicenciasOtPuerto,
            CargaDocumentos.CargaLicenciasOtPuerto>();

        // Épica #13216 — HU13373: persistencia de la creación del lote (lote + ítems + auditoría en una transacción)
        // y de su purga (borrado criptográfico), reutilizada por #13379.
        services.AddScoped<IConsolidadoLoteRepository, ConsolidadoLoteRepository>();
        // Épica #13216 — HU13420: lectura y edición de los parámetros del motor por el Super Admin (row_version).
        services.AddScoped<IConsolidadoExportSettingsRepository, ConsolidadoExportSettingsRepository>();
        // Épica #13216 — HU13375: revalidación de acceso por ítem (caché 60 s por lote) y cierre del ítem.
        services.AddScoped<IConsolidadoLoteAccessChecker, Security.ConsolidadoLoteAccessChecker>();
        services.AddScoped<IConsolidadoLoteItemProceso, Persistence.Repositories.ConsolidadoLoteItemProceso>();
        // Épica #13216 — HU13392: procesamiento por ítem del lote de maestros de la bandeja OT (origen ot_bandeja): acceso de
        // la bandeja + transacción del tenant cliente + matriz del OT + guard de Quipux, sobre el entregador común.
        services.AddScoped<Flit.Tramites.Application.UseCases.ConsolidadoLotes.ILoteItemOrigen,
            ConsolidadoLotes.Ot.OtConsolidadoLoteEntregador>();
        // Épica #13216 — HU13378: carril de empaquetado (reclamo de partes, cierre condicionado, terminal + lote_finalizado).
        // Temporales en {TMPDIR}/flit-consolidado-lotes salvo ConsolidadoLotes:DirectorioTemporal (volumen dedicado ≥ 2 × M).
        services.AddScoped<IConsolidadoLoteEmpaquetado, Persistence.Repositories.ConsolidadoLoteEmpaquetado>();
        // Épica #13216 — HU13379: lectura del lote para su dueño (sub), vencidos para la purga y auditoría parte_descargada.
        services.AddScoped<IConsolidadoLoteLectura, Persistence.Repositories.ConsolidadoLoteLectura>();
        services.AddSingleton(_ =>
            configuration["ConsolidadoLotes:DirectorioTemporal"] is { Length: > 0 } dir
                ? new ConsolidadoLoteTemporales(dir)
                : ConsolidadoLoteTemporales.Predeterminado());

        // === FLIT Suite: infraestructura ===
        // Una línea por frente que llama a Add<Modulo>Infrastructure(), definido en un archivo
        // propio (regla R5 de docs/suite/reglas-trabajo-paralelo.md).
        services.AddPlatformInfrastructure(); // Frente B · HU #12958
        // === FLIT Suite: fin infraestructura ===

        return services;
    }

    private static void AddAttachmentStorage(IServiceCollection services, IConfiguration configuration)
    {
        // Adjuntos en el file-manager de la empresa (S3 vía presigned URLs). Sin disco, sin
        // credenciales AWS en flit. Config primero (appsettings/`FileManager__*`), fallback a
        // env crudas FILE_MANAGER_* (mismo patrón que Verifik/Kyverum).
        services.Configure<FileManagerOptions>(o => FileManagerDownloader.Configure(o, configuration));

        // Typed HttpClient (compatible con PublishAot, como Verifik/Kyverum). El BaseAddress apunta
        // al file-manager; las subidas/descargas a S3 usan la presigned URL absoluta (lo ignora).
        services.AddHttpClient<IAttachmentStorage, FileManagerAttachmentStorage>((sp, c) =>
            FileManagerDownloader.ConfigureClient(
                c, sp.GetRequiredService<IOptions<FileManagerOptions>>().Value, "el almacenamiento de adjuntos"));
        // Épica #13216 — HU13372: partes cifradas del lote; sin timeout global (lo aplica el adaptador por llamada).
        services.AddHttpClient<IConsolidadoLoteParteStorage, ConsolidadoLoteParteStorage>((sp, c) =>
        {
            FileManagerDownloader.ConfigureClient(
                c, sp.GetRequiredService<IOptions<FileManagerOptions>>().Value, "las partes del lote de consolidados");
            c.Timeout = Timeout.InfiniteTimeSpan;
        });
    }

    private static void AddConsultationProviders(IServiceCollection services)
    {
        // HU #13348 (Epic #13316): los proveedores, sus secretos y los avalúos viven en core-consultas (Flit.Api registra
        // los clientes remotos). Aquí queda solo el puente tenant → override de cadena/timeout (HU #10478, Fase 5),
        // que también leen las políticas de Trámites. Lee admin.tenant_operational_policies vía ITenantSettingsRepository.
        services.AddScoped<IConsultationTenantOverrideProvider, TenantConsultationOverrideProvider>();
    }

    private static void AddIdentityValidation(IServiceCollection services, IConfiguration configuration)
    {
        // HU #10233 — Kyverum Verify. Env var CRUDA primero (override de deploy 12-factor),
        // fallback a configuration (appsettings/user-secrets/`Kyverum__*`). Es OBLIGATORIO este
        // orden: appsettings.json base define valores no-nulos (Provider="mock", ApiKey="") que,
        // con la precedencia inversa, "taparían" las env vars del contenedor y nunca se leerían.
        // Un env var vacío/whitespace se trata como ausente → cae al fallback de config.
        // La API key y el secreto del webhook NUNCA se loguean.
        string? Cfg(string key, string env)
        {
            var fromEnv = Environment.GetEnvironmentVariable(env);
            return !string.IsNullOrWhiteSpace(fromEnv) ? fromEnv : configuration[key];
        }

        // Feature flag de proveedor (AC4): mock por defecto ⇒ no rompe la regresión Slice 6.
        var biometrics = new BiometricsProviderOptions
        {
            Provider = Cfg("Biometrics:Provider", "BIOMETRICS_PROVIDER") ?? Flit.Tramites.Domain.Entities.BiometricProviders.Mock,
        };
        services.AddSingleton(biometrics);

        // HU #13348: los clientes de Kyverum Verify viven en core-consultas (Flit.Api registra los remotos).
        services.AddSingleton<IIdentitySignatureExtractor, Documents.IdentitySignatureExtractor>();
        services.AddScoped<IIdentitySignatureArtifactStorage, Storage.IdentitySignatureArtifactStorage>();

        // Cifrado del secreto del webhook (AC2/seguridad): Data Protection API.
        // El keyring se persiste en Postgres (tabla data_protection_keys vía FlitDbContext) y se
        // fija un ApplicationName estable: así todas las réplicas comparten las mismas llaves y
        // sobreviven a reinicios. Sin esto, las llaves quedan en el filesystem efímero de cada pod
        // y el secreto HMAC del webhook de Kyverum no se puede descifrar tras un restart/otra réplica.
        // Epic #13217 (HU #13232): mismo nombre de aplicación y misma tabla que core-identity.
        services.AddFlitDataProtection<FlitDbContext>();
        services.AddSingleton<IWebhookSecretProtector, DataProtectionWebhookSecretProtector>();
        services.AddSingleton<IConsolidadoLoteCipher, ConsolidadoLoteCipher>(); // Épica #13216 — HU13372
        services.AddSingleton<Flit.Tramites.Application.UseCases.ProcedureInstances.IVisorDocumentoTicketProtector,
            Flit.Infrastructure.Security.DataProtectionVisorDocumentoTicketProtector>(); // Bug #14912
        // Bitácora ÚNICA del ciclo de identidad (envío/webhook/descifrado/errores). Escribe en su propio
        // scope, así queda registrada aunque el webhook termine en 500/401.
        services.AddScoped<IIdentityValidationAuditLog, IdentityValidationAuditLog>();

        // Publisher de eventos (AC6): in-process por defecto. HU #13350: con el bus de Trámites encendido
        // (Tramites:Bus:Habilitado) los eventos salen además a flit.tramites por la outbox del SDK.
        var messaging = Cfg("Messaging:IdentityValidation", "MESSAGING_IDENTITY_VALIDATION") ?? "inprocess";
        var bus = services.AddTramitesBus(configuration, messaging);
        if (bus.Habilitado)
            services.AddScoped<IIdentityValidationEventPublisher, RabbitMqIdentityValidationEventPublisher>();
        else
            services.AddScoped<IIdentityValidationEventPublisher, InProcessIdentityValidationEventDispatcher>();

        // HU #10349 (AC4/AC6) — worker que consume los eventos 'completed' pendientes de la outbox y
        // encadena el auto-flujo (firma/FUR) de los borradores finalizados. Único para ambos modos:
        // in-process (default) y el publicador a RabbitMQ dejan el evento en la outbox; este servicio lo procesa.
        services.AddHostedService<IdentityValidationOutboxProcessor>();

        // Cola de ENVÍO de validaciones de identidad (provider-agnostic): proveedores registrados +
        // resolver por nombre + worker que reintenta el envío de las validaciones en 'pendiente_envio'.
        // Añadir un proveedor = registrar su IIdentityValidationProvider aquí; el worker no cambia.
        services.AddScoped<IIdentityValidationProvider, KyverumIdentityValidationProvider>();
        services.AddScoped<IIdentityValidationProviderResolver, IdentityValidationProviderResolver>();
        services.AddHostedService<IdentityValidationSendRetryProcessor>();
        // Red de seguridad: reconcilia por consulta las validaciones en_proceso colgadas (webhook perdido).
        services.AddHostedService<IdentityValidationReconcileProcessor>();

        // HU-3 (N03): puerto de publicación del lifecycle de estados. Encola en
        // procedure_state_change_outbox (misma unidad de trabajo del lifecycle service); el worker
        // despacha las filas pendientes hacia IProcedureStateChangeNotifier (webhooks OT) tras el commit.
        services.AddScoped<ITramiteTransitionPublisher, ProcedureStateChangeOutboxPublisher>();
        services.AddHostedService<ProcedureStateChangeOutboxProcessor>();
        // HU #11467 — worker de la cola de avisos de correo al cambio de estado (ADR-0045).
        services.AddHostedService<ProcedureStateChangeEmailDispatchProcessor>();
        // Bug #11613 — traza persistida de los fallos de regeneración documental (aprobar / asignar
        // placa). Escribe con SQL parametrizado, sin pasar por el change tracker del intento fallido.
        services.AddScoped<Flit.Tramites.Application.UseCases.ProcedureInstances.IRegeneracionDocumentalTrazaWriter,
            RegeneracionDocumentalTrazaWriter>();
        // Bug #11612 — compañía radicadora de la portada del consolidado: razón social del tenant
        // dueño del trámite (identity.tenants.legal_name), resuelta siempre por id.
        services.AddScoped<Flit.Tramites.Domain.Integration.ICompaniaRadicadoraDirectory,
            CompaniaRadicadoraDirectory>();
        // HU #11485 (Feature #11482, ADR-0046) — sink post-asignación de placa (Flujo B).
        services.AddScoped<Flit.Tramites.Application.Notifications.IPlateAssignmentEmailEnqueuer,
            PlateAssignmentEmailEnqueuer>();
        // Proyección del modelo y marca FLIT/Renting por canal del tenant (worker plate-assignment).
        services.AddScoped<Flit.Tramites.Application.Notifications.IPlateAssignmentBrandResolver,
            PlateAssignmentBrandResolver>();
        services.AddScoped<Flit.Tramites.Application.Notifications.IPlateAssignmentEmailModelProjector,
            PlateAssignmentEmailModelProjectorService>();
        // HU #13287 (Feature #13280, Épica #13202) — correo con el enlace de captura de la identidad manual, por el mismo
        // canal de correo (IEmailSender) y el mismo tema de marca que el resto de avisos.
        // Configurador global de rondas de identidad: almacén global (admin.*), alerta por correo y auditoría de cambios.
        services.AddScoped<Flit.Tramites.Application.Identity.Rounds.IIdentityRoundsStore, Flit.Infrastructure.IdentityRounds.IdentityRoundsStore>();
        services.AddScoped<Flit.Tramites.Application.Identity.Rounds.IIdentityRoundsAlertSender, Flit.Infrastructure.IdentityRounds.IdentityRoundsAlertSender>();
        services.AddScoped<Flit.Tramites.Application.Identity.Rounds.IIdentityRoundsConfigAuditor, Flit.Infrastructure.IdentityRounds.IdentityRoundsConfigAuditor>();
        services.AddScoped<Flit.Tramites.Application.Identity.IManualCaptureLinkNotifier,
            Flit.Infrastructure.Notifications.Identity.EmailManualCaptureLinkNotifier>();
        // Bug #14720 — correo de FLIT al titular cuando Kyverum rechaza o la persona reabre el enlace.
        services.AddScoped<Flit.Tramites.Application.Identity.IIdentityActorNotifier,
            Flit.Infrastructure.Notifications.Identity.EmailIdentityActorNotifier>();
        services.AddSingleton<Flit.Tramites.Application.Identity.IManualCaptureTokenProtector,
            Flit.Infrastructure.Notifications.Identity.DataProtectionManualCaptureTokenProtector>();
        services.AddSingleton<Flit.Tramites.Application.Identity.IManualCaptureLinkUrlBuilder,
            Flit.Infrastructure.Notifications.Identity.ManualCaptureLinkUrlBuilder>();
        // HU #11487 — worker de la cola de avisos de correo al asignar placa (ADR-0046).
        services.AddHostedService<PlateAssignmentEmailDispatchProcessor>();
        // HU #12579 (Feature #12565, ADR-0046 Opción B extendido) — worker de la cola de avisos de
        // correo por hito del sub-flujo de revocatoria (solicitada|aprobada|rechazada).
        services.AddHostedService<RevocationRequestEmailDispatchProcessor>();
        // HU #12210 (Feature #12201, I3) — worker de lotes XLSX de generación documental. Reclama
        // lotes queued (y los processing atascados: reaper R5) y delega el recorrido en el runner de
        // Application, que invoca los MISMOS handlers de la generación individual.
        services.AddHostedService<StandaloneDocumentBatchProcessor>();
        // HU #12523 (Feature #12519) — worker de lotes de carga masiva de TRÁMITES. Mismo patrón que
        // el de generación documental, pero recorriendo los casos de uso del wizard (consulta de
        // vehículo, creación y actores) fila a fila y en secuencia.
        services.AddHostedService<BulkTramitesBatchProcessorService>();
        // HU #14910 — worker del cambio masivo asignado → entregado (un lote a la vez, ítems en secuencia).
        services.AddHostedService<EnvioOtMasivoProcessorService>();
        // HU #12795 (Épica #12760, D1) — regeneración ANTICIPADA de consolidados: canal acotado en
        // memoria + worker con debounce y coalescing por (tenant, trámite, documento). Sin scheduler
        // externo (ADR-0024). Cada trabajo corre en su propio scope con el tenant de la solicitud.
        services.Configure<ConsolidadoRegeneracionOptions>(
            configuration.GetSection(ConsolidadoRegeneracionOptions.SectionName));
        services.AddSingleton<ChannelConsolidadoRegeneracionQueue>();
        services.AddSingleton<Flit.Tramites.Application.UseCases.ProcedureInstances.IConsolidadoRegeneracionQueue>(
            sp => sp.GetRequiredService<ChannelConsolidadoRegeneracionQueue>());
        services.AddHostedService<ConsolidadoRegeneracionProcessor>();
        // HU #13625 (Épica #13614) — avisos de sincronización a FLITO: configuración por ambiente (apagada por defecto)
        // y su estado en el log al arrancar. El despachador (HU #13624) solo encola si EsOperable.
        services.Configure<FlitoSignals.FlitoSignalsOptions>(
            configuration.GetSection(FlitoSignals.FlitoSignalsOptions.SectionName));
        services.AddHostedService<FlitoSignals.FlitoSignalsStartupCheck>();
        // HU #13624 — despachador: deja cada aviso maduro como trabajo notificaciones.webhook.send (origen flito) por la
        // outbox del SDK; core-notificaciones hace el POST con reintentos y .dlq.
        services.AddHostedService<FlitoSignals.FlitoSignalDispatcher>();
        // Épica #13216 — HU13376: carril de ítems del lote de descarga masiva de consolidados (reclamo con lease, equidad
        // entre lotes, reanudación). Sus parámetros y su interruptor viven en tramites.consolidado_export_settings: sin
        // fila (base de pruebas recién reseteada) o con is_active = false no reclama nada.
        // HU13378 AC5: limpieza de temporales huérfanos del carril de empaquetado ANTES de arrancar el procesador.
        services.AddHostedService<ConsolidadoLoteTemporalesLimpieza>();
        services.AddHostedService<ConsolidadoLoteProcessor>();
        // HU13379: carril de purga a las 24 h (cada 10 min). Corre aunque el motor esté apagado (is_active = false): la
        // retención de 24 h es una garantía de privacidad (CF-12, Ley 1581), no un trabajo del motor.
        services.AddHostedService<ConsolidadoLotePurgaProcessor>();
        // Épica #14676 (HU #14999): expiración y purga de los temporales de la carga masiva de documentos entre trámites (cada 10 min).
        // Corre aunque el interruptor de OCR esté apagado: la retención es una garantía de privacidad, no un trabajo del motor.
        services.AddHostedService<CargaDocumentosPurgaProcessor>();

        // Plano C (ICT §A.3/§A.9): reflejo de estado hacia core-ict. Añade el sink ICT al notifier
        // COMPUESTO (junto a los webhooks OT) cuando hay Ict:StateCallback:Address; sin endpoint es no-op.
        services.AddIctStateReflection(configuration);
    }

    /// <summary>
    /// Integración Quipux: radicación de trámites en las secretarías de tránsito.
    /// </summary>
    /// <remarks>
    /// <para>A diferencia del resto de integraciones, <b>no recibe <see cref="IConfiguration"/> ni
    /// tiene gate de registro</b>. La configuración de Quipux (credenciales, URLs, cadencia) vive
    /// en <c>admin.quipux_settings</c>, no en appsettings/env vars, por requisito explícito:
    /// rotar una credencial o cambiar el intervalo debe ser un UPDATE, sin desplegar. Por eso todo
    /// se registra siempre y el gate real es <c>settings.Enabled</c>, releído por los workers en
    /// cada ciclo. Sin fila o con <c>enabled = false</c> la integración es inerte.</para>
    /// <para>El corolario es que el patrón de "no registrar el cliente y dejar la dependencia en
    /// null" (el de RUES) aquí no aplica: no se puede decidir en el arranque algo que la BD puede
    /// cambiar en caliente.</para>
    /// <para>Tampoco se usa <c>IsDevelopment()</c> como gate de mock/real: el compose de PDN corre
    /// con <c>ASPNETCORE_ENVIRONMENT=Development</c>.</para>
    /// </remarks>
    private static void AddQuipux(IServiceCollection services)
    {
        // Los handlers del módulo. Se registran aquí —y no en Program.cs— igual que
        // AddSecurityApplication(): quien consume estos handlers son los workers de este mismo
        // ensamblado, así que registrarlos juntos evita que un módulo quede a medio cablear.
        // Sin esta línea todo COMPILA pero los workers revientan en el primer ciclo al resolverlos.
        services.AddQuipuxApplication();

        // Configuración y secretos. El protector cifra password_enc / aws_secret_access_key_enc con
        // Data Protection (keyring ya persistido en Postgres): el claro nunca toca la BD.
        services.AddSingleton<IQuipuxSecretProtector, DataProtectionQuipuxSecretProtector>();
        services.AddScoped<IQuipuxSettingsRepository, QuipuxSettingsRepository>();

        // Estado de la radicación y trazabilidad.
        services.AddScoped<IQuipuxSubmissionRepository, QuipuxSubmissionRepository>();

        // Consola de cola QX (HU #10774): lectura por secretaría destino + acciones manuales. Puerto
        // aparte del de los workers — sin claim/lease, con filtro explícito por transit_office_id.
        services.AddScoped<IQuipuxSubmissionConsoleRepository, DbQuipuxSubmissionConsoleRepository>();

        // LOG QX (HU #10793): lectura de trazabilidad para soporte/admin. Solo consulta (sin claim ni
        // transiciones), cross-tenant por el mismo motivo que la consola de cola.
        services.AddScoped<IQuipuxLogRepository, DbQuipuxLogRepository>();

        // Bandeja del LOG QX (HU #11786): universo por TRÁMITE (no por radicación), con los
        // elegibles sin radicar incluidos. SQL crudo — el predicado depende del jsonb external_refs.
        services.AddScoped<IQuipuxBandejaRepository, DbQuipuxBandejaRepository>();

        // Trazabilidad de una radicación (HU #11787): cabecera + eventos para hitos + log paginado.
        services.AddScoped<IQuipuxTrazabilidadRepository, DbQuipuxTrazabilidadRepository>();
        services.AddSingleton<IQuipuxAuditLog, QuipuxSubmissionAuditLog>();
        services.AddSingleton<IQuipuxJobRunLog, QuipuxJobRunLog>();

        // Adaptadores de los puertos que declara Quipux.Application, para que el módulo no dependa
        // de Tramites.Application ni del DbContext.
        services.AddScoped<IQuipuxConsolidadoMaestroPort, QuipuxConsolidadoMaestroAdapter>();
        // HU #12787 (AC2) — maestro radicado ante Quipux, fijo en el servidor (puerto de Trámites).
        services.AddScoped<Flit.Tramites.Application.UseCases.ProcedureInstances.IMaestroRadicadoLookup,
            MaestroRadicadoLookup>();
        services.AddScoped<IQuipuxOrganismoPort, QuipuxOrganismoAdapter>();
        services.AddScoped<IQuipuxTenantPort, QuipuxTenantAdapter>();

        // Publicación del PDF en el bucket S3 DE QUIPUX. Scoped: resuelve el adjunto vía DbContext.
        services.AddScoped<IQuipuxDocumentUploader, QuipuxS3DocumentUploader>();

        // Cliente HTTP. Sin BaseAddress: las URLs son absolutas y salen de la BD en cada llamada,
        // porque un BaseAddress fijado aquí se congelaría en el arranque y no podría cambiar en
        // caliente. El Timeout sí queda fijado (limitación de HttpClient) con un valor holgado.
        services.AddHttpClient<IQuipuxClient, QuipuxApiClient>(c =>
            c.Timeout = TimeSpan.FromSeconds(120));

        // Los dos workers (el "cron"). ADR-0024 rechaza cron/broker externo: van dentro de core-api
        // con claim FOR UPDATE SKIP LOCKED. Registrados siempre; el gate es la BD.
        services.AddHostedService<QuipuxRegisterProcessor>();
        services.AddHostedService<QuipuxStatusPollProcessor>();
    }

    /// <summary>
    /// Épica #12718 (ADR-0060) — DR. FLIT. El LLM del chat reutiliza el <see cref="AnthropicMessagesClient"/>
    /// y las opciones <c>Anthropic:DrFlit*</c> que registra <see cref="AddOcr"/>. Los casos de soporte (Feature #12915)
    /// leen <c>DrFlit:AzureDevOps</c> y <c>DrFlit:SupportCase:*</c> con fallback a env <c>DR_FLIT_*</c>.
    /// </summary>
    private static void AddDrFlit(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        // HU #13510 — chat vía router multi-proveedor (failover). AnthropicDrFlitChatModel queda disponible
        // como referencia; el puerto IDrFlitChatModel apunta al routed.
        services.AddScoped<AnthropicDrFlitChatModel>();
        services.AddScoped<IDrFlitChatModel, RoutedDrFlitChatModel>();
        services.AddScoped<IDrFlitUsageCounter>(sp => new DrFlitUsageCounterRepository(sp.GetRequiredService<FlitDbContext>()));
        services.AddSingleton<IDrFlitChatSettings, DrFlitChatSettings>();

        // HU #12921 — manual desde Content/dr-flit/ del content root. Singleton: se lee una vez. El
        // entorno llega por parámetro (no se resuelve de DI) porque es el mismo que recibe el resto de
        // la infraestructura y así el grafo valida también fuera del host web.
        services.AddSingleton<IDrFlitManualCatalogProvider>(sp => new DrFlitManualCatalogProvider(
            environment, sp.GetRequiredService<ILogger<DrFlitManualCatalogProvider>>()));
        // HU #12923 — Bug en Azure DevOps (FLIT - SOPORTE). Env cruda primero (12-factor), como AddOcr.
        // El PAT es de la cuenta de servicio "Dr. FLIT"; nunca se loguea.
        string? Cfg(string key, string env)
        {
            var fromEnv = Environment.GetEnvironmentVariable(env);
            return !string.IsNullOrWhiteSpace(fromEnv) ? fromEnv : configuration[key];
        }

        services.Configure<AzureDevOpsOptions>(o =>
        {
            o.OrganizationUrl = Cfg("DrFlit:AzureDevOps:OrganizationUrl", "DR_FLIT_ADO_ORG_URL") ?? o.OrganizationUrl;
            o.Project = Cfg("DrFlit:AzureDevOps:Project", "DR_FLIT_ADO_PROJECT") ?? o.Project;
            o.Pat = Cfg("DrFlit:AzureDevOps:Pat", "DR_FLIT_ADO_PAT") ?? string.Empty;
            o.TimeoutSeconds = int.TryParse(Cfg("DrFlit:AzureDevOps:TimeoutSeconds", "DR_FLIT_ADO_TIMEOUT_SECONDS"), out var ts) ? ts : o.TimeoutSeconds;
            o.TitlePrefix = configuration["DrFlit:AzureDevOps:TitlePrefix"] ?? o.TitlePrefix;
            o.AssignedTo = Cfg("DrFlit:AzureDevOps:AssignedTo", "DR_FLIT_EMAIL") ?? o.AssignedTo;
        });
        services.Configure<DrFlitFieldMappingOptions>(o =>
        {
            var section = configuration.GetSection(DrFlitFieldMappingOptions.SectionName);
            // Una lista configurada REEMPLAZA el allow-list por defecto: el binder de .NET agregaría al
            // final en vez de sustituir, y así sería imposible quitar un módulo retirado del picklist.
            var modules = section.GetSection(nameof(DrFlitFieldMappingOptions.AffectedModules)).Get<List<string>>();
            section.Bind(o);
            if (modules is { Count: > 0 })
                o.AffectedModules = modules;
        });
        services.AddHttpClient<IDrFlitSupportCaseGateway, AzureDevOpsSupportCaseClient>(c =>
            c.Timeout = TimeSpan.FromSeconds(60)); // cada llamada impone su propio deadline (TimeoutSeconds)

        // HU #12924 — límites de los adjuntos previos y ambiente que se reporta en el caso.
        services.Configure<DrFlitSupportCaseOptions>(o =>
        {
            var section = configuration.GetSection(DrFlitSupportCaseOptions.SectionName);
            var mimes = section.GetSection(nameof(DrFlitSupportCaseOptions.AllowedMimeTypes)).Get<List<string>>();
            section.Bind(o);
            if (mimes is { Count: > 0 })
                o.AllowedMimeTypes = mimes; // reemplaza, no agrega (mismo motivo que AffectedModules)
            o.DeployEnvironment = Cfg("DrFlit:DeployEnvironment", "DR_FLIT_DEPLOY_ENVIRONMENT");
        });
        services.AddSingleton<IDrFlitSupportCaseSettings, DrFlitSupportCaseSettings>();
        services.AddScoped<IDrFlitSupportAttachmentStore, DrFlitSupportAttachmentStore>();
        services.AddScoped<IDrFlitSupportCaseRepository, DrFlitSupportCaseRepository>(); // HU #12925

        // HU #12931 — consentimiento de tratamiento de datos para el chat con IA y los casos de soporte.
        services.Configure<DrFlitConsentOptions>(configuration.GetSection(DrFlitConsentOptions.SectionName));
        services.AddSingleton<IDrFlitConsentSettings, DrFlitConsentSettings>();
        services.AddScoped<IDrFlitConsentStore, DrFlitConsentStore>();
    }

    private static void AddOcr(IServiceCollection services, IConfiguration configuration)
    {
        // OCR semántico de documentos de trámites. Env var CRUDA primero (override 12-factor),
        // fallback a configuration — mismo orden y motivo que el resto de integraciones externas.
        // La API key NUNCA se loguea.
        string? Cfg(string key, string env)
        {
            var fromEnv = Environment.GetEnvironmentVariable(env);
            return !string.IsNullOrWhiteSpace(fromEnv) ? fromEnv : configuration[key];
        }

        services.Configure<AnthropicOptions>(o =>
        {
            o.BaseUrl = Cfg("Anthropic:BaseUrl", "ANTHROPIC_BASE_URL") ?? "https://api.anthropic.com";
            o.ApiKey = Cfg("Anthropic:ApiKey", "ANTHROPIC_API_KEY") ?? "";
            o.Model = Cfg("Anthropic:Model", "ANTHROPIC_MODEL") ?? "claude-haiku-4-5";
            o.TimeoutSeconds = int.TryParse(Cfg("Anthropic:TimeoutSeconds", "ANTHROPIC_TIMEOUT_SECONDS"), out var t) ? t : 60;
            o.MaxTokens = int.TryParse(Cfg("Anthropic:MaxTokens", "ANTHROPIC_MAX_TOKENS"), out var m) ? m : 2000;
            o.OrientacionMaxTokens = int.TryParse(Cfg("Anthropic:OrientacionMaxTokens", "ANTHROPIC_ORIENTACION_MAX_TOKENS"), out var om) ? om : 100;
            o.OrientacionTimeoutSeconds = int.TryParse(Cfg("Anthropic:OrientacionTimeoutSeconds", "ANTHROPIC_ORIENTACION_TIMEOUT_SECONDS"), out var ots) ? ots : 30;
            o.ClassifierModel = Cfg("Anthropic:ClassifierModel", "ANTHROPIC_CLASSIFIER_MODEL") ?? "claude-sonnet-5";
            o.ClassifierMaxTokens = int.TryParse(Cfg("Anthropic:ClassifierMaxTokens", "ANTHROPIC_CLASSIFIER_MAX_TOKENS"), out var cm) ? cm : 8000;
            o.ClassifierTimeoutSeconds = int.TryParse(Cfg("Anthropic:ClassifierTimeoutSeconds", "ANTHROPIC_CLASSIFIER_TIMEOUT_SECONDS"), out var ctd) ? ctd : 180;

            // Épica #12718 (ADR-0060) — chat de DR. FLIT sobre el mismo cliente y la misma API key.
            o.DrFlitModel = Cfg("Anthropic:DrFlitModel", "ANTHROPIC_DRFLIT_MODEL") ?? "claude-haiku-4-5";
            o.DrFlitMaxTokens = int.TryParse(Cfg("Anthropic:DrFlitMaxTokens", "ANTHROPIC_DRFLIT_MAX_TOKENS"), out var dm) ? dm : 600;
            o.DrFlitTimeoutSeconds = int.TryParse(Cfg("Anthropic:DrFlitTimeoutSeconds", "ANTHROPIC_DRFLIT_TIMEOUT_SECONDS"), out var dt) ? dt : 20;
            o.DrFlitDailyMessageLimit = int.TryParse(Cfg("Anthropic:DrFlitDailyMessageLimit", "ANTHROPIC_DRFLIT_DAILY_MESSAGE_LIMIT"), out var dl) ? dl : 30;
            o.DrFlitEnabled = !string.Equals(Cfg("Anthropic:DrFlitEnabled", "ANTHROPIC_DRFLIT_ENABLED"), "false", StringComparison.OrdinalIgnoreCase);
        });

        // Typed HttpClient (compatible con PublishAot, como Verifik/Kyverum). El timeout del cliente es
        // el MAYOR de los deadlines (analizador, clasificador y chat de DR. FLIT); cada llamada impone
        // el suyo con un CTS enlazado, así el analizador conserva sus 60s y el clasificador los suyos.
        services.AddHttpClient<AnthropicMessagesClient>((sp, c) =>
        {
            var o = sp.GetRequiredService<IOptions<AnthropicOptions>>().Value;
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = TimeSpan.FromSeconds(
                Math.Max(Math.Max(o.TimeoutSeconds, o.ClassifierTimeoutSeconds), o.DrFlitTimeoutSeconds));
        });

        // Contrato ia-consumo v1 (ADR-0090): cada llamada HTTP a un proveedor de IA deja una fila en
        // admin.ia_consumo_log, escrita en segundo plano por lotes. Banderas IA_CONSUMO_LOG / IA_CONSUMO_DETALLE
        // (ambas encendidas por defecto, sin purga); nunca bloquea ni rompe la llamada.
        services.AddFlitIaConsumo<FlitDbContext>(configuration, aplicativo: "flit", servicio: "core-api");
        services.AddScoped<Flit.Tramites.Application.Ocr.IIaConsumoAmbito, IaConsumoAmbitoTramites>();

        // HU #13510 — clientes OpenAI-compatible (openai / kimi / deepseek) + adapters + router.
        BindOpenAiCompatibleOptions(services, configuration, Cfg);
        services.AddHttpClient<OpenAiCompatibleClient>(c =>
            c.Timeout = TimeSpan.FromSeconds(180));

        services.AddScoped<AnthropicAiProviderAdapter>();
        services.AddScoped<IAiVisionProvider>(sp => sp.GetRequiredService<AnthropicAiProviderAdapter>());
        services.AddScoped<IAiChatProvider>(sp => sp.GetRequiredService<AnthropicAiProviderAdapter>());

        services.AddScoped<OpenAiAiProviderAdapter>();
        services.AddScoped<IAiVisionProvider>(sp => sp.GetRequiredService<OpenAiAiProviderAdapter>());
        services.AddScoped<IAiChatProvider>(sp => sp.GetRequiredService<OpenAiAiProviderAdapter>());

        services.AddScoped<KimiAiProviderAdapter>();
        services.AddScoped<IAiVisionProvider>(sp => sp.GetRequiredService<KimiAiProviderAdapter>());
        services.AddScoped<IAiChatProvider>(sp => sp.GetRequiredService<KimiAiProviderAdapter>());

        services.AddScoped<DeepSeekAiProviderAdapter>();
        services.AddScoped<IAiChatProvider>(sp => sp.GetRequiredService<DeepSeekAiProviderAdapter>());

        // auto_return_to_primary: cada cuánto se vuelve a probar el principal tras un failover (por réplica).
        var intervaloRegreso = int.TryParse(Cfg("Ai:AutoReturnIntervalSeconds", "AI_AUTO_RETURN_INTERVAL_SECONDS"), out var ir) && ir > 0
            ? TimeSpan.FromSeconds(ir)
            : AiAutoReturnGate.IntervaloPorDefecto;
        services.AddSingleton(new AiAutoReturnGate(intervaloRegreso));
        services.AddScoped<IAiProviderRouter, AiProviderRouter>();

        services.AddScoped<AnthropicDocumentOcrAnalyzer>();
        services.AddScoped<RoutedDocumentOcrAnalyzer>();
        services.AddScoped<AnthropicDocumentBatchClassifier>();
        services.AddScoped<RoutedOrientationProbe>();

        // Recorte de páginas de PDFs multi-documento (PdfSharpCore). Stateless ⇒ singleton. El handler
        // (Application) lo usa tras el análisis para devolver sólo el subconjunto de páginas del tipo.
        services.AddSingleton<IPdfPageExtractor, PdfSharpPageExtractor>();

        // Feature flag de proveedor (mock por defecto ⇒ no rompe dev/CI sin API key). Mismo patrón que
        // BiometricsProviderOptions / ConsultationProviderModeOptions. El MockDocumentOcrAnalyzer vive en
        // Application; el handler (AnalyzeDocumentHandler) se registra en Application DI y no cambia.
        // HU #13510: cualquier valor distinto de mock usa el router (RoutedDocumentOcrAnalyzer).
        var provider = Cfg("Ocr:Provider", "OCR_PROVIDER") ?? "mock";
        if (!string.Equals(provider, "mock", StringComparison.OrdinalIgnoreCase))
        {
            services.AddScoped<IDocumentOcrAnalyzer>(sp => sp.GetRequiredService<RoutedDocumentOcrAnalyzer>());
            services.AddScoped<IDocumentBatchClassifier>(sp => sp.GetRequiredService<AnthropicDocumentBatchClassifier>());

            // HU #12036 — el enderezado SOLO se registra con el proveedor real: con el mock no hay a
            // quién preguntarle si la página está derecha, y el handler lo trata como opcional.
            services.AddScoped<IDocumentOrientationProbe>(sp => sp.GetRequiredService<RoutedOrientationProbe>());
            services.AddScoped<PdfOrientationNormalizer>();
        }
        else
        {
            services.AddScoped<IDocumentOcrAnalyzer, MockDocumentOcrAnalyzer>();
            services.AddScoped<IDocumentBatchClassifier, MockDocumentBatchClassifier>();
        }
    }

    /// <summary>HU #13510 — liga opciones openai / kimi / deepseek (env cruda primero).</summary>
    private static void BindOpenAiCompatibleOptions(
        IServiceCollection services,
        IConfiguration configuration,
        Func<string, string, string?> cfg)
    {
        services.Configure<OpenAiProviderOptions>(o =>
        {
            o.BaseUrl = cfg("OpenAI:BaseUrl", "OPENAI_BASE_URL") ?? "https://api.openai.com/v1";
            o.ApiKey = cfg("OpenAI:ApiKey", "OPENAI_API_KEY") ?? string.Empty;
            o.Model = cfg("OpenAI:Model", "OPENAI_MODEL") ?? "gpt-4o-mini";
            o.VisionModel = cfg("OpenAI:VisionModel", "OPENAI_VISION_MODEL") ?? "gpt-4o";
            o.TimeoutSeconds = int.TryParse(cfg("OpenAI:TimeoutSeconds", "OPENAI_TIMEOUT_SECONDS"), out var t) ? t : 60;
            o.MaxTokens = int.TryParse(cfg("OpenAI:MaxTokens", "OPENAI_MAX_TOKENS"), out var m) ? m : 2000;
            o.DrFlitMaxTokens = int.TryParse(cfg("OpenAI:DrFlitMaxTokens", "OPENAI_DRFLIT_MAX_TOKENS"), out var dm) ? dm : 600;
            o.DrFlitTimeoutSeconds = int.TryParse(cfg("OpenAI:DrFlitTimeoutSeconds", "OPENAI_DRFLIT_TIMEOUT_SECONDS"), out var dt) ? dt : 20;
            o.OrientacionMaxTokens = int.TryParse(cfg("OpenAI:OrientacionMaxTokens", "OPENAI_ORIENTACION_MAX_TOKENS"), out var om) ? om : 100;
            o.OrientacionTimeoutSeconds = int.TryParse(cfg("OpenAI:OrientacionTimeoutSeconds", "OPENAI_ORIENTACION_TIMEOUT_SECONDS"), out var ot) ? ot : 30;
        });

        services.Configure<KimiProviderOptions>(o =>
        {
            o.BaseUrl = cfg("Kimi:BaseUrl", "KIMI_BASE_URL") ?? "https://api.moonshot.cn/v1";
            o.ApiKey = cfg("Kimi:ApiKey", "KIMI_API_KEY") ?? string.Empty;
            o.Model = cfg("Kimi:Model", "KIMI_MODEL") ?? "moonshot-v1-8k";
            o.VisionModel = cfg("Kimi:VisionModel", "KIMI_VISION_MODEL") ?? "moonshot-v1-8k-vision-preview";
            o.TimeoutSeconds = int.TryParse(cfg("Kimi:TimeoutSeconds", "KIMI_TIMEOUT_SECONDS"), out var t) ? t : 60;
            o.MaxTokens = int.TryParse(cfg("Kimi:MaxTokens", "KIMI_MAX_TOKENS"), out var m) ? m : 2000;
            o.DrFlitMaxTokens = int.TryParse(cfg("Kimi:DrFlitMaxTokens", "KIMI_DRFLIT_MAX_TOKENS"), out var dm) ? dm : 600;
            o.DrFlitTimeoutSeconds = int.TryParse(cfg("Kimi:DrFlitTimeoutSeconds", "KIMI_DRFLIT_TIMEOUT_SECONDS"), out var dt) ? dt : 20;
            o.OrientacionMaxTokens = int.TryParse(cfg("Kimi:OrientacionMaxTokens", "KIMI_ORIENTACION_MAX_TOKENS"), out var om) ? om : 2000;
            o.OrientacionTimeoutSeconds = int.TryParse(cfg("Kimi:OrientacionTimeoutSeconds", "KIMI_ORIENTACION_TIMEOUT_SECONDS"), out var ot) ? ot : 45;
        });

        services.Configure<DeepSeekProviderOptions>(o =>
        {
            o.BaseUrl = cfg("DeepSeek:BaseUrl", "DEEPSEEK_BASE_URL") ?? "https://api.deepseek.com";
            o.ApiKey = cfg("DeepSeek:ApiKey", "DEEPSEEK_API_KEY") ?? string.Empty;
            o.Model = cfg("DeepSeek:Model", "DEEPSEEK_MODEL") ?? "deepseek-chat";
            o.VisionModel = cfg("DeepSeek:VisionModel", "DEEPSEEK_VISION_MODEL") ?? string.Empty;
            o.TimeoutSeconds = int.TryParse(cfg("DeepSeek:TimeoutSeconds", "DEEPSEEK_TIMEOUT_SECONDS"), out var t) ? t : 60;
            o.MaxTokens = int.TryParse(cfg("DeepSeek:MaxTokens", "DEEPSEEK_MAX_TOKENS"), out var m) ? m : 2000;
            o.DrFlitMaxTokens = int.TryParse(cfg("DeepSeek:DrFlitMaxTokens", "DEEPSEEK_DRFLIT_MAX_TOKENS"), out var dm) ? dm : 600;
            o.DrFlitTimeoutSeconds = int.TryParse(cfg("DeepSeek:DrFlitTimeoutSeconds", "DEEPSEEK_DRFLIT_TIMEOUT_SECONDS"), out var dt) ? dt : 20;
            o.OrientacionMaxTokens = int.TryParse(cfg("DeepSeek:OrientacionMaxTokens", "DEEPSEEK_ORIENTACION_MAX_TOKENS"), out var om) ? om : 100;
            o.OrientacionTimeoutSeconds = int.TryParse(cfg("DeepSeek:OrientacionTimeoutSeconds", "DEEPSEEK_ORIENTACION_TIMEOUT_SECONDS"), out var ot) ? ot : 30;
        });
    }

    /// <summary>
    /// HU #15216 — sustituye el enviador masivo después de <c>AddTramitesApplication</c>.
    /// <c>Replace</c> antes de registrar la interfaz no sustituye nada y deja dos fábricas (la última gana y pierde el RLS).
    /// </summary>
    public static IServiceCollection AddEnvioOtMasivoRlsDecorator(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Scoped<Flit.Tramites.Application.EnvioOtMasivo.IEnvioOtMasivoEnviador>(sp =>
            new Messaging.EnvioOtMasivoEnviadorConRls(
                sp.GetRequiredService<Flit.Tramites.Application.EnvioOtMasivo.EnvioOtMasivoEnviador>(),
                sp.GetRequiredService<FlitDbContext>())));
        return services;
    }

    public static async Task InitializeInfrastructureAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FlitDbContext>();
        var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        await db.Database.MigrateAsync(cancellationToken);
        await DevelopmentAuthSeeder.SeedAsync(db, hasher, SeedSettings.From(configuration, env), cancellationToken);
    }
}


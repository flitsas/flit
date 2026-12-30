using Flit.Admin.Domain.Auditing;
using Flit.Admin.Domain.Companies;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.Settings;
using Flit.Admin.Domain.Companies.LegalRepresentatives;
using Flit.Admin.Domain.Companies.SignatureVault;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.Companies.VehicleOwnership;
using Flit.Admin.Domain.Companies.Whitelist;
using Flit.Admin.Domain.DocumentOrderOverrides;
using Flit.Admin.Domain.DocumentRequirementOverrides;
using Flit.Admin.Domain.DocumentRequirements;
using Flit.Admin.Domain.DocumentTypes;
using Flit.Admin.Domain.Improntas;
using Flit.Admin.Domain.Ict;
using Flit.Admin.Domain.Plataforma.Ai;
using Flit.Admin.Application.Plataforma.Ai;
using Flit.Infrastructure.Ai;
using Flit.Admin.Domain.OtProfile;
using Flit.Admin.Domain.OtRequirements;
using Flit.Admin.Domain.OtWebhooks;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Admin.Domain.OtDocumentPrecedence;
using Flit.Admin.Domain.OtDocumentTags;
using Flit.Admin.Domain.OtRules;
using Flit.Admin.Domain.PlatePreassign;
using Flit.Admin.Application.Auditing;
using Flit.Infrastructure.Auditing;
using Flit.Infrastructure.OtRules;
using Flit.Infrastructure.OtWebhooks;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Integration;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.Tramites;
using Flit.Admin.Domain.ProcedureSnapshots;
using Flit.Queries.Domain.Tenancy;
using Flit.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure;

/// <summary>
/// Registro de las dependencias de persistencia del módulo Admin (HU #10189, #10190, #10191).
/// </summary>
public static class AdminInfrastructureExtensions
{
    /// <summary>
    /// <paramref name="configuration"/> es opcional (retrocompatible con el único call site anterior,
    /// <c>Program.cs</c>): HU #12416 la necesita para ligar <c>DomainOptions</c> (sección
    /// <c>Domains</c>); sin ella, los dominios reservados quedan vacíos y <c>EdgeIp</c> en blanco
    /// (falla cerrado: nada queda "reservado" por omisión, así que en ese caso el SuperAdmin debe
    /// tener presente que la lista de reservados no está poblada).
    /// </summary>
    public static IServiceCollection AddAdminInfrastructure(this IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        // RNF01 (ADR-0024) / HU #10678 — contexto de auditoría de la petición y rastro administrativo en su propio scope.
        // Epic #13217 (HU #13232): compartidos con core-identity (IdentityInfrastructureExtensions.AddIdentityAuditing).
        services.AddIdentityAuditing();
        // Writer de fallos en scope independiente (solo core-api).
        services.AddScoped<IAuditFailureWriter, AuditFailureWriter>();

        // HU #10679 — consulta global (cross-tenant, SuperAdmin) del rastro unificado de
        // auditoría administrativa/seguridad.
        services.AddScoped<IAdminAuditLogRepository, AdminAuditLogRepository>();

        // HU #12512 — ict.job_settings (schema ict, DDL de core-ict; SQL parametrizado).
        services.AddScoped<IIctJobSettingsRepository, IctJobSettingsRepository>();

        // Feature #13508 (HU #13509) — admin.ai_tool_provider_settings + transiciones manuales.
        services.AddScoped<IAiToolProviderSettingsRepository, AiToolProviderSettingsRepository>();
        services.AddSingleton<IAiApiKeyEnvironmentProbe, AiApiKeyEnvironmentProbe>();
        // HU #12513 — ict.job_runs (último ciclo / take acotado; sin error_message).
        services.AddScoped<IIctJobRunRepository, IctJobRunRepository>();

        services.AddScoped<ICompanyReadRepository, CompanyReadRepository>();
        services.AddScoped<ICompanyWriteRepository, CompanyWriteRepository>();
        services.AddScoped<ICompanyHierarchyRepository, CompanyHierarchyRepository>();
        services.AddScoped<Flit.Admin.Application.Companies.Invitations.IGroupHeadInvitationRolePolicy,
            Flit.Infrastructure.Security.GroupHeadInvitationRolePolicy>();
        // Epic #13217 (HU #13232): Marca Blanca de lectura (configuración operativa, marca, tema de correo, dominios y
        // pertenencia a red) compartida con core-identity (IdentityInfrastructureExtensions.AddIdentityMarcaBlanca).
        services.AddIdentityMarcaBlanca(configuration);
        // Logos de marca: core-api los lee y los guarda (core-identity solo los lee).
        services.AddScoped<Flit.Admin.Application.Companies.Branding.IBrandLogoStorage,
            Flit.Infrastructure.Storage.BrandLogoStorage>();

        // HU #12416 — handlers de la consola SuperAdmin de dominio (alta/cambio, consulta y retiro).
        // Bug #12735: los endpoints de AdminCompaniesDomainEndpoints los resuelven por [FromServices],
        // pero quedaron sin registrar (solo se registraron los de verificación de #12425), lo que
        // provocaba 500 "No service for type ...Handler has been registered". Dependen solo de
        // ITenantDomainRepository (Scoped, arriba) y DomainOptions (Singleton, arriba).
        services.AddScoped<Flit.Admin.Application.Companies.Domains.RegisterDomain.RegisterDomainHandler>();
        services.AddScoped<Flit.Admin.Application.Companies.Domains.GetDomain.GetDomainHandler>();
        services.AddScoped<Flit.Admin.Application.Companies.Domains.RemoveDomain.RemoveDomainHandler>();
        services.AddScoped<Flit.Admin.Application.Companies.Domains.Activation.ActivateNetworkHandler>();

        // HU #12425 (Feature #12370, Épica #12237) — comprobación de titularidad por TXT DNS y ciclo
        // de estados pending → verified → active. Mismo patrón que DomainOptions: Application consume
        // el POCO ya resuelto por IOptions, sin depender de Microsoft.Extensions.Options.
        if (configuration is not null)
        {
            services.Configure<Flit.Admin.Application.Companies.Domains.Verification.DomainVerificationOptions>(
                configuration.GetSection(Flit.Admin.Application.Companies.Domains.Verification.DomainVerificationOptions.SectionName));
            services.AddSingleton(sp =>
                sp.GetRequiredService<IOptions<Flit.Admin.Application.Companies.Domains.Verification.DomainVerificationOptions>>().Value);
        }
        else
        {
            services.AddSingleton(new Flit.Admin.Application.Companies.Domains.Verification.DomainVerificationOptions());
        }

        services.AddSingleton<Flit.Admin.Application.Companies.Domains.Verification.IDnsTxtResolver,
            Flit.Infrastructure.Domains.DnsClientTxtResolver>();
        services.AddScoped<Flit.Admin.Application.Companies.Domains.Verification.VerifyDomainHandler>();
        services.AddScoped<Flit.Admin.Application.Companies.Domains.Verification.ApplyDomainCertificateHandler>();
        // El BackgroundService respeta Domains:Verification:Enabled en su propio ExecuteAsync (AC6);
        // se registra siempre para que encender/apagar por configuración no requiera reiniciar el DI.
        services.AddHostedService<Flit.Infrastructure.Domains.DomainVerificationSchedulerProcessor>();

        // Feature #14380 (Epica #14297) - dominio del portal de cada organismo: mismo ciclo, sobre su tabla propia (DDL 183).
        services.AddScoped<Flit.Admin.Application.Companies.TransitOffices.PortalDominio.PortalDominioVerificador>();
        services.AddScoped<Flit.Admin.Application.Companies.TransitOffices.PortalDominio.PortalDominioAdminHandler>();
        services.AddScoped<Flit.Admin.Application.Companies.TransitOffices.PortalDominio.PortalDominioPuntoHandler>();
        services.AddScoped<Flit.Admin.Application.Companies.TransitOffices.PortalDominio.PortalDominioCertificadoHandler>();
        services.AddHostedService<Flit.Infrastructure.Domains.PortalDomainVerificationSchedulerProcessor>();

        // HU #12321 (Feature #12254) — alcance de lectura tipado por jerarquía de clientes; fail-closed
        // (Single ante cualquier fallo, nunca All). Scoped, sin caché: una consulta por petición.
        services.AddScoped<ITenantScopeResolver, DbTenantScopeResolver>();

        // HU #12323 (Feature #12254) — interruptores globales de la jerarquía leídos por petición,
        // sin caché y fail-closed (fila ausente/error ⇒ apagado). El resolver los consulta antes que
        // la jerarquía: apagar group_read_scope degrada a Single sin desplegar ni tocar tenants.
        services.AddScoped<IHierarchySwitches, DbHierarchySwitches>();

        // HU #10191 — lista blanca + checker de propiedad vehicular (stub transitorio).
        services.AddScoped<IWhitelistRepository, WhitelistRepository>();
        services.AddScoped<IVehicleTenantOwnershipChecker, StubVehicleTenantOwnershipChecker>();

        // HU #10192 — grants de organismos de tránsito + catálogo OT desde BD.
        services.AddScoped<ITransitOfficeCatalog, DbTransitOfficeCatalog>();
        services.AddScoped<ITransitGrantRepository, TransitGrantRepository>();
        services.AddScoped<ITenantAuditLogRepository, TenantAuditLogRepository>();

        // HU #10759 — restricciones de consulta (RNMC, comparendos) por OT de la compañía.
        services.AddScoped<IOtConsultationRestrictionRepository, OtConsultationRestrictionRepository>();

        // Refactor adminOT — alta/listado de tenants Organismo de Tránsito (OT como
        // tenant de primera clase: tenant + rol ot_admin + perfil OT en una operación).
        services.AddScoped<ITransitOfficeTenantWriteRepository, TransitOfficeTenantWriteRepository>();

        // RF01 — estado operativo del catálogo OT (catálogo LEFT JOIN perfil + tenant),
        // lectura cross-tenant para el listado del SuperAdmin.
        services.AddScoped<ITransitOfficeOperationalStatusReader, DbTransitOfficeOperationalStatusReader>();

        // HU #10710 — parametrización Quipux de la secretaría DESTINO (code_divipo + banderas).
        // Escritura sobre el catálogo global catalogs.transit_offices (sin RLS), solo SuperAdmin.
        services.AddScoped<ITransitOfficeQuipuxSettingsWriter, DbTransitOfficeQuipuxSettingsWriter>();

        // ADR-0023 — mandatarios (firmantes de mandato) por OT: lectura cross-tenant +
        // escritura con auditoría atómica (RF22–RF28).
        services.AddScoped<IMandateSignerReader, DbMandateSignerReader>();
        // HU #15268 — mandatario del organismo visto por la compañía (solo lectura).
        services.AddScoped<IOrganismMandateSignerReader, Persistence.Repositories.DbOrganismMandateSignerReader>();
        services.AddScoped<IMandateSignerRepository, MandateSignerRepository>();
        services.AddScoped<IFlitMandateSignerStore, FlitMandateSignerStore>(); // HU #15258
        // HU #15263 — compañías asignadas al Mandatario de FLIT y su vista previa.
        services.AddScoped<IFlitMandatarioAssignmentStore, FlitMandatarioAssignmentStore>();
        services.AddScoped<IFlitMandatarioSigningReader, OtRules.FlitMandatarioSigningReader>();
        services.AddSingleton<Messaging.FlitMandatoRefreshQueue>();
        services.AddSingleton<IFlitMandatoRefresh>(sp => sp.GetRequiredService<Messaging.FlitMandatoRefreshQueue>());
        services.AddHostedService<Messaging.FlitMandatoRefreshProcessor>();
        services.AddScoped<IOrganismMandateSignerSigningReader, OtRules.OrganismMandateSignerSigningReader>();
        // HU #13135 — impacto de dar de baja a un mandatario (solo lectura).
        services.AddScoped<IMandateSignerImpactReader, DbMandateSignerImpactReader>();
        // HU #13137 — reasignación de trámites radicados sin aprobar al dar de baja un mandatario (prelación ADR-0066).
        services.AddScoped<IMandateSignerProcedureReassigner, Flit.Infrastructure.OtRules.MandateSignerProcedureReassigner>();
        // HU #13246 (Feature #13245) — lanza la validación de identidad PROPIA del mandatario por el flujo del trámite
        // (Kyverum; mock en local). Sustituye al lector de aprobación por documento de la HU #13123.
        services.AddScoped<IMandateSignerIdentityLauncher, Persistence.Repositories.MandateSignerIdentityLauncher>();
        services.AddScoped<IMandateSignerIdentityReconciler, Persistence.Repositories.MandateSignerIdentityReconciler>();
        // HU #13131 - reporte de migracion de la firma fisica (solo Super Admin).
        services.AddScoped<IPhysicalSignatureMigrationReader, DbPhysicalSignatureMigrationReader>();
        services.AddScoped<IMandateSignerLinkCollapseReader, DbMandateSignerLinkCollapseReader>();
        // HU #13247 — reporte de mandatarios con biometría sin validación propia aprobada (solo Super Admin).
        services.AddScoped<IMandateIdentityAffectedReader, DbMandateIdentityAffectedReader>();
        services.AddScoped<IRepresentedAssociationRetirementStore, RepresentedAssociationRetirementStore>();
        services.AddScoped<IManagingCompanyDirectory, ManagingCompanyDirectory>();

        // HU #10642 (ADR-0025) — baúl de firmas: custodia de firmas precargadas tenant-scoped.
        services.AddScoped<ISignatureVaultReader, DbSignatureVaultReader>();
        services.AddScoped<ISignatureVaultRepository, SignatureVaultRepository>();

        // HU #10643 (ADR-0025) — custodia del artefacto de firma en storage (delega en
        // IAttachmentStorage) + política de consumo que ACTIVA el flag inerte SignatureVaultEnabled.
        services.AddScoped<Flit.Admin.Application.Companies.SignatureVault.ISignatureVaultArtifactStorage,
            Flit.Infrastructure.Storage.SignatureVaultArtifactStorage>();
        services.AddScoped<ISignatureVaultPolicy, SignatureVaultPolicy>();

        // HU #11195 — el directorio de representantes visto desde trámites: dice si el NIT de una parte
        // tiene un representante utilizable (escritura vigente + firma o identidad vigente). Sin él, la
        // ruta de registro no sabe cuándo el gestor se está quedando sin salida.
        services.AddScoped<Flit.Tramites.Domain.Integration.IRepresentanteLegalDirectory,
            RepresentanteLegalDirectory>();

        // HU #11196 (AC4) — tras firmar el lote diferido, el directorio queda apuntando a la identidad
        // recién validada; si no, el siguiente trámite volvería a pedirle la validación a esa persona.
        services.AddScoped<Flit.Tramites.Domain.Integration.IRepresentanteLegalIdentityUpdater,
            RepresentanteLegalIdentityUpdater>();

        // HU #10912 (ADR-0036) — configuración de mandato por OT (plantilla + exige-PN + mandatario
        // institucional), leída por código de OT para el flujo de trámite.
        services.AddScoped<Flit.Tramites.Domain.Integration.IMandateRequirementPolicy,
            Flit.Infrastructure.OtRules.MandateRequirementPolicy>();

        // Plataforma → Mandatos: CRUD SuperAdmin de config por OT + extract OCR de referencia.
        services.AddScoped<Flit.Admin.Application.Plataforma.Mandatos.IMandateConfigAdminService,
            Flit.Infrastructure.OtRules.MandateConfigAdminService>();
        // HU #13169 — personalización y versiones inmutables de cada formato de contrato de mandato.
        services.AddScoped<Flit.Admin.Application.Plataforma.Mandatos.IMandateFormatRepository,
            Flit.Infrastructure.OtRules.MandateFormatRepository>();
        services.AddScoped<Flit.Admin.Application.Plataforma.Mandatos.IMandateFormatAdminService,
            Flit.Infrastructure.OtRules.MandateFormatAdminService>();
        // HU #13172 — plantilla publicada de cada formato para generar el contrato (y el simulador).
        services.AddScoped<Flit.Tramites.Domain.Integration.IMandateFormatTemplateProvider,
            Flit.Infrastructure.OtRules.MandateFormatTemplateProvider>();
        services.AddScoped<Flit.Admin.Application.Plataforma.Mandatos.IMandateTemplateStorage,
            Flit.Infrastructure.Storage.MandateTemplateStorage>();
        // Simulador de mandatos (HU #11706): reusa la política del trámite, no una propia.
        services.AddScoped<Flit.Admin.Application.Plataforma.Mandatos.IMandateSimulatorService,
            Flit.Infrastructure.OtRules.MandateSimulatorService>();
        services.AddScoped<Flit.Tramites.Domain.Integration.IMandateCustomTemplateBlobReader,
            Flit.Infrastructure.Storage.MandateCustomTemplateBlobReader>();

        // HU #11366 (Feature #11349) — buzón de pruebas de notificaciones: lectura/actualización de
        // la fila única admin.notification_test_settings sembrada por la HU #11365.
        services.AddScoped<Flit.Admin.Application.Plataforma.Notificaciones.INotificationTestMailboxAdminService,
            Flit.Infrastructure.Notifications.Admin.NotificationTestMailboxAdminService>();

        // HU #14771 → Épica #14791 — visibilidad de DR. FLIT por producto (admin.dr_flit_settings_productos).
        services.AddScoped<Flit.Admin.Application.Plataforma.DrFlit.IDrFlitProductSettingsService,
            Flit.Infrastructure.DrFlit.DrFlitProductSettingsService>();

        // Épica #14676 (HU #15009) — interruptor de OCR y límite de zip de la carga masiva (admin.carga_documentos_ocr_settings).
        services.AddScoped<Flit.Admin.Application.Plataforma.CargaDocumentosOcr.ICargaDocumentosOcrSettingsStore,
            Flit.Infrastructure.CargaDocumentos.CargaDocumentosOcrSettingsStore>();
        services.AddSingleton<Flit.Tramites.Application.Storage.ICargaDocumentosOcrSwitch,
            Flit.Infrastructure.CargaDocumentos.CargaDocumentosOcrSwitch>();

        // HU #11367 (Feature #11349) — canales de notificación con su remitente; desde el corte (HU #13359) los da
        // core-notificaciones (ICanalesDeNotificaciones, que registra Flit.Api).
        services.AddScoped<Flit.Admin.Application.Plataforma.Notificaciones.INotificationChannelsAdminService,
            Flit.Infrastructure.Notifications.Admin.NotificationChannelsAdminService>();

        // HU #11368 (Feature #11349) — envío de prueba con límite de frecuencia persistido; envía por
        // core-notificaciones (HU #13359).
        services.AddScoped<Flit.Admin.Application.Plataforma.Notificaciones.INotificationTestSendAdminService,
            Flit.Infrastructure.Notifications.Admin.NotificationTestSendAdminService>();

        // HU #10916 (ADR-0036 §D9) — directorio de mandatarios por OT/compañía: resuelve el firmante del
        // mandato al aprobar y rellena su nombre/documento en el PDF regenerado.
        services.AddScoped<Flit.Tramites.Domain.Integration.IMandateSignerDirectory,
            Flit.Infrastructure.OtRules.MandateSignerDirectory>();

        // HU #10900 (ADR-0033) — directorio de representantes legales por compañía + escrituras.
        // Readers/repos tenant-scoped (RLS) + adaptador del puerto de identidad biométrica que
        // consume el resolutor de firma/identidad (registrado en AddAdminApplication).
        services.AddScoped<ILegalRepresentativeReader, DbLegalRepresentativeReader>();
        services.AddScoped<ILegalRepresentativeRepository, LegalRepresentativeRepository>();
        services.AddScoped<IDeedReader, DbDeedReader>();
        services.AddScoped<IDeedRepository, DeedRepository>();

        // HU #10902 (ADR-0033) — custodia del PDF de la escritura en storage (delega en
        // IAttachmentStorage vía presigned URLs; el SHA-256 lo aporta el cliente).
        services.AddScoped<Flit.Admin.Application.Companies.Deeds.IDeedDocumentStorage,
            Flit.Infrastructure.Storage.DeedDocumentStorage>();
        services.AddScoped<Flit.Admin.Application.Companies.LegalRepresentatives.IRepresentativeIdentityLookup,
            RepresentativeIdentityLookup>();

        // HU #11313 (Feature #11309, ADR-0042) — documentos personalizados por compañía: repositorio
        // tenant-scoped (WHERE tenant_id explícito, RLS decorativo), custodia del PDF en storage
        // (delega en IAttachmentStorage) e inspector de PDF (PdfSharpCore) para el validador de
        // integridad del confirm.
        services.AddScoped<Flit.Admin.Application.Companies.PersonalizedDocuments.ICompanyPersonalizedDocumentRepository,
            Flit.Infrastructure.Persistence.Repositories.CompanyPersonalizedDocumentRepository>();
        services.AddScoped<Flit.Admin.Application.Companies.PersonalizedDocuments.ICompanyPersonalizedDocumentStorage,
            Flit.Infrastructure.Storage.CompanyPersonalizedDocumentStorage>();
        services.AddScoped<Flit.Admin.Application.Companies.PersonalizedDocuments.IPdfDocumentInspector,
            Flit.Infrastructure.Documents.PdfSharpDocumentInspector>();

        // HU #11363 — el registro de entregas lo lleva core-notificaciones desde el corte (HU #13359): el repositorio lo
        // registra Flit.Api (gRPC ListarEntregas).

        // HU #11764 (ADR-0050) — el bloque de validación de identidad administrativa desacoplada por
        // correo (HU #10907/#11028) se RETIRA por completo: sin consumidor real (el módulo Identidad es
        // la única fuente que puede originar una validación). Se fueron IAdminIdentityValidationService/
        // Provider/Repository/SubjectLinker/PersonIdentityLookup y sus implementaciones
        // (AdminIdentityValidationRepository, AdminIdentitySubjectLinker, PersonIdentityLookup,
        // KyverumAdminIdentityValidationProvider). La tabla admin.admin_identity_validations queda sin
        // lectores de identidad: el estado que muestra la consola (ficha de mandatarios y representantes)
        // sale del módulo Identidad (IdentityVigenciaPorDocumentoResolver, HU #11765), en el tenant de la
        // compañía que registró a la persona (HU #13121). El retiro físico de la tabla y de las dos columnas huérfanas
        // (HU #13160, fase 2) es el script manual docs/sql/127-HU13160-fase2-drop-identidad-mandatario.sql, no una migración.

        // HU #10193 — catálogo de tipos de documento (CRUD SuperAdmin).
        services.AddScoped<IDocumentTypeRepository, DocumentTypeRepository>();

        // HU #12239 (CRUD) + HU #12240 (lectura publica) del Feature #12236 -- banners
        // promocionales. admin.banners es global (ADR-0058, sin tenant_id). El puerto de imagen
        // delega en IAttachmentStorage con clave de agrupacion fija (ADR-0057). Un solo registro
        // para ambas HUs: comparten la misma implementacion de repositorio y de storage.
        services.AddScoped<Flit.Admin.Domain.Banners.IBannerRepository,
            Flit.Infrastructure.Persistence.Repositories.BannerRepository>();
        services.AddScoped<Flit.Admin.Application.Banners.Ports.IBannerImageStorage,
            Flit.Infrastructure.Storage.BannerImageStorage>();

        // HU #15289 (Épica #15203) — catálogo canónico de clases de tarifario y mapas RUNT/OT.
        services.AddScoped<Flit.Admin.Domain.Plataforma.VehicleTariff.IVehicleTariffCatalogRepository,
            Flit.Infrastructure.Persistence.Repositories.VehicleTariffCatalogRepository>();

        // HU #15292 (Épica #15203) — cabecera de año tarifario y flag impuesto/semaforización.
        services.AddScoped<Flit.Admin.Domain.Plataforma.CompanyTariff.ICompanyTariffYearRepository,
            Flit.Infrastructure.Persistence.Repositories.CompanyTariffYearRepository>();

        // HU #15293 (Épica #15203) — importación de plantilla de 21 columnas del tarifario OT.
        services.AddScoped<Flit.Admin.Domain.Plataforma.OtTariff.IOtTariffImportRepository,
            Flit.Infrastructure.Persistence.Repositories.OtTariffImportRepository>();
        services.AddSingleton<Flit.Admin.Application.Plataforma.OtTariff.IOtTariffXlsxParser,
            Flit.Infrastructure.Documents.OtTariffs.OtTariffXlsxParser>();
        services.AddSingleton<Flit.Admin.Application.Plataforma.OtTariff.IOtTariffXlsxTemplate,
            Flit.Infrastructure.Documents.OtTariffs.OtTariffXlsxTemplate>();

        // HU #15294 (Épica #15203) — filas vigentes, PATCH de TOTAL y lookup cotizable.
        services.AddScoped<Flit.Admin.Domain.Plataforma.OtTariff.IOtTariffRowRepository,
            Flit.Infrastructure.Persistence.Repositories.OtTariffRowRepository>();

        // HU #15316 (Épica #15203) — cobros adicionales por organismo y año.
        services.AddScoped<Flit.Admin.Domain.Plataforma.OtTariff.IOtAdditionalChargeRepository,
            Flit.Infrastructure.Persistence.Repositories.OtAdditionalChargeRepository>();

        // HU #15297 (Épica #15203) — servicio FLIT por compañía, tipo y año.
        services.AddScoped<Flit.Admin.Domain.Plataforma.FlitService.ICompanyFlitServiceTariffRepository,
            Flit.Infrastructure.Persistence.Repositories.CompanyFlitServiceTariffRepository>();

        // HU #15298 (Épica #15203) — tramos de cilindraje y primas SOAT.
        services.AddScoped<Flit.Admin.Domain.Plataforma.Soat.ISoatTariffRepository,
            Flit.Infrastructure.Persistence.Repositories.SoatTariffRepository>();

        // HU #14071 (Feature J, Épica #14021) — tarifas del portal de Persona Natural (admin.persona_natural_tariffs).
        services.AddScoped<Flit.Admin.Domain.Plataforma.PersonaNatural.IPersonaNaturalTarifaRepository,
            Flit.Infrastructure.PersonaNatural.PersonaNaturalTarifaRepository>();
            // HU #14393 (Feature #14392) — banderas de medios y switches de cobro del portal (DDL 182).
            services.AddScoped<Flit.Admin.Domain.Plataforma.PersonaNatural.IPersonaNaturalCobroRepository,
                Flit.Infrastructure.PersonaNatural.PersonaNaturalCobroRepository>();
            // Ventana de anulación de la caja por organismo y su historial (DDL 200).
            services.AddScoped<Flit.Admin.Domain.Plataforma.PersonaNatural.IPersonaNaturalCajaAnulacionRepository,
                Flit.Infrastructure.PersonaNatural.PersonaNaturalCajaAnulacionRepository>();
        // HU #14072 — configuración del portal (lista blanca de tipos, parámetros y organismos).
        services.AddScoped<Flit.Admin.Domain.Plataforma.PersonaNatural.IPersonaNaturalConfigRepository,
            Flit.Infrastructure.PersonaNatural.PersonaNaturalConfigRepository>();
            // HU #14397 / #14398 (Feature #14396, Épica #14297) — reporte de los trámites del portal por alcance y su Excel.
            services.AddScoped<Flit.Admin.Domain.Plataforma.PersonaNatural.IReportePortalReadRepository,
                Flit.Infrastructure.PersonaNatural.ReportePortalReadRepository>();
            services.AddScoped<Flit.Admin.Application.Plataforma.PersonaNatural.IReportePortalExcelExporter,
                Flit.Infrastructure.Documents.ReportePortalExcelExporter>();
        // Feature #14374 (Épica #14297) — marca del portal por organismo (DDL 180), sin tablas de marca blanca.
        services.AddScoped<Flit.Admin.Domain.Companies.TransitOffices.PortalMarca.IPortalMarcaRepository,
            Flit.Infrastructure.PortalMarca.PortalMarcaRepository>();
        services.AddScoped<Flit.Admin.Domain.Companies.TransitOffices.PortalMarca.IPortalMarcaImagenStorage,
            Flit.Infrastructure.PortalMarca.PortalMarcaImagenStorage>();
        // HU #14073 — contenido administrable del portal (preguntas, banners, enlaces y versiones publicadas).
        services.AddScoped<Flit.Admin.Domain.Plataforma.PersonaNatural.IPersonaNaturalContenidoRepository,
            Flit.Infrastructure.PersonaNatural.PersonaNaturalContenidoRepository>();

        // HU #13084 (Épica #12737) — clientes de integración externos (integrations.external_clients).
        // Entidad de plataforma sin tenant: la administra el SuperAdmin y el login la busca por client_id.
        services.AddScoped<Flit.Admin.Domain.Integrations.IExternalClientRepository,
            ExternalClientRepository>();
        // HU #13086 — bitácora de accesos externos (integrations.external_access_log).
        services.AddScoped<Flit.Admin.Domain.Integrations.IExternalAccessLogRepository,
            ExternalAccessLogRepository>();

        // Causales de rechazo — catálogo global (CRUD SuperAdmin) y validación de las causales
        // que llegan en el rechazo del organismo.
        services.AddScoped<Flit.Admin.Domain.RejectionReasons.IRejectionReasonRepository,
            RejectionReasonRepository>();

        // Reportes del organismo: acceso cross-tenant por grant, mismo mecanismo que la bandeja.
        services.AddScoped<Flit.Admin.Domain.OtMetrics.IOtMetricsReadRepository,
            OtMetricsReadRepository>();

        // Consultas que el usuario del organismo arma, guarda y exporta. Mismo alcance OT.
        services.AddScoped<Flit.Admin.Domain.OtQueries.IOtQueryRepository,
            OtQueryRepository>();

        // HU #10195 — asociación documentos ↔ tipos de trámite + catálogo de trámites
        // (read-only). El guard de uso es ahora la implementación real (HU #10197).
        services.AddScoped<IProcedureDocumentRequirementRepository, ProcedureDocumentRequirementRepository>();
        services.AddScoped<IProcedureTypeCatalog, ProcedureTypeCatalog>();
        services.AddScoped<IProcedureDocumentRequirementUsageGuard, ProcedureDocumentRequirementUsageGuard>();

        // HU #10196 — overrides de orden documental (OT/Cliente) + catálogo de clientes
        // (read-only) + resolutor de la matriz documental (precedencia Cliente > OT > Default).
        services.AddScoped<IDocumentOrderOverrideRepository, DocumentOrderOverrideRepository>();
        services.AddScoped<ITenantCatalog, TenantCatalog>();
        services.AddScoped<IResolvedDocumentMatrixResolver, ResolvedDocumentMatrixResolver>();

        // HU #10198 — overrides de obligatoriedad documental por OT (3 estados).
        services.AddScoped<IDocumentRequirementOverrideRepository, DocumentRequirementOverrideRepository>();

        // HU #10197 — instancias de trámite + snapshot documental inmutable.
        // Tras el merge del rework (#10128) la implementación vive en
        // AdminProcedureInstanceRepository (opera sobre la entidad canónica del runtime).
        services.AddScoped<IProcedureInstanceRepository, AdminProcedureInstanceRepository>();
        services.AddScoped<IProcedureDocumentSnapshotRepository, ProcedureDocumentSnapshotRepository>();

        // HU #10215 — perfil OT y feature flags.
        services.AddScoped<IOtProfileRepository, OtProfileRepository>();
        services.AddScoped<IOtFeatureFlagRepository, OtFeatureFlagRepository>();

        // HU #10545 — requisitos configurables por OT + provider con defaults seguros.
        services.AddScoped<IOtRequirementsRepository, OtRequirementsRepository>();
        services.AddScoped<IOtRequirementsProvider, OtRequirementsProvider>();

        // HU #10216 — webhooks OT, bitácora API y dispatch de cambios de estado.
        services.AddScoped<IOtWebhookSubscriptionRepository, OtWebhookSubscriptionRepository>();
        services.AddScoped<IOtApiCallLogRepository, OtApiCallLogRepository>();
        services.AddScoped<IOtWebhookSecretHasher, OtWebhookSecretHasherService>();
        services.AddScoped<IOtWebhookDispatchService, OtWebhookDispatchService>();
        // Concreto del sink OT. El mapeo a IProcedureStateChangeNotifier vive SOLO en
        // ProcedureStateChangeNotifierRegistration (HU #11464), invocado desde AddIctStateReflection
        // (con o sin canal inverso), para que un sink nuevo no silencie OT al registrarse aparte.
        services.AddScoped<OtWebhookProcedureStateChangeNotifier>();

        // Alcance de compañías cliente por usuario OT (todos|especificos). Servicio único que intersecan la bandeja,
        // métricas, consultas, reportes del portal, Quipux y mandatos.
        services.AddHttpContextAccessor();
        services.AddScoped<IOtUserClientScopeResolver, HttpOtUserClientScopeResolver>();
        services.AddScoped<IOtUserClientScopeRepository, OtUserClientScopeRepository>();
        // El hook de activación (OtInvitationClientScopeActivationHook) se registra en AddIdentityInfrastructure: lo ejecuta
        // UserActivationRepository en core-api y en core-identity (Bug #15054).

        // HU #10217 — trámites de clientes OT (cross-tenant vía grants).
        services.AddScoped<IOtClientProcedureRepository, OtClientProcedureRepository>();

        // HU #10221 — motor de reglas OT (sobre ot_feature_flags) + runtime gate.
        services.AddScoped<IOtRuleRepository, OtRuleRepository>();
        services.AddScoped<IOtRuleGate, OtRuleGateService>();

        // HU #12407 — bloqueos de OT para cabezas Marca Blanca.
        services.AddScoped<ITenantTransitOfficeBlockRepository, TenantTransitOfficeBlockRepository>();

        // HU #12347 — lista efectiva de OT según jerarquía.
        services.AddScoped<IEffectiveTransitOfficeListResolver, EffectiveTransitOfficeListResolver>();

        // #2 — validación de OT habilitado por empresa en el submit de trámites.
        services.AddScoped<ITransitOfficeGrantGate, TransitOfficeGrantGate>();

        // HU #12348 / #12409 — gate de radicación (OT permitido + compañía/red activa).
        services.AddScoped<IProcedureRadicationGate, ProcedureRadicationGate>();

        // HU #10518 — enforcement runtime del ciclo de vida OT: el OT elegido debe estar
        // OPERATIVO (catálogo activo + perfil/tenant OT + tenant activo), no solo con grant.
        services.AddScoped<IOtOperabilityGate, OtOperabilityGate>();

        // Bloqueo de creación de trámites por familia (config compañía → Trámites).
        services.AddScoped<IProcedureFamilyCreationGate, ProcedureFamilyCreationGate>();

        // HU #10548 — exigibilidad de la validación de identidad según la config del OT destino.
        services.AddScoped<IIdentityValidationPolicy, IdentityValidationPolicy>();

        // HU #10602 — exigibilidad de la consulta RNMC según la config del OT destino (requires_rnmc).
        services.AddScoped<IRnmcRequirementPolicy, RnmcRequirementPolicy>();

        // HU #10760 — consultas que la compañía inhabilitó para el OT destino: el preflight las omite.
        // Eje ortogonal al anterior (el OT declara qué exige; la compañía, qué no quiere consultar).
        services.AddScoped<IConsultationRestrictionPolicy, ConsultationRestrictionPolicy>();

        // FEATURE 05 — política de bloqueo de preflight por criterio y OT: decide si un hallazgo
        // negativo (soat/rtm/estado/fines/rnmc) bloquea (rojo) o solo advierte (amarillo).
        services.AddScoped<IOtBlockingPolicyRepository, OtBlockingPolicyRepository>();
        services.AddScoped<IOtPrendaDocumentPolicyRepository, OtPrendaDocumentPolicyRepository>();
        services.AddScoped<IConsultationBlockingPolicy, ConsultationBlockingPolicy>();

        // B11 (HU #10659) — en traspaso el OT lo fija el RUNT: resuelve el OT habilitado de la
        // empresa por nombre (grants + catálogo) para poblar transit_office_id en el preflight.
        services.AddScoped<ITransitOfficeResolver, TransitOfficeResolver>();

        // HU #15301 (Épica #15203) — tarifas y opciones del motor de cotización de compañía.
        services.AddScoped<ICotizacionTarifas, Flit.Infrastructure.Cotizacion.CotizacionTarifas>();
        services.AddScoped<ISimulacionCotizacionCatalogo, Flit.Infrastructure.Cotizacion.SimulacionCotizacionCatalogo>(); // HU #15310
        services.AddScoped<ISimulacionCotizacionRastro, Flit.Infrastructure.Cotizacion.SimulacionCotizacionRastro>(); // HU #15310
        services.AddScoped<Flit.Tramites.Domain.Repositories.IProcedureInstanceQuoteRepository, ProcedureInstanceQuoteRepository>(); // HU #15304
        services.AddScoped<Flit.Tramites.Domain.Repositories.IProcedureInstanceQuoteReconciliationRepository, ProcedureInstanceQuoteReconciliationRepository>(); // HU #15312
        var opcionesCotizacion = services.AddOptions<Flit.Tramites.Application.UseCases.Cotizacion.CotizacionOpciones>()
            .Validate(o => o.Tiempos.Validos, "Cotizacion:Tiempos: cada tiempo debe ser mayor que 0 y menor que un minuto.")
            .Validate(o => o.Limites.Validos, "Cotizacion:Limites: cada tope debe ser mayor que 0.")
            .ValidateOnStart();
        if (configuration is not null)
            opcionesCotizacion.Bind(configuration.GetSection(Flit.Tramites.Application.UseCases.Cotizacion.CotizacionOpciones.SectionName));
        services.AddSingleton(sp =>
            sp.GetRequiredService<IOptions<Flit.Tramites.Application.UseCases.Cotizacion.CotizacionOpciones>>().Value);

        // Bug #13912 — DIVIPO + banderas Quipux de la secretaría destino (submit → preparado solo si integrado).
        services.AddScoped<ITransitOfficeQuipuxCanalReader, TransitOfficeQuipuxCanalReader>();

        // HU #12538 (Feature #12519) — la carga masiva resuelve el representante legal de un actor
        // con NIT contra el directorio de la empresa, con el mismo caso de uso de la precarga del wizard.
        services.AddScoped<
            Flit.Tramites.Application.BulkTramites.Processing.IBulkTramitesLegalRepresentativeDirectory,
            Tramites.BulkTramitesLegalRepresentativeDirectory>();

        // HU #10222 — prelación documental y etiquetas OT.
        services.AddScoped<IOtDocumentPrecedenceRepository, OtDocumentPrecedenceRepository>();
        services.AddScoped<IOtDocumentTagRepository, OtDocumentTagRepository>();

        // HU #12789 (Épica #12760) — invalidación masiva (un UPDATE set-based) de consolidados ante
        // cambios de configuración externos: prelación OT, escrituras/RL y firmas del baúl.
        services.AddScoped<
            Flit.Admin.Application.Consolidados.IConsolidadoInvalidacionMasiva,
            Services.ConsolidadoInvalidacionMasiva>();

        // HU #10466 — historial de improntas generadas (ADR-0022).
        services.AddScoped<IImprontaRepository, ImprontaRepository>();

        // HU #10650 (Feature #10587) — inventario de rangos de placas de preasignación.
        services.AddScoped<IPlateRangeRepository, PlateRangeRepository>();

        // HU #12203 (Feature #12201, ADR-0056-generacion-documental-standalone) — generación
        // documental SIN trámite. Repositorio tenant-scoped (WHERE tenant_id explícito; la RLS de
        // la tabla es decorativa) y los tres puertos acotados del módulo, implementados aquí para
        // que Flit.Admin.Application no tenga que nombrar ningún tipo de Flit.Tramites.* (C6):
        //   · storage    -> delega en IAttachmentStorage pasando el tenantId como agrupación
        //   · renderer   -> delega en IRuesCertificateGenerator, que NO se modifica
        //   · lookup     -> reusa RuesActorJuridicalLookup con Guid.Empty (sin instancia)
        services.AddScoped<Flit.Admin.Domain.GeneracionDocumental.IStandaloneDocumentRepository,
            Flit.Infrastructure.Persistence.Repositories.StandaloneDocumentRepository>();
        services.AddScoped<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneDocumentStorage,
            Flit.Infrastructure.Storage.StandaloneDocumentStorage>();
        services.AddScoped<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneRuesCertificateRenderer,
            Flit.Infrastructure.Documents.Standalone.StandaloneRuesCertificateRenderer>();
        services.AddScoped<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneRuesCompanyLookup,
            Flit.Infrastructure.Consultations.StandaloneRuesCompanyLookup>();
        // HU #12207 — generador del Documento de Transferencia de Dominio (QuestPDF + membrete
        // FLIT). Sin dependencias del baúl de firmas: el modo de firma vigente es MANUSCRITA.
        services.AddScoped<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneTransferGenerator,
            Flit.Infrastructure.Documents.Standalone.StandaloneTransferDocumentGenerator>();

        // HU #12206 — prellenado standalone (CF-25). Los tres adaptadores consultan y nada más: no
        // persisten documentos, no crean instancias y no evalúan ningún gate de trámite. El de
        // vehículo NO reutiliza RunPreflightPreviewHandler: un trámite activo sobre la placa no puede
        // impedir prellenar un documento.
        services.AddScoped<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneVehiclePrefill,
            Flit.Infrastructure.Consultations.StandaloneVehiclePrefillAdapter>();
        services.AddScoped<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneRuntPersonPrefill,
            Flit.Infrastructure.Consultations.StandalonePersonPrefillAdapter>();
        services.AddScoped<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneActorContactLookup,
            Flit.Infrastructure.Consultations.StandaloneActorContactLookupAdapter>();

        // HU #12210 — lotes XLSX (I3). El parser y el generador de plantilla son SIN ESTADO y van
        // singleton. Van sobre DocumentFormat.OpenXml crudo (SAX): NO se añadió ClosedXML ni EPPlus,
        // porque una dependencia nueva exige auditoría previa (regla FLIT 18).
        services.AddSingleton<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneDocumentXlsxParser,
            Flit.Infrastructure.Documents.Standalone.StandaloneDocumentXlsxParser>();
        services.AddSingleton<Flit.Admin.Application.GeneracionDocumental.Ports.IStandaloneDocumentXlsxTemplate,
            Flit.Infrastructure.Documents.Standalone.StandaloneDocumentXlsxTemplate>();
        services.AddScoped<Flit.Admin.Domain.GeneracionDocumental.IStandaloneDocumentBatchRepository,
            Flit.Infrastructure.Persistence.Repositories.StandaloneDocumentBatchRepository>();

        // Épica #14775 (HU 1.2, ADR-0091) — configuración general del muro de mensajes por trámite.
        services.AddScoped<Flit.Admin.Domain.ProcedureMessages.IProcedureMessageSettingsRepository,
            ProcedureMessageSettingsRepository>();
        services.AddScoped<Flit.Admin.Application.ProcedureMessages.GetProcedureMessageSettingsHandler>();
        services.AddScoped<Flit.Admin.Application.ProcedureMessages.UpdateProcedureMessageSettingsHandler>();

        // Épica #14775 (HU 2.1, ADR-0091) — muro de mensajes por trámite (OT y SuperAdmin).
        services.AddScoped<Flit.Tramites.Domain.ProcedureMessages.IProcedureMessageRepository,
            ProcedureMessageRepository>();

        return services;
    }
}

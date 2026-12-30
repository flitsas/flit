using Flit.Admin.Application.Auditing.GetAdminAuditLog;
using Flit.Admin.Application.Companies.CreateCompany;
using Flit.Admin.Application.Companies.ListCompanies;
using Flit.Admin.Application.Companies.SetCompanyStatus;
using Flit.Admin.Application.Companies.UpdateCompany;
using Flit.Admin.Application.Companies.Settings.GetActiveModules;
using Flit.Admin.Application.Companies.Settings.GetTenantSettings;
using Flit.Admin.Application.Companies.Settings.UpdateTenantSettings;
using Flit.Admin.Application.Companies.TransitOffices;
using Flit.Admin.Application.Companies.MandateSigners.CompanyMandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.CreateMandateSigner;
using Flit.Admin.Application.Companies.MandateSigners.DeleteMandateSigner;
using Flit.Admin.Application.Companies.MandateSigners.GetMandateSignerImpact;
using Flit.Admin.Application.Companies.MandateSigners.GetMandateSignerSignatureImage;
using Flit.Admin.Application.Companies.MandateSigners.InactivateMandateSigner;
using Flit.Admin.Application.Companies.MandateSigners.ListCompanyMandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.ListMandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.ListOtCompanies;
using Flit.Admin.Application.Companies.MandateSigners.ReactivateMandateSigner;
using Flit.Admin.Application.Companies.MandateSigners.UpdateMandateSigner;
using Flit.Admin.Application.Companies.TransitOffices.TransitBlocks.AddTransitBlock;
using Flit.Admin.Application.Companies.TransitOffices.TransitBlocks.GetTransitBlocks;
using Flit.Admin.Application.Companies.TransitOffices.TransitBlocks.RemoveTransitBlock;
using Flit.Admin.Application.Companies.TransitOffices.AddTransitGrant;
using Flit.Admin.Application.Companies.TransitOffices.CreateTransitOffice;
using Flit.Admin.Application.Companies.TransitOffices.GetOtBlockingPolicies;
using Flit.Admin.Application.Companies.TransitOffices.GetOtConsultationRestrictions;
using Flit.Admin.Application.Companies.TransitOffices.GetTenantAuditLog;
using Flit.Admin.Application.Companies.TransitOffices.GetTransitGrants;
using Flit.Admin.Application.Companies.TransitOffices.ListTransitOfficeTenants;
using Flit.Admin.Application.Companies.TransitOffices.ListTransitOfficesOperationalStatus;
using Flit.Admin.Application.Companies.TransitOffices.RemoveTransitGrant;
using Flit.Admin.Application.Companies.TransitOffices.SearchTransitOffices;
using Flit.Admin.Application.Companies.TransitOffices.SetOtBlockingPolicy;
using Flit.Admin.Application.Companies.TransitOffices.SetOtConsultationRestriction;
using Flit.Admin.Application.Companies.TransitOffices.SetTransitOfficeTenantStatus;
using Flit.Admin.Application.Companies.TransitOffices.UpdateTransitOfficeQuipuxSettings;
using Flit.Admin.Application.Companies.VehicleOwnership;
using Flit.Admin.Application.Companies.Whitelist.AddWhitelistEmails;
using Flit.Admin.Application.Companies.Whitelist.GetWhitelist;
using Flit.Admin.Application.DocumentOrderOverrides.CreateDocumentOrderOverride;
using Flit.Admin.Application.DocumentOrderOverrides.DeleteDocumentOrderOverride;
using Flit.Admin.Application.DocumentOrderOverrides.GetResolvedDocumentMatrix;
using Flit.Admin.Application.DocumentOrderOverrides.ListDocumentOrderOverrides;
using Flit.Admin.Application.DocumentOrderOverrides.UpdateDocumentOrderOverride;
using Flit.Admin.Application.DocumentRequirementOverrides.ListDocumentRequirementOverrides;
using Flit.Admin.Application.DocumentRequirementOverrides.SetDocumentRequirementOverride;
using Flit.Admin.Application.DocumentRequirements.CreateProcedureDocumentRequirement;
using Flit.Admin.Application.DocumentRequirements.DeleteProcedureDocumentRequirement;
using Flit.Admin.Application.DocumentRequirements.ListProcedureDocumentRequirements;
using Flit.Admin.Application.DocumentRequirements.PreviewInformativos;
using Flit.Admin.Application.DocumentRequirements.UpdateProcedureDocumentRequirement;
using Flit.Admin.Application.RejectionReasons;
using Flit.Admin.Application.DocumentTypes.CreateDocumentType;
using Flit.Admin.Application.DocumentTypes.DeleteDocumentType;
using Flit.Admin.Application.DocumentTypes.ListDocumentTypes;
using Flit.Admin.Application.DocumentTypes.PurgeDocumentType;
using Flit.Admin.Application.DocumentTypes.ReactivateDocumentType;
using Flit.Admin.Application.DocumentTypes.UpdateDocumentType;
using Flit.Admin.Application.GeneracionDocumental.Download;
using Flit.Admin.Application.GeneracionDocumental.GenerateRues;
using Flit.Admin.Application.GeneracionDocumental.GenerateTransferencia;
using Flit.Admin.Application.GeneracionDocumental.List;
using Flit.Admin.Application.GeneracionDocumental.Prefill;
using Flit.Admin.Application.Improntas.GenerarImpronta;
using Flit.Admin.Application.Improntas.ListImprontas;
using Flit.Admin.Application.ProcedureInstances.CreateProcedureInstance;
using Flit.Admin.Application.ProcedureSnapshots.GetProcedureDocumentRequirements;
using Flit.Admin.Application.OtProfile;
using Flit.Admin.Application.OtProfile.GetOtProfile;
using Flit.Admin.Application.OtProfile.UpdateOtFeatureFlag;
using Flit.Admin.Application.OtProfile.UpdateOtProfile;
using Flit.Admin.Application.OtRequirements.GetOtRequirements;
using Flit.Admin.Application.OtRequirements.UpdateOtRequirements;
using Flit.Admin.Application.OtWebhooks.CreateOtWebhook;
using Flit.Admin.Application.OtWebhooks.ListOtApiLogs;
using Flit.Admin.Application.OtWebhooks.ListOtWebhooks;
using Flit.Admin.Application.OtWebhooks.ProcessOtWebhookCallback;
using Flit.Admin.Application.OtWebhooks.UpdateOtWebhook;
using Flit.Admin.Application.OtClientProcedures.ApproveOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.GetOtBandejaCounters;
using Flit.Admin.Application.OtClientProcedures.GetOtBandejaHealth;
using Flit.Admin.Application.OtClientProcedures.GetOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.ListOtClientProcedures;
using Flit.Admin.Application.OtClientProcedures.RejectOtClientProcedure;
using Flit.Admin.Application.OtClientProcedures.RevokeOtClientProcedure;
using Flit.Admin.Application.OtDocumentPrecedence.ListOtDocumentPrecedence;
using Flit.Admin.Application.OtDocumentPrecedence.UpdateOtDocumentPrecedence;
using Flit.Admin.Application.OtDocumentTags.CreateOtDocumentTag;
using Flit.Admin.Application.OtDocumentTags.DeleteOtDocumentTag;
using Flit.Admin.Application.OtDocumentTags.ListOtDocumentTags;
using Flit.Admin.Application.OtRules;
using Flit.Admin.Application.OtRules.CreateOtRule;
using Flit.Admin.Application.OtRules.ListOtRules;
using Flit.Admin.Application.OtRules.UpdateOtRule;
using Flit.Admin.Domain.Companies.Settings;
using Flit.Admin.Domain.OtProfile;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.Companies.VehicleOwnership;
using Flit.Admin.Application.Banners.GetBannerImage;
using Flit.Admin.Application.Banners.ListActiveBanners;
using Flit.Admin.Application.Ict;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Admin.Application;

/// <summary>
/// Registro de los casos de uso del módulo Admin en el contenedor DI.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddAdminApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // HU #10189 — listado de compañías.
        services.AddScoped<ListCompaniesHandler>();

        // HU #13087 (Épica #12737) — pase de los clientes de integración externos. Repositorio, hasher,
        // emisor y ExternalClientAuthSettings se registran en Infrastructure.
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<Integrations.Auth.IssueExternalClientTokenHandler>();

        // HU #13088 — administración de clientes externos (SuperAdmin).
        services.AddScoped<Integrations.Clients.ListExternalClientsHandler>();
        services.AddScoped<Integrations.Clients.GetExternalClientHandler>();
        services.AddScoped<Integrations.Clients.CreateExternalClientHandler>();
        services.AddScoped<Integrations.Clients.UpdateExternalClientHandler>();
        services.AddScoped<Integrations.Clients.RegenerateExternalClientSecretHandler>();
        services.AddScoped<Integrations.Clients.UnlockExternalClientHandler>();

        // HU #14067 (Épica #14021) — integraciones externas ligadas a una compañía.
        services.AddScoped<Integrations.Clients.ListExternalIntegrationsHandler>();
        services.AddScoped<Integrations.Clients.CreateExternalIntegrationHandler>();
        services.AddScoped<Integrations.Clients.RotateExternalIntegrationSecretHandler>();
        services.AddScoped<Integrations.Clients.ChangeExternalIntegrationStateHandler>();

        // Alta de compañías (botón "Crear compañía" en la consola, #10118).
        services.AddScoped<CreateCompanyHandler>();

        // Activar/desactivar compañía (toggle de estado en el listado, #10118).
        services.AddScoped<SetCompanyStatusHandler>();

        // Editar compañía (botón "Editar" en el listado, #10118).
        services.AddScoped<UpdateCompanyHandler>();

        // HU #12412 (Feature #12366, ADR-0060 D1) — identidad de marca de la cabeza MARCA_BLANCA.
        services.AddScoped<Companies.Branding.GetBranding.GetBrandingHandler>();
        services.AddScoped<Companies.Branding.UpsertBrandingDraft.UpsertBrandingDraftHandler>();
        services.AddScoped<Companies.Branding.PublishBranding.PublishBrandingHandler>();
        services.AddScoped<Companies.Branding.RetireBranding.RetireBrandingHandler>();
        services.AddScoped<Companies.Branding.UploadBrandLogo.UploadBrandLogoHandler>();

        // HU #12345 — gestión de clientes hijos por cabeza de grupo.
        services.AddScoped<Companies.Children.CreateChildCompany.CreateChildCompanyHandler>();
        services.AddScoped<Companies.Children.UpdateChildCompany.UpdateChildCompanyHandler>();
        services.AddScoped<Companies.Children.SetChildCompanyStatus.SetChildCompanyStatusHandler>();
        services.AddScoped<Companies.Children.BulkSetChildCompanyStatus.BulkSetChildCompanyStatusHandler>();
        services.AddScoped<Companies.Children.ListChildCompanies.ListChildCompaniesHandler>();

        // HU #12355 — vínculo/desvínculo SuperAdmin.
        services.AddScoped<Companies.Hierarchy.LinkTenantParent.LinkTenantParentHandler>();
        services.AddScoped<Companies.Hierarchy.UnlinkTenantParent.UnlinkTenantParentHandler>();

        // HU #10190 — configuración operativa + audit log.
        services.AddScoped<GetTenantSettingsHandler>();
        services.AddScoped<UpdateTenantSettingsHandler>();
        services.AddSingleton<ITenantPolicyResolver, SnapshotTenantPolicyResolver>();

        // HU #12251 (Feature #12249) — flags de módulos activos del dashboard, sin AdminCompanyPolicy.
        services.AddScoped<GetActiveModulesHandler>();
        services.AddScoped<Companies.Settings.GetComparendosMetrics.GetComparendosMetricsHandler>(); // HU #14762 (ADR-0094): métricas por NIT de Comparendos
        services.AddScoped<Companies.Settings.GetComparendosMetrics.GetComparendosNitListingsHandler>(); // HU #14758 (ADR-0094): listados de comparendos y resoluciones por NIT

        // HU #10191 — interceptor propiedad vehicular + API whitelist.
        services.AddScoped<IVehicleOwnershipGuard, VehicleOwnershipGuard>();
        services.AddScoped<AddWhitelistEmailsHandler>();
        services.AddScoped<GetWhitelistHandler>();

        // HU #10192 — catálogo OT (BD) + grants + consulta audit log.
        // ITransitOfficeCatalog se registra en AddAdminInfrastructure (DbTransitOfficeCatalog).
        services.AddScoped<SearchTransitOfficesHandler>();
        // RF01 — estado operativo del catálogo OT (join catálogo + perfil + tenant).
        // ITransitOfficeOperationalStatusReader se registra en AddAdminInfrastructure.
        services.AddScoped<ListTransitOfficesOperationalStatusHandler>();
        // HU #10710 — parametrización Quipux de la secretaría DESTINO (code_divipo + banderas
        // por familia de trámite). ITransitOfficeQuipuxSettingsWriter se registra en
        // AddAdminInfrastructure.
        services.AddScoped<UpdateTransitOfficeQuipuxSettingsHandler>();
        services.AddScoped<AddTransitGrantHandler>();
        services.AddScoped<RemoveTransitGrantHandler>();
        services.AddScoped<GetTransitBlocksHandler>();
        services.AddScoped<AddTransitBlockHandler>();
        services.AddScoped<RemoveTransitBlockHandler>();

        // Refactor adminOT — alta/listado de tenants OT.
        // ITransitOfficeTenantWriteRepository se registra en AddAdminInfrastructure.
        services.AddScoped<CreateTransitOfficeHandler>();
        services.AddScoped<ListTransitOfficeTenantsHandler>();
        // HU #10518 — cambio de estado del tenant OT con auditoría atómica.
        services.AddScoped<SetTransitOfficeTenantStatusHandler>();
        services.AddScoped<GetTransitGrantsHandler>();
        services.AddScoped<GetTenantAuditLogHandler>();

        // HU #10759 — restricciones de consulta (RNMC, comparendos) por OT de la compañía.
        // IOtConsultationRestrictionRepository se registra en AddAdminInfrastructure.
        services.AddScoped<GetOtConsultationRestrictionsHandler>();
        services.AddScoped<SetOtConsultationRestrictionHandler>();

        // FEATURE 05 — política de bloqueo de preflight por criterio y OT.
        // IOtBlockingPolicyRepository se registra en AddAdminInfrastructure.
        services.AddScoped<GetOtBlockingPoliciesHandler>();
        services.AddScoped<SetOtBlockingPolicyHandler>();

        // Documento de prenda: opt-out por compañía + OT (default obligatorio).
        services.AddScoped<Flit.Admin.Application.Companies.TransitOffices.OtPrendaDocumentPolicy.GetOtPrendaDocumentPoliciesHandler>();
        services.AddScoped<Flit.Admin.Application.Companies.TransitOffices.OtPrendaDocumentPolicy.SetOtPrendaDocumentPolicyHandler>();

        // HU #10679 — consulta global (cross-tenant, SuperAdmin) del rastro unificado de
        // auditoría administrativa/seguridad. IAdminAuditLogRepository se registra en
        // AddAdminInfrastructure.
        services.AddScoped<GetAdminAuditLogHandler>();

        // ADR-0023 — mandatarios (firmantes de mandato) por OT: CRUD (RF22–RF27), regla de
        // uso RF33 y vista consolidada RF34. IMandateSignerReader/Repository → AddAdminInfrastructure.
        services.AddScoped<CreateMandateSignerHandler>();
        services.AddScoped<UpdateMandateSignerHandler>();
        services.AddScoped<InactivateMandateSignerHandler>();
        // HU #15258 — Mandatario de FLIT (solo Super Admin).
        services.AddScoped<Companies.MandateSigners.FlitSigners.FlitMandateSignerHandler>();
        services.AddScoped<Companies.MandateSigners.FlitSigners.ResendFlitMandateSignerIdentityHandler>();
        services.AddScoped<Companies.MandateSigners.FlitSigners.FlitMandatarioAssignmentHandler>();
        services.AddScoped<Companies.MandateSigners.FlitSigners.GetFlitMandatarioViewHandler>();
        services.AddScoped<ReactivateMandateSignerHandler>();
        // HU #13246/#13247 (Feature #13245) — «Reenviar validación» del mandatario y reporte de afectados.
        services.AddScoped<Companies.MandateSigners.IdentityValidation.ResendMandateSignerIdentityHandler>();
        services.AddScoped<Companies.MandateSigners.IdentityValidation.ReconcileMandateSignerIdentityHandler>();
        services.AddScoped<Companies.MandateSigners.IdentityValidation.GetMandateIdentityAffectedReportHandler>();
        // HU #13134/#13135 — permisos por origen y rol; eliminación (baja lógica) e impacto previo.
        services.AddScoped<Companies.MandateSigners.MandateSignerAccessGuard>();
        services.AddScoped<DeleteMandateSignerHandler>();
        services.AddScoped<GetMandateSignerImpactHandler>();
        services.AddScoped<ListMandateSignersHandler>();
        services.AddScoped<Companies.MandateSigners.PhysicalSignatureMigration.GetPhysicalSignatureMigrationReportHandler>();
        services.AddScoped<Companies.MandateSigners.PhysicalSignatureMigration.GetMandateLinkCollapseReportHandler>();
        services.AddScoped<Companies.MandateSigners.RepresentedAssociations.GetRepresentedAssociationImpactReportHandler>();
        services.AddScoped<Companies.MandateSigners.RepresentedAssociations.RetireRepresentedAssociationsHandler>();
        services.AddScoped<Flit.Admin.Domain.Companies.MandateSigners.IMandatarioAssociableCompanies, Companies.MandateSigners.AssociableCompanies.MandatarioAssociableCompanies>();
        services.AddScoped<GetMandateSignerSignatureImageHandler>();
        services.AddScoped<ListOtCompaniesHandler>();

        // HU #11202 — vista inversa: la COMPAÑÍA registra sus mandatarios y elige en qué organismos
        // aplican. Reusa los handlers de arriba para no duplicar operabilidad, huella ni identidad.
        services.AddScoped<ListCompanyMandateSignersHandler>();
        services.AddScoped<ListCompanyTransitOfficesHandler>();
        services.AddScoped<CreateCompanyMandateSignerHandler>();
        services.AddScoped<UpdateCompanyMandateSignerHandler>();

        // HU #10643 (ADR-0025) — baúl de firmas: CRUD SuperAdmin. ISignatureVaultReader/Repository
        // e ISignatureVaultArtifactStorage se registran en AddAdminInfrastructure.
        services.AddScoped<Companies.SignatureVault.CreateSignatureVault.CreateSignatureVaultHandler>();
        services.AddScoped<Companies.SignatureVault.ListSignatureVault.ListSignatureVaultHandler>();
        services.AddScoped<Companies.SignatureVault.GetSignatureVault.GetSignatureVaultByIdHandler>();
        services.AddScoped<Companies.SignatureVault.UpdateSignatureVault.UpdateSignatureVaultHandler>();
        services.AddScoped<Companies.SignatureVault.RevokeSignatureVault.RevokeSignatureVaultHandler>();

        // HU #10900 (ADR-0033) — resolutor de firma/identidad al guardar un representante legal
        // (precedencia baúl > identidad). ISignatureVaultReader e IRepresentativeIdentityLookup se
        // registran en AddAdminInfrastructure.
        services.AddScoped<Companies.LegalRepresentatives.ILegalRepresentativeSignatureResolver,
            Companies.LegalRepresentatives.LegalRepresentativeSignatureResolver>();

        // HU #10901 (ADR-0033) — CRUD de representantes legales por compañía (API paginada). El writer
        // comparte validación + upsert de compañía + resolución de firma/identidad + persistencia entre
        // el alta y la edición. ILegalRepresentativeReader/Repository e IProcedureTypeCatalog se
        // registran en AddAdminInfrastructure. TimeProvider ancla el "hoy" en Colombia para la vigencia.
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<Companies.LegalRepresentatives.LegalRepresentativeWriter>();
        services.AddScoped<Companies.LegalRepresentatives.CreateLegalRepresentative.CreateLegalRepresentativeHandler>();
        services.AddScoped<Companies.LegalRepresentatives.UpdateLegalRepresentative.UpdateLegalRepresentativeHandler>();
        services.AddScoped<Companies.LegalRepresentatives.ListLegalRepresentatives.ListLegalRepresentativesHandler>();
        services.AddScoped<Companies.LegalRepresentatives.GetLegalRepresentative.GetLegalRepresentativeByIdHandler>();
        services.AddScoped<Companies.LegalRepresentatives.DeleteLegalRepresentative.DeleteLegalRepresentativeHandler>();

        // HU #10902 (ADR-0033) — gestión de escrituras (PDF) con vigencia por compañía: CRUD
        // paginado SuperAdmin. IDeedReader/IDeedRepository e IDeedDocumentStorage se registran en
        // AddAdminInfrastructure.
        services.AddScoped<Companies.Deeds.CreateDeed.CreateDeedHandler>();
        services.AddScoped<Companies.Deeds.UpdateDeed.UpdateDeedHandler>();
        services.AddScoped<Companies.Deeds.ListDeeds.ListDeedsHandler>();
        services.AddScoped<Companies.Deeds.GetDeed.GetDeedByIdHandler>();
        services.AddScoped<Companies.Deeds.DeleteDeed.DeleteDeedHandler>();

        // HU #10903 (ADR-0033 §5.4) — endpoints de CONSUMO del wizard (tenant-scoped por el JWT del
        // operador): escrituras activas y vigentes del tenant + lookup de representante por NIT con
        // banderas de firma/identidad vigentes (recalculadas). Readers/lookups se registran en
        // AddAdminInfrastructure; el reloj se ancla a TimeProvider.System (hoy en Colombia).
        services.AddScoped<Companies.Deeds.ListActiveDeeds.ListActiveDeedsForTenantHandler>();
        services.AddScoped<Companies.LegalRepresentatives.FindByNit.FindRepresentativeByNitHandler>();

        // HU #11313 (Feature #11309, ADR-0042) — documentos personalizados por compañía: alta de
        // versión, confirmación (validación de integridad del PDF) y listado del historial.
        // ICompanyPersonalizedDocumentRepository/Storage e IPdfDocumentInspector se registran en
        // AddAdminInfrastructure.
        services.AddScoped<Companies.PersonalizedDocuments.PdfIntegrityValidator>();
        services.AddScoped<Companies.PersonalizedDocuments.Create.CreatePersonalizedDocumentVersionHandler>();
        services.AddScoped<Companies.PersonalizedDocuments.Confirm.ConfirmPersonalizedDocumentVersionHandler>();
        services.AddScoped<Companies.PersonalizedDocuments.List.ListPersonalizedDocumentsHandler>();

        // HU #11363 (Feature #11348) — bitácora consultable de intentos de envío. El repositorio
        // (INotificationDeliveryLogRepository) se registra en AddAdminInfrastructure.
        services.AddScoped<Companies.NotificationDeliveryLogs.List.ListNotificationDeliveryLogsHandler>();

        // HU #11314 (Feature #11309, ADR-0042) — ciclo de vida del documento personalizado:
        // reactivar una versión histórica, «volver al documento del sistema» (sin borrar nada) y
        // vista previa sin activar (presigned GET inline, ADR-0029).
        services.AddScoped<Companies.PersonalizedDocuments.Activate.ActivatePersonalizedDocumentVersionHandler>();
        services.AddScoped<Companies.PersonalizedDocuments.Deactivate.DeactivatePersonalizedDocumentHandler>();
        services.AddScoped<Companies.PersonalizedDocuments.GetView.GetPersonalizedDocumentViewHandler>();

        // HU #10468 — listado paginado/filtrable del historial de improntas (ADR-0022).
        // IImprontaRepository se registra en AddAdminInfrastructure.
        services.AddScoped<ListImprontasHandler>();

        // HU #10193 — catálogo de tipos de documento (CRUD SuperAdmin).
        services.AddScoped<CreateDocumentTypeHandler>();
        services.AddScoped<ListDocumentTypesHandler>();
        services.AddScoped<UpdateDocumentTypeHandler>();
        services.AddScoped<DeleteDocumentTypeHandler>();
        services.AddScoped<PurgeDocumentTypeHandler>();
        services.AddScoped<ReactivateDocumentTypeHandler>();

        // HU #12239 (Feature #12236) -- CRUD de banners promocionales (admin.banners, ADR-0058).
        // IBannerRepository e IBannerImageStorage se registran en Flit.Infrastructure.AddAdminInfrastructure.
        services.AddScoped<Banners.CreateBanner.CreateBannerHandler>();
        services.AddScoped<Banners.UpdateBanner.UpdateBannerHandler>();
        services.AddScoped<Banners.ListBanners.ListBannersHandler>();
        services.AddScoped<Banners.SetBannerActive.SetBannerActiveHandler>();
        services.AddScoped<Banners.DeleteBanner.DeleteBannerHandler>();

        // Causales de rechazo — catálogo global (CRUD SuperAdmin). Sustituye al motivo escrito a
        // mano como dato agregable del reporte de motivos del organismo y de la empresa.
        services.AddScoped<ListRejectionReasonsHandler>();
        services.AddScoped<CreateRejectionReasonHandler>();
        services.AddScoped<UpdateRejectionReasonHandler>();
        services.AddScoped<SetRejectionReasonActiveHandler>();

        // Feature #14374 (Épica #14297): marca del portal Persona Natural de cada organismo.
        services.AddScoped<Companies.TransitOffices.PortalMarca.PortalMarcaAdminHandler>();
        services.AddScoped<Companies.TransitOffices.PortalMarca.PortalMarcaImagenHandler>();
        services.AddScoped<Companies.TransitOffices.PortalMarca.PortalMarcaPuntoHandler>();

        // Reportes del organismo de tránsito: hasta ahora el módulo de reportes solo existía para
        // la empresa gestora, y el organismo operaba sin ningún instrumento propio.
        services.AddScoped<OtMetrics.GetOtOperationalPanelHandler>();
        services.AddScoped<OtMetrics.GetOtPerformanceHandler>();
        services.AddScoped<OtMetrics.GetOtRejectionReasonsHandler>();
        services.AddScoped<OtMetrics.GetOtDrilldownHandler>();
        services.AddScoped<OtMetrics.GetOtReportHandler>();
        services.AddScoped<OtMetrics.ListOtClientCompaniesHandler>();
        services.AddScoped<OtMetrics.GetOtClientsByFamilyHandler>();
        services.AddScoped<OtMetrics.GetOtReviewersReportHandler>();
        services.AddScoped<OtMetrics.ListOtReviewerOptionsHandler>();

        // Consultas propias: el usuario del organismo arma su búsqueda, la guarda y la exporta.
        services.AddScoped<OtQueries.ExecuteOtQueryHandler>();
        services.AddScoped<OtQueries.GetOtQueryFieldsHandler>();
        services.AddScoped<OtQueries.ListOtSavedQueriesHandler>();
        services.AddScoped<OtQueries.SaveOtQueryHandler>();
        services.AddScoped<OtQueries.DeleteOtSavedQueryHandler>();

        // HU #10195 — asociación de documentos a tipos de trámite (CRUD SuperAdmin).
        services.AddScoped<CreateProcedureDocumentRequirementHandler>();
        services.AddScoped<ListProcedureDocumentRequirementsHandler>();
        services.AddScoped<UpdateProcedureDocumentRequirementHandler>();
        services.AddScoped<DeleteProcedureDocumentRequirementHandler>();

        // HU #10196 — overrides de orden documental (OT/Cliente) + matriz resuelta.
        services.AddScoped<CreateDocumentOrderOverrideHandler>();
        services.AddScoped<ListDocumentOrderOverridesHandler>();
        services.AddScoped<UpdateDocumentOrderOverrideHandler>();
        services.AddScoped<DeleteDocumentOrderOverrideHandler>();
        services.AddScoped<GetResolvedDocumentMatrixHandler>();

        // HU #10198 — obligatoriedad documental por OT (3 estados, granular solo para OT).
        services.AddScoped<SetDocumentRequirementOverrideHandler>();
        services.AddScoped<ListDocumentRequirementOverridesHandler>();

        // Preview informativo de documentos (paso 1 wizard, sin instancia).
        services.AddScoped<PreviewDocumentosInformativosHandler>();

        // HU #10197 — alta de trámite con snapshot documental inmutable + lectura del snapshot.
        services.AddScoped<CreateProcedureInstanceHandler>();
        services.AddScoped<GetProcedureDocumentRequirementsHandler>();

        // HU #10215 — perfil OT, modo Dashboard/QX y feature flags.
        services.AddScoped<GetOtProfileHandler>();
        services.AddScoped<UpdateOtProfileHandler>();
        services.AddScoped<UpdateOtFeatureFlagHandler>();
        services.AddScoped<IQuipuxReadOnlyGuard, QuipuxReadOnlyGuard>();

        // HU #10546 — requisitos configurables por OT (RNMC, ruta de placa, validación de identidad).
        services.AddScoped<GetOtRequirementsHandler>();
        services.AddScoped<UpdateOtRequirementsHandler>();

        // HU #10216 — webhooks OT y bitácora API.
        services.AddScoped<CreateOtWebhookHandler>();
        services.AddScoped<UpdateOtWebhookHandler>();
        services.AddScoped<ListOtApiLogsHandler>();
        services.AddScoped<ListOtWebhooksHandler>();
        services.AddScoped<ProcessOtWebhookCallbackHandler>();

        // HU #10217 — trámites de clientes OT (tenant admin).
        services.AddScoped<ListOtClientProceduresHandler>();
        services.AddScoped<GetOtBandejaFilterFieldsHandler>();
        services.AddScoped<GetOtClientProcedureHandler>();
        services.AddScoped<ApproveOtClientProcedureHandler>();
        services.AddScoped<RejectOtClientProcedureHandler>();
        // HU #12166 (Feature #12156) — el OT revoca su propia aprobación.
        services.AddScoped<RevokeOtClientProcedureHandler>();
        // HU #10540 (R09) — diagnóstico de bandeja OT (entregados con/sin grant).
        services.AddScoped<GetOtBandejaHealthHandler>();
        services.AddScoped<GetOtBandejaCountersHandler>();
        services.AddScoped<Flit.Admin.Application.OtClientScopes.SetOtUserClientScopeHandler>();
        services.AddScoped<Flit.Admin.Application.OtClientScopes.ValidateOtInvitationClientScopeHandler>();
        services.AddScoped<Flit.Admin.Application.OtClientScopes.GetOtUserClientScopeHandler>();
        services.AddScoped<Flit.Admin.Application.OtClientScopes.ListOtClientCompaniesHandler>();

        // HU #10221 — motor de reglas AND/OR.
        services.AddScoped<CreateOtRuleHandler>();
        services.AddScoped<UpdateOtRuleHandler>();
        services.AddScoped<ListOtRulesHandler>();

        // HU #10222 — prelación documental y etiquetas.
        services.AddScoped<ListOtDocumentPrecedenceHandler>();
        services.AddScoped<UpdateOtDocumentPrecedenceHandler>();
        services.AddScoped<CreateOtDocumentTagHandler>();
        services.AddScoped<DeleteOtDocumentTagHandler>();
        services.AddScoped<ListOtDocumentTagsHandler>();

        // HU #10467 — generación/persistencia/entrega del PDF de impronta (Kyverum RUNT).
        // IImprontaExternalClient (HU #10465) e IImprontaRepository (HU #10466) se registran en
        // Flit.Infrastructure (InfrastructureExtensions/AddAdminInfrastructure).
        services.AddScoped<GenerarImprontaHandler>();

        // HU #12203 (Feature #12201) — generación documental SIN trámite. Los puertos
        // (IStandaloneDocumentStorage / IStandaloneRuesCertificateRenderer /
        // IStandaloneRuesCompanyLookup) y el repositorio se registran en
        // Flit.Infrastructure.AddAdminInfrastructure.
        services.AddScoped<GenerateRuesDocumentHandler>();
        services.AddScoped<PreviewRuesCompanyHandler>();

        // HU #12204 (Feature #12201) — historial tenant-scoped y redescarga presignada auditada.
        services.AddScoped<ListStandaloneDocumentsHandler>();
        services.AddScoped<GetStandaloneDocumentDownloadHandler>();

        // HU #12206 (Feature #12201) — fachadas standalone de prellenado (CF-25). Ninguno de estos
        // handlers recibe repositorio ni storage: el prellenado NO persiste. Los puertos
        // (IStandaloneVehiclePrefill / IStandaloneRuntPersonPrefill / IStandaloneActorContactLookup)
        // se registran en Flit.Infrastructure.AddAdminInfrastructure; el directorio de representantes
        // (ILegalRepresentativeReader) ya está registrado para el módulo de compañías.
        services.AddScoped<PrefillVehiculoHandler>();
        services.AddScoped<PrefillPersonaJuridicaHandler>();
        services.AddScoped<PrefillPersonaNaturalHandler>();

        // HU #12207 (Feature #12201) — Documento de Transferencia de Dominio, escenario A. La
        // política de validaciones (TransferValidationPolicy) es una función pura sin estado y no
        // se registra: HU-06 la extiende con VB-B-*, VB-C-* y VB-07 en ese mismo archivo. El puerto
        // IStandaloneTransferGenerator se registra en Flit.Infrastructure; NO se inyecta ningún
        // lector del baúl de firmas (modo MANUSCRITA fijo, anexo §9.0).
        services.AddScoped<GenerateTransferenciaHandler>();

        // HU #12210 (Feature #12201, I3) — carga masiva XLSX. El runner del lote se registra scoped
        // porque arrastra repositorios y handlers scoped; el BackgroundService de Infrastructure
        // abre un scope por ciclo y lo resuelve ahí. Los puertos del parser y de la plantilla se
        // registran en Flit.Infrastructure.AddAdminInfrastructure.
        services.AddScoped<GeneracionDocumental.Batches.CreateBatchHandler>();
        services.AddScoped<GeneracionDocumental.Batches.StandaloneDocumentBatchRunner>();

        // HU #12211 (Feature #12201, I3) — seguimiento del lote y descarga ZIP. Los tres consultan
        // por tenant y ninguno persiste nada: el ZIP se arma contra el cuerpo de la respuesta y no
        // llega a storage ni a base de datos (CF-15).
        services.AddScoped<GeneracionDocumental.Batches.GetBatchStatusHandler>();
        services.AddScoped<GeneracionDocumental.Batches.ListBatchItemsHandler>();
        services.AddScoped<GeneracionDocumental.Batches.DownloadBatchZipHandler>();

        // HU #12240 (Feature #12236, Feature #12231) — banners: endpoint publico de banners
        // activos + imagen por streaming con ETag. Sin filtro de tenant (ADR-0058).
        services.AddScoped<ListActiveBannersHandler>();
        services.AddScoped<GetBannerImageHandler>();

        // HU #12512 — GET/PUT SuperAdmin de ict.job_settings (cadencia ICT en caliente).
        services.AddScoped<GetIctJobSettingsHandler>();
        services.AddScoped<SaveIctJobSettingsHandler>();

        // HU #12513 — catálogo de jobs ICT + último run (sin PII).
        services.AddScoped<GetIctJobCatalogHandler>();
        services.AddScoped<GetIctJobRunsHandler>();

        // HU #14071 (Feature J, Épica #14021) — tarifas del portal de Persona Natural (SuperAdmin Plataforma).
        services.AddScoped<Plataforma.PersonaNatural.ListarTarifasPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.HistorialTarifaPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.TarifaVigentePnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.VersionarTarifasPnHandler>();
        // HU #14388 (Feature #14387, Épica #14297) — los mismos precios vistos desde el dashboard del organismo.
        services.AddScoped<Plataforma.PersonaNatural.ListarTarifasOtHandler>();
        services.AddScoped<Plataforma.PersonaNatural.HistorialTarifaOtHandler>();
        services.AddScoped<Plataforma.PersonaNatural.TiposTarifaOtHandler>();
        services.AddScoped<Plataforma.PersonaNatural.VersionarTarifasOtHandler>();
        // HU #14393 (Feature #14392, Épica #14297) — medios de pago y switches de cobro del portal.
        services.AddScoped<Plataforma.PersonaNatural.LeerCobroPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.GuardarMedioCobroPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.GuardarSwitchCobroPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.LeerVentanaAnulacionCajaHandler>();
        services.AddScoped<Plataforma.PersonaNatural.GuardarVentanaAnulacionCajaHandler>();
        services.AddScoped<Plataforma.PersonaNatural.HistorialVentanaAnulacionCajaHandler>();
        // HU #14397 / #14398 (Feature #14396, Épica #14297) — reporte de los trámites del portal y su Excel.
        services.AddScoped<Plataforma.PersonaNatural.ListarReportePortalHandler>();
        services.AddScoped<Plataforma.PersonaNatural.ExportarReportePortalHandler>();
        // HU #14072 — configuración del portal: parámetros, organismos y lista blanca de tipos.
        services.AddScoped<Plataforma.PersonaNatural.ParametrosPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.OrganismosPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.CanalPuntoPnHandler>();
        services.AddScoped<Plataforma.PersonaNatural.TiposPnHandler>();
        // HU #14073 — contenido del portal: preguntas, banners, enlaces y publicación.
        services.AddScoped<Plataforma.PersonaNatural.ContenidoPnHandler>();

        // Feature #13508 (HU #13509 / #13512) — configuración multi-proveedor IA (SuperAdmin Plataforma).
        services.AddScoped<Plataforma.Ai.ListAiToolsHandler>();
        services.AddScoped<Plataforma.Ai.GetAiToolSettingsHandler>();
        services.AddScoped<Plataforma.Ai.SaveAiToolSettingsHandler>();
        services.AddScoped<Plataforma.Ai.ActivateAiProviderHandler>();
        services.AddScoped<Plataforma.Ai.ListAiProviderTransitionsHandler>();
        services.AddScoped<Plataforma.Ai.ListAiFailoverAlertsHandler>();
        services.AddScoped<Plataforma.Ai.AcknowledgeAiFailoverAlertHandler>();

        // Épica #14644 (HU #14648) — contingencia de proveedor RUNT (Super Admin FLIT, permiso runt_contingency.manage).
        services.AddScoped<Plataforma.RuntContingency.GetRuntContingencyHandler>();
        services.AddScoped<Plataforma.RuntContingency.SaveRuntContingencyHandler>();

        // Épica #14676 (HU #15009) — interruptor de OCR y límite de zip de la carga masiva (Super Admin FLIT, permiso carga_documentos_ocr.manage).
        services.AddScoped<Plataforma.CargaDocumentosOcr.GetCargaDocumentosOcrHandler>();
        services.AddScoped<Plataforma.CargaDocumentosOcr.SaveCargaDocumentosOcrHandler>();

        // HU #15289 (Épica #15203) — catálogo canónico de clases de tarifario y mapeos RUNT/OT.
        services.AddScoped<Plataforma.VehicleTariff.ListVehicleTariffClassesHandler>();
        services.AddScoped<Plataforma.VehicleTariff.CreateVehicleTariffClassHandler>();
        services.AddScoped<Plataforma.VehicleTariff.UpdateVehicleTariffClassHandler>();
        services.AddScoped<Plataforma.VehicleTariff.ListRuntVehicleClassMapsHandler>();
        services.AddScoped<Plataforma.VehicleTariff.UpsertRuntVehicleClassMapsHandler>();
        services.AddScoped<Plataforma.VehicleTariff.ListTransitOfficeVehicleClassMapsHandler>();
        services.AddScoped<Plataforma.VehicleTariff.UpsertTransitOfficeVehicleClassMapsHandler>();

        // HU #15290 (Épica #15203) — cadena RUNT → canónico → mapa OT para el tarifario.
        services.AddScoped<Flit.Admin.Domain.Plataforma.VehicleTariff.IVehicleTariffClassResolver,
            Plataforma.VehicleTariff.VehicleTariffClassResolver>();

        // HU #15292 (Épica #15203) — crear año tarifario vacío y marcar impuesto/semaforización.
        services.AddScoped<Plataforma.CompanyTariff.ListCompanyTariffYearsHandler>();
        services.AddScoped<Plataforma.CompanyTariff.CreateCompanyTariffYearHandler>();
        services.AddScoped<Plataforma.CompanyTariff.UpsertTransitOfficeYearSettingsHandler>();

        // HU #15293 (Épica #15203) — preview y confirmación de plantilla de 21 columnas.
        services.AddScoped<Plataforma.OtTariff.DownloadOtTariffTemplateHandler>();
        services.AddScoped<Plataforma.OtTariff.PreviewOtTariffImportHandler>();
        services.AddScoped<Plataforma.OtTariff.ConfirmOtTariffImportHandler>();
        services.AddScoped<Plataforma.OtTariff.ListOtTariffImportsHandler>();
        services.AddScoped<Plataforma.OtTariff.GetOtTariffImportHandler>();

        // HU #15316 (Épica #15203) — cobros adicionales por organismo y año.
        services.AddScoped<Plataforma.OtTariff.ListOtAdditionalChargesHandler>();
        services.AddScoped<Plataforma.OtTariff.CreateOtAdditionalChargeHandler>();
        services.AddScoped<Plataforma.OtTariff.UpdateOtAdditionalChargeHandler>();
        services.AddScoped<Plataforma.OtTariff.RetireOtAdditionalChargeHandler>();

        // HU #15294 y #15317 (Épica #15203) — consultar y mantener filas, y lookup cotizable.
        services.AddScoped<Plataforma.OtTariff.ListOtTariffRowsHandler>();
        services.AddScoped<Plataforma.OtTariff.PatchOtTariffRowTotalHandler>();
        services.AddScoped<Plataforma.OtTariff.CreateOtTariffRowHandler>();
        services.AddScoped<Plataforma.OtTariff.UpdateOtTariffRowHandler>();
        services.AddScoped<Plataforma.OtTariff.RetireOtTariffRowHandler>();
        services.AddScoped<Plataforma.OtTariff.GetOtTariffOptionsHandler>();
        services.AddScoped<Flit.Admin.Domain.Plataforma.OtTariff.IOtTariffQuoteLookup,
            Plataforma.OtTariff.OtTariffQuoteLookup>();

        // HU #15297 (Épica #15203) — servicio FLIT por compañía, tipo y año.
        services.AddScoped<Plataforma.FlitService.GetFlitServiceTariffYearHandler>();
        services.AddScoped<Plataforma.FlitService.UpdateFlitServiceTariffsHandler>();

        // HU #15298 (Épica #15203) — tramos de cilindraje y primas SOAT.
        services.AddScoped<Plataforma.Soat.ListSoatBandsHandler>();
        services.AddScoped<Plataforma.Soat.CreateSoatBandHandler>();
        services.AddScoped<Plataforma.Soat.UpdateSoatBandHandler>();
        services.AddScoped<Plataforma.Soat.GetSoatTariffYearHandler>();
        services.AddScoped<Plataforma.Soat.UpdateSoatTariffsHandler>();

        return services;
    }
}

using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Analytics;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Entities.Integrations;
using Flit.Infrastructure.Persistence.Entities.Platform;
using Flit.Infrastructure.Persistence.Entities.Quipux;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Infrastructure.Persistence.Entities.Tramites;
using Flit.Modules.Quipux.Domain.Envios;
using Flit.Modules.Quipux.Domain.Trazabilidad;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.RevocationRequests;
using Flit.Tramites.Domain.ReturnRequests;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Flit.Platform.Sdk.IaConsumo;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Flit.Infrastructure.Persistence;

public sealed class FlitDbContext(DbContextOptions<FlitDbContext> options)
    : DbContext(options), IDataProtectionKeyContext, IIdentityDb, IOtClientScopeDb
{
    // Epic #13217 (HU #13231): en core-api, los repositorios de identidad usan este mismo contexto vía IIdentityDb.
    DbSet<Entities.Admin.NotificationDeliveryLogEntity> IIdentityDb.NotificationDeliveryLogs => NotificationDeliveryLogs;

    /// <summary>
    /// HU #12797 (F2) — acciones diferidas al fin de la transacción ambiente gestionada (borrados del
    /// reemplazo seguro del consolidado, bitácora de fallos). No es un mapeo: EF no lo toca.
    /// </summary>
    internal AccionesPostTransaccion AccionesPostTransaccion { get; } = new();

    public DbSet<Tenant> Tenants => Set<Tenant>();

    // HU #12323 (ADR-0057) — interruptores globales de la jerarquía y bitácora append-only del
    // vínculo padre-hija. La bitácora la escribe solo el trigger tr_tenants_hierarchy_audit.
    public DbSet<HierarchySwitch> HierarchySwitches => Set<HierarchySwitch>();

    public DbSet<TenantHierarchyAuditEntry> TenantHierarchyAuditEntries => Set<TenantHierarchyAuditEntry>();

    // Keyring de ASP.NET Data Protection persistido en Postgres (HU #10233): compartido entre
    // réplicas y estable entre reinicios, para poder descifrar el secreto HMAC del webhook Kyverum.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<User> Users => Set<User>();

    public DbSet<UserCredential> UserCredentials => Set<UserCredential>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    public DbSet<UserTempSuspension> UserTempSuspensions => Set<UserTempSuspension>();

    public DbSet<SessionActivity> SessionActivities => Set<SessionActivity>();

    public DbSet<SessionPolicySetting> SessionPolicySettings => Set<SessionPolicySetting>();

    // ── Seguridad / RBAC (develop) ────────────────────────────────────────────
    public DbSet<SecurityModule> SecurityModules => Set<SecurityModule>();

    public DbSet<RbacAction> RbacActions => Set<RbacAction>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<RoleGrant> RoleGrants => Set<RoleGrant>();

    public DbSet<UserRoleAssignment> UserRoleAssignments => Set<UserRoleAssignment>();

    public DbSet<UserInvitation> UserInvitations => Set<UserInvitation>();

    // HU #10506 — soporte multi-rol: tabla puente N:M invitación-roles.
    public DbSet<InvitationRole> InvitationRoles => Set<InvitationRole>();

    public DbSet<TenantOperationalPolicy> TenantOperationalPolicies => Set<TenantOperationalPolicy>();

    public DbSet<TenantConfigAuditLog> TenantConfigAuditLogs => Set<TenantConfigAuditLog>();

    public DbSet<TenantWhitelistUser> TenantWhitelistUsers => Set<TenantWhitelistUser>();

    public DbSet<TenantTransitOfficeGrant> TenantTransitOfficeGrants => Set<TenantTransitOfficeGrant>();

    public DbSet<OtUserClientScopeEntity> OtUserClientScopes => Set<OtUserClientScopeEntity>();

    public DbSet<OtUserClientScopeClientEntity> OtUserClientScopeClients => Set<OtUserClientScopeClientEntity>();

    public DbSet<OtInvitationClientScopeClientEntity> OtInvitationClientScopeClients => Set<OtInvitationClientScopeClientEntity>();
    public DbSet<OtInvitationClientScopeEntity> OtInvitationClientScopes => Set<OtInvitationClientScopeEntity>();

    /// <summary>HU #12407 — bloqueos de OT para cabezas Marca Blanca.</summary>
    public DbSet<TenantTransitOfficeBlock> TenantTransitOfficeBlocks => Set<TenantTransitOfficeBlock>();

    /// <summary>HU #12348 — rechazos auditados al crear trámite.</summary>
    public DbSet<ProcedureRadicationGateDenial> ProcedureRadicationGateDenials =>
        Set<ProcedureRadicationGateDenial>();

    /// <summary>
    /// HU #12361 — auditoría append-only del acceso consolidado de una cabeza de red a datos de sus
    /// hijos (<c>tramites.network_access_audit</c>). Se escribe solo vía <c>NetworkAccessAuditWriter</c>.
    /// </summary>
    public DbSet<NetworkAccessAuditEntry> NetworkAccessAuditEntries => Set<NetworkAccessAuditEntry>();

    // HU #10759 — restricciones de consulta (RNMC, comparendos) por OT de la compañía.
    public DbSet<TenantTransitOfficeConsultationRestriction> TenantTransitOfficeConsultationRestrictions =>
        Set<TenantTransitOfficeConsultationRestriction>();

    // FEATURE 05 — política de bloqueo de preflight (soat/rtm/estado/fines/rnmc) por OT de la compañía.
    public DbSet<TenantTransitOfficeBlockingPolicy> TenantTransitOfficeBlockingPolicies =>
        Set<TenantTransitOfficeBlockingPolicy>();

    /// <summary>
    /// Opt-out de documento de prenda obligatorio por compañía + OT.
    /// Ausencia de fila = obligatorio; <c>document_optional=true</c> = opcional.
    /// </summary>
    public DbSet<TenantTransitOfficePrendaDocumentPolicy> TenantTransitOfficePrendaDocumentPolicies =>
        Set<TenantTransitOfficePrendaDocumentPolicy>();

    // ── Admin OT — mandatarios (firmantes de mandato) y sus compañías (ADR-0023) ──
    public DbSet<MandateSigner> MandateSigners => Set<MandateSigner>();

    public DbSet<MandateSignerCompany> MandateSignerCompanies => Set<MandateSignerCompany>();

    /// <summary>
    /// HU #11201 — organismos donde aplica cada mandatario. Fuente de verdad desde este cambio;
    /// <c>MandateSigner.TransitOfficeId</c> queda como organismo primario para compatibilidad.
    /// </summary>
    public DbSet<Entities.Admin.FlitMandataryAssignment> FlitMandataryAssignments =>
        Set<Entities.Admin.FlitMandataryAssignment>();

    public DbSet<MandateSignerTransitOffice> MandateSignerTransitOffices =>
        Set<MandateSignerTransitOffice>();

    /// <summary>
    /// Empresas representadas para las que firma cada mandatario, por organismo. Distinto de
    /// <see cref="MandateSignerCompanies"/>, que lleva la compañía GESTORA.
    /// </summary>
    public DbSet<MandateSignerRepresentedCompany> MandateSignerRepresentedCompanies =>
        Set<MandateSignerRepresentedCompany>();

    /// <summary>HU #13177 — compañías de FLIT (por tenant) a las que se asocia cada mandatario, por organismo.</summary>
    public DbSet<MandateSignerAssociatedCompany> MandateSignerAssociatedCompanies =>
        Set<MandateSignerAssociatedCompany>();

    // ── Admin OT — configuración de mandato por OT (ADR-0036, HU #10912) ───────────
    public DbSet<TransitOfficeMandateConfigEntity> TransitOfficeMandateConfigs =>
        Set<TransitOfficeMandateConfigEntity>();

    /// <summary>Personalización por formato de contrato de mandato (HU #13169).</summary>
    public DbSet<MandateFormatSettingEntity> MandateFormatSettings => Set<MandateFormatSettingEntity>();

    /// <summary>Versiones inmutables de la plantilla de cada formato (HU #13169).</summary>
    public DbSet<MandateFormatVersionEntity> MandateFormatVersions => Set<MandateFormatVersionEntity>();

    /// <summary>Tipo de mandato (3) por compañía gestora × OT.</summary>
    public DbSet<CompanyOtMandateRuleEntity> CompanyOtMandateRules =>
        Set<CompanyOtMandateRuleEntity>();

    // ── Admin Compañías — baúl de firmas precargadas (HU #10642, ADR-0025) ─────────
    public DbSet<SignatureVaultEntity> SignatureVault => Set<SignatureVaultEntity>();

    // ── Admin Compañías — representantes legales por compañía + escrituras (HU #10900, ADR-0033) ──
    public DbSet<RepresentedCompanyEntity> RepresentedCompanies => Set<RepresentedCompanyEntity>();

    public DbSet<CompanyLegalRepresentativeEntity> CompanyLegalRepresentatives =>
        Set<CompanyLegalRepresentativeEntity>();

    public DbSet<CompanyLegalRepresentativeProcedureTypeEntity> CompanyLegalRepresentativeProcedureTypes =>
        Set<CompanyLegalRepresentativeProcedureTypeEntity>();

    // Puente representante ↔ compañía (HU #10932, Feature #10929): representante multiempresa.
    public DbSet<LegalRepresentativeCompanyEntity> LegalRepresentativeCompanies =>
        Set<LegalRepresentativeCompanyEntity>();

    public DbSet<CompanyDeedEntity> CompanyDeeds => Set<CompanyDeedEntity>();

    public DbSet<CompanyDeedCompanyEntity> CompanyDeedCompanies => Set<CompanyDeedCompanyEntity>();

    // HU #11313 (Feature #11309, ADR-0042) — versiones de documento personalizado por compañía.
    public DbSet<CompanyPersonalizedDocumentEntity> CompanyPersonalizedDocuments => Set<CompanyPersonalizedDocumentEntity>();

    /// <summary>HU #14642 — overrides manuales de respuesta de conductor RUNT por tenant (SuperAdmin).</summary>
    public DbSet<TenantRuntPersonOverrideEntity> TenantRuntPersonOverrides => Set<TenantRuntPersonOverrideEntity>();

    // HU #12412 (Feature #12366, Épica #12237, ADR-0060 D1) — identidad de marca de la cabeza
    // MARCA_BLANCA (borrador + publicada) y versiones de su logotipo.
    public DbSet<TenantBrandingEntity> TenantBrandings => Set<TenantBrandingEntity>();

    public DbSet<TenantBrandLogoEntity> TenantBrandLogos => Set<TenantBrandLogoEntity>();

    // HU #12416 (Feature #12368, Épica #12237, ADR-0060 D1/D2) — dominio dedicado de la red MARCA_BLANCA
    // y la vista de solo lectura con los dominios que resuelven red (resolutor por host, CORS).
    public DbSet<TenantDomainEntity> TenantDomains => Set<TenantDomainEntity>();

    public DbSet<ActiveNetworkDomainView> ActiveNetworkDomains => Set<ActiveNetworkDomainView>();

    public DbSet<TransitOffice> TransitOffices => Set<TransitOffice>();

    public DbSet<VehicleColor> VehicleColors => Set<VehicleColor>();

    public DbSet<VehicleBodywork> VehicleBodyworks => Set<VehicleBodywork>();

    /// <summary>Catálogo global de tipos de servicio del vehículo (sección 18 del FUR, ADR-0019).</summary>
    public DbSet<VehicleServiceType> VehicleServiceTypes => Set<VehicleServiceType>();

    /// <summary>HU #15289 — clases canónicas de tarifario de compañía (<c>catalogs.vehicle_tariff_classes</c>).</summary>
    public DbSet<VehicleTariffClass> VehicleTariffClasses => Set<VehicleTariffClass>();

    /// <summary>HU #15289 — mapa clase RUNT → canónico (<c>catalogs.runt_vehicle_class_maps</c>).</summary>
    public DbSet<RuntVehicleClassMap> RuntVehicleClassMaps => Set<RuntVehicleClassMap>();

    /// <summary>HU #15289 — mapa etiqueta OT → canónico (<c>catalogs.transit_office_vehicle_class_maps</c>).</summary>
    public DbSet<TransitOfficeVehicleClassMap> TransitOfficeVehicleClassMaps => Set<TransitOfficeVehicleClassMap>();

    /// <summary>HU #15292 — cabecera de año tarifario de compañía (<c>admin.company_tariff_years</c>).</summary>
    public DbSet<CompanyTariffYear> CompanyTariffYears => Set<CompanyTariffYear>();

    /// <summary>HU #15292 — flag impuesto/semaforización por organismo × año (<c>admin.transit_office_year_settings</c>).</summary>
    public DbSet<TransitOfficeYearSettings> TransitOfficeYearSettings => Set<TransitOfficeYearSettings>();

    /// <summary>HU #15293 — códigos de trámite de plantilla OT (<c>catalogs.ot_tariff_procedure_codes</c>).</summary>
    public DbSet<OtTariffProcedureCode> OtTariffProcedureCodes => Set<OtTariffProcedureCode>();

    /// <summary>HU #15293 — lotes de importación de plantilla OT (<c>admin.transit_office_tariff_imports</c>).</summary>
    public DbSet<TransitOfficeTariffImport> TransitOfficeTariffImports => Set<TransitOfficeTariffImport>();

    /// <summary>HU #15293 — filas de plantilla de 21 columnas (<c>admin.transit_office_tariff_rows</c>).</summary>
    public DbSet<TransitOfficeTariffRow> TransitOfficeTariffRows => Set<TransitOfficeTariffRow>();

    /// <summary>HU #15316 — cobros adicionales por organismo × año (<c>admin.transit_office_additional_charges</c>).</summary>
    public DbSet<TransitOfficeAdditionalCharge> TransitOfficeAdditionalCharges => Set<TransitOfficeAdditionalCharge>();

    /// <summary>HU #15298 — tramos de cilindraje SOAT (<c>catalogs.soat_displacement_bands</c>).</summary>
    public DbSet<Flit.Admin.Domain.Plataforma.Soat.SoatDisplacementBand> SoatDisplacementBands =>
        Set<Flit.Admin.Domain.Plataforma.Soat.SoatDisplacementBand>();

    /// <summary>HU #15298 — primas de renovación SOAT (<c>admin.soat_renewal_tariffs</c>).</summary>
    public DbSet<Flit.Admin.Domain.Plataforma.Soat.SoatRenewalTariff> SoatRenewalTariffs =>
        Set<Flit.Admin.Domain.Plataforma.Soat.SoatRenewalTariff>();

    /// <summary>HU #15297 — servicio FLIT por compañía (<c>admin.company_flit_service_tariffs</c>).</summary>
    public DbSet<Flit.Admin.Domain.Plataforma.FlitService.CompanyFlitServiceTariff> CompanyFlitServiceTariffs =>
        Set<Flit.Admin.Domain.Plataforma.FlitService.CompanyFlitServiceTariff>();

    /// <summary>HU #15304 — cotizaciones del trámite (<c>tramites.procedure_instance_quotes</c>).</summary>
    public DbSet<ProcedureInstanceQuote> ProcedureInstanceQuotes =>
        Set<ProcedureInstanceQuote>();

    /// <summary>HU #15304 — rubros de la cotización (<c>tramites.procedure_instance_quote_lines</c>).</summary>
    public DbSet<ProcedureInstanceQuoteLine> ProcedureInstanceQuoteLines =>
        Set<ProcedureInstanceQuoteLine>();

    /// <summary>HU #15304 — comparendos de la cotización (<c>tramites.procedure_instance_quote_fines</c>).</summary>
    public DbSet<ProcedureInstanceQuoteFine> ProcedureInstanceQuoteFines =>
        Set<ProcedureInstanceQuoteFine>();

    /// <summary>HU #15312 — conciliaciones con la factura del organismo (<c>tramites.procedure_instance_quote_reconciliations</c>).</summary>
    public DbSet<ProcedureInstanceQuoteReconciliation> ProcedureInstanceQuoteReconciliations =>
        Set<ProcedureInstanceQuoteReconciliation>();

    /// <summary>
    /// Catálogo global de causales de rechazo (SuperAdmin). Sustituye al motivo escrito a mano
    /// como dato agregable del reporte de motivos.
    /// </summary>
    public DbSet<RejectionReason> RejectionReasons => Set<RejectionReason>();

    /// <summary>Causales marcadas por el organismo en cada evento de rechazo.</summary>
    public DbSet<ProcedureInstanceRejectionReason> ProcedureInstanceRejectionReasons =>
        Set<ProcedureInstanceRejectionReason>();

    // ── Admin OT — perfil y feature flags (HU #10152 DDL, HU #10215 API) ───────
    public DbSet<TransitOfficeProfile> TransitOfficeProfiles => Set<TransitOfficeProfile>();

    public DbSet<OtFeatureFlagEntity> OtFeatureFlags => Set<OtFeatureFlagEntity>();

    // Preferencias de UI por usuario (base compartida: elegir columnas visibles en tablas).
    public DbSet<UserUiPreferenceEntity> UserUiPreferences => Set<UserUiPreferenceEntity>();

    // Permisos individuales por usuario y su bitácora append-only (HU #13642, ADR-0073).
    public DbSet<UserPermissionOverrideEntity> UserPermissionOverrides => Set<UserPermissionOverrideEntity>();

    public DbSet<UserPermissionAuditEntity> UserPermissionAudits => Set<UserPermissionAuditEntity>();

    // Suspensión de un usuario en UN producto (ADR-0089, HU #14587): la cuenta y los demás productos no cambian.
    public DbSet<ProductRoleSuspensionEntity> ProductRoleSuspensions => Set<ProductRoleSuspensionEntity>();

    // Estado de aprovisionamiento por empresa y producto que reporta el servicio del producto (HU #14694, ADR-0093, DDL 205).
    public DbSet<TenantProductProvisioningEntity> TenantProductProvisionings => Set<TenantProductProvisioningEntity>();

    // Consultas que cada usuario del organismo arma y guarda sobre los trámites.
    public DbSet<OtSavedQueryEntity> OtSavedQueries => Set<OtSavedQueryEntity>();

    // Lo mismo, del otro lado del trámite: las que guarda un usuario de la empresa gestora.
    public DbSet<CompanySavedQueryEntity> CompanySavedQueries => Set<CompanySavedQueryEntity>();

    // Las que guarda SuperAdmin en modo «todas las compañías»: sin tenant, compartidas entre todo
    // el equipo de SuperAdmin.
    public DbSet<SuperAdminSavedQueryEntity> SuperAdminSavedQueries => Set<SuperAdminSavedQueryEntity>();

    // Consultas que un usuario de la empresa arma y guarda sobre sus propios pre-trámites de ICT.
    public DbSet<IctSavedQueryEntity> IctSavedQueries => Set<IctSavedQueryEntity>();

    // HU #10545 — requisitos configurables por OT (RNMC, ruta de placa, validación de identidad).
    public DbSet<OtRequirementsEntity> OtRequirements => Set<OtRequirementsEntity>();

    // HU #10650 (Feature #10587) — inventario de preasignación de placa.
    public DbSet<PlateRangeEntity> PlateRanges => Set<PlateRangeEntity>();

    public DbSet<PlateRangeDetailEntity> PlateRangeDetails => Set<PlateRangeDetailEntity>();

    public DbSet<OtWebhookSubscriptionEntity> OtWebhookSubscriptions => Set<OtWebhookSubscriptionEntity>();

    public DbSet<OtApiCallLogEntity> OtApiCallLogs => Set<OtApiCallLogEntity>();

    // HU #10466 — historial de improntas generadas (ADR-0022). Sin RLS (dispensa documentada A10).
    public DbSet<ImprontaGenerationEntity> ImprontaGenerations => Set<ImprontaGenerationEntity>();

    public DbSet<OtDocumentPrecedenceEntity> OtDocumentPrecedences => Set<OtDocumentPrecedenceEntity>();

    public DbSet<OtDocumentTagEntity> OtDocumentTags => Set<OtDocumentTagEntity>();

    // ── Admin / parametrización documental (develop, HU #10193–#10198) ─────────
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();

    public DbSet<Banner> Banners => Set<Banner>();

    /// <summary>HU #13084 — clientes de integración externos (<c>integrations.external_clients</c>).</summary>
    public DbSet<ExternalClient> ExternalClients => Set<ExternalClient>();

    public DbSet<ProcedureDocumentRequirement> ProcedureDocumentRequirements => Set<ProcedureDocumentRequirement>();

    public DbSet<DocumentOrderOverride> DocumentOrderOverrides => Set<DocumentOrderOverride>();

    public DbSet<DocumentRequirementOverride> DocumentRequirementOverrides => Set<DocumentRequirementOverride>();

    // Snapshot documental inmutable (HU #10197). Ancla a la instancia canónica del runtime.
    public DbSet<ProcedureDocumentSnapshot> ProcedureDocumentSnapshots => Set<ProcedureDocumentSnapshot>();

    // ── Trámites: catálogos globales del rework (#10128, ADR-0019: sin tenant_id) ─
    public DbSet<ProcedureType> ProcedureTypes => Set<ProcedureType>();
    public DbSet<ProcedureEntity> ProcedureEntities => Set<ProcedureEntity>();
    public DbSet<ConformationRule> ConformationRules => Set<ConformationRule>();
    public DbSet<ProcedureStep> ProcedureSteps => Set<ProcedureStep>();
    public DbSet<ProcedureSection> ProcedureSections => Set<ProcedureSection>();
    public DbSet<FormField> FormFields => Set<FormField>();
    public DbSet<ExternalDataSource> ExternalDataSources => Set<ExternalDataSource>();
    public DbSet<ConsultationTemplate> ConsultationTemplates => Set<ConsultationTemplate>();
    public DbSet<FieldApiBinding> FieldApiBindings => Set<FieldApiBinding>();

    // Trámites — runtime instancias (HU10150, con tenant_id)
    public DbSet<ProcedureInstance> ProcedureInstances => Set<ProcedureInstance>();
    public DbSet<ProcedureInstanceActor> ProcedureInstanceActors => Set<ProcedureInstanceActor>();
    public DbSet<ProcedureInstanceFieldValue> ProcedureInstanceFieldValues => Set<ProcedureInstanceFieldValue>();
    public DbSet<ProcedureInstanceStatusHistory> ProcedureInstanceStatusHistories => Set<ProcedureInstanceStatusHistory>();

    // Trámites — rework núcleo (Slice 1): attachments, preflight, comercial, eventos
    public DbSet<ProcedureInstanceAttachment> ProcedureInstanceAttachments => Set<ProcedureInstanceAttachment>();

    /// <summary>HU #15249 (ADR-0105) — almacén reservado de versiones de documentos (solo inserción).</summary>
    public DbSet<ProcedureInstanceAttachmentVersion> ProcedureInstanceAttachmentVersions => Set<ProcedureInstanceAttachmentVersion>();
    public DbSet<ProcedureInstancePreflightSnapshot> ProcedureInstancePreflightSnapshots => Set<ProcedureInstancePreflightSnapshot>();
    public DbSet<ProcedureInstanceCommercial> ProcedureInstanceCommercials => Set<ProcedureInstanceCommercial>();
    public DbSet<ProcedureInstanceEvent> ProcedureInstanceEvents => Set<ProcedureInstanceEvent>();

    // Trámites — biométrica (Slice 6, mock)
    public DbSet<ProcedureInstanceBiometricValidation> ProcedureInstanceBiometricValidations => Set<ProcedureInstanceBiometricValidation>();

    // Trámites — marcas de firma a posteriori (HU #11196): el lote que se firma cuando el representante valida
    public DbSet<DeferredSignatureMark> DeferredSignatureMarks => Set<DeferredSignatureMark>();

    // Trámites — copia de la firma de baúl tomada al radicar (DDL 195)
    public DbSet<ProcedureInstanceFirmaBaulCopia> ProcedureInstanceFirmaBaulCopias => Set<ProcedureInstanceFirmaBaulCopia>();

    // Trámites — auditoría de impronta manual firmada (HU #12116, paridad vehicle_signature_imprints)
    public DbSet<VehicleSignatureImprint> VehicleSignatureImprints => Set<VehicleSignatureImprint>();

    // Trámites — log append-only de validaciones OT de firma de impronta (HU #12148)
    public DbSet<ImprintSignatureValidation> ImprintSignatureValidations => Set<ImprintSignatureValidation>();

    // Trámites — outbox de eventos de validación de identidad (HU #10233, fase 2 event-driven)
    public DbSet<IdentityValidationOutbox> IdentityValidationOutbox => Set<IdentityValidationOutbox>();

    // Trámites — outbox de cambios de estado del trámite (N 03 RNF01, ADR-0022)
    public DbSet<ProcedureStateChangeOutbox> ProcedureStateChangeOutbox => Set<ProcedureStateChangeOutbox>();

    // Trámites — carga masiva por Excel (HU #12522, Feature #12519)
    public DbSet<Flit.Tramites.Domain.Entities.BulkTramites.BulkTramitesBatch> BulkTramitesBatches =>
        Set<Flit.Tramites.Domain.Entities.BulkTramites.BulkTramitesBatch>();
    public DbSet<Flit.Tramites.Domain.Entities.BulkTramites.BulkTramitesBatchRow> BulkTramitesBatchRows =>
        Set<Flit.Tramites.Domain.Entities.BulkTramites.BulkTramitesBatchRow>();

    // Trámites — cambio masivo asignado → entregado (HU #14910)
    public DbSet<Flit.Tramites.Domain.Entities.EnvioOtMasivo.EnvioOtMasivoLote> EnvioOtMasivoLotes =>
        Set<Flit.Tramites.Domain.Entities.EnvioOtMasivo.EnvioOtMasivoLote>();
    public DbSet<Flit.Tramites.Domain.Entities.EnvioOtMasivo.EnvioOtMasivoItem> EnvioOtMasivoItems =>
        Set<Flit.Tramites.Domain.Entities.EnvioOtMasivo.EnvioOtMasivoItem>();

    // Trámites — motor de lotes de descarga masiva de consolidados (HU #13367, Feature #13306, ADR-0070)
    public DbSet<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportSettings> ConsolidadoExportSettings =>
        Set<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportSettings>();
    public DbSet<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportBatch> ConsolidadoExportBatches =>
        Set<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportBatch>();

    // HU #13368: partes, ítems y auditoría append-only del lote (Ley 1581). La auditoría solo se inserta.
    public DbSet<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportBatchPart> ConsolidadoExportBatchParts =>
        Set<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportBatchPart>();
    public DbSet<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportBatchItem> ConsolidadoExportBatchItems =>
        Set<Flit.Tramites.Domain.Entities.ConsolidadoLotes.ConsolidadoExportBatchItem>();
    public DbSet<ConsolidadoExportAuditEntry> ConsolidadoExportAuditEntries => Set<ConsolidadoExportAuditEntry>();

    // Trámites — cola de despachos de correo al cambio de estado (HU #11461, ADR-0045)
    public DbSet<ProcedureStateChangeEmailDispatch> ProcedureStateChangeEmailDispatches =>
        Set<ProcedureStateChangeEmailDispatch>();

    // Trámites — cola de despachos de correo al asignar placa (HU #11484, ADR-0046)
    public DbSet<PlateAssignmentEmailDispatch> PlateAssignmentEmailDispatches =>
        Set<PlateAssignmentEmailDispatch>();

    // Trámites — bitácora ÚNICA del ciclo de validación de identidad (envío/webhook/descifrado/errores)
    public DbSet<IdentityValidationAuditEvent> IdentityValidationAudits => Set<IdentityValidationAuditEvent>();

    // Trámites — firma electrónica (Slice 7, mock)
    public DbSet<ProcedureInstanceSignature> ProcedureInstanceSignatures => Set<ProcedureInstanceSignature>();

    // Trámites — portal público de participantes (Slice 7 Part B)
    public DbSet<ProcedureInstanceParticipant> ProcedureInstanceParticipants => Set<ProcedureInstanceParticipant>();

    // Trámites — prenda / gravamen (IT-3, Feature #10585): agregado compañero con versionado por estado.
    public DbSet<ProcedureInstancePrenda> ProcedureInstancePrendas => Set<ProcedureInstancePrenda>();

    // Trámites — solicitudes de revocatoria de un trámite Aprobado (HU #12570/#12571, Feature #12565):
    // una fila por intento (attempt_number), ortogonal a TramiteEstado/TramiteStateMachine (ADR-0022).
    public DbSet<ProcedureRevocationRequest> ProcedureRevocationRequests => Set<ProcedureRevocationRequest>();

    // Trámites — solicitud de devolución del estado (HU #15120–#15123): una fila por trámite.
    public DbSet<ProcedureReturnRequest> ProcedureReturnRequests => Set<ProcedureReturnRequest>();

    // Trámites — cola de despachos de correo por hito del sub-flujo de revocatoria (HU #12579,
    // Feature #12565, ADR-0046 Opción B extendido).
    public DbSet<RevocationRequestEmailDispatch> RevocationRequestEmailDispatches =>
        Set<RevocationRequestEmailDispatch>();

    // Trámites — avalúo comercial (Feature #10707): valores de referencia por VIN/placa y fuente.
    public DbSet<AvaluoMockValue> AvaluoMockValues => Set<AvaluoMockValue>();

    // Trámites — caché cross-trámite de consultas externas + gate de consentimiento Habeas Data
    // (HU #10878, Feature #10862, CF-04, ADR-0030/ADR-0031).
    public DbSet<ExternalQueryCacheEntry> ExternalQueryCache => Set<ExternalQueryCacheEntry>();
    public DbSet<PersonDataConsent> PersonDataConsents => Set<PersonDataConsent>();

    // Trámites — certificaciones externas en modelo canónico persistido (HU #11302, Feature #11301,
    // ADR-0041). Almacén propio para SOAT, RTM y registro mercantil: reemplaza las llaves sueltas de
    // field_values, que son inmutables fuera de borrador y por tanto irreparables, y admite el
    // histórico que el RUNT ya entrega. El payload crudo habilita reprocesar un mapeo corregido sin
    // volver a pagar la consulta.
    public DbSet<ExternalQueryPayload> ExternalQueryPayloads => Set<ExternalQueryPayload>();
    public DbSet<VehicleSoatPolicy> VehicleSoatPolicies => Set<VehicleSoatPolicy>();
    public DbSet<VehicleRtmInspection> VehicleRtmInspections => Set<VehicleRtmInspection>();
    public DbSet<CompanyRegistration> CompanyRegistrations => Set<CompanyRegistration>();

    // Trámites — entidad persona/sujeto a nivel tenant para prevalidaciones de identidad
    // (HU #10865, Feature #10864, CF-00, ADR-0030).
    public DbSet<Person> Persons => Set<Person>();

    // FEATURE-08 / Fase 2b — catálogo global de fuentes por tipo (CFD-04, ADR-0019 excepción A4/A20).
    public DbSet<ProcedureTypeSource> ProcedureTypeSources => Set<ProcedureTypeSource>();

    // FEATURE-08 / Fase 2b — snapshots inmutables del tipo al crear instancia (CFD-01/AC#5).
    public DbSet<ProcedureTypeSnapshot> ProcedureTypeSnapshots => Set<ProcedureTypeSnapshot>();

    // Quipux — radicación de trámites en secretarías de tránsito. El activador es el modo QX del
    // perfil OT (admin.transit_office_profiles.operation_mode = 'quipux').
    public DbSet<QuipuxSubmission> QuipuxSubmissions => Set<QuipuxSubmission>();

    // Quipux — bitácora por radicación (trazabilidad de la ejecución a la finalización).
    public DbSet<QuipuxSubmissionEvent> QuipuxSubmissionEvents => Set<QuipuxSubmissionEvent>();

    // Quipux — bitácora por ejecución del worker (¿corrió el cron? ¿cuántos falló?).
    public DbSet<QuipuxJobRun> QuipuxJobRuns => Set<QuipuxJobRun>();

    // Confirmación RUNT (Feature #12276) — configuración global de fila única, bitácora por corrida
    // e intentos por trámite. La marca del trámite vive en ProcedureInstance (runt_*).
    // Epic #12543 — evidencia de aceptación de T&C por creación de trámite.
    public DbSet<Flit.Tramites.Domain.TermsAcceptance.ProcedureTermsAcceptance> ProcedureTermsAcceptances =>
        Set<Flit.Tramites.Domain.TermsAcceptance.ProcedureTermsAcceptance>();

    public DbSet<Flit.Tramites.Domain.RuntConfirmation.RuntConfirmationSettings> RuntConfirmationSettings =>
        Set<Flit.Tramites.Domain.RuntConfirmation.RuntConfirmationSettings>();
    public DbSet<Flit.Tramites.Domain.RuntConfirmation.RuntConfirmationRun> RuntConfirmationRuns =>
        Set<Flit.Tramites.Domain.RuntConfirmation.RuntConfirmationRun>();
    public DbSet<Flit.Tramites.Domain.RuntConfirmation.RuntConfirmationAttempt> RuntConfirmationAttempts =>
        Set<Flit.Tramites.Domain.RuntConfirmation.RuntConfirmationAttempt>();

    // Quipux — configuración operativa (fila única, secretos cifrados). Entidad de persistencia:
    // el dominio los ve en claro, la BD solo cifrados.
    internal DbSet<QuipuxSettingsRow> QuipuxSettings => Set<QuipuxSettingsRow>();

    // Banco de pruebas de notificaciones (HU #11365) — fila única y global de plataforma: buzón de
    // pruebas y marca del último envío. Sin tenant_id (y por tanto sin RLS) a propósito: lo gestiona
    // el SuperAdmin, no un cliente.
    internal DbSet<Entities.Admin.NotificationTestSettingsRow> NotificationTestSettings =>
        Set<Entities.Admin.NotificationTestSettingsRow>();

    // Épica #14676 (HU #14997) — lote de carga masiva de documentos (DDL 217, tablas excluidas de las migraciones EF).
    public DbSet<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosSettings> CargaDocumentosSettings =>
        Set<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosSettings>();
    public DbSet<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosBatch> CargaDocumentosBatches =>
        Set<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosBatch>();
    public DbSet<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosBatchTramite> CargaDocumentosBatchTramites =>
        Set<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosBatchTramite>();
    public DbSet<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosFile> CargaDocumentosFiles =>
        Set<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosFile>();
    public DbSet<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosAudit> CargaDocumentosAudits =>
        Set<Flit.Tramites.Domain.Entities.CargaDocumentos.CargaDocumentosAudit>();

    // HU #14771 (Feature #14769) — visibilidad UI de DR. FLIT; fila única global (sin tenant_id / RLS).
    internal DbSet<Entities.Admin.DrFlitSettingsRow> DrFlitSettings =>
        Set<Entities.Admin.DrFlitSettingsRow>();

    // Épica #14791 (HU #14924) — interruptor de DR. FLIT por producto; global (sin tenant_id / RLS).
    internal DbSet<Entities.Admin.DrFlitProductSettingsRow> DrFlitProductSettings =>
        Set<Entities.Admin.DrFlitProductSettingsRow>();

    // Épica #14676 (HU #15009) — interruptor de OCR y límite de zip de la carga masiva; fila única global (sin tenant_id / RLS).
    internal DbSet<Entities.Admin.CargaDocumentosOcrSettingsRow> CargaDocumentosOcrSettings =>
        Set<Entities.Admin.CargaDocumentosOcrSettingsRow>();
    // Épica #14775 (ADR-0091) — configuración general y muro de mensajes por trámite (OT – Super Admin).
    internal DbSet<Entities.Admin.ProcedureMessageSettingsRow> ProcedureMessageSettings =>
        Set<Entities.Admin.ProcedureMessageSettingsRow>();

    internal DbSet<Entities.Admin.TransitOfficeMessageRecipientRow> TransitOfficeMessageRecipients =>
        Set<Entities.Admin.TransitOfficeMessageRecipientRow>();

    internal DbSet<Entities.Tramites.ProcedureInstanceMessageRow> ProcedureInstanceMessages =>
        Set<Entities.Tramites.ProcedureInstanceMessageRow>();

    internal DbSet<Entities.Tramites.ProcedureInstanceMessageRevisionRow> ProcedureInstanceMessageRevisions =>
        Set<Entities.Tramites.ProcedureInstanceMessageRevisionRow>();

    internal DbSet<Entities.Tramites.ProcedureMessageEmailDispatchRow> ProcedureMessageEmailDispatches =>
        Set<Entities.Tramites.ProcedureMessageEmailDispatchRow>();

    // Feature #13508 (Épica #13272) — configuración multi-proveedor IA por herramienta (global SuperAdmin).
    internal DbSet<Entities.Admin.AiToolProviderSettingsRow> AiToolProviderSettings =>
        Set<Entities.Admin.AiToolProviderSettingsRow>();

    internal DbSet<Entities.Admin.AiProviderTransitionRow> AiProviderTransitions =>
        Set<Entities.Admin.AiProviderTransitionRow>();

    internal DbSet<Entities.Admin.AiFailoverAlertRow> AiFailoverAlerts =>
        Set<Entities.Admin.AiFailoverAlertRow>();

    // Bitácora append-only de intentos de envío de notificación (HU #11363, esquema de la
    // HU #11357). tenant_id NOT NULL en BD — ver NotificationDeliveryLoggingEmailSender.
    internal DbSet<Entities.Admin.NotificationDeliveryLogEntity> NotificationDeliveryLogs =>
        Set<Entities.Admin.NotificationDeliveryLogEntity>();

    // Generación documental autónoma (Feature #12201, ADR-0056-generacion-documental-standalone):
    // documentos emitidos SIN trámite. Ninguna FK hacia tramites.*; el PDF vive en storage y aquí
    // solo hay metadata, hash, snapshot inmutable y auditoría de descarga.
    public DbSet<Entities.Admin.StandaloneDocumentEntity> StandaloneDocuments =>
        Set<Entities.Admin.StandaloneDocumentEntity>();

    // Cabecera de lote XLSX de generación documental (Feature #12201, I3). Sin tabla de items: una
    // fila del XLSX es una fila de StandaloneDocuments vinculada por (batch_id, row_number).
    public DbSet<Entities.Admin.StandaloneDocumentBatchEntity> StandaloneDocumentBatches =>
        Set<Entities.Admin.StandaloneDocumentBatchEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FlitDbContext).Assembly);
        // Epic #13217 (HU #13231): las tablas de identidad viven en su propia librería, compartida con core-identity.
        modelBuilder.ApplyConfigurationsFromAssembly(IdentityPersistence.Assembly);

        // HU #12990 (FLIT Suite A-05): almacenes del servidor OIDC del hub (OpenIddict) en identity.oidc_*.
        Configurations.Identity.OidcModel.Map(modelBuilder);

        // HU #13350 (Epic #13316): outbox del SDK para los eventos que Trámites publica en flit.tramites.
        modelBuilder.AddFlitOutbox("tramites");
        // HU #13351: bandeja de entrada de los eventos que Trámites consume (avisos de Kyverum desde Consultas).
        modelBuilder.AddFlitInbox("tramites");
        // Contrato ia-consumo v1 (ADR-0090): registro de consumo de IA en admin.*; lo crea el DDL 202, no EF.
        modelBuilder.AddFlitIaConsumo(Flit.Infrastructure.Persistence.Schemas.SchemaNames.Admin, excluirDeMigraciones: true);
    }

    // ── Vigencia del expediente consolidado (Feature #10701 / HU #10860) ─────────────────────
    // Cualquier cambio del expediente baja las marcas de vigencia para que la próxima generación
    // regenere el PDF. Va aquí y no en un interceptor registrado en AddDbContext porque hay código
    // (y tests) que construye el contexto a mano: así no se puede saltar. El PORQUÉ de cada decisión
    // —qué cuenta como cambio, y por qué el UPDATE va en un segundo save— está en
    // ConsolidadoVigenciaTracker.
    //
    // Bug #13055 — además encola la regeneración anticipada de los consolidados. La cola se toma del
    // contenedor de la aplicación (el que registró el contexto con AddDbContext): un contexto armado a
    // mano en tests no tiene contenedor, la cola sale null y no se encola nada.
    private Flit.Tramites.Application.UseCases.ProcedureInstances.IConsolidadoRegeneracionQueue? RegeneracionQueue() =>
        this.GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>()
            ?.ApplicationServiceProvider
            ?.GetService(typeof(Flit.Tramites.Application.UseCases.ProcedureInstances.IConsolidadoRegeneracionQueue))
            as Flit.Tramites.Application.UseCases.ProcedureInstances.IConsolidadoRegeneracionQueue;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var candidatas = ConsolidadoVigenciaTracker.Candidatas(ChangeTracker);
        var afectadas = base.SaveChanges(acceptAllChangesOnSuccess);

        var tocadas = ConsolidadoVigenciaTracker.InvalidarAsync(this, candidatas, CancellationToken.None)
            .GetAwaiter().GetResult();
        if (tocadas.Count > 0)
        {
            base.SaveChanges(acceptAllChangesOnSuccess);
            // Bug #13194 — el trigger subió row_version: sin releerlo, el siguiente save del contexto falla.
            ConsolidadoVigenciaTracker.AvanzarRowVersion(this, tocadas);
        }

        ConsolidadoVigenciaTracker
            .EncolarRegeneracionAsync(this, RegeneracionQueue(), candidatas, CancellationToken.None)
            .GetAwaiter().GetResult();

        return afectadas;
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        var candidatas = ConsolidadoVigenciaTracker.Candidatas(ChangeTracker);
        var afectadas = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
            .ConfigureAwait(false);

        var tocadas = await ConsolidadoVigenciaTracker.InvalidarAsync(this, candidatas, cancellationToken)
            .ConfigureAwait(false);
        if (tocadas.Count > 0)
        {
            await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
            // Bug #13194 — el trigger subió row_version: sin releerlo, el siguiente save del contexto falla.
            ConsolidadoVigenciaTracker.AvanzarRowVersion(this, tocadas);
        }

        await ConsolidadoVigenciaTracker
            .EncolarRegeneracionAsync(this, RegeneracionQueue(), candidatas, cancellationToken)
            .ConfigureAwait(false);

        // El número de filas que se devuelve es el del save del LLAMADOR: las marcas de vigencia son
        // contabilidad interna del consolidado y no deben alterar un conteo del que ya depende código
        // ajeno (p. ej. SaveChangesWithConcurrencyGuardAsync).
        return afectadas;
    }
}

using Flit.Api.Endpoints;
using Flit.Api.Endpoints.Analytics;
using Flit.Api.Endpoints.Internal;
using Flit.Api.Endpoints.Public;
using Flit.Api.Endpoints.SuperAdmin;
using Flit.Api.Endpoints.Tramites;

namespace Flit.Api.Hosting;

/// <summary>
/// Rutas de negocio de <c>core-api</c>: todo menos <see cref="IdentityHosting.MapIdentityEndpoints"/>, que mapean los
/// dos papeles (HU #13224). Se movieron tal cual desde <c>Program.cs</c>.
/// </summary>
internal static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapApiEndpoints(this IEndpointRouteBuilder app)
    {
        // Orquestación ICT (core-ict -> core-api): exige el service-token (esquema/policy IctService) para que
        // solo core-ict autenticado como sistema pueda invocar la orquestación (no un tercero en el puerto interno).
        app.MapGrpcService<Flit.Api.Grpc.IctOrchestrationService>()
            .RequireAuthorization(Flit.Api.Authorization.ApiSecurityExtensions.IctServicePolicy);
        // HU #13348: la consulta de fuentes de ICT va directo a core-consultas (ya no hay IctConsultation aquí).
        // HU #13459: catálogo de organismos de tránsito para la réplica de Comparendos (token de servicio, aud=tramites).
        app.MapGrpcService<Flit.Api.Grpc.CatalogosGrpcService>()
            .RequireAuthorization(Flit.Api.Authorization.ApiSecurityExtensions.CatalogosServicioPolicy);
        // HU #14034 (Épica #14021): fachada del portal de persona natural. APAGADA por defecto: solo se mapea con
        // PersonaNatural:Fachada:Habilitada=true, y aun así solo la atiende el cliente svc-personanatural para su empresa.
        if (app.ServiceProvider.GetRequiredService<IConfiguration>().GetValue("PersonaNatural:Fachada:Habilitada", false))
        {
            app.MapGrpcService<Flit.Api.Grpc.PersonaNaturalGrpcService>()
                .RequireAuthorization(Flit.Api.Authorization.ApiSecurityExtensions.PersonaNaturalServicioPolicy);
        }

        // ADR-0084 (Punto 4): creación de borradores desde Diagnóstico. APAGADA por defecto (Tramites:Derivacion:Habilitada);
        // solo la atiende svc-diagnostico con el scope platform.tramites.derivacion.
        Flit.Api.Derivacion.DerivacionExtensions.MapDerivacionDiagnostico(app);
        // ADR-0089 (HU #14587): usuarios de Diagnóstico gestionados desde el producto; solo svc-diagnostico con su scope.
        Flit.Api.Usuarios.UsuariosProductoExtensions.MapUsuariosProducto(app);
        // ADR-0091: configuración de IA con la llave sellada; solo svc-diagnostico con platform.ia.diagnostico.
        Flit.Api.Plataforma.Ai.ConfiguracionIaExtensions.MapConfiguracionIaDiagnostico(app);

        // ── Endpoints de seguridad + Admin/parametrización (develop) ──────────────────
        app.MapInternalJwksEndpoints(); // JWKS público del token de usuario (core-ict valida con él)
        app.MapExternalAuthEndpoints(); // HU #13087 (Épica #12737) — POST /api/v1/external/auth/token
        app.MapExternalAttachmentEndpoints(); // HU #13263 (Épica #12741) — POST /api/v1/external/tramites/{id}/adjuntos
        app.MapExternalIrucEndpoints(); // Épica #14780 (IRUC) — POST /api/v1/external/iruc/consultas/{servicio}
        app.MapExternalSyncEndpoints(); // HU #13081 (Épica #12737) — GET /api/v1/external/tramites/sync
        app.MapSecurityEndpoints();
        app.MapSecurityBulkInvitationEndpoints(); // Feature #14420 (HU #14424) — /security/invitations/bulk*
        app.MapUserUiPreferencesEndpoints();
        app.MapSessionPolicyEndpoints(); // Épica #14492 (HU #14834) — /api/v1/admin/plataforma/sesion
        app.MapSessionActivityEndpoints(); // Épica #14492 (HU #14830) — /api/v1/me/session/{heartbeat,status}
        app.MapDrFlitEndpoints(); // Épica #12718 — POST /api/v1/dr-flit/chat
        app.MapAdminPlataformaDrFlitEndpoints(); // HU #14771 — visibilidad UI DR. FLIT (SuperAdmin)
        app.MapAdminCompaniesEndpoints();
        app.MapAdminCompaniesBrandingEndpoints();
        app.MapCompanyBrandingEndpoints();
        app.MapAdminCompaniesDomainEndpoints();
        app.MapCompanyDomainEndpoints();
        app.MapInternalDomainsEndpoints();
        app.MapAdminCompanyChildrenEndpoints();
        app.MapAdminCompanyChildrenConfigEndpoints();
        app.MapAdminCompanyChildrenInvitationsEndpoints();
        app.MapAdminOtEndpoints();
        app.MapAdminOtProcedureMessagesEndpoints(); // Épica #14775 (HU 2.1) — muro de mensajes OT
        app.MapAdminOtMetricsEndpoints();
        app.MapAdminOtPortalMarcaEndpoints();
        app.MapAdminOtPortalDominioEndpoints();
        app.MapAdminOtQueriesEndpoints();
        app.MapAdminPlateRangesEndpoints();
        app.MapOtIntegrationEndpoints();
        app.MapAdminTransitOfficesEndpoints();
        app.MapAdminQuipuxEndpoints();
        app.MapAdminIctJobSettingsEndpoints();
        app.MapAdminIctJobCatalogEndpoints();
        app.MapAdminPlataformaMandatosEndpoints();
        app.MapAdminOtMandatosEndpoints();
        app.MapAdminPlataformaFurEndpoints();
        app.MapAdminHierarchySwitchesEndpoints(); // HU #12323 — interruptores globales de jerarquía (SuperAdmin)
        app.MapAdminPlataformaNotificacionesEndpoints();
        app.MapAdminPlataformaConsolidadoLotesEndpoints(); // Épica #13216 — HU13420: parámetros del motor de descarga masiva
        app.MapAdminPlataformaNotificacionesPlantillasEndpoints();
        app.MapAdminPlataformaAiEndpoints(); // Feature #13508 — Configuración multi-proveedor IA (HU #13509)
        app.MapAdminRuntConfirmationEndpoints();
        app.MapAdminRuntContingencyEndpoints(); // Épica #14644 — contingencia de proveedor RUNT (Super Admin FLIT)
        app.MapAdminCargaDocumentosOcrEndpoints(); // Épica #14676 — interruptor de OCR y límite de zip de la carga masiva (Super Admin FLIT)
        app.MapAdminIdentityRoundsEndpoints(); // Configurador global de rondas de identidad (Super Admin FLIT)
        app.MapAdminLogQxEndpoints();
        app.MapAdminTransitOfficeTenantsEndpoints();
        app.MapAdminMandateSignersEndpoints();
        app.MapAdminFlitMandateSignersEndpoints(); // HU #15258 — Mandatario de FLIT (Super Admin)
        app.MapAdminCompanyMandateSignersEndpoints();
        app.MapAdminMandateSignerIdentityEndpoints();
        app.MapAdminSignatureVaultEndpoints();
        app.MapAdminOtSignatureVaultEndpoints();
        app.MapAdminLegalRepresentativesEndpoints();
        app.MapAdminDeedsEndpoints();
        app.MapAdminPersonalizedDocumentsEndpoints();
        app.MapAdminCompanyNotificationDeliveryLogsEndpoints();
        app.MapAdminLegalRepresentativeIdentityEndpoints();
        app.MapAdminIdentityVigenciaEndpoints();
        app.MapAdminDocumentTypesEndpoints();
        app.MapAdminBannersEndpoints();
        app.MapAdminExternalClientsEndpoints(); // HU #13088 (Épica #12737) — clientes de integración externos (SuperAdmin)
        app.MapAdminExternalIntegrationsEndpoints(); // HU #14067 (Épica #14021) — integraciones externas por compañía (SuperAdmin)
        app.MapServiceIrucExternalIntegrationsEndpoints(); // Épica #14780 — clientes de API de IRUC, para core-iruc (svc-iruc)
        app.MapAdminPlataformaPersonaNaturalEndpoints(); // Feature J (Épica #14021) — tarifas, configuración y contenido del portal (SuperAdmin)
        app.MapAdminPlataformaVehicleTariffEndpoints(); // HU #15289 (Épica #15203) — catálogo canónico y mapeos de clase
        app.MapAdminPlataformaCompanyTariffYearEndpoints(); // HU #15292 (Épica #15203) — año tarifario vacío y flag impuesto
        app.MapAdminPlataformaOtTariffImportEndpoints(); // HU #15293 (Épica #15203) — importar plantilla de 21 columnas
        app.MapAdminPlataformaOtTariffRowEndpoints(); // HU #15294 (Épica #15203) — filas, TOTAL y lookup cotizable
        app.MapAdminPlataformaOtAdditionalChargeEndpoints(); // HU #15316 (Épica #15203) — cobros adicionales del organismo
        app.MapAdminCompanyFlitServiceTariffEndpoints(); // HU #15297 (Épica #15203) — servicio FLIT por compañía, tipo y año
        app.MapAdminPlataformaSoatTariffEndpoints(); // HU #15298 (Épica #15203) — tramos de cilindraje y primas SOAT
        app.MapAdminPlataformaSimuladorCotizacionEndpoints(); // HU #15310 (Épica #15203) — simulador de cotización
        app.MapAdminOtPortalTarifasEndpoints(); // Épica #14297 (Feature #14387) — precios del portal Persona Natural desde el dashboard del OT
        app.MapAdminPortalCobroEndpoints(); // HU#14393 (Feature #14392, Épica #14297) — medios de pago y switches de cobro del portal
        app.MapAdminPortalCajaUsuariosEndpoints(); // HU#14454/#14455 (Épica #14210) — usuarios de caja del organismo (rol ot_caja)
        app.MapAdminPortalCajaCobrosEndpoints(); // HU#14461 (Épica #14210) — cobros en caja y anulación desde el hub (fachada gRPC)
        app.MapAdminCompanyComparendosEndpoints(); // HU#14778 (Feature #14766, Épica #12553) — NITs y agenda de Comparendos desde la ficha de la compañía (fachada gRPC, solo SuperAdmin)
        app.MapOtCajaEndpoints(); // Épica #14210 — la caja del organismo como módulo de FLIT 2.0 (ot_caja y Admin OT; fachada gRPC)
        app.MapAdminOtPortalReportesEndpoints(); // Épica #14297 (Feature #14396) — reporte de los trámites del portal por organismo
        app.MapAdminRejectionReasonsEndpoints();
        app.MapAdminProcedureDocumentRequirementsEndpoints();
        app.MapAdminDocumentOrderOverridesEndpoints();
        app.MapAdminDocumentRequirementOverridesEndpoints();
        app.MapAdminOtPrendaDocumentPolicyEndpoints();
        app.MapAdminResolvedDocumentMatrixEndpoints();
        app.MapAdminImprontasEndpoints();
        // Feature #12201 (ADR-0056-generacion-documental-standalone) — generación documental SIN trámite.
        // Autorización por permiso (generacion-documental.*), no por policy de grupo.
        app.MapAdminGeneracionDocumentalEndpoints();
        app.MapTramitesEndpoints();
        app.MapBulkTramitesEndpoints();
        app.MapEnvioOtMasivoEndpoints(); // HU #14910
        // Epic #12543 — aceptación de Términos y Condiciones antes de abrir el asistente.
        app.MapTramitesTermsAcceptanceEndpoints();
        app.MapTransfersEndpoints();

        // ── Runtime de trámites (rework #10128) ───────────────────────────────────────
        app.MapSuperAdminEndpoints();
        app.MapPublicProcedureEndpoints();
        app.MapPublicProcedureTypeEndpoints();
        app.MapPublicBiometricaEndpoints();
        app.MapPublicManualCaptureEndpoints(); // HU #13289/#13290 (Épica #13202) — captura manual por token
        app.MapPublicKyverumWebhookEndpoints();
        app.MapPublicPortalEndpoints();
        app.MapVisorDocumentoEndpoints(); // Bug #14912 — PDF del consolidado por ticket de vida corta (anónimo)
        // HU #12240 (Feature #12236) — banners promocionales: listado publico + imagen por streaming.
        app.MapPublicBannersEndpoints();
        // HU #12418 — /api/v1/me/branding (la marca pública va en MapIdentityEndpoints).
        app.MapMeBrandingEndpoints();
        app.MapTramitesInstanceEndpoints();
        // Épica #14775 (HU #15073/#15078) — muro del trámite para la empresa gestora (hilos gestor-organismo y gestor-plataforma).
        app.MapTramitesProcedureMessageEndpoints();
        // HU #12358 (Feature #12257) — vista consolidada de la red (solo lectura) bajo /api/v1/tramites/network.
        app.MapTramitesNetworkEndpoints();
        // HU #12361 (Feature #12257) — consulta de la auditoría de accesos consolidados (hijo + SuperAdmin).
        app.MapNetworkAccessAuditEndpoints();
        app.MapTramitesActorEndpoints();
        // HU #11196 / #11197 — firma a posteriori: marcar el trámite y consultar si la opción aplica.
        app.MapTramitesFirmaPosteriorEndpoints();
        app.MapTramitesAttachmentEndpoints();
        app.MapTramitesRevocationRequestEndpoints(); // HU #12572 (Feature #12565) — solicitud de revocatoria de trámite Aprobado
        app.MapReturnRequestEndpoints(); // HU #15121–#15123 (Feature "devolver estado") — devolución de estado
        app.MapTramitesOcrEndpoints();
        app.MapTramitesParticipantEndpoints();
        app.MapTramitesBiometricaEndpoints();
        app.MapManualIdentityReviewEndpoints(); // HU #13296 — listado de validaciones manuales (solo Super Admin)
        app.MapTramitesFirmaEndpoints();
        app.MapTramitesFurEndpoints();
        app.MapTramitesConsolidadoEndpoints();
        app.MapCargaDocumentosLotesEndpoints(); // Épica #14676 — HU14997: lotes de carga masiva de documentos (crear, subir, leer)
        app.MapConsolidadoLoteEndpoints(); // Épica #13216 — HU13374: POST /api/v1/tramites/consolidados/lotes (descarga masiva)
        app.MapCargaDocumentosEndpoints(); // Épica #14676 (HU #14993) — POST /api/v1/tramites/carga-documentos/faltantes
        app.MapAdminTramiteConsolidadoEndpoints(); // HU #12158 — limpiar/cargar consolidado (admin)
        app.MapAdminTramiteDocumentoEndpoints(); // Bug #14604 — carga administrativa de documentos en cualquier estado (admin)
        app.MapAdminTramiteEstadoEndpoints(); // HU #12159 — cambiar estado sin restricción de flujo (admin)
        app.MapAdminTramiteAnularEndpoints(); // HU #12160 — anular desde cualquier estado salvo Aprobado/Revocado
        app.MapAdminTramiteReenviarValidacionEndpoints(); // HU #12161 — reenviar validación de identidad (admin, correo opcional)
        app.MapAdminTramiteReasignarGestorEndpoints(); // HU #12162 — reasignar gestor (AssignedToUserId) + selector de disponibles
        app.MapConsultationEndpoints();
        app.MapTramitesCommercialEndpoints();
        app.MapCotizacionTramiteEndpoints(); // HU #15304 a #15306 (Épica #15203) — cotización del trámite
        app.MapConciliacionCotizacionEndpoints(); // HU #15312 (Épica #15203) — conciliación con la factura del organismo (SuperAdmin)
        app.MapTramitesPreflightEndpoints();
        app.MapTramitesRnmcEndpoints();
        app.MapTramitesWizardEndpoints();
        app.MapTramitesVehicleColorsEndpoints();
        app.MapTramitesVehicleBodyworksEndpoints();
        app.MapTramitesVehicleServiceTypesEndpoints();
        app.MapTramitesStatusHistoryEndpoints();
        app.MapTramitesTrackingPdfEndpoints(); // Épica #14781
        app.MapTrackingDocumentoPdfEndpoints(); // Feature B: LOG QX, Confirmación RUNT, historial por placa
        app.MapTramitesNotificationDispatchesEndpoints();
        app.MapLegalRepresentativeConsumptionEndpoints();

        // ── Dashboard analítico (Feature #10139) ──────────────────────────────────────
        app.MapAnalyticsEndpoints();
        app.MapGestorDashboardEndpoints(); // Inicio del Gestor (rediseño de los 3 dashboards)
        app.MapDashboardActiveModulesEndpoints(); // HU #12251 (Feature #12249) — flags de módulos activos, sin AdminCompanyPolicy
        app.MapDetailedReportEndpoints(); // Feature #10813
        app.MapReportSchedulesEndpoints(); // Reportes2 HU-D
        app.MapSuperAdminReportSchedulesEndpoints(); // Reportes2 HU-D 2da ola — informes de consulta SuperAdmin
        app.MapAlertRulesEndpoints(); // Reportes2 HU-D
        app.MapAdminOtReportSchedulesEndpoints(); // Reportes2 HU-D 3ra ola — informes programados del OT
        app.MapAdminOtAlertRulesEndpoints(); // Reportes2 HU-D 3ra ola — alertas por umbral del OT
        app.MapAnalyticsMetricsEndpoints(); // Reportes2 HU-B
        app.MapCompanyQueriesEndpoints(); // Consultas propias de la empresa
        app.MapSuperAdminQueriesEndpoints(); // Consultas de SuperAdmin sobre todas las compañías
        app.MapSuperAdminDashboardEndpoints(); // Inicio del SuperAdmin: compañías y organismos (rediseño de los 3 dashboards)
        app.MapIctQueriesEndpoints(); // Consultas propias de la empresa sobre sus pre-trámites de ICT
        app.MapIctReportsEndpoints(); // Reportes de ICT en vivo (HU #11617)
        app.MapUsageEventsEndpoints(); // Reportes2 HU-A

        return app;
    }
}

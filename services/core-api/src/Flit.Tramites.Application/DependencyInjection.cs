using Microsoft.Extensions.DependencyInjection.Extensions;
using Flit.Tramites.Application.BulkTramites.Processing;
using Flit.Tramites.Application.BulkTramites.SubmitBatch;
using Flit.Tramites.Application.UseCases.Catalogs;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Application.UseCases.ImprintSignatures;
using Flit.Tramites.Application.UseCases.ProcedureTypes;
using Flit.Tramites.Domain.RevocationRequests;
using Flit.Tramites.Domain.Services;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.Extensions.DependencyInjection;

namespace Flit.Tramites.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddTramitesApplication(this IServiceCollection services)
    {
        services.AddScoped<IProcedureTypeValidator, ProcedureTypeValidator>();
        // HU #12571 (Feature #12565) — calculador de días hábiles para la ventana de revocatoria.
        // Sin estado ni dependencias: Singleton (ver justificación de la implementación en
        // IBusinessDayCalculator sobre por qué es una versión simple sin festivos colombianos).
        services.AddSingleton<IBusinessDayCalculator, BusinessDayCalculator>();

        services.AddScoped<Flit.Tramites.Application.UseCases.ExternalAttachments.SubmitExternalAttachmentHandler>(); // HU #13263
        services.AddScoped<CreateProcedureTypeHandler>();
        services.AddScoped<ListProcedureTypesHandler>();
        services.AddScoped<GetProcedureTypeHandler>();
        services.AddScoped<UpdateProcedureTypeHandler>();
        services.AddScoped<DeleteProcedureTypeHandler>();
        services.AddScoped<PublishProcedureTypeHandler>();
        services.AddScoped<ArchiveProcedureTypeHandler>();
        services.AddScoped<SetWizardEnabledHandler>();
        services.AddScoped<ValidateProcedureTypeHandler>();
        services.AddScoped<GetConformationRulesHandler>();
        services.AddScoped<UpsertConformationRulesHandler>();
        services.AddScoped<GetProcedureStepsHandler>();
        services.AddScoped<UpsertProcedureStepsHandler>();
        services.AddScoped<GetProcedureTypeConfigurationHandler>();
        // FEATURE-08 / HU-BE-01 (CFD-01) — perfil de conformación (gate_profile) + snapshot por instancia.
        services.AddScoped<GetConformationProfileHandler>();
        services.AddScoped<UpdateConformationProfileHandler>();
        // FEATURE-08 / HU-BE-08 (CFD-12) — listado de tipos publicados para el selector de operador.
        services.AddScoped<GetPublishedProcedureTypesHandler>();

        services.AddScoped<CaptureTypeSnapshotHandler>();
        services.AddScoped<CreateProcedureInstanceHandler>();
        // HU #12522 (Feature #12519) — carga masiva de trámites por Excel.
        services.AddScoped<SubmitBulkTramitesBatchHandler>();
        // HU #12523 — procesamiento fila a fila del lote sobre los casos de uso del wizard.
        services.AddScoped<IBulkTramitesWizardGateway, BulkTramitesWizardGateway>();
        services.AddScoped<BulkTramitesBatchProcessor>();
        // HU #12524 — resumen de lotes en /tramites.
        services.AddScoped<BulkTramites.Query.GetBulkTramitesBatchesHandler>();
        // HU #14910 — cambio masivo asignado → entregado.
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoEvaluador>();
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoVistaPreviaHandler>();
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoCrearLoteHandler>();
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoConsultaHandler>();
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoReintentarHandler>();
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoEnviador>();
        services.AddScoped<EnvioOtMasivo.IEnvioOtMasivoEnviador>(sp =>
            sp.GetRequiredService<EnvioOtMasivo.EnvioOtMasivoEnviador>());
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoItemProcessor>();
        services.AddScoped<EnvioOtMasivo.EnvioOtMasivoBatchProcessor>();
        services.AddScoped<GetProcedureInstanceHandler>();
        services.AddScoped<ListProcedureInstancesHandler>();
        // Filtrado/ordenamiento server-side del listado (WHERE/ORDER BY en SQL, no en memoria).
        services.AddScoped<BusquedaRapidaResolver>();
        services.AddScoped<ListProcedureInstancesFilteredHandler>();
        services.AddScoped<CountProcedureInstancesByStatusHandler>();
        services.AddScoped<CountProcedureInstancesByFamilyHandler>();
        services.AddScoped<NetworkCountProcedureInstancesByFamilyHandler>();
        // HU #12358 (Feature #12257) - lectura consolidada de la red por TenantScope (rutas /network/**).
        services.AddScoped<NetworkListProcedureInstancesHandler>();
        services.AddScoped<NetworkCountProcedureInstancesByStatusHandler>();
        services.AddScoped<NetworkGetProcedureInstanceHandler>();
        // HU #12410 (Feature #12257) - documentos de un tramite de la red: metadatos + descarga proxeada.
        services.AddScoped<NetworkAttachmentsHandler>();
        services.AddScoped<GetTramitesQueryFieldsHandler>();
        services.AddScoped<PatchFieldValuesHandler>();
        services.AddScoped<GuardarFurObservacionesHandler>(); // HU #14949 — observación del FUR en Entregado
        // HU #10975 (Feature #10972) — persiste en field_values lo que el OCR semántico ya extrae.
        services.AddScoped<PersistOcrFieldsHandler>();
        // HU #10990 (Feature #10972) — resuelve el RUES por actor al generar el expediente.
        // HU #11305 (Feature #11301, ADR-0041) — lector documental de certificaciones. Sustituye a
        // IRuesActorDataResolver, que consultaba el RUES EN VIVO al generar el expediente. Generar un
        // documento pasa a costar cero llamadas externas (D4).
        services.AddScoped<UseCases.Certifications.ICertificationReader,
            UseCases.Certifications.CertificationReader>();
        services.AddScoped<SubmitProcedureInstanceHandler>();
        // ICT (paridad v1) — pausar/reanudar trámites ICT desde la UI de FLIT (individual + masivo).
        services.AddScoped<PauseProcedureInstanceHandler>();
        services.AddScoped<EnviarAlOtHandler>();
        // HU #14177 — registra evento dato_modificado cuando el OT asigna o corrige la placa.
        services.AddScoped<BitacoraPlacaOtHandler>();
        // HU #10349 — finalizar borrador (fase 2): datos completos sin exigir identidad/FUR.
        services.AddScoped<FinalizeDraftProcedureInstanceHandler>();
        // HU #10536 — marcar trámite como prioritario (ordenamiento con primacía en los listados).
        services.AddScoped<SetPriorityProcedureInstanceHandler>();
        // HU #10879 — persistir el avance del borrador por pasos (autosave del paso actual del wizard).
        services.AddScoped<SetCurrentStepProcedureInstanceHandler>();

        // N 03 (ADR-0022) — ciclo de vida de estados: servicio único de transición + endpoint
        // /transition. Puertos: el recorder de historial (HU-2) se registra abajo; el publisher
        // de outbox hacia webhooks OT (HU-3) se registra en Infraestructura
        // (ProcedureStateChangeOutboxPublisher, InfrastructureExtensions).
        services.AddScoped<ITramiteLifecycleService, TramiteLifecycleService>();
        // Bug #13194 (P4, D2) — gate de firma para módulos que deciden un envío al OT fuera de una
        // transición (encolado de Quipux). Misma regla que el ciclo de vida.
        services.AddScoped<ITramiteFirmaGate, TramiteFirmaGate>();
        // Épica #14666 / HU #14698 (ADR-0092) — «firmado por todas las partes» con el criterio del listado.
        services.AddScoped<ITramiteFirmaEvaluator, TramiteFirmaEvaluator>();
        services.AddScoped<TransitionProcedureInstanceHandler>();
        services.AddScoped<StartSubsanacionHandler>();
        services.AddScoped<CancelSubsanacionHandler>();
        services.AddScoped<GetActorsHandler>();
        // HU #12775 — escalera de obligatoriedad del certificado de Cámara de Comercio. El resolutor
        // es scoped porque depende de los puertos del baúl y de las escrituras, que ya lo son.
        services.AddScoped<CamaraComercioRequirementResolver>();
        services.AddScoped<GetCamaraComercioRequirementsHandler>();
        services.AddScoped<PutActorsHandler>();
        // HU #10955 (AC2/AC3/AC4/AC5) — lookup de datos de contacto ya conocidos (ciudad/email/
        // dirección/teléfono) de una persona, sin gate de consentimiento.
        services.AddScoped<ActorContactLookupHandler>();
        // HU #10520 — validación de carga por tipo (MIME/tamaño) con respaldo global. El catálogo
        // (IDocumentTypeCatalog) se registra en Infraestructura; aquí solo el validador que lo consume.
        services.AddScoped<AttachmentValidator>();
        services.AddScoped<UploadAttachmentHandler>();
        services.AddScoped<PresignAttachmentHandler>();
        services.AddScoped<RegisterAttachmentHandler>();
        // Materialización de adjuntos ICT por referencia (escritura de sistema; bypassa el whitelist del front).
        services.AddScoped<RegisterIntegrationAttachmentHandler>();
        services.AddScoped<ListAttachmentsHandler>();
        services.AddScoped<DeleteAttachmentHandler>();
        services.AddScoped<DownloadAttachmentHandler>();
        services.AddScoped<GenerarImprontaAttachmentHandler>();
        // HU #11017 - el consolidado genera en cascada la impronta que falte a traves de este puerto.
        services.AddScoped<IImprontaAutoGenerator, ImprontaAutoGenerator>();
        // Diferir la impronta al paso FUR: marca el ítem de checklist sin adjuntar para no bloquear el paso 2.
        services.AddScoped<SetImprontaDiferidaHandler>();
        // RF36 — autogeneración del Certificado RUES (NIT). El cliente externo (IRuesExternalClient) se
        // registra en Infraestructura SOLO si Rues:Enabled=true; sin él, el handler cae a carga manual.
        services.AddScoped<GenerarRuesAttachmentHandler>();
        // HU #10522 (RF17/RF22) — completitud documental "gestor manda" compartida por display y gates.
        services.AddScoped<UseCases.ProcedureInstances.ChecklistMatrixCompleteness>();
        services.AddScoped<GetChecklistHandler>();
        // IT-3 (Feature #10585) — prenda: comando base (registrar/leer decisión vigente).
        services.AddScoped<RegistrarPrendaHandler>();
        services.AddScoped<GetPrendaVigenteHandler>();
        services.AddScoped<GetCommercialHandler>();
        services.AddScoped<PutCommercialHandler>();
        services.AddScoped<UseCases.Avaluos.GetSuggestedCommercialValueHandler>();
        services.AddScoped<RunPreflightHandler>();

        // HU #15301 (Épica #15203) — insumos de la cotización de compañía.
        services.AddScoped<UseCases.Cotizacion.CotizacionComparendos>();
        services.AddScoped<UseCases.Cotizacion.CotizacionInsumosResolver>();
        services.AddScoped<UseCases.Cotizacion.SimularCotizacionHandler>(); // HU #15310
        // HU #15304 a #15306 — cotizar, recotizar y leer. El limitador cuenta en memoria: uno por proceso.
        services.AddScoped<UseCases.Cotizacion.CotizarTramiteHandler>();
        services.AddScoped<UseCases.Cotizacion.GetCotizacionTramiteHandler>();
        services.AddSingleton<UseCases.Cotizacion.ICotizacionLimitador>(sp => new UseCases.Cotizacion.CotizacionLimitador(
            sp.GetRequiredService<UseCases.Cotizacion.CotizacionOpciones>().Limites, sp.GetService<TimeProvider>() ?? TimeProvider.System));
        // HU #15312 — conciliación con la factura del organismo (Super Admin).
        services.AddScoped<UseCases.Cotizacion.ListarConciliacionesHandler>();
        services.AddScoped<UseCases.Cotizacion.ConciliarCotizacionHandler>();
        services.AddScoped<ForzarMatriculaHandler>(); // Forzar matrícula (SuperAdmin)
        services.AddScoped<GetPreflightHandler>();

        // CF-02 (HU #10879/#10883) — consulta del paso 1 sin trámite creado y creación al avanzar al
        // paso 2. El store es SINGLETON: custodia en memoria las consultas del paso 1 (minutos) para
        // que crear el trámite no repita la llamada al proveedor externo.
        services.AddSingleton<IPreflightPreviewStore, InMemoryPreflightPreviewStore>();
        services.AddScoped<RunPreflightPreviewHandler>();
        // ADR-0051 Decisión 5 — sincroniza el actor "vendedor" desde las consultas del paso 1 (RUNT
        // persona natural / RUES persona jurídica) cuando el tipo no lo captura por formulario
        // (TRASPASO_UNILATERAL). Registrado ANTES de su consumidor.
        services.AddScoped<SyncSellerActorFromConsultationsHandler>();
        services.AddScoped<CreateProcedureInstanceFromConsultaHandler>();

        // HU #11203 — elección del mandatario que firma, adelantada al registro del trámite.
        // HU #13144/#13145 (ADR-0066) — evaluador único del mandatario y firmante previsto de solo lectura.
        services.AddScoped<MandateSignerEvaluator>();
        services.AddScoped<GetMandateSignerPrevistoHandler>();

        // FEATURE 05 — consulta RNMC desacoplada del pre-vuelo (corre en el paso final, por actor).
        services.AddScoped<RunRnmcConsultHandler>();
        services.AddScoped<GetRnmcHandler>();
        services.AddScoped<GetWizardStateHandler>();
        // HU #10478 — proveedor de consulta resuelto por tenant, para adaptar la UI del wizard.
        services.AddScoped<UseCases.Consultations.GetConsultationConfigHandler>();

        // HU-2 (N03): puerto de historial del lifecycle — 1 fila de status_history + 1 evento por transición.
        services.AddScoped<Domain.Tramites.Estados.ITramiteTransitionRecorder, UseCases.ProcedureInstances.Estados.TramiteTransitionRecorder>();
        services.AddScoped<UseCases.ProcedureInstances.Estados.GetStatusHistoryHandler>();
        // Épica #14781 — PDF de tracking (trámite e identidad): misma fuente que la pantalla.
        services.AddScoped<UseCases.ProcedureInstances.Tracking.GetTrackingPdfContentHandler>();
        services.AddScoped<UseCases.ProcedureInstances.Tracking.GetIdentityTrackingPdfContentHandler>();
        services.AddScoped<UseCases.ProcedureInstances.Notifications.GetNotificationDispatchesHandler>();

        // Biométrica (Slice 6, mock). El scorer es un MOCK determinista; se reemplazará por uno real
        // (proveedor biométrico) sin tocar handlers. Contract-first, igual que los consultation providers.
        services.AddSingleton<Biometrics.IBiometricScorer, Biometrics.MockBiometricScorer>();
        services.AddScoped<IniciarBiometriaHandler>();
        services.AddScoped<ListBiometriaHandler>();
        // HU #10234 — vista transversal del submódulo "Validaciones de Identidad" (todas las instancias).
        services.AddScoped<ListTenantBiometricValidationsHandler>();
        // HU #13296 — listado de validaciones manuales del Super Admin (cross-tenant).
        services.AddScoped<ListManualIdentityValidationsHandler>();
        // HU #13297 — detalle e imágenes (auditados) de una validación manual, solo Super Admin.
        services.AddScoped<GetManualDetailHandler>();
        services.AddScoped<GetManualImageHandler>();
        services.AddScoped<GetProviderImageHandler>(); // HU #14951
        // HU #11270 — vista agrupada por persona (ADR-0040); endpoint propio.
        services.AddScoped<ListTenantBiometricPersonsHandler>();
        // HU #12708 — Validación de Identidad de la red (cabeza de grupo, solo lectura).
        services.AddScoped<NetworkListIdentityPersonsHandler>();
        services.AddScoped<NetworkListPersonIdentityValidationsHandler>();
        services.AddScoped<NetworkGetIdentityAuditHandler>();
        services.AddScoped<GetBiometriaByTokenHandler>();
        services.AddScoped<CompletarBiometriaHandler>();
        services.AddScoped<SimularBiometriaHandler>();
        // HU #10350 — asegurar identidad vigente (reuso de validación ≤30 días) al guardar la parte.
        services.AddScoped<EnsureIdentityHandler>();
        // Bug #13194 (punto 4) — asegurar identidad + disparar el correo de validación (reutilizable por
        // ICT y por el gate de envío al organismo) y completar el RL de una PJ desde el directorio.
        services.AddScoped<EnsureIdentityAndNotifyHandler>();
        // Bug #13194 (P4, D2) — el gate de firma notifica cada parte sin firma vía este adaptador.
        services.AddScoped<IFirmaPendienteNotifier, EnsureIdentityFirmaPendienteNotifier>();
        // Bug #13194 (MAYOR-1) — partes del último bloqueo de firma de la petición (extensión del 409).
        services.AddScoped<UltimoBloqueoFirma>();
        services.AddScoped<RepresentanteLegalDesdeDirectorio>();

        // HU #10866 (CF-01, Feature #10864) — Prevalidación standalone (sin trámite): upsert de
        // la entidad Person + inicio de validación biométrica con ProcedureInstanceId=null.
        services.AddScoped<UseCases.Persons.IniciarPrevalidacionHandler>();
        // HU #10943 (CF-03, Feature #10864) — editar datos de contacto (reenvío automático si cambia
        // el correo) y reenviar manualmente una prevalidación standalone.
        services.AddScoped<UseCases.Persons.EditarPrevalidacionHandler>();
        services.AddScoped<UseCases.Persons.ReenviarPrevalidacionHandler>();
        // HU #14045 (Feature #14023, Épica #14021) — reenvío de la validación de una parte del portal de Persona Natural.
        services.AddScoped<UseCases.Persons.ReenviarValidacionPortalHandler>();
        // CF-06 (Feature #11004, ADR-0036) — detalle de UNA validación por id (poll), tenant-scoped,
        // sirve tanto a standalone como a trámite.
        services.AddScoped<UseCases.Persons.GetPrevalidacionDetailHandler>();
        // HU #11272 — historial multi-validación por persona (ADR-0040).
        services.AddScoped<UseCases.Persons.ListPersonBiometricValidationsHandler>();
        // HU #11751 (ADR-0050) — resolución/clasificación de vigencia de identidad por documento,
        // fuente única reutilizada también por MandateSignerDirectory (HU #11752).
        services.AddScoped<UseCases.Persons.IdentityVigenciaPorDocumentoResolver>();
        services.AddScoped<UseCases.Persons.GetIdentityVigenciaPorDocumentoHandler>();

        // Kyverum Verify (HU #10233): iniciar validación remota + procesar webhook firmado. El cliente
        // HTTP, el protector de secretos y el publisher de eventos se registran en Infraestructura.
        services.AddScoped<IniciarKyverumVerifyHandler>();
        services.AddScoped<KyverumWebhookHandler>();
        // Punto único de aplicación del resultado (webhook + reconciliación) y reconciliación por consulta
        // (fallback cuando el webhook se pierde): desatasca validaciones colgadas consultando a Kyverum.
        services.AddScoped<Identity.IdentityValidationResultApplier>();
        // Configurador GLOBAL de rondas de identidad: tope de reenvíos (por fila) y alerta por correo al rechazo terminal.
        services.AddScoped<Identity.Rounds.IIdentityRoundsPolicy, Identity.Rounds.IdentityRoundsPolicy>();
        // Reemisión automática tras un rechazo terminal de Kyverum (respeta el tope de rondas).
        services.AddScoped<Identity.IIdentityRejectionReissue, UseCases.Persons.IdentityRejectionReissueService>();
        services.AddScoped<UseCases.IdentityRounds.GetIdentityRoundsConfigHandler>();
        services.AddScoped<UseCases.IdentityRounds.UpdateIdentityRoundsConfigHandler>();
        services.AddScoped<ReconciliarIdentidadHandler>();

        // HU #10349 (fase 2) — consumidor de IdentityValidationCompleted: encadena firma/FUR de los
        // borradores finalizados del sujeto validado. Lo invoca el procesador de outbox (Infraestructura).
        services.AddScoped<Identity.IdentityValidationCompletedConsumer>();
        // HU #11196 — consumidor del MISMO evento para el lote de firma a posteriori: firma de una todos
        // los trámites marcados que esperaban a esa persona. Separado del anterior a propósito: son dos
        // políticas distintas y mezclarlas haría imposible saber cuál disparó qué.
        services.AddScoped<Identity.DeferredSignatureBatchConsumer>();
        services.AddScoped<ITramiteFirmaAplicador, TramiteFirmaAplicador>();
        services.AddScoped<MarcarFirmaPosteriorHandler>();
        // HU #10349 (fase 2) — observabilidad: consulta + reencolar eventos de identidad ATASCADOS (dead-letter).
        services.AddScoped<ListStuckIdentityValidationsHandler>();
        services.AddScoped<RequeueStuckIdentityValidationHandler>();
        services.AddScoped<RequeueAllStuckIdentityValidationsHandler>();
        // HU #10873 — alertas y recordatorios de validación de identidad (AC1/AC2), entrega POR PULL.
        services.AddScoped<ListIdentityValidationAlertsHandler>();

        // Firma electrónica + FUR. El proveedor de firma es MOCK swappable (contract-first).
        // IFurDocumentGenerator se registra en Infrastructure (FurOverlayDocumentGenerator — overlay PdfSharpCore, HU #10256).
        // MockFurDocumentGenerator se conserva para tests; solo se quitó el registro de DI.
        services.AddSingleton<Signatures.ISignatureProvider, Signatures.MockSignatureProvider>();
        // Certificado de identidad: el FUR embebe el PDF REAL de Kyverum (IKyverumCertificateClient,
        // registrado en Infraestructura, HttpClient con cookie). IIdentityCertificateGenerator (#10458,
        // QuestPDF) permanece registrado en Infraestructura; MockIdentityCertificateGenerator solo para tests.
        services.AddScoped<SolicitarFirmaHandler>();
        services.AddScoped<ListFirmasHandler>();
        services.AddScoped<SimularFirmaHandler>();
        services.AddScoped<ActorNameBreakdownReader>();
        services.AddScoped<GenerarFurHandler>();
        services.AddScoped<PreviewFurHandler>();
        services.AddScoped<ListFurClassificationsHandler>();
        // ADR-0036 §D9 (HU #10916) — resolución del mandatario al aprobar (consumida por AdminOtEndpoints).
        services.AddScoped<MandatoApprovalHandler>();
        // HU #10860 (ADR-0032) — el consolidado del wizard regenera en cascada el FUR/documentos en
        // caliente vía este puerto, resuelto al mismo GenerarFurHandler (mismo scope/unidad de trabajo).
        services.AddScoped<IExpedienteHotDocumentsRegenerator>(sp => sp.GetRequiredService<GenerarFurHandler>());
        // HU #14547 — regenerar SOLO el mandato (mandatario recalculado), mismo GenerarFurHandler del scope.
        services.AddScoped<IMandatoRegenerador>(sp => sp.GetRequiredService<GenerarFurHandler>());
        // Bug #11613 — envoltura trazada de la regeneración en caliente para los flujos internos del OT
        // (aprobar, asignar placa): inspecciona el resultado, loguea a Error y persiste evento.
        services.AddScoped<RegenerarDocumentosTrazadoHandler>();
        services.AddScoped<GetFurTemplateFormatHandler>(); // HU #10924 — formato de FUR por clasificación
        services.AddScoped<GenerarConsolidadoHandler>();
        // HU #12116 — firma automática de la impronta manual al radicar / asignar placa / backfill,
        // sin depender de que alguien genere el consolidado.
        services.AddScoped<FirmarImprontaManualSiListaHandler>();
        services.AddScoped<BackfillFirmaImprontaManualHandler>();
        // Copia de la firma de baúl de cada parte al radicar (el trámite radicado ya no lee el baúl en vivo).
        services.AddScoped<FirmaBaulCopiaCapturer>();
        // HU #12158 — acciones avanzadas del admin sobre el consolidado (limpiar/cargar externo).
        services.AddScoped<LimpiarConsolidadoHandler>();
        services.AddScoped<CargarConsolidadoExternoHandler>();
        services.AddScoped<AdminDocumentoTiposHandler>(); // Bug #14604 — tipos de documento que el admin puede cargar
        services.AddScoped<AdminDocumentoVersionesHandler>(); // HU #15252 — versiones anteriores, solo Super Admin
        services.AddScoped<AdminCargarDocumentoHandler>(); // Bug #14604 — carga administrativa de documentos en cualquier estado
        // HU #14547 — «Regenerar mandato y consolidado» (solo SuperAdmin).
        services.AddScoped<RegenerarMandatoYConsolidadoHandler>();
        // HU #12159 — cambio de estado administrativo (sin TramiteStateMachine, excluye 'aprobado').
        services.AddScoped<AdminCambiarEstadoHandler>();
        // HU #12160 — anulación administrativa (cualquier origen, excluye 'aprobado' y 'revocado').
        services.AddScoped<AdminAnularHandler>();
        // HU #12161 — reenvío administrativo de la validación de identidad de un trámite (correo
        // opcional), fuera del gate not_draft y del mecanismo standalone.
        services.AddScoped<AdminReenviarValidacionIdentidadHandler>();
        // HU #13821 (Épica #13817) — a quién se le puede reenviar: una entrada por persona sin firmar.
        services.AddScoped<ListValidacionesReenviablesHandler>();
        services.AddScoped<AdminReenviarValidacionesLoteHandler>();
        // HU #13284/#13287 (Épica #13202) — activar el flujo manual de identidad y regenerar su enlace (Super Admin). El
        // notificador del enlace (IManualCaptureLinkNotifier, correo al titular) se registra en Infraestructura.
        services.AddScoped<ActivarIdentidadManualHandler>();
        // Bug #15020 — recuperar la aprobación de la verificación Kyverum cancelada por el flujo manual.
        services.AddScoped<RecuperarAprobacionKyverumHandler>();
        services.AddScoped<VencerIdentidadHandler>();
        services.AddScoped<RegenerarEnlaceManualHandler>();
        services.AddScoped<CopiarEnlaceManualHandler>();
        // HU #13298/#13299 (Feature #13282 C) — aprobar y rechazar la revisión manual (Super Admin).
        services.AddScoped<AprobarValidacionManualHandler>();
        services.AddScoped<RechazarValidacionManualHandler>();
        // HU #13289/#13290 (Feature #13281 B) — captura manual pública por token.
        services.AddScoped<UseCases.ProcedureInstances.ManualCapture.GetManualCaptureHandler>();
        services.AddScoped<UseCases.ProcedureInstances.ManualCapture.RegistrarConsentimientoManualHandler>();
        services.AddScoped<UseCases.ProcedureInstances.ManualCapture.EnviarCapturaManualHandler>();
        // Épica #14777 — solicitud de ayuda del cliente desde el enlace de captura (despacho en segundo plano en Infraestructura).
        services.AddScoped<UseCases.ProcedureInstances.ManualCapture.SolicitarAyudaCapturaManualHandler>();
        // HU #12162 — reasignar el gestor responsable del trámite (AssignedToUserId), sin tocar
        // CreatedByUserId (quién radicó).
        services.AddScoped<AdminReasignarGestorHandler>();
        // HU #12162 (AC-selector) — gestores disponibles del tenant para el selector de reasignación.
        services.AddScoped<ListGestoresDisponiblesHandler>();
        // HU #11051 — gate de generación documental del GESTOR (estado final ⇒ documentación definitiva).
        // Lo consumen SOLO los endpoints de /api/v1/tramites; la regeneración interna del sistema
        // (aprobación OT, placa, identidad validada, transiciones) NO pasa por él a propósito.
        services.AddScoped<GeneracionDocumentalGestorGuard>();
        // Feature #10701 — presigned view URL inline (HU #10702) y consolidado maestro (HU #10706).
        services.AddScoped<GetAttachmentPreviewUrlHandler>();
        services.AddScoped<VisorDocumentoHandler>(); // Bug #14912 — entrega del PDF por ticket de corta vida
        services.AddScoped<GenerarConsolidadoMaestroHandler>();
        // HU #12785 — ruta única de entrega de ambos consolidados (reconstruye solo si está desactualizado).
        services.AddScoped<EntregarConsolidadoHandler>();
        // HU #12795 (Épica #12760) — un trabajo de la cola de regeneración anticipada: comprueba
        // vigencia / estado final / migrado / Source=user y delega en los dos handlers de arriba.
        services.AddScoped<RegenerarConsolidadoAnticipadoHandler>();
        // HU #12798 — bitácora de fallos de regeneración del consolidado (evento
        // consolidado_regeneracion_fallida + aviso en cascada) y POST del wizard con respaldo del anterior.
        services.AddScoped<ConsolidadoFalloBitacora>();
        services.AddScoped<GenerarConsolidadoConRespaldoHandler>();
        // Perfil OT: visualizar el consolidado y adjuntar la Licencia de Tránsito (LT) sobre
        // trámites de clientes (se ejecutan en el scope RLS del tenant cliente vía AdminOtEndpoints).
        services.AddScoped<DescargarConsolidadoHandler>();
        services.AddScoped<AdjuntarLicenciaTransitoHandler>();
        // Descarga on-demand del certificado (PDF) de la validación de identidad desde Kyverum.
        services.AddScoped<DescargarCertificadoIdentidadHandler>();
        services.AddScoped<Identity.IdentitySignatureCapture>();
        services.AddScoped<Identity.IIdentitySignatureCapture>(sp => sp.GetRequiredService<Identity.IdentitySignatureCapture>());
        // HU #14301 (Feature #14300, Épica #14271) — carta de identidad de FLIT al aprobar una validación manual.
        services.AddScoped<Identity.IIdentityLetterService, Identity.IdentityLetterService>();
        // Bitácora de solo lectura del ciclo de una validación (diagnóstico desde la API).
        services.AddScoped<GetIdentityAuditHandler>();
        // CF-07 (Feature #11004, ADR-0036) — misma bitácora, sin depender de instanceId (standalone + trámite).
        services.AddScoped<GetIdentityAuditByValidationHandler>();

        // Portal público de participantes + consent Ley 1581 (Slice 7 Part B). Magic-link con token
        // hasheado (solo SHA-256 en BD); el portal agrega/encadena biométrica y firma reusando los
        // handlers existentes (no se duplican reglas).
        services.AddScoped<InvitarParticipanteHandler>();
        services.AddScoped<ListParticipantesHandler>();
        services.AddScoped<ReinvitarParticipanteHandler>();
        services.AddScoped<GetPortalByTokenHandler>();
        services.AddScoped<AceptarConsentimientoHandler>();
        services.AddScoped<SubirDocumentoPortalHandler>();
        services.AddScoped<FinalizarPortalHandler>();
        services.AddScoped<GetFirmaUrlPortalHandler>();
        services.AddScoped<SimularFirmaPortalHandler>();

        // HU #11304 (Feature #11301, ADR-0041) — único punto de escritura del almacén canónico de
        // certificaciones. Lo consumen los escritores de SOAT/RTM/RUES (consulta, OCR y validación
        // del OT) para que la precedencia entre fuentes sea una sola regla y no una por escritor.
        services.AddScoped<UseCases.Certifications.ICertificationIngestionService,
            UseCases.Certifications.CertificationIngestionService>();

        // HU #10878 (Feature #10862, CF-04, ADR-0030/ADR-0031) — cache-aside cross-trámite de
        // consultas externas, consumido por los 3 handlers de consulta de abajo.
        services.AddScoped<UseCases.Consultations.ExternalQueryCacheService>();
        services.AddScoped<UseCases.Consultations.RunConsultationHandler>();

        // Epic #12543 — aceptación de Términos y Condiciones antes de crear un trámite.
        services.AddScoped<UseCases.TermsAcceptance.RecordProcedureTermsAcceptanceHandler>();

        // Confirmación RUNT (Epic #12234, Feature #12276): configuración global (HU #12277).
        services.AddScoped<UseCases.RuntConfirmation.GetRuntConfirmationSettingsHandler>();
        services.AddScoped<UseCases.RuntConfirmation.UpdateRuntConfirmationSettingsHandler>();
        services.AddScoped<UseCases.RuntConfirmation.ReevaluateRuntConfirmationAttemptHandler>();
        services.AddScoped<UseCases.RuntConfirmation.RuntConfirmationRunner>();
        services.AddScoped<UseCases.RuntConfirmation.ListRuntConfirmationAttemptsHandler>();
        services.AddScoped<UseCases.RuntConfirmation.GetRuntConfirmationAttemptHandler>();
        services.AddScoped<UseCases.RuntConfirmation.ListRuntConfirmationRunsHandler>();
        services.AddScoped<UseCases.RuntConfirmation.ConsultNowHandler>();
        services.AddScoped<UseCases.Consultations.RuntPersonLookupHandler>();
        services.AddScoped<UseCases.Consultations.RuntPersonManualConfirmationHandler>();
        services.AddScoped<UseCases.Consultations.ValidateSoatViaRuntHandler>();
        // Lookup jurídico RUES (bifurcación del "Consultar RUNT" para persona jurídica / NIT).
        services.AddScoped<UseCases.Consultations.RuesPersonLookupHandler>();
        // HU sin ADO 2026-08-11 — mismo lookup RUES pero SIN instancia (paso 1, casilla 19 del FUR).
        services.AddScoped<UseCases.Consultations.RuesPreviewHandler>();

        // OCR semántico de documentos de trámites (prompt + LLM de visión). El handler es Application;
        // el IDocumentOcrAnalyzer (mock | Anthropic según Ocr:Provider) se registra en Infraestructura
        // (AddOcr) — mismo split app-layer/infra que los consultation providers.
        services.AddScoped<Ocr.AnalyzeDocumentHandler>();

        // Cargue masivo: clasifica el archivo, recorta y verifica cada documento. Mismo split — el
        // IDocumentBatchClassifier (mock | Anthropic) también se registra en AddOcr.
        services.AddScoped<Ocr.AnalyzeBatchHandler>();

        services.AddScoped<ListProcedureEntitiesHandler>();
        services.AddScoped<ListExternalDataSourcesHandler>();
        services.AddScoped<ListConsultationTemplatesHandler>();
        services.AddScoped<ApplyConsultationTemplateFieldsHandler>();

        // HU #11462 — resolución de destinatarios del aviso de cambio de estado (ADR-0045).
        services.AddScoped<Notifications.ITramiteNotificationRecipientResolver,
            Notifications.TramiteNotificationRecipientResolver>();

        // HU #12572 (Feature #12565) — endpoint de solicitud de revocatoria.
        services.AddScoped<UseCases.RevocationRequests.RequestRevocationHandler>();

        // HU #12578 (Feature #12565) — listado dedicado "Revocatorias" del lado gestor.
        services.AddScoped<UseCases.RevocationRequests.ListRevocationRequestsHandler>();

        // HU #15121–#15123 (Feature "devolver estado") — handlers del sub-flujo de devolución.
        services.AddScoped<UseCases.ReturnRequests.SubmitReturnRequestHandler>();
        services.AddScoped<UseCases.ReturnRequests.GetReturnRequestHandler>();
        services.AddScoped<UseCases.ReturnRequests.DecideReturnRequestHandler>();

        // HU #12148 — validación OT de firma digital de impronta manual.
        services.AddScoped<ListImprintSignaturesByPlacaHandler>();
        services.AddScoped<ValidateImprintSignatureHandler>();
        services.AddScoped<GetImprintSignaturePreviewUrlHandler>();
        services.AddScoped<ListImprintSignatureValidationsHandler>();

        // Épica #13216 — HU13370: resolución de la selección del lote por origen (la bandeja OT añade el suyo).
        services.AddScoped<UseCases.ConsolidadoLotes.ILoteSeleccionResolver,
            UseCases.ConsolidadoLotes.TramitesSeleccionResolver>();
        // Épica #13216 — HU13383: selección del Super Admin (origen superadmin) sobre el mismo listado, sin compañía.
        services.AddScoped<UseCases.ConsolidadoLotes.ILoteSeleccionResolver,
            UseCases.ConsolidadoLotes.SuperAdminSeleccionResolver>();
        services.AddScoped<UseCases.ConsolidadoLotes.LoteSeleccionResolverPorOrigen>();

        // Épica #14676 (HU #14994) — carga masiva de documentos: trámites visibles y elegibles por principal de canal.
        services.AddScoped<UseCases.CargaDocumentos.ICargaDocumentosVisibilidad,
            UseCases.CargaDocumentos.CargaDocumentosVisibilidad>();
        services.AddScoped<UseCases.CargaDocumentos.ResolverTramitesCargablesHandler>();
        // Épica #14676 (HU #14992) — consulta de faltantes documentales por lote.
        services.AddScoped<UseCases.CargaDocumentos.GetFaltantesDocumentalesHandler>();
        // Épica #14676 (HU #14997) — recepción del lote: crear, subir archivos, leer.
        services.AddScoped<UseCases.CargaDocumentos.CargaDocumentosResolverTramites>();
        services.AddScoped<UseCases.CargaDocumentos.CrearLoteCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.SubirArchivoCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.GetLoteCargaDocumentosHandler>();
        // Épica #14676 (HU #15001) — worker de análisis del lote: clasificación y conflictos. El OCR es un punto de extensión
        // (HU 3.2 registra su implementación antes de esta: TryAdd no la pisa).
        services.AddSingleton(sp => new UseCases.CargaDocumentos.Proceso.CargaDocumentosContextoCache(sp.GetService<TimeProvider>()));
        services.AddScoped<UseCases.CargaDocumentos.Proceso.CargaDocumentosContextoLoteCargador>();
        // HU #15002 — el paso real: OCR del trámite reutilizado, cruce placa+VIN y tolerancia a fallos del proveedor.
        services.AddScoped<UseCases.CargaDocumentos.Proceso.ICargaDocumentosOcrPaso,
            UseCases.CargaDocumentos.Proceso.OcrCargaDocumentosPaso>();
        services.AddScoped<UseCases.CargaDocumentos.Proceso.AnalizarArchivoCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.Proceso.IniciarLoteCargaDocumentosHandler>();
        // Épica #14676 (HU #14993) — endpoint masivo de faltantes: ids o ID/placa, tope y mensajes por lote.
        services.AddScoped<UseCases.CargaDocumentos.ConsultarFaltantesLoteHandler>();
        // Épica #14676 (HU #14998) — plantilla zip con carpetas ID_placa/ y faltantes.txt (reutiliza la consulta de faltantes).
        services.AddScoped<UseCases.CargaDocumentos.GenerarPlantillaCargaHandler>();
        // Épica #14676 (HU #14999) — cancelar un lote no confirmado y purgar los vencidos (borrado criptográfico de temporales).
        services.AddScoped<UseCases.CargaDocumentos.CancelarLoteCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.PurgarCargaDocumentosVencidosHandler>();
        // Épica #14676 (HU #15003) — consulta y decisiones de la revisión del lote (la foto del lote es la misma del worker).
        services.AddScoped<UseCases.CargaDocumentos.Proceso.ICargaDocumentosContextoProveedor>(
            sp => sp.GetRequiredService<UseCases.CargaDocumentos.Proceso.CargaDocumentosContextoLoteCargador>());
        services.AddScoped<UseCases.CargaDocumentos.Revision.ConsultarRevisionLoteCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.Revision.GuardarDecisionesRevisionCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.Revision.AbrirArchivoCargaDocumentosHandler>();
        // HU #15004 — confirmación: foto del lote de vigencia corta, el adjuntado del worker y el endpoint de confirmar.
        services.AddSingleton(sp => new UseCases.CargaDocumentos.Confirmacion.CargaDocumentosContextoFresco(sp.GetService<TimeProvider>()));
        services.AddScoped<UseCases.CargaDocumentos.Confirmacion.AdjuntarArchivoCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.Confirmacion.ConfirmarLoteCargaDocumentosHandler>();
        services.AddScoped<UseCases.CargaDocumentos.Confirmacion.ReintentarLoteCargaDocumentosHandler>();
        // HU #15006 — resultado del lote terminado: por trámite, por archivo y lo que sigue faltando.
        services.AddScoped<UseCases.CargaDocumentos.Resultado.ConsultarResultadoLoteCargaDocumentosHandler>();
        // HU #15066 — lote de LICENCIAS DE TRÁNSITO del OT (kind = licencias_ot): crear, analizar (asignación por nombre/OCR y cotejo),
        // revisar, confirmar (reusa AdjuntarLicenciaTransitoHandler) y resultado.
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.CrearLoteLicenciasOtHandler>();
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.AnalizarLicenciaOtPaso>();
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.LicenciasOtContextoCargador>();
        services.AddSingleton(sp => new UseCases.CargaDocumentos.LicenciasOt.LicenciasOtContextoFresco(sp.GetService<TimeProvider>()));
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.ConsultarRevisionLicenciasOtHandler>();
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.GuardarDecisionesLicenciasOtHandler>();
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.ConfirmarLoteLicenciasOtHandler>();
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.AdjuntarLicenciaOtArchivoHandler>();
        services.AddScoped<UseCases.CargaDocumentos.LicenciasOt.ConsultarResultadoLicenciasOtHandler>();

        // Épica #13216 — HU13373: crear el lote (selección congelada + auditoría lote_creado en una transacción).
        services.AddScoped<UseCases.ConsolidadoLotes.CrearLoteConsolidadosHandler>();
        // Épica #13216 — HU13420: ver y editar los parámetros del motor desde el Super Admin.
        services.AddScoped<UseCases.ConsolidadoLotes.ObtenerParametrosMotorLoteHandler>();
        services.AddScoped<UseCases.ConsolidadoLotes.ActualizarParametrosMotorLoteHandler>();
        // Épica #13216 — HU13375: procesamiento por ítem del lote (entregador común, procesadores por origen y handler).
        services.AddScoped<UseCases.ConsolidadoLotes.ILoteItemEntregador, UseCases.ConsolidadoLotes.ConsolidadoLoteEntregador>();
        services.AddScoped<UseCases.ConsolidadoLotes.ILoteItemOrigen, UseCases.ConsolidadoLotes.TramitesLoteItemOrigen>();
        services.AddScoped<UseCases.ConsolidadoLotes.ILoteItemOrigen, UseCases.ConsolidadoLotes.SuperAdminLoteItemOrigen>();
        services.AddScoped<UseCases.ConsolidadoLotes.LoteItemOrigenPorOrigen>();
        services.AddScoped<UseCases.ConsolidadoLotes.ProcesarItemLoteHandler>();
        // Épica #13216 — HU13378: empaquetado de partes (ZIP + cifrado + subida) y plan B del snapshot (adjunto actual).
        services.AddScoped<UseCases.ConsolidadoLotes.IConsolidadoLoteAdjuntoActual, UseCases.ConsolidadoLotes.ConsolidadoLoteAdjuntoActual>();
        services.AddScoped<UseCases.ConsolidadoLotes.EmpaquetarParteHandler>();
        // Épica #13216 — HU13379: consulta del lote (actual / por id), descarga de partes del dueño y purga a las 24 h.
        services.AddScoped<UseCases.ConsolidadoLotes.ConsultarLoteConsolidadosHandler>();
        services.AddScoped<UseCases.ConsolidadoLotes.DescargarParteHandler>();
        services.AddScoped<UseCases.ConsolidadoLotes.PurgarLotesExpiradosHandler>();
        // Épica #13216 — HU13385: cancelación del lote por su dueño (lote_cancelado en la misma transacción).
        services.AddScoped<UseCases.ConsolidadoLotes.CancelarLoteConsolidadosHandler>();

        // Épica #14775 (HU 2.1, ADR-0091) — muro de mensajes por trámite (OT y SuperAdmin).
        services.AddScoped<UseCases.ProcedureMessages.ListProcedureMessagesHandler>();
        services.AddScoped<UseCases.ProcedureMessages.PublishProcedureMessageHandler>();
        services.AddScoped<UseCases.ProcedureMessages.EditProcedureMessageHandler>();
        // Épica #14775 (HU #15073/#15079) — acceso al trámite de las rutas del muro del gestor y de la red (paridad con el detalle).
        services.AddScoped<UseCases.ProcedureMessages.ProcedureMessageTramiteAccess>();

        return services;
    }
}

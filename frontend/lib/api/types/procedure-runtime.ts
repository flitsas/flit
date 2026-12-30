import type { OtGrupoPlaca } from '@/lib/api/types-ot';

import type { QueryCondition } from '@/lib/api/queries';
// Tipos espejo de los DTOs de instancia de trámite (runtime/operación).
// La CONFIG dinámica (steps/sections/fields) se reutiliza desde
// procedure-parametrization.ts — aquí solo se modelan instancias y el stub semáforo.

import type {
  ProcedureFamily,
  ProcedureStep,
} from './procedure-parametrization';

// N 03 (ADR-0022) — estados de NEGOCIO del trámite, vocabulario único de la API.
// Fuente de verdad de labels/estilos: lib/tramites/estados.ts.
/** Valor de la columna «Confirmado en RUNT» (Feature #12276): mismo vocabulario que `RuntConfirmedColumn` del backend. */
export type RuntConfirmedValue = 'yes' | 'no' | 'not_consulted';

export type InstanceStatus =
  | 'borrador'
  | 'anulado'
  | 'preparado'
  // ADR-0059 (Epic #12549) — ruta de placa de la matrícula inicial: radicado sin placa (el OT la
  // asigna) y con placa asignada (el gestor gestiona SOAT/impuestos y envía al OT).
  | 'preasignacion'
  | 'asignado'
  | 'entregado'
  | 'aprobado'
  | 'rechazado'
  // HU #12166 — el OT deshizo su propia aprobación. Final.
  | 'revocado'
  // HU #10870 — reabre la edición de un entregado/rechazado sin volver a borrador; re-radicar
  // (subsanacion → entregado) es la única transición permitida desde aquí (HU #10874, AC2).
  | 'subsanacion'
  // HU #12166 (Feature #12156) — Aprobado→Revocado (unilateral del OT o vía revocatoria solicitada,
  // Feature #12565): libera placa/VIN, la documentación anterior queda histórica. Faltaba en este
  // vocabulario — sin él, cualquier `switch`/lookup tipado sobre `InstanceStatus` no podía distinguir
  // 'revocado' de un estado desconocido cualquiera.
  | 'revocado';

/**
 * ADR-0059 — estado desde el que el OT rechazó por última vez (`entregado` | `preasignacion`), o
 * `null` si el trámite no está rechazado o ya se tomó en subsanación. Activa el distintivo
 * «Rechazado preasignación» del gestor.
 */
export type RejectedFrom = 'entregado' | 'preasignacion';



/**
 * HU #12573 (Feature #12565) — gates del botón "Solicitar revocatoria" (AC1-AC3), YA RESUELTOS por el
 * backend con la MISMA regla de negocio que el gate de creación de la solicitud (`RevocationRequestGate`,
 * HU #12571/#12572): fuente FLIT (no ICT/migrado) + ventana en días hábiles desde la aprobación
 * ORIGINAL. Evita reimplementar el cálculo de días hábiles en el cliente. Solo viene poblado cuando
 * `status === 'aprobado'` — en cualquier otro estado (o en la vista de red, que no la calcula) llega
 * `null`/`undefined`.
 */
export interface RevocationEligibility {
  /** AC1/AC3 — el trámite fue creado en FLIT (no integración ICT ni foto migrada de V1). */
  sourceSupported: boolean;
  /** Fecha límite de la ventana, ya calculada en días hábiles. `null` = sin ventana configurada = sin límite. */
  windowExpiresAt: string | null;
  /** AC3 — `true` si hay ventana configurada y ya venció (motivo "Ventana de revocatoria vencida"). */
  windowExpired: boolean;
}

/**
 * HU #12575 (Feature #12565, AC1) — los dos únicos valores que el backend considera ACTIVOS
 * (`ProcedureRevocationRequestStatus.EsActivo`, HU #12571): una fila `aprobada`/`rechazada` ya no es
 * "activa" y por tanto nunca llega en {@link ActiveRevocationRequest} (decisión que resuelve la
 * HU #12576, todavía no implementada).
 */
export type ActiveRevocationRequestStatus = 'solicitada' | 'en_revision';

/**
 * HU #12575 (Feature #12565, AC1) — sub-estado ACTIVO de revocatoria sobre un trámite `aprobado`,
 * ORTOGONAL al `status` del trámite (que permanece 'aprobado' durante todo el sub-flujo, ADR-0022):
 * mismo precedente que `PlateFlowStatus` para la ruta de placa. Gobierna el badge secundario del
 * detalle. `null`/ausente en `ProcedureInstanceDetail.activeRevocationRequest` = no hay solicitud
 * activa ahora mismo.
 */
export interface ActiveRevocationRequest {
  status: ActiveRevocationRequestStatus;
  attemptNumber: number;
  requestedAt: string;
}

/**
 * Feature #12565 — decisión del OT sobre el intento de revocatoria MÁS RECIENTE, para el detalle del
 * trámite (gestor y OT) incluso después de que el sub-flujo ya se cerró. Ausente/null cuando nunca se
 * solicitó una revocatoria o cuando la solicitud sigue activa (ver {@link ActiveRevocationRequest}).
 */
export interface RevocationDecision {
  /** 'aprobada' | 'rechazada' */
  status: 'aprobada' | 'rechazada';
  attemptNumber: number;
  requestedAt: string;
  decidedAt: string;
  /** Motivo con el que el gestor pidió la revocatoria. */
  reason: string | null;
  /** Motivo de la decisión del OT: obligatorio al rechazar, opcional al aprobar. */
  decisionReason: string | null;
}

/**
 * HU #12574 (Feature #12565) — payload del Paso 2 del modal de revocatoria: motivo + los 2 checks
 * de confirmación (AC1/AC2 del texto de copy) + el documento de soporte (PDF, "el certificado" es
 * el mismo adjunto obligatorio, no un segundo documento). Viaja como multipart/form-data
 * (POST /instances/{id}/revocation-requests, HU #12572 — el archivo no cabe en JSON).
 */
export interface RequestRevocationInput {
  reason: string;
  confirmAccuracy: boolean;
  confirmConsequences: boolean;
  file: File;
}

/** Cuerpo 201 de POST /instances/{id}/revocation-requests (espejo de `RequestRevocationResult` backend). */
export interface RequestRevocationResult {
  id: string;
  procedureInstanceId: string;
  attemptNumber: number;
  status: string;
  requestedAt: string;
}

/** Configuración pública por code: GET /procedure-types/{code}/configuration. */
export interface ProcedureConfiguration {
  id: string;
  code: string;
  name: string;
  family: ProcedureFamily;
  publishedAt: string | null;
  conformationRules: unknown[];
  steps: ProcedureStep[];
}

/**
 * POST /tramites/instances — tenant viaja en el BODY (inconsistencia documentada).
 *
 * Entrada por MODALIDAD (M0): el backend deriva la tipología desde `modalidad`,
 * por lo que `procedureTypeId` ya NO es obligatorio cuando se envía `modalidad`.
 * Se mantiene `procedureTypeId` opcional para el flujo legacy (selector de tipos
 * publicados) que aún cubren los tests del wizard.
 */
export interface CreateInstanceRequest {
  tenantId: string;
  createdByUserId: string;
  modalidad?: WizardModalidad;
  procedureTypeId?: string;
  transitOfficeId?: string;
}

/**
 * CF-02 (HU #10879/#10883) — datos del vehículo capturados en el PASO 1, cuando el trámite todavía
 * no existe. Alimentan tanto la consulta desacoplada (`runPreflightPreview`) como la creación al
 * avanzar al paso 2 (`createInstanceFromConsulta`).
 */
export interface ConsultaVehiculoInput {
  /** Familia del trámite; gobierna el bloqueo por compañía. El nombre del campo es heredado. */
  modalidad: ProcedureFamily | WizardModalidad;
  /**
   * ADR-0050 — `code` del tipo elegido en el catálogo. Manda sobre `modalidad`: decide qué
   * identificador exige la consulta y qué trámite se crea. Sin él, todo lo que no fuera traspaso se
   * consultaba y creaba como matrícula inicial.
   */
  procedureTypeCode?: string | null;
  vin?: string | null;
  plate?: string | null;
  ownerDocumentType?: string | null;
  ownerDocumentNumber?: string | null;
  /**
   * HU #11199 — secretaría de tránsito elegida en el primer paso. Obligatoria en matrícula inicial
   * (sin ella el backend no consulta el VIN); en traspaso va nula, porque el organismo lo impone el
   * RUNT según dónde esté matriculado el vehículo.
   */
  transitOfficeId?: string | null;
  /**
   * Paridad FLIT 1 — el SuperAdmin decidió seguir con la matrícula pese a que el vehículo ya figura
   * matriculado. Solo se envía tras confirmarlo en el modal; el backend lo ignora para otros roles.
   */
  forzarMatricula?: boolean;
  /**
   * Token de la consulta guardada que trae el 422 «ya matriculado». Solo se envía junto con
   * `forzarMatricula` para que el backend no vuelva a consultar el RUNT.
   */
  previewToken?: string | null;
}

/**
 * Resultado de la consulta del paso 1 SIN trámite creado. `previewToken` se devuelve al backend al
 * avanzar al paso 2 para que la creación reuse esta consulta en vez de repetirla contra el RUNT.
 */
export interface PreflightPreviewResult {
  previewToken: string;
  preflight: PreflightSnapshot;
  /** Atributos del vehículo hidratados por la consulta, en la forma que ya pinta el wizard. */
  vehicleFields: FieldValue[];
  /**
   * Epic #12550 — ruta de la matrícula inicial que decide el RUNT: `corta` si el vehículo ya tiene
   * placa (llega al organismo en Entregado), `larga` si no (Preasignación). `null` fuera de matrícula.
   */
  route: MatriculaRuta | null;
  /**
   * Organismo ante el que se radica la Ruta Corta: el que reporta el RUNT, ya resuelto contra los
   * habilitados de la compañía. `null` en Ruta Larga (lo elige el gestor).
   */
  transitOffice: PreflightPreviewTransitOffice | null;
  /**
   * HU9 (registro diferido 2026-11-09) — grupo de formato de placa de la clase consultada, resuelto
   * por el backend con su catálogo (misma regla de HU8). Opcional: sin él el paso 1 usa las listas
   * exactas por `vehicle_class` (HU5).
   */
  grupoPlaca?: OtGrupoPlaca | null;
}

export type MatriculaRuta = 'corta' | 'larga';

export interface PreflightPreviewTransitOffice {
  id: string;
  code: string;
  name: string;
  cityName: string | null;
}

/** Trámite recién creado al avanzar al paso 2, con su preflight ya persistido. */
export interface CreateFromConsultaResult {
  instance: ProcedureInstanceSummary;
  preflight: PreflightSnapshot | null;
}

export interface ProcedureInstanceSummary {
  id: string;
  referenceNumber: string;
  status: InstanceStatus;
  procedureTypeId: string;
  tenantId: string;
  createdAt: string;
  submittedAt?: string | null;
  /** HU #10350 — sello de borrador finalizado (datos completos a la espera de identidad async). */
  draftFinalizedAt?: string | null;
}

/**
 * Respuesta de POST /instances/{id}/enviar-al-ot (ADR-0059). El trámite pasó a Entregado, pero
 * puede hacerlo con salvedades: p. ej. la compañía permite continuar sin SOAT vigente
 * (`warningCode = 'soat_no_vigente_advertencia'`). La UI debe mostrar `warningMessage` aunque la
 * llamada haya sido exitosa.
 */
export interface EnviarAlOtResult {
  instance: ProcedureInstanceSummary | null;
  warningCode: string | null;
  warningMessage: string | null;
}

// ── Listado de instancias (Slice M6) ───────────────────────────────
// Contrato FIJO acordado con backend:
//   GET /api/v1/tramites/instances  (X-Tenant-Id)  -> { items: InstanceSummary[] }
// Resumen pensado para la tabla de "Trámites en curso" de OperacionView:
// trae placa/VIN/vehículo/comprador desnormalizados + progreso del wizard.
export interface InstanceSummary {
  id: string;
  referenceNumber: string;
  /**
   * ADR-0050 — FAMILIA del tipo de trámite (`MATRICULAS` | `TRASPASO` | `OTROS`). Conserva el
   * nombre `modalidad` porque así viaja en el contrato del listado; lo que cambió es su contenido,
   * que antes era una de las dos modalidades de entrada.
   */
  modalidad: ProcedureFamily;
  /**
   * ADR-0050 — nombre del TIPO en el catálogo («Blindaje», «Cambio de color», «Levantamiento de
   * prenda»…). La familia sola identifica bien una matrícula o un traspaso, pero agrupa quince tipos
   * bajo «Otros»: sin esto, tres trámites distintos se ven idénticos en el listado.
   * Ausente en expedientes servidos por un backend anterior a este campo.
   */
  tipoNombre?: string | null;
  /** `code` canónico del tipo, para decidir por tipo sin depender del nombre mostrado. */
  tipoCodigo?: string | null;
  /**
   * HU #12182 — marcas informativas de la fila: el trámite tiene un gravamen de prenda, o declara
   * (o ES) una transformación del vehículo. Las decide el servidor con `TramiteMarcas`; el cliente
   * solo las pinta. Un mismo trámite puede llevar las dos.
   *
   * Opcionales para expedientes servidos por un backend anterior al campo: la columna pinta un
   * guion, que es lo mismo que pinta cuando la marca es `false`.
   */
  tienePrenda?: boolean;
  tieneTransformacion?: boolean;
  /**
   * ADR-0053 (Múltiple Propietario) — algún lado del trámite tiene 2+ propietarios. Marca
   * informativa de la fila, como prenda y transformación.
   */
  multiplesPropietarios?: boolean;
  /**
   * En qué punto del canal Quipux está el trámite. Nulo o ausente: no va por Quipux (o backend
   * anterior al campo). La columna «Marcas» lo pinta como píldora con texto.
   */
  quipuxEstado?: 'en_cola' | 'radicado' | 'fallido' | 'rechazado' | 'aprobado' | null;
  /** Id del último envío Quipux del trámite (trazabilidad en `/log-qx/{id}`). Nulo: aún sin envío. */
  quipuxEnvioId?: string | null;
  /**
   * ADR-0053 — todos los propietarios de cada lado, principal primero, con la acreditación de CADA
   * persona. `vendedorNombre`/`compradorNombre` traen solo al principal; con copropietarios la celda
   * ofrece un desplegable con esta lista. Ausentes en backends anteriores al campo: la celda cae al
   * nombre único de siempre.
   */
  vendedoresActores?: ActorListado[] | null;
  compradoresActores?: ActorListado[] | null;
  /**
   * Feature #12276 (HU #12312) — «Confirmado en RUNT». Exactamente uno de tres valores en trámites
   * aprobados; `null`/ausente cuando no aplica. La celda pinta SÍ / NO / — y NADA más: intentos,
   * marcas y motivos son del Historial interno de plataforma, no del gestor.
   */
  runtConfirmed?: RuntConfirmedValue | null;
  /**
   * Epic #14503 (HU #14744) — dígito de preferencia de placa, SOLO en matrícula inicial (en el resto
   * de trámites los cuatro campos vienen `null`). `plateDigitoPreferido`: 0-9, o `null` si no indicó
   * o declaró sin preferencia. `plateDigitoDeclarado`: `true` con dígito `null` = «sin preferencia»;
   * `null`/`false` = no decidido. `clase`: vehicle_class crudo (decide Inicia/Termina). `placaRutaCorta`:
   * `true` = la placa vino del RUNT (no hay preferencia que mostrar). Opcionales: backends anteriores.
   */
  plateDigitoPreferido?: string | null;
  plateDigitoDeclarado?: boolean | null;
  clase?: string | null;
  placaRutaCorta?: boolean | null;
  estado: InstanceStatus;
  /** ADR-0059 — origen del último rechazo; `preasignacion` pinta «Rechazado preasignación». */
  rejectedFrom?: RejectedFrom | null;
  placa: string | null;
  vin: string | null;
  vehiculoMarca: string | null;
  vehiculoLinea: string | null;
  compradorNombre: string | null;
  compradorDocumento: string | null;
  /**
   * HU #11020 — parte SALIENTE del traspaso, para identificar el trámite desde el dashboard sin
   * abrirlo. `null` en matrícula inicial (no hay vendedor).
   */
  vendedorNombre?: string | null;
  vendedorDocumento?: string | null;
  organismoTransito: string | null;
  pasoActual: number;
  totalPasos: number;
  /**
   * Rótulo del paso en curso, tomado del recorrido del TIPO. Antes el cliente lo derivaba de una
   * lista de nombres por familia: para OTROS estaba vacía —salía «—»— y de todos modos no puede
   * acertar, porque desde ADR-0050 cada tipo tiene su propio recorrido.
   * Ausente si el tipo no está parametrizado o el backend es anterior al campo.
   */
  pasoNombre?: string | null;
  createdAt: string;
  // HU #10350 — desacople de la validación de identidad async. Derivan los chips del listado
  // ("Pendiente validación" / "Pendiente firma") y la acción de la fila ("Radicar"/"Continuar").
  /** Sello de borrador finalizado; null si el borrador no se ha finalizado. */
  draftFinalizedAt: string | null;
  /** Estado agregado de identidad: 'aprobado' | 'en_proceso' | 'rechazado' | null (sin iniciar). */
  identityValidationStatus: string | null;
  /** Traspaso: firma de la compraventa de alguna parte aún pendiente. */
  signaturePending: boolean;
  /** Gates de radicación satisfechos (mismo cómputo que el wizard). */
  canSubmit: boolean;
  /** HU #10536 — marcado prioritario por el gestor: el OT lo revisa con primacía (ordenamiento). */
  prioritario: boolean;
  /** Compañía dueña (#1): para abrir el trámite como SuperAdmin y para la columna/filtro Compañía. */
  tenantId: string;
  /** Razón social de la compañía; solo presente en el listado multi-tenant del SuperAdmin. */
  companiaNombre: string | null;
  /** Subsanación activa sobre rechazado (edición sin cambiar status). */
  subsanacionActiva?: boolean;
  /** Veces que se activó la subsanación en este expediente. */
  subsanacionCount?: number;
  /** Motivo (texto libre) del último rechazo del OT; null si no hay rechazo con motivo. */
  ultimoRechazoMotivo?: string | null;
  // ── HU #11056 — columnas de seguimiento del listado ──────────────────────────────
  /** Última modificación del trámite; null si no se ha modificado desde que se creó. */
  updatedAt?: string | null;
  /** Persona que radica (nombre visible del usuario creador); null si no se pudo resolver. */
  gestorNombre?: string | null;
  /** Fuente por la que entró el trámite. Ver `TramiteFuente` en backend. */
  fuente?: TramiteFuente | null;
  /**
   * Cómo queda ACREDITADA cada parte: por validación de identidad o por firma del baúl. `null` = no
   * aplica (el vendedor no existe en matrícula inicial).
   */
  firmaVendedorEstado?: FirmaParteEstado | null;
  firmaCompradorEstado?: FirmaParteEstado | null;
  /**
   * Bug #15279 — una parte está pendiente porque su identidad aprobada venció y el trámite no conserva la
   * firma. Ausente en backends anteriores.
   */
  identidadVencida?: boolean;
  /** Bug #15279 — partes (`comprador`, `vendedor`) cuya identidad venció; solo esas se marcan. */
  partesIdentidadVencida?: string[];
  /**
   * HU #11055 — adjunto del expediente consolidado del gestor, si ya está generado. `null` = no
   * generado ⇒ la fila NO ofrece la acción (el botón no dispara generación).
   */
  consolidadoAttachmentId?: string | null;
  /**
   * HU #12791 (Épica #12760) — vigencia del consolidado del wizard. `null`/ausente en backends
   * anteriores al campo: la UI no infiere vigencia, pide la entrega.
   */
  consolidadoWizard?: ConsolidadoVigencia | null;
  // ── ICT (PR #204) — pausa de trámites de la integración ──────────────────────────
  /**
   * ICT (servicio v1 pauseDraftProcess / bandera starts_procedure_in_paused): el trámite está pausado
   * y no avanza (la radicación se bloquea) hasta reanudarlo. Default false para trámites de plataforma.
   */
  isPaused?: boolean;
  /** Nota informativa mostrada cuando el trámite está pausado (origen ICT). null si no está pausado. */
  pausedObservation?: string | null;
  /**
   * Origen del trámite: 'ict' para los creados por la integración con terceros. Solo esos ofrecen la
   * acción de pausar/reanudar en la UI (paridad v1). null/'' para trámites de plataforma.
   */
  origin?: string | null;
  /**
   * Feature #12565 — sub-estado ACTIVO ('solicitada' | 'en_revision') de la solicitud de revocatoria
   * del trámite; null si nunca se solicitó o ya se decidió. Alimenta el indicativo "Revocatoria en
   * curso" de la fila (no reemplaza el detalle del modal, que trae `activeRevocationRequest` completo).
   */
  revocationRequestStatus?: string | null;
}

/** Fuente por la que el trámite entró a FLIT (HU #11056). No existe fuente "QX": Quipux es salida. */
export type TramiteFuente = 'dashboard' | 'integracion' | 'migrado';

/**
 * Épica #14296 — canal por el que entró el trámite (código del contrato). Distinto de `fuente`: la
 * fuente es la columna del listado de trámites; el canal es el eje de Reportes Detallados y del
 * detalle.
 */
export type TramiteCanal = 'tramites' | 'pn_web' | 'pn_punto' | 'integracion' | 'aplicacion';

/**
 * Cómo queda acreditada una parte en el listado. Son los ÚNICOS tres estados válidos:
 * - `pendiente`: la validación de identidad no se ha realizado (y no hay firma del baúl).
 * - `firmado`: identidad validada y aprobada, o firma del baúl vigente.
 * - `rechazado`: identidad rechazada, o firma del baúl vencida.
 *
 * No habla de la firma electrónica de la compraventa: ese es otro eje (`signaturePending`).
 */
export type FirmaParteEstado = 'pendiente' | 'firmado' | 'rechazado';

/**
 * ADR-0053 — un propietario de un lado en el listado: nombre y acreditación de esa persona.
 * `firmaEstado` es `null` cuando el tipo no manda a ese lado a validar identidad.
 */
export interface ActorListado {
  nombre: string;
  firmaEstado: FirmaParteEstado | null;
  /**
   * Posición del propietario dentro del lado (1 = principal) y su documento: con ellos la tabla abre
   * el tracking de identidad de ESA persona. Opcionales para backends anteriores al campo.
   */
  ordinal?: number;
  numeroDocumento?: string | null;
}

/**
 * Query params de GET /api/v1/tramites/instances (filtros + orden server-side).
 * Si no se envía ninguno, el backend responde el TOP-N legacy sin `total`.
 */
/** Totales del listado por familia (`POST /instances/familia-counts`). Una familia sin clave no tiene trámites contados. */
export interface FamiliaCountsResponse {
  total: number;
  porFamilia: Partial<Record<ProcedureFamily, number>>;
}

export interface ListInstancesParams {
  /** SuperAdmin: acota el listado a una compañía (header X-Tenant-Id). */
  filterTenantId?: string;
  vin?: string;
  placa?: string;
  /** Subcadena sobre el nombre del propietario/vendedor. */
  vendedor?: string;
  comprador?: string;
  gestor?: string;
  /**
   * Firma electrónica de la compraventa completa (`true`) o pendiente (`false`).
   * No es el chip de identidad/baúl de la columna de actores.
   */
  firmado?: boolean;
  /**
   * Estados del ciclo de vida a incluir, separados por coma (`'borrador,preparado'`). Vacío = todos.
   *
   * Dejó de filtrarse en el cliente: el listado trae como mucho 200 filas, así que aplicar el
   * estado sobre lo ya traído respondía "los borradores que cupieron en la ventana" en vez de "los
   * borradores del tenant" — una respuesta distinta, y silenciosamente incompleta.
   */
  estado?: string;
  /** Familia del trámite (MATRICULAS | TRASPASO | OTROS). Misma razón que `estado`. */
  modalidad?: string;
  /** Subcadena sobre el nombre del organismo de tránsito elegido en el trámite. */
  organismoTransito?: string;
  /** Código del TIPO concreto, no la familia: "OTROS" agrupa quince tipos distintos. */
  tipoCodigo?: string;
  /**
   * HU #12187 — búsqueda de texto libre, transversal a radicado, placa, VIN, nombre y documento de
   * las partes, organismo y compañía. El RADICADO casa exacto; el resto, por subcadena.
   *
   * Dejó de resolverse en el cliente: se filtraba sobre las filas ya traídas, así que buscar un
   * trámite que existe pero quedó fuera de la página respondía «sin resultados» — una respuesta
   * falsa, no una limitación visible.
   */
  busqueda?: string;
  /** HU #12187 — solo los marcados como prioritarios. Misma razón que `busqueda`. */
  prioritario?: boolean;
  /** ISO-8601 / fecha `YYYY-MM-DD` (el cliente normaliza a inicio/fin de día). */
  createdFrom?: string;
  createdTo?: string;
  updatedFrom?: string;
  updatedTo?: string;
  /**
   * HU #12106 — condiciones de la gramática de Consultas (campo del catálogo, operador, valores).
   * Viajan solo por el camino POST (`searchInstances`): una lista de placas pegada desde Excel no
   * cabe en una query string, que es justo lo que estos campos admiten.
   */
  condiciones?: QueryCondition[];
  /**
   * Epic #12686 (HU #12805) — atajo de la búsqueda rápida que resuelve el servidor:
   * `mas_de_5_dias`, `mas_de_10_dias`, `sin_firmas`, `sin_documento`, `pausados`.
   */
  busquedaRapida?: string;
  /**
   * Whitelist backend: vin | placa | comprador | gestor | createdAt | updatedAt y, desde la
   * HU #12106, radicado | estado | tipo_tramite | fuente (los subcampos de las celdas compuestas).
   */
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  skip?: number;
  take?: number;
}

/** Respuesta de GET /instances. `total` solo viene en el camino filtrado/ordenado. */
export interface InstancesResponse {
  items: InstanceSummary[];
  total?: number;
}

/**
 * Respuesta de GET /instances/estado-counts: cuántos trámites hay de cada estado bajo los filtros
 * activos, sobre el UNIVERSO completo y no sobre la página que trae la tabla.
 *
 * Endpoint aparte del listado porque los conteos se piden con un juego de filtros DISTINTO —sin
 * `estado`—: las tarjetas dicen a dónde puede moverse el gestor, y acotarlas al estado ya elegido
 * dejaría las otras seis en cero.
 */
export interface InstanceEstadoCountsResponse {
  counts: Record<string, number>;
}

/** Organismo de tránsito habilitado para la empresa (catálogo + grant). */
export interface TransitOfficeOption {
  id: string;
  code: string;
  name: string;
  cityCode: string;
}

export interface TransitOfficesResponse {
  items: TransitOfficeOption[];
}

/**
 * Tipo de servicio del vehículo — catálogo cerrado `catalogs.vehicle_service_types` (sección 18 del
 * FUR). Seis valores fijos (PARTICULAR/PUBLICO/DIPLOMATICO/OFICIAL/ESPECIAL/OTROS); `sortOrder`
 * respeta el orden normativo del FUR con el que el backend ya lo devuelve.
 */
export interface VehicleServiceTypeOption {
  id: string;
  code: string;
  name: string;
  sortOrder: number;
}

export interface VehicleServiceTypesResponse {
  items: VehicleServiceTypeOption[];
}

export interface FieldValue {
  formFieldId: string;
  fieldKey: string;
  valueText: string | null;
  valueJson: string | null;
  source: string;
}

export interface StatusHistory {
  fromStatus: InstanceStatus | null;
  toStatus: InstanceStatus;
  changedAt: string;
  reason: string | null;
  /**
   * HU #10871/#10872 (backend) — observación de subsanación serializada como JSON en
   * `procedure_instance_status_history.metadata`. `GetProcedureInstanceHandler.ToDetail`
   * (commit f3b64f5e) la expone filtrada a `{motivo, items:[{campo,detalle}]}`; por
   * seguridad/Habeas Data NO incluye `fieldSnapshot` ni los tenant ids. Llega `null` en
   * entradas sin observación (p. ej. aprobar/rechazar); `lib/tramites/subsanacion.ts` degrada
   * entonces al `reason` plano (ver SubsanacionPanel).
   */
  metadata?: string | null;
  /**
   * Bug #12526 — quién ejecutó la transición: nombre, correo y compañía. `null`/ausente cuando fue un
   * proceso automático o el usuario ya no existe; la tarjeta de la Línea de tiempo cae al guion en vez
   * de inventar el dato.
   */
  changedByName?: string | null;
  changedByEmail?: string | null;
  changedByCompania?: string | null;
}

export interface Actor {
  actorType: string;
  documentType: string;
  documentNumber: string;
  fullName: string;
  /**
   * HU #11014 — correo del actor. Respaldo del expediente cuando la identidad está apalancada o
   * cubierta por el baúl y no hay validación propia de la que leerlo. PII (Ley 1581).
   */
  email?: string | null;
}

export interface ProcedureInstanceDetail {
  id: string;
  referenceNumber: string;
  /**
   * HU #14322 (Épica #14296) — canal de entrada. Ausente en un backend anterior al campo o en un
   * trámite histórico: la pantalla lo muestra como «Trámites».
   */
  channel?: TramiteCanal | null;
  /** Solo con canal `pn_punto`: el OT del punto. */
  channelTransitOfficeId?: string | null;
  channelTransitOfficeName?: string | null;
  status: InstanceStatus;
  /** ADR-0059 — origen del último rechazo; `preasignacion` pinta «Rechazado preasignación». */
  rejectedFrom?: RejectedFrom | null;
  procedureTypeId: string;
  tenantId: string;
  createdAt: string;
  submittedAt: string | null;
  completedAt: string | null;
  /** HU #10350 — sello de borrador finalizado; controla el modo readOnly parcial del wizard. */
  draftFinalizedAt?: string | null;
  /**
   * HU #13403 — false ⇒ la compañía tiene deshabilitada la generación automática de improntas: el
   * radicador la carga a mano. Ausente/undefined ⇒ true (comportamiento histórico).
   */
  improntaGeneracionHabilitada?: boolean;
  /**
   * HU #10879/#10883 — paso actual PERSISTIDO del wizard (autosave por paso). `null`/ausente ⇒ el
   * frontend cae al paso derivado de los gates (comportamiento previo).
   */
  currentStep?: string | null;
  /** Subsanación activa sobre rechazado (edición sin cambiar status). */
  subsanacionActiva?: boolean;
  /** Veces que se activó la subsanación en este expediente. */
  subsanacionCount?: number;
  /**
   * HU #10536 — marca de prioridad. Vive en una columna del expediente, no en `fieldValues`, así que
   * es el único dato del paso 1 que no se puede releer desde ahí al volver sobre un trámite creado.
   */
  prioritario?: boolean;
  fieldValues: FieldValue[];
  statusHistory: StatusHistory[];
  actors: Actor[];
  /**
   * Bug #12376, defectos 3/4 — eventos administrativos relevantes para el tracking del dashboard
   * (reenvío de validación de identidad, reasignación de gestor). Solo estos dos tipos: el resto ya
   * está cubierto por `statusHistory`. `undefined`/vacío en consumidores previos a este campo.
   */
  events?: ProcedureInstanceEvent[];
  /** Ver {@link RevocationEligibility}. */
  revocationEligibility?: RevocationEligibility | null;
  /** Ver {@link ActiveRevocationRequest}. */
  activeRevocationRequest?: ActiveRevocationRequest | null;
  /** Ver {@link RevocationDecision}. */
  lastRevocationDecision?: RevocationDecision | null;
  /** HU #12791 (Épica #12760) — vigencia del consolidado del wizard. Ver {@link ConsolidadoVigencia}. */
  consolidadoWizard?: ConsolidadoVigencia | null;
  /** HU #12791 (Épica #12760) — vigencia del consolidado maestro. Ver {@link ConsolidadoVigencia}. */
  consolidadoMaestro?: ConsolidadoVigencia | null;
  /** HU #14470 — pago en caja del punto. Ausente si el trámite no tiene pago del portal. */
  pagoPortal?: PagoPortal | null;
}

/** HU #14470 — pago registrado en caja (o «sin cobro») de un trámite del punto. */
export interface PagoPortal {
  valorCop: number;
  medio: 'caja' | 'sin_cobro';
  medioCaja?: 'efectivo' | 'datafono' | 'transferencia' | 'otro' | null;
  medioDetalle?: string | null;
  pagadoEn: string;
}

/** Ver `ProcedureInstanceDetail.events`. */
export interface ProcedureInstanceEvent {
  tipo:
    | 'reasignar_gestor_admin'
    | 'reenvio_validacion_admin'
    | 'revocatoria_solicitada'
    | 'revocatoria_aprobada'
    | 'revocatoria_rechazada'
    | 'documento_cargado_admin'
    | 'identidad_manual_rechazada'
    | 'observacion_fur_actualizada'
  | 'identidad_solicitada'
  | 'identidad_ayuda_solicitada'
  | 'solicitud_operaciones_creada'
  | 'solicitud_superadmin_aprobada'
  | 'solicitud_superadmin_rechazada'
  | 'devolucion_estado_solicitada'
  | 'devolucion_estado_aprobada'
  | 'devolucion_estado_rechazada';
  createdAt: string;
  createdByName: string | null;
  // reasignar_gestor_admin
  previousAssignedToName?: string | null;
  newAssignedToName?: string | null;
  /** Correo/compañía del gestor NUEVO (misma persona que `newAssignedToName`). */
  newAssignedToEmail?: string | null;
  newAssignedToCompania?: string | null;
  // reenvio_validacion_admin
  partyRole?: BiometricParte | 'locatario' | null;
  emailActualizado?: boolean | null;
  /** Correo en claro (a pedido del producto): el admin necesita ver la dirección exacta reenviada. */
  correoDestino?: string | null;
  /** HU #13822 — correo previo cuando el reenvío lo cambió (null/ausente si no cambió). */
  correoAnterior?: string | null;
  /** Compañía de quien ejecutó el evento (ya nombrado en `createdByName`). */
  createdByCompania?: string | null;
  // revocatoria_solicitada (HU #12575, Feature #12565) — payload de RequestRevocationHandler
  // (HU #12572): número de intento y motivo escrito por el Administrador.
  revocationAttemptNumber?: number | null;
  revocationReason?: string | null;
  /**
   * Correo de quien EJECUTÓ el evento — a diferencia de `reasignar_gestor_admin`/
   * `reenvio_validacion_admin` (que hablan de un TERCERO), aquí el ejecutor ES el Administrador que
   * solicitó la revocatoria, así que su correo es el dato relevante de "Correo" en la tarjeta.
   */
  createdByEmail?: string | null;
  // revocatoria_aprobada / revocatoria_rechazada (Feature #12565) — motivo de la DECISIÓN del OT,
  // distinto de `revocationReason` (motivo original del gestor al pedirla). Reutilizan
  // `revocationAttemptNumber` de arriba.
  revocationDecisionReason?: string | null;
  // documento_cargado_admin (Bug #14604) — el payload del evento es { tipo, filename, attachmentId,
  // previousAttachmentIds, estado, observacion }; como `tipo` ya es el discriminador del evento, el
  // DTO lo expone con prefijo para no colisionar.
  /** Tipo de documento cargado (código; se muestra con `documentLabel`). */
  documentoTipo?: string | null;
  documentoFilename?: string | null;
  /** Estado del trámite en el momento de la carga. */
  estadoAlMomento?: string | null;
  /** Observación obligatoria escrita por el administrador. */
  observacion?: string | null;
  /** HU #15256 — «Super Admin» si la carga se hizo con ese rol; `null` en eventos anteriores. */
  createdByRol?: string | null;
  // identidad_manual_rechazada (Bug #14634) — motivo YA homologado a texto (lista cerrada, HU #13299): no
  // delata el mecanismo, así que se ve en el tracking para cualquiera con acceso al módulo. Reutiliza
  // `partyRole` de arriba.
  rejectionReasonLabel?: string | null;
  // identidad_solicitada (Épica #14777) — quién pidió la validación de identidad de la parte y desde dónde.
  // Reutiliza `createdByName` y `partyRole`.
  requestedByRole?: string | null;
  requestedByCompany?: string | null;
  // identidad_ayuda_solicitada (Épica #14777) — el cliente pidió ayuda desde la página pública (sin sesión:
  // `createdByName` es null). Reutiliza `partyRole`.
  /** Novedad escrita por el cliente. */
  helpNovedad?: string | null;
  /** Paso del flujo desde el que pidió ayuda. */
  helpPaso?: string | null;
  /** Caso de soporte; null mientras se radica. */
  helpTicketId?: string | null;
}

/** Item del body de PATCH /instances/{id}/field-values. */
export interface FieldValueInput {
  /** Nullable: el backend resuelve el campo por fieldKey si llega null. */
  formFieldId: string | null;
  fieldKey: string;
  valueText?: string | null;
  valueJson?: string | null;
}

// ── Actores del trámite (Slice 2) ──────────────────────────────────
// Contrato FIJO acordado con backend:
//   GET  /api/v1/tramites/instances/{id}/actors  -> { actors: ProcedureActor[] }
//   PUT  /api/v1/tramites/instances/{id}/actors  body { actors }
// La entidad `Actor` (arriba) es el espejo del detalle de instancia ya
// existente; estos tipos modelan la captura/edición dedicada de actores.

/**
 * Rol de la parte en el trámite.
 *
 * `locatario` es el arrendatario del leasing (`LESSEE`). Se identifica y recibe los correos del
 * trámite, pero NO valida identidad ni firma — eso es del propietario, y por eso no está en
 * {@link BiometricParte}.
 */
export type ActorRol = 'comprador' | 'vendedor' | 'locatario';

export type ActorDocumentType = 'CC' | 'CE' | 'NIT' | 'PAS' | 'TI' | 'PPT';

/**
 * Tipo de persona del actor (HU #10542/#10543). Para persona natural, el documento de
 * identidad se incorpora desde la validación biométrica y el checklist no ofrece la carga
 * manual de cédula; persona jurídica la conserva.
 */
export type ActorPersonType = 'natural' | 'juridical';

// HU #10478 — proveedor primario de consulta resuelto para el tenant, por tipo. El wizard lo usa para
// adaptar la UI (p. ej. en traspaso ocultar el tipo de documento del propietario cuando el proveedor de
// placa es Kyverum RUNT, que lo resuelve solo y lo devuelve en la respuesta).
export interface ConsultationProvidersConfig {
  vehicleVin: string;
  vehiclePlate: string;
  conductor: string;
  // FEATURE 02 — legado: espejo de onlyOwnVehiclesByFamily.traspaso.
  onlyOwnVehicles: boolean;
  /** Solo vehículos propios por familia de trámite. */
  onlyOwnVehiclesByFamily?: {
    matriculas: boolean;
    traspaso: boolean;
    otros: boolean;
  };
  /** Bloqueo de creación por familia (`true` = no permitir crear). */
  blockProcedureFamily?: {
    matriculas: boolean;
    traspaso: boolean;
    otros: boolean;
  };
}

/**
 * Representante legal / apoderado de una persona jurídica (persona natural). Solo aplica cuando
 * el actor es jurídico (NIT). Se captura manualmente o se autopobla desde el RUNT y viaja embebido
 * en actor.metadata (sin columnas nuevas). No es un actor de primera clase.
 */
/**
 * HU #11061 — mecanismo con el que se plasma la firma del representante legal. `'baul'` = firma
 * precargada del baúl; `'identidad'` = sello de la validación biométrica.
 */
export type MecanismoFirma = 'baul' | 'identidad';

export interface RepresentanteLegal {
  tipoDocumento?: ActorDocumentType;
  numeroDocumento?: string;
  nombreCompleto?: string;
  email?: string;
  telefono?: string;
  /**
   * HU #11061 — mecanismo de firma ELEGIDO cuando el representante tiene el baúl y la identidad
   * vigentes a la vez. Ausente = sin elección explícita ⇒ el backend aplica la precedencia del baúl
   * (HU #11031), que es el comportamiento previo.
   */
  mecanismoFirma?: MecanismoFirma;
}

export interface ProcedureActor {
  rol: ActorRol;
  tipoDocumento: ActorDocumentType;
  numeroDocumento: string;
  nombreCompleto: string;
  email: string;
  telefono?: string;
  /** Persistidos en actor.metadata (JSON) — opcionales. */
  ciudad?: string;
  direccion?: string;
  /**
   * Tipo de persona (HU #10543). Persona natural omite la carga manual de cédula en el
   * checklist (el documento llega desde la validación de identidad).
   */
  personType?: ActorPersonType;
  /** Representante legal (solo persona jurídica). Embebido en actor.metadata. */
  representanteLegal?: RepresentanteLegal;
  /**
   * @deprecated HU #10956 revierte el check de consentimiento Habeas Data de HU #10885: el
   * formulario ya NO ofrece esta opción (la identidad de un actor se consulta SIEMPRE en vivo,
   * ver ADR-0031 actualizado). El campo se mantiene tipado solo porque el backend puede devolver
   * actores persistidos ANTES de esta HU con un valor previo en `GET actors`; `normalizeActors`
   * lo descarta explícitamente antes de cada guardado — nunca vuelve a viajar en el PUT.
   */
  autorizaReutilizacionDatos?: boolean;
  /**
   * Múltiple Propietario (ADR-0053). Posición del actor dentro de su `rol`, 1..4. `1` es el
   * actor PRINCIPAL/solidario (el que ya existía antes de esta funcionalidad: siembra del
   * documento del paso 1, consulta RUNT automática, no se elimina). `2`..`4` son propietarios
   * AGREGADOS. Ausente/`1` ⇒ comportamiento idéntico al contrato previo (un solo actor por rol).
   */
  ordinal?: number;
  /**
   * Múltiple Propietario (ADR-0053). Porcentaje de propiedad, 2 decimales. `null`/ausente cuando
   * el `rol` tiene un solo actor (sin pestañas de reparto, sin bloque de porcentaje — comportamiento
   * previo sin cambios). Con 2+ actores del mismo `rol`, todos traen valor y la suma del lado debe
   * ser exactamente 100 (validado autoritativamente en backend; el frontend valida para UX).
   */
  porcentaje?: number | null;
}

// ── Precarga de datos de CONTACTO ya conocidos (HU #10956, revierte parcialmente HU #10885) ──────
// GET /api/v1/tramites/actors/contact-lookup?tipoDocumento=..&numeroDocumento=..  (header
// X-Tenant-Id). Se dispara tras resolver la IDENTIDAD del actor en vivo (RUNT/RUES/directorio):
// NUNCA incluye nombre ni documento (esos siempre vienen de esa consulta) ni requiere consentimiento
// previo — el contacto es un dato que la propia compañía ya capturó, no una consulta a un tercero.
// Sin antecedentes, responde 200 con los 4 campos en null (AC4), nunca 404.
export interface ActorContactLookupInput {
  tipoDocumento: ActorDocumentType;
  numeroDocumento: string;
}

export interface ActorContactLookupResult {
  ciudad: string | null;
  email: string | null;
  direccion: string | null;
  telefono: string | null;
}

/** Respuesta de GET /instances/{id}/actors. */
export interface ActorsResponse {
  actors: ProcedureActor[];
}

// ── Autopopulado desde RUNT (Slice M3) ─────────────────────────────
// POST /instances/{id}/runt-person  body { documentType, documentNumber }
// Siempre 200 ante una petición válida. `found` indica si RUNT entregó a la persona;
// `providerUnavailable` separa la falla del proveedor del "sin datos" (confirmación manual).
export interface RuntPersonLookupInput {
  documentType: ActorDocumentType;
  documentNumber: string;
}

// POST /instances/{id}/runt-person/manual-confirmation — 200 con el shape de RuntPersonLookupResult
// (found=true, mode='manual'); 409 `manual_confirmation_not_allowed` si hay que volver a consultar.
export interface RuntPersonManualConfirmationInput extends RuntPersonLookupInput {
  nombres: string;
  apellidos: string;
}

export interface RuntPersonLookupResult {
  found: boolean;
  fullName: string | null;
  // El nombre llega desglosado: `firstName` es el PRIMER nombre (no todos los de pila) y
  // `lastName` conserva los dos apellidos juntos. El RUNT enmascara sus campos de display, así
  // que el backend resuelve la separación y el front no debe volver a partir `fullName`.
  firstName: string | null;
  lastName: string | null;
  secondName?: string | null;
  firstLastName?: string | null;
  secondLastName?: string | null;
  documentType: string;
  documentNumber: string;
  licenseStatus: string | null;    // driverStatus del conductor
  source: 'RUNT' | 'MANUAL_CONFIRMATION';
  // HU #10885 (Feature #10862, CF-04) — 'cache' cuando el dato se reutilizó de una consulta previa
  // vigente del mismo tenant (AC1, ADR-0030/ADR-0031), sin llamar al proveedor externo. El backend
  // NO expone `queriedAt` para este lookup (gap de contrato documentado, HU #10885): solo el origen.
  // 'manual' = nombres y apellidos confirmados por el gestor porque el RUNT no entregó datos.
  mode: 'real' | 'mock' | 'cache' | 'manual';
  // true = ningún proveedor respondió (no se sabe si la persona existe). No habilita captura manual.
  providerUnavailable?: boolean;
  // Campos enriquecidos (presentes cuando found=true)
  citizenStatus?: string | null;    // Estado del ciudadano (ACTIVA/INACTIVA)
  hasPendingFines?: boolean;        // true si tieneMultas == "SI"
  nroPazYSalvo?: string | null;     // Número del paz y salvo
  hasActiveLicense?: boolean;       // true si tiene al menos 1 licencia ACTIVA
  licenseCategories?: string | null; // "B1" o "B1,C1"
  // Detalle de comparendos del SIMIT (best-effort), presente cuando hasPendingFines=true y el SIMIT
  // respondió. El RUNT conductor solo trae el flag; el detalle viene del SIMIT del mismo documento.
  fines?: FineDetail[] | null;
  // true = no se pudo consultar el SIMIT: `hasPendingFines` no dice nada y no hay paz y salvo.
  finesUnavailable?: boolean;
}

// HU #10611 (Feature #10587) — validación en línea del SOAT (re-consulta RUNT) en estado 'asignado'.
export type SoatEstado = 'vigente' | 'vencido' | 'unknown';
export interface ValidateSoatResult {
  vigente: boolean;
  soatEstado: SoatEstado;
  vencimiento: string | null;
  aseguradora: string | null;
  message: string;
}

// ── Autopopulado JURÍDICO desde RUES (persona jurídica / NIT) ───────
// POST /instances/{id}/rues-lookup  body { documentNumber }
// Bifurcación del "Consultar RUNT" cuando el actor es persona jurídica. Siempre 200 ante una
// petición válida; `found` indica si RUES halló la empresa. Si no, el usuario completa la razón
// social manualmente (fallback).
export interface RuesPersonLookupInput {
  documentNumber: string;
}

export interface RuesPersonLookupResult {
  found: boolean;
  razonSocial: string | null;
  estado: string | null;             // ACTIVA / INACTIVA / …
  documentNumber: string;
  matriculaMercantil: string | null;
  camaraComercio: string | null;
  documentType: 'NIT';
  source: 'RUES';
  // HU #10885 — igual que RuntPersonLookupResult.mode: 'cache' = dato reutilizado (AC1), sin
  // `queriedAt` disponible en el backend para este lookup.
  mode: 'real' | 'mock' | 'cache';
}

// ── Consulta RUES SIN trámite (paso 1, empresa vinculadora del tipo de servicio PÚBLICO) ──
// POST /api/v1/tramites/rues-preview  body { documentNumber }
// No está anclada a una instancia (el paso 1 puede correr sin trámite creado, CF-02): a diferencia
// de `ruesPersonLookup`, siempre viaja el NIT en el body y nunca un instanceId en la ruta.
export interface RuesPreviewInput {
  documentNumber: string;
}

export interface RuesPreviewResult {
  /** El proveedor respondió y no existe ese NIT en el RUES (distinto de un fallo transitorio 503). */
  found: boolean;
  nit: string;
  razonSocial: string | null;
}

// ── Directorio de representantes/escrituras — consumo del wizard (HU #10903/#10906) ──
// GET /api/v1/tramites/deeds/active (tenant-scoped por header). Cada fila es el par (escritura ×
// compañía representada) de una escritura activa y VIGENTE del tenant, proyectada para el collapse
// del primer paso del wizard: NIT + razón social + días restantes de vigencia. Una misma compañía
// (NIT) puede aparecer en varias filas si tiene más de una escritura vigente (Feature #10929); `id`
// (de la escritura) y `description` distinguen esas filas.
export interface ActiveDeed {
  /** Id de la escritura (llave estable de la fila; distingue dos escrituras del mismo NIT). */
  id: string;
  nit: string;
  name: string;
  diasRestantes: number;
  /** Vigencia hasta (fecha ISO YYYY-MM-DD). */
  vigenciaHasta: string;
  /** Descripción de la escritura (p. ej. número/notaría), si viene. */
  description?: string | null;
  /** Id del RL que asoció la escritura; null en escrituras legadas. */
  representativeId?: string | null;
  /** Nombre completo del RL. */
  representativeName?: string | null;
  /** Tipo de documento del RL (CC, CE, …). */
  representativeDocumentType?: string | null;
  /** Número de documento del RL (PII). */
  representativeDocumentNumber?: string | null;
}

/** Compañía representada precargada por NIT (razón social + contacto). */
export interface LegalRepresentativeLookupCompany {
  nit: string;
  razonSocial: string;
  email?: string | null;
  address?: string | null;
  city?: string | null;
  phone?: string | null;
}

/** Representante legal (persona natural) precargado por NIT. */
export interface LegalRepresentativeLookupContact {
  tipoDoc: string;
  documento: string;
  nombres: string;
  primerApellido: string;
  segundoApellido?: string | null;
  email?: string | null;
  telefono?: string | null;
}

/**
 * Un representante seleccionable de la compañía (HU #10937), con sus banderas de firma/identidad
 * vigentes calculadas por su propio documento. Cuando la compañía tiene VARIOS, el FE muestra un
 * selector; el elegido precarga sus datos y firma con su información (firma del baúl o validación de
 * identidad por su documento). `documento` es PII (Ley 1581): no loguear.
 */
export interface LegalRepresentativeOption {
  tipoDoc: string;
  documento: string;
  nombres: string;
  primerApellido: string;
  segundoApellido?: string | null;
  email?: string | null;
  telefono?: string | null;
  firmaVigente: boolean;
  identidadVigente: boolean;
  razonSocial?: string | null;
  companyEmail?: string | null;
  companyAddress?: string | null;
  companyCity?: string | null;
  companyPhone?: string | null;
}

// GET /api/v1/tramites/legal-representatives/lookup?nit=NNN — datos básicos de empresa y RL
// para el wizard. La razón social del actor jurídico sale de RUES (ruesPersonLookup), no de aquí.
export interface LegalRepresentativeLookupResult {
  company: LegalRepresentativeLookupCompany;
  representante: LegalRepresentativeLookupContact;
  firmaVigente: boolean;
  identidadVigente: boolean;
  /** HU #10937 — todos los representantes activos de la compañía (para elegir cuál firma). */
  representantes: LegalRepresentativeOption[];
}

// ── Semáforo de consulta (stub #10201) ─────────────────────────────

// 'error' = un proveedor no se pudo verificar (no-200/timeout): bloqueo DURO, no subsanable con
// "aceptar riesgo" (a diferencia de 'fail', que sí es subsanable). Se pinta rojo como 'fail'.
export type PreflightCheckStatus = 'ok' | 'warn' | 'fail' | 'unknown' | 'error';
export type PreflightOverall = 'green' | 'yellow' | 'red';

export interface PreflightAction {
  label: string;
  ctaId: string;
  href?: string;
}

/**
 * Detalle de un comparendo/multa pendiente, para listarlo bajo la advertencia de multas del
 * pre-vuelo. Todos los campos son opcionales (cada fuente expone lo que trae). Nunca lleva datos del
 * infractor (Habeas Data): solo información del comparendo.
 */
export interface FineDetail {
  numero?: string | null;
  fecha?: string | null;
  valor?: number | null;
  organismo?: string | null;
  estado?: string | null;
  infraccion?: string | null;
}

export interface PreflightCheck {
  key: string;
  label: string;
  status: PreflightCheckStatus;
  source: string;
  message: string;
  action?: PreflightAction | null;
  /** Detalle line-by-line del hallazgo (hoy: los comparendos de un check de multas). */
  details?: FineDetail[] | null;
  /**
   * Datos del proveedor que respaldan el resultado, ya separados en etiqueta y valor: vencimiento del
   * SOAT, número de póliza, aseguradora, CDA de la revisión…
   *
   * <p>Vienen separados y no como una frase porque el mapeador ya los tiene así: encadenarlos con
   * puntos medios obligaba a la pantalla a desarmarlos otra vez y se leía mal —el salto de línea
   * partía el nombre de la aseguradora, y el último campo se quedaba sin etiqueta—.</p>
   */
  datos?: CheckDato[] | null;
}

/** Un dato del proveedor que respalda un check: etiqueta y valor, por separado. */
export interface CheckDato {
  etiqueta: string;
  valor: string;
}

export interface PreflightSnapshot {
  overall: PreflightOverall;
  checks: PreflightCheck[];
  createdAt: string;
  /**
   * HU #10885 (Feature #10862, CF-04, AC1) — presentes solo cuando el snapshot viene de
   * `tramitesClient.runConsultation` (espejo de `ConsultationResult.fromCache/queriedAt`, ADR-0030).
   * `runPreflight`/`getPreflight` (semáforo multi-proveedor) no los completan hoy: quedan
   * `undefined` y el panel simplemente no muestra el badge de origen/fecha.
   */
  fromCache?: boolean;
  queriedAt?: string | null;
}

// ── Consulta real #10201: POST /instances/{id}/consultations/{templateCode} ──
// Tipos aditivos espejo del DTO ConsultationResult del backend.

export interface ConsultationCheck {
  key: string;
  label: string;
  status: PreflightCheckStatus;
  source: string;
  message?: string;
  /** Detalle line-by-line del hallazgo (los comparendos de un check de multas). */
  details?: FineDetail[] | null;
  /**
   * Datos del proveedor que respaldan el resultado (ver {@link CheckDato}). El tipo los declaraba
   * incompletos respecto de lo que el servidor manda, y como el cliente mapea campo por campo, lo no
   * declarado se perdía sin que TypeScript dijera nada.
   */
  datos?: CheckDato[] | null;
}

export interface ConsultationHydratedField {
  fieldKey: string;
  valueText?: string;
  valueJson?: string;
}

export interface ConsultationResult {
  provider: string;
  overall: PreflightOverall;
  checks: ConsultationCheck[];
  hydratedFields: ConsultationHydratedField[];
  /**
   * HU #10878/#10885 (ADR-0030, CF-04) — `true` cuando el resultado se sirvió desde
   * `tramites.external_query_cache` (AC1), sin llamar al proveedor externo. `queriedAt` es la
   * fecha de la consulta ORIGEN (la que generó el dato cacheado, no necesariamente "ahora").
   */
  fromCache?: boolean;
  queriedAt?: string | null;
}

// ── Documentos / checklist del trámite (Slice 3) ───────────────────
// Contrato FIJO acordado con backend:
//   GET    /api/v1/tramites/instances/{id}/attachments   -> { attachments }
//   POST   /api/v1/tramites/instances/{id}/attachments   (multipart) -> AttachmentDto
//   DELETE /api/v1/tramites/instances/{id}/attachments/{attachmentId} -> 204
//   GET    /api/v1/tramites/instances/{id}/checklist     -> ChecklistView

/** Espejo del AttachmentDto del backend. */
export interface ProcedureAttachment {
  id: string;
  tipo: string;
  filename: string;
  mimetype: string;
  sizeBytes: number;
  sha256: string;
  /**
   * Origen del adjunto. NO es un catálogo cerrado (el backend puede sumar valores sin romper el
   * contrato): usar {@link ATTACHMENT_SOURCE_LABELS} para la etiqueta, con fallback al valor crudo.
   * `'company'` (Feature #11309/#11313, ADR-0042) — versión activa de un documento personalizado de
   * la compañía (mandato | tramite_virtual), sustituida en el único punto del pipeline de
   * generación. Se distingue así de `'system'` (generado por FLIT) y de `'user'`/`'ot'` (cargado por
   * una persona).
   */
  source: string;
  uploadedAt: string;
  /** Proveedor externo opcional (p. ej. `kyverum`). Ausente en cargas manuales del gestor. */
  provider?: string | null;
  /**
   * HU #12116 — true si la impronta manual ya tiene firma digital de auditoría vigente.
   * Reemplazar el archivo no es bloqueante; se firmará de nuevo al enviar a OT.
   */
  digitallySigned?: boolean;
  /**
   * Bug #14559 — veredicto OCR declarado por el cliente al registrar el adjunto. Informativo, nunca
   * compuerta (ADR-0085). null/ausente = sin dato (previo al fix, tipo sin OCR o generado) ⇒ «Cargado».
   */
  ocrStatus?: AttachmentOcrStatus | null;
  /** Código cerrado del motivo (solo rejected/skipped). Nunca texto libre del documento (Ley 1581). */
  ocrReason?: string | null;
  /**
   * Bug #14604 — true si el documento quedó como «versión anterior» porque un administrador cargó
   * otro del mismo tipo. Opcional para tolerar backends que aún no lo envían (ausente = vigente).
   * Un histórico NUNCA cuenta como el documento vigente de la casilla, pero sí se puede abrir.
   */
  isHistorico?: boolean;
}

/** Bug #14559 — valores persistidos del veredicto OCR del adjunto. */
export type AttachmentOcrStatus = 'verified' | 'rejected' | 'skipped';

/** Bug #14559 — códigos cerrados del motivo del veredicto OCR (whitelist del backend). */
export type AttachmentOcrReason =
  | 'vin_mismatch'
  | 'tipo_invalido'
  | 'no_confirmado'
  | 'ilegible'
  | 'excede_tamano'
  | 'analisis_fallido';

/** Bug #14559 — veredicto que el cliente declara en `POST .../attachments/register`. */
export interface AttachmentOcrVerdict {
  status: AttachmentOcrStatus;
  reason?: AttachmentOcrReason;
}

/**
 * Etiqueta legible del origen de un adjunto (HU #11315). Un valor no listado aquí no es un error: se
 * muestra su texto crudo (`source`) en vez de asumir el conjunto cerrado — el backend no promete una
 * lista fija.
 */
export const ATTACHMENT_SOURCE_LABELS: Partial<Record<string, string>> = {
  system: 'Generado por FLIT',
  company: 'Documento de la compañía',
  user: 'Cargado por el usuario',
  ot: 'Cargado por el organismo',
  ocr: 'Cargado (OCR)',
  portal: 'Cargado desde el portal',
  consultation: 'Consulta automática',
  ict: 'Integración (ICT)',
};

/** Etiqueta de un `source` de adjunto, con fallback al valor crudo si no está en el mapa. */
export function attachmentSourceLabel(source: string): string {
  return ATTACHMENT_SOURCE_LABELS[source] ?? source;
}

/** Respuesta de GET /instances/{id}/attachments. */
export interface AttachmentsResponse {
  attachments: ProcedureAttachment[];
}

/**
 * Respuesta de POST /instances/{id}/attachments/presign (ADR-0057).
 * `method`: "POST" (multipart + fields) o "PUT" (bytes crudos; Contabo). Ausente ⇒ POST.
 */
export interface PresignAttachmentResponse {
  storagePath: string;
  url: string;
  fields: Record<string, string>;
  method?: string | null;
}

/**
 * Respuesta de POST /instances.../ocr/{tipo}: análisis semántico del documento con el modelo de
 * visión, ANTES de subirlo al expediente. No persiste nada en el backend.
 */
export interface DocumentOcrResult {
  ok: boolean;
  tipo: string;
  /** JSON extraído por el modelo (campos según el tipo). null si no se pudo interpretar. */
  data: Record<string, unknown> | null;
  /**
   * PDF recortado (base64) cuando el documento ocupaba sólo un subconjunto de páginas de un PDF
   * multi-documento; null/ausente si no hubo recorte. El wizard sube este recorte en vez del original.
   */
  extractedPdfBase64?: string | null;
}

/**
 * Una pieza propuesta por el cargue masivo: un documento que el clasificador reconoció dentro de un
 * archivo, ya recortado y verificado con el prompt de su tipo. NO está subida — vive en la pantalla de
 * revisión hasta que el operador la confirma.
 */
export interface BatchOcrPiece {
  /** Tipo de documento al que se propone asignarla. */
  tipo: string;
  /** Archivo del lote del que salió, para que el operador se ubique. */
  sourceFilename: string;
  /** Nombre propuesto del adjunto (`soat_expediente.pdf` cuando hubo recorte). */
  filename: string;
  mimetype: string;
  sizeBytes: number;
  /** Páginas del archivo original que ocupa, base 1. */
  paginas: number[];
  /** Páginas del archivo original, para el chip «recorte 3/16 págs». */
  totalPaginasOrigen: number;
  /** Certeza del clasificador, 0.0–1.0. */
  confianza: number;
  /** Por qué el clasificador la reconoció así. */
  motivo?: string | null;
  /**
   * JSON del prompt por tipo — el MISMO que devuelve el cargue campo a campo, así que se evalúa con
   * `evaluateOcr` y se pinta con `OcrStatusPanel` sin duplicar reglas. null si el análisis falló.
   */
  data: Record<string, unknown> | null;
  /** Por qué no hay `data`; null si el análisis fue bien. */
  analisisError?: string | null;
  /** Bytes de la pieza recortada, listos para subir al confirmar. */
  contentBase64: string;
}

/**
 * Páginas que el clasificador no supo ubicar en ningún tipo. Sin binario a propósito: el cliente
 * todavía tiene el archivo original, y la salida que se le ofrece al operador es cargarlo a mano en un
 * campo (donde el OCR dirigido reintenta la extracción) o descartarlo.
 */
export interface BatchOcrUnrecognized {
  sourceFilename: string;
  paginas: number[];
  totalPaginas: number;
}

/** Archivo del lote que no se pudo procesar, con el motivo en lenguaje del operador. */
export interface BatchOcrFileError {
  filename: string;
  motivo: string;
}

/**
 * Respuesta de POST /tramites/ocr/lote. Las tres listas son la pantalla de revisión: lo que se propone
 * subir, lo que sobró, y lo que ni siquiera se pudo abrir. Un lote donde todo falla sigue siendo un 200
 * con `piezas` vacío — el error por archivo es información para el operador, no un fallo de la petición.
 */
export interface BatchOcrResult {
  piezas: BatchOcrPiece[];
  noReconocidos: BatchOcrUnrecognized[];
  errores: BatchOcrFileError[];
}

/**
 * HU #10975 (Feature #10972) — resultado de persistir en `field_values` lo que extrajo el OCR.
 * Las dos listas de omitidos son deliberadas: sin ellas, "el certificado sigue saliendo vacío"
 * no se puede depurar desde fuera del backend.
 */
export interface PersistOcrFieldsResult {
  /** Cuántas llaves se escribieron efectivamente. */
  persistidos: number;
  /** Llaves que ya tenían un valor de mayor precedencia (consulta al RUNT o dato del usuario). */
  omitidosPorPrecedencia: string[];
  /** Campos del OCR que no están en la whitelist del tipo de documento. */
  ignoradosFueraDeAlcance: string[];
}

/** Item del checklist guiado por la tipología del trámite. */
/**
 * HU #12775/#12776 — obligatoriedad del certificado de Cámara de Comercio de un actor jurídico.
 *
 * <p>`exencion` dice POR QUÉ el buzón quedó opcional. Solo hay un motivo: el actor tiene firma
 * precargada vigente en el baúl Y escritura vigente. Cualquiera de las dos por separado no exime
 * (Épica #12754).</p>
 *
 * <p>`vigencia` es `indeterminada` cuando el OCR no pudo leer la fecha de expedición. Ese caso NO
 * pinta alerta: una fecha ilegible no es un documento vencido.</p>
 */
export interface CamaraComercioRequirement {
  rol: ActorRol;
  tipo: string;
  esObligatorio: boolean;
  exencion: 'ninguna' | 'firma_y_escritura';
  vigencia: 'vigente' | 'excedida' | 'indeterminada';
  diasDesdeExpedicion: number | null;
}

export interface ChecklistItemView {
  key: string;
  label: string;
  obligatorio: boolean;
  docTipo?: string;
  satisfied: boolean;
  /** RF09 — tamaño máximo por tipo (bytes). Ausente ⇒ usar el límite global. */
  maxSizeBytes?: number;
  /** RF08 — formatos MIME permitidos por tipo. Ausente/vacío ⇒ formatos globales. */
  mimeTypesAllowed?: string[];
  /**
   * HU #12066 — instrucción de cargue del catálogo: qué debe subir el gestor en esta casilla.
   * La escribe el administrador en el módulo documental. Ausente ⇒ la tarjeta no la muestra.
   */
  instruccionCargue?: string | null;
}

/** Respuesta de GET /instances/{id}/checklist. */
export interface ChecklistView {
  items: ChecklistItemView[];
  faltanObligatorios: number;
  completo: boolean;
}

// ── Wizard diferenciado server-driven (Slice 4b) ───────────────────
// Contrato FIJO acordado con backend:
//   GET /api/v1/tramites/instances/{id}/wizard -> WizardState
// El backend manda el orden, status y razones de cada paso por modalidad
// (matrícula 5 pasos VIN-first / traspaso 6 pasos placa-first). La shell
// pinta lo que el backend decide; no recalcula gates en el cliente.

export type WizardModalidad = 'matricula_inicial' | 'traspaso';

/** Ítem de la guía informativa de documentos (paso 1, sin checklist de carga). */
export interface DocumentoInformativoPreviewItem {
  documentTypeId: string;
  codigo: string;
  nombre: string;
  obligatorio: boolean;
  orden: number;
  descripcion?: string | null;
  /** HU #12066 — instrucción de cargue del catálogo, la misma que se ve en Requisitos. */
  instruccionCargue?: string | null;
}

export type WizardStepStatus = 'complete' | 'incomplete' | 'locked';

/** Keys canónicas por modalidad (matrícula: 5, traspaso: 6). */
export type WizardStepKey =
  // matrícula
  | 'consulta_vin'
  | 'documentos'
  | 'comprador'
  | 'identidad'
  | 'fur'
  // traspaso
  | 'consulta'
  | 'validacion'
  | 'vendedor'
  | 'comercial';

/**
 * Renderer de una sección del paso (CFD-09). Catálogo CERRADO: espeja el CHECK de
 * `tramites.procedure_sections.section_type` y las ramas de `DynamicGateEvaluator`. Añadir un valor
 * exige PR coordinado backend + frontend + migración.
 */
export type WizardSectionType =
  | 'vehicle_query'
  | 'document_checklist'
  | 'actor_form'
  | 'commercial'
  | 'biometric'
  | 'signature_fur'
  | 'plate_request'
  | 'prenda_decision'
  | 'generic_form';

export interface WizardStep {
  index: number;
  key: WizardStepKey | string;
  label: string;
  status: WizardStepStatus;
  /** Códigos de razón de incompletitud (mapeados a copy en la UI). */
  reasons: string[];
  /**
   * ADR-0050 / CFD-09 — renderer principal del paso, decidido por la parametrización del tipo y no
   * por su clave. Es lo que permite que un trámite de OTROS tenga recorrido propio sin que el
   * cliente conozca su `key`.
   */
  sectionType?: WizardSectionType;
  /** Todas las secciones del paso, en orden. Un paso puede tener más de una. */
  sectionTypes?: WizardSectionType[];
  /**
   * Capacidades del tipo que la sección necesita para pintarse (entryMode, actores, firma…).
   *
   * ADR-0051 — la sección `actor_form` trae `revealSellerForm?: boolean`: señal POR INSTANCIA (no
   * de tipo) que excepciona `sellerCapturedViaForm:false` cuando el vendedor sincronizado quedó sin
   * un dato que el backend necesita para poder enviarle la validación de identidad (persona jurídica
   * sin representante legal resoluble, o persona natural sin correo). El backend ya calculó la
   * excepción — el cliente solo la lee, no la recalcula.
   */
  sectionConfig?: Record<string, unknown> | null;
}

/** Respuesta de GET /instances/{id}/wizard. */
/**
 * Capacidades del tipo con el que se conformó el expediente (ADR-0050).
 *
 * Es lo que le faltaba al asistente para dejar de decidir por modalidad: qué partes pide el trámite,
 * si lleva datos comerciales, si la prenda es una puerta y por qué identificador entra el vehículo.
 * Salen del mismo `gate_profile` que gobierna los gates del backend, congelado en el snapshot del
 * expediente, así que el asistente y el servidor no pueden discrepar.
 *
 * Es una proyección PARCIAL a propósito: lo que solo afecta a validaciones del servidor no viaja,
 * para que el frontend no pueda reimplementar un gate.
 */
export interface WizardCapabilities {
  /** `VIN` (el vehículo aún no tiene placa) o `PLATE`. */
  entryMode: string | null;
  /** Hay parte vendedora. En la familia OTROS el titular no vende. */
  requiresSeller: boolean;
  /** Hay parte compradora o titular. */
  requiresBuyer: boolean;
  /**
   * ADR-0051 — hay parte vendedora (`requiresSeller`) pero esa parte NO se captura tecleando datos
   * en el wizard: llega de otra fuente (sincronizada desde el RUNT, `TRASPASO_UNILATERAL`). Separa
   * "hay vendedor" (`requiresSeller`, sin cambio) de "el vendedor llena un formulario" — antes una
   * sola llave gobernaba ambas preguntas y por eso no podían responderse distinto para el mismo tipo.
   *
   * Ausente ⇒ `true` (todo tipo que hoy captura al vendedor por formulario sigue haciéndolo).
   */
  sellerCapturedViaForm?: boolean;
  /**
   * Interviene un arrendatario además del propietario (leasing). Parte declarativa: se identifica y
   * se le notifica, pero no valida identidad ni firma. Ausente ⇒ `false`.
   */
  requiresLessee?: boolean;
  allowsMultipleBuyer: boolean;
  requiresCommercialValue: boolean;
  requiresBiometrics: boolean;
  /** Actores a validar: `OWNER`, `BUYER`. */
  biometricActors: string[];
  /** La decisión de prenda es una puerta y no una declaración. */
  hasPrendaGate: boolean;
  /**
   * ADR-0050 — el expediente admite declarar transformaciones POR ENCIMA del tipo base (los
   * «trámites simultáneos» del art. 5.1.8). El backend lo entrega ya resuelto: la familia OTROS no
   * acumula —ahí el cambio ES el trámite— y matrícula y traspaso sí.
   *
   * Ausente ⇒ se trata como `true` (un borrador abierto antes de esta llave no debe perder los
   * simultáneos que ya tenía).
   */
  allowsComplementaryTransformations?: boolean;
  /**
   * Admite un gravamen por encima del tipo base. No se refiere a la prenda de un TIPO de prenda:
   * ahí la prenda es el trámite y su paso se pinta igual. Ausente ⇒ `true`.
   */
  allowsComplementaryPrenda?: boolean;
  /**
   * El organismo de tránsito lo ELIGE el operador entre los habilitados de su compañía, en vez de
   * imponerlo el RUNT. Dejó de deducirse de `entryMode`: un radicado de cuenta entra por placa y aun
   * así lo elige, porque el trámite consiste en llevar la cuenta a OTRO organismo.
   *
   * Ausente ⇒ se cae a `entryMode === 'VIN'`, que es el criterio anterior a esta llave.
   */
  operatorChoosesTransitOffice?: boolean;
  /**
   * El trámite DECLARA un organismo de destino además del suyo: el traslado de cuenta, que expide el
   * organismo de ORIGEN pero tiene que decir a dónde va la cuenta.
   *
   * No confundir con `operatorChoosesTransitOffice`: ahí el organismo elegido ES el del trámite (el
   * radicado de cuenta). Aquí el del trámite lo sigue imponiendo el RUNT y el destino es un dato más.
   */
  requiresDestinationTransitOffice?: boolean;
  /**
   * El trámite PIDE una placa nueva al organismo (matrícula, rematrícula, duplicado de placa). Es lo
   * que decide si la preferencia de dígito de preasignación tiene sentido: en un radicado de cuenta
   * el vehículo ya tiene placa y no hay ninguna que asignar.
   *
   * Ausente ⇒ se cae a `entryMode === 'VIN'`, que es como se decidía antes de esta llave.
   */
  requiresPlateRequest?: boolean;
  /**
   * Cómo se obtiene la impronta (`AUTO` | `MANUAL` | `OPERATOR_CHOICE`). Ausente ⇒ se puede generar
   * (también si el documento es opcional). `MANUAL` ⇒ solo carga de archivo.
   */
  improntaSource?: string | null;
}

export interface WizardState {
  /**
   * ADR-0050 — familia del tipo (`MATRICULAS` | `TRASPASO` | `OTROS`). El nombre del campo es
   * heredado; el backend escribe aquí `procedure_types.family` desde que se retiró
   * `modalidad_entrada`, así que declararlo como `WizardModalidad` era una promesa falsa: ninguna
   * comparación contra `'traspaso'` podía acertar.
   */
  modalidad: ProcedureFamily | WizardModalidad;
  tipologiaCodigo: string;
  /** Nombre del tipo del catálogo, para titular el trámite que se está haciendo. */
  typeName?: string | null;
  /** Ausente solo si el tipo no tiene pasos parametrizados (el asistente pinta el bloqueo). */
  capabilities?: WizardCapabilities | null;
  totalSteps: number;
  steps: WizardStep[];
  canSubmit: boolean;
  /**
   * Matrícula Inicial por preasignación sin placa asignada: el trámite se puede enviar sin la firma
   * (identidad aprobada y vigente); se pedirá cuando el organismo asigne la placa. Lo decide el
   * backend; el cliente no recalcula la regla. Ausente ⇒ false.
   */
  firmaExentaPorPreasignacion?: boolean;
  /** Códigos de bloqueo de envío (mapeados a copy en la UI). */
  blockers: string[];
  /** N 03 — estado de negocio actual del trámite (borrador|anulado|preparado|entregado|aprobado|rechazado). */
  status: InstanceStatus | string;
  /** N 03 — transiciones permitidas por la máquina de estados (el backend manda). */
  allowedTransitions: string[];
  /**
   * HU #10549 — si el OT destino tenía la validación de identidad deshabilitada llegaba en `false` y
   * el wizard ocultaba el paso de identidad.
   *
   * @deprecated Bug #13194 (P4) — la firma se exige siempre: el backend lo manda siempre en `true` y
   * la UI ya no lo lee (el paso de identidad se muestra siempre). Se conserva solo por compatibilidad.
   */
  identityValidationEnabled?: boolean;
  /**
   * FEATURE 05 — `true` si el RNMC aplica a este trámite (el OT destino lo exige y la compañía no lo
   * inhabilitó para ese OT). Solo entonces el formulario de actores muestra la fecha de expedición del
   * documento (se consulta y se genera el certificado). Ausente/false ⇒ se oculta.
   */
  rnmcEnabled?: boolean;
  /**
   * HU #10879/#10883 — paso actual PERSISTIDO (autosave del avance del wizard, PATCH
   * /instances/{id}/current-step). Si NO es null/ausente, PRIMA como punto de retoma al reabrir el
   * borrador (AC2 de HU #10883): el frontend abre en esta `key` de paso. Si es null, el frontend cae
   * al paso DERIVADO de los gates (comportamiento previo, sin regresión).
   */
  persistedCurrentStep?: string | null;
  /** Subsanación activa sobre rechazado (edición sin cambiar status). */
  subsanacionActiva?: boolean;
  /** Veces que se activó la subsanación en este expediente. */
  subsanacionCount?: number;
  /**
   * Migración V1→V2 — el trámite viene de V1 y no se capturó paso a paso aquí, así que llega sin las
   * consultas de RUNT/SIMIT hechas (no se migran: caducan en minutos y no quedan atadas al trámite).
   * El wizard lo usa para DESTACAR la petición de correrlas, sin exponer ese porqué en la UI.
   * Ausente/false ⇒ trámite nativo de V2.
   */
  esMigrado?: boolean;
  /**
   * Compañía+OT: certificado de prenda obligatorio (default) u opcional (opt-out vigente al crear
   * el trámite). Ausente ⇒ se trata como obligatorio.
   */
  prendaDocumentRequired?: boolean;
  /**
   * Feature #13110 / HU #13778 — el servidor resuelve si se ofrece «Omitir prenda»: `true` siempre
   * que la decisión de prenda aplique (gravamen RUNT o tipo prendario), sin importar familia ni
   * política del OT. El front no replica la regla: solo lee este booleano. Ausente o `false` ⇒ no se
   * ofrece.
   */
  prendaOmitAllowed?: boolean;
  /**
   * HU #13778 — señal única de gravamen del servidor: prenda, gravamen, garantía RNGM,
   * `runt_prendario` o limitaciones a la propiedad «a favor de». Gobierna el aviso de gravamen y el
   * resumen RUNT del paso de prenda. Ausente ⇒ el front usa el check `gravamenes` del pre-vuelo.
   */
  runtReportaGravamen?: boolean;
}

// ── Datos comerciales (traspaso) — GET/PUT /instances/{id}/commercial ──

export type CommercialCausal =
  | 'COMPRAVENTA'
  | 'DONACION'
  | 'DACION_EN_PAGO'
  | 'ADJUDICACION';

export type CommercialMetodoPago = string;

export interface CommercialData {
  valorVenta: number | null;
  causal: CommercialCausal | null;
  tasaImpuesto: number | null;
  derechos: number | null;
  metodoPago: CommercialMetodoPago | null;
  // Feature #10707 — trazabilidad del avalúo (opcional; el back las persiste).
  valueOrigin?: 'suggestion' | 'manual' | null;
  suggestedSource?: string | null;
  suggestedValue?: number | null;
}

// ── Avalúo comercial (Feature #10707) — GET /commercial/suggested-value ──

export type AvaluoSourceKey = 'fasecolda' | 'base_gravable' | 'mercado_libre';
export type AvaluoStatus = 'ok' | 'no_data' | 'error';

export interface AvaluoSource {
  source: AvaluoSourceKey | string;
  status: AvaluoStatus | string;
  value: number | null;
  currency: string;
  message: string | null;
  muestras: number | null;
}

export interface SuggestedCommercialValue {
  sugerido: number | null;
  fuentePrincipal: string | null;
  sources: AvaluoSource[];
}

// ── Prenda / gravamen (IT-3, Feature #10585; captura dual ADR-0055/HU #12129) ─
//   PUT /api/v1/tramites/instances/{id}/prenda -> PrendaData
//   GET /api/v1/tramites/instances/{id}/prenda -> PrendaData[] (0 a 2 elementos)
//
// Cambio de contrato de lectura (ADR-0055, HU #12129/#12130): antes devolvía `PrendaData | null`
// (a lo sumo una decisión), porque el modelo solo admitía una fila vigente por instancia. Desde
// HU #12128, `PRENDA_INSCRIPCION`/`LEVANTAMIENTO_PRENDA` pueden tener constitución y levantamiento
// vigentes A LA VEZ (una por familia), así que el shape pasa a ARRAY de 0-2 elementos. Matrícula y
// Traspaso siguen devolviendo, en la práctica, 0 o 1 elemento — no admiten la acción complementaria.
export type PrendaDecision =
  | 'solicitar'
  | 'registrar'
  | 'levantar'
  | 'omitir'
  | 'sin_prenda';

/** Una decisión de prenda vigente del trámite. `GET /prenda` devuelve un ARRAY de 0-2 de este DTO. */
export interface PrendaData {
  id: string;
  decision: PrendaDecision;
  estado: 'vigente' | 'reemplazada';
  acreedorNombre: string | null;
  acreedorDocumento: string | null;
  /**
   * Entidad ante la que se levantó el gravamen. Solo la captura el trámite de levantamiento de
   * prenda: es lo que su FUR declara en el párrafo 23. En traspaso y matrícula llega `null` y el
   * literal de esas modalidades no cambia.
   */
  levantamientoEntidad: string | null;
  createdAt: string;
}

/** Payload de PUT /prenda. */
export interface PrendaInput {
  decision: PrendaDecision;
  acreedorNombre?: string | null;
  acreedorDocumento?: string | null;
  levantamientoEntidad?: string | null;
}

// ── Biométrica (Slice 6) ────────────────────────────────────────────
// Contrato FIJO acordado con backend:
//   POST /api/v1/tramites/instances/{id}/biometric  -> IniciarBiometriaResult (201)
//   GET  /api/v1/tramites/instances/{id}/biometric  -> { validations }
//   GET  /api/v1/public/biometric/{token}           -> BiometriaPublicView
//   POST /api/v1/public/biometric/{token} (multipart: rostro|cedula_frontal|cedula_reverso)
//        -> CompletarBiometriaResult
// La parte es null en matrícula (única parte = comprador) y 'comprador'|'vendedor'
// en traspaso. El status/gating lo decide el wizard server-driven (no se calcula aquí).

/** Estados posibles de una validación biométrica (espejo de BiometricEstados). */
export type BiometricEstado =
  | 'enviado'
  | 'en_proceso'
  | 'aprobado'
  | 'rechazado'
  | 'expirado'
  // Cola de envío (provider-agnostic): el envío al proveedor falló y se reintenta / agotó intentos.
  | 'pendiente_envio'
  | 'error_envio'
  // Flujo manual de identidad (Épica #13202): esperando la captura del cliente / pendiente de revisión.
  | 'manual_activo'
  | 'pendiente_revision_manual';

/** Parte a la que pertenece la validación. null = matrícula (comprador único). */
export type BiometricParte = 'comprador' | 'vendedor';

/**
 * Proveedor de validación de identidad (espejo de BiometricProviders).
 * `migracion_v1` = identidad que ya venía validada de V1 y la migración trajo como hecho
 * consumado; no hubo captura ni proveedor externo, y solo acredita a su propio trámite.
 */
export type BiometricProvider = 'mock' | 'kyverum' | 'migracion_v1' | 'manual';

/** Estado de vigencia derivado de una identidad aprobada (espejo de BiometricVigenciaEstados). */
export type BiometricVigenciaEstado = 'vigente' | 'por_vencer' | 'vencida';

/** Tipos de documento admitidos por la captura biométrica. */
export type BiometricTipoDoc = 'CC' | 'CE' | 'TI' | 'PPT' | 'PAS';

/** Espejo de BiometricValidationDto (vista del gestor autenticado). */
export interface BiometricValidation {
  /** Bug #15279 — la identidad de esta persona venció en este trámite (estado biométrico del asistente). */
  identidadVencida?: boolean;
  id: string;
  partyRole: BiometricParte | null;
  name: string;
  documentType: string;
  documentNumber: string;
  email: string;
  status: BiometricEstado;
  intentos: number;
  maxIntentos: number;
  score: number | null;
  expiresAt: string;
  validatedAt: string | null;
  expired: boolean;
  // HU #10233: proveedor de la validación y URL de captura (solo kyverum + en_proceso).
  provider: string;
  captureUrl: string | null;
  // HU #10234 (AC4): motivo de rechazo sanitizado (solo estado rechazado). Opcional por compat.
  rejectionReason?: string | null;
  // Épica #13202: código homologado del motivo que eligió el Super Admin al rechazar una validación MANUAL.
  // Solo con status 'rechazado' y provider 'manual'; null/ausente en los demás casos (Kyverum/mock usan rejectionReason).
  rejectionReasonCode?: string | null;
  // Motivo del ÚLTIMO intento fallido mientras la validación sigue ABIERTA (en_proceso): Kyverum permite
  // reintentar. Guía amigable de Kyverum (p.ej. "rostro no completamente visible"). Null si no aplica.
  ultimoIntentoMotivo?: string | null;
  // HU #11069 — trámite primario + otros del tenant con la misma identidad (detalle VID).
  procedureInstanceId?: string | null;
  referenceNumber?: string | null;
  modalidad?: string | null;
  linkedProcedures?: LinkedProcedureRef[] | null;
  /** AB#15144 — estado del trámite propio de la validación (solo en el historial por persona). */
  procedureStatus?: string | null;
  /** Fecha de registro (historial por persona: más reciente → más antigua). */
  createdAt?: string | null;
  /**
   * ADR-0053 (Múltiple Propietario) — posición (1..4) del actor de `partyRole` al que pertenece
   * esta validación (1 = principal/solidario). Permite emparejar la fila con el actor SIN comparar
   * documentos — necesario para persona jurídica, donde `documentNumber` es el del representante
   * legal (el sujeto de identidad), no el NIT de la compañía: comparar contra `actor.numeroDocumento`
   * ahí daría un falso negativo. `null` cuando no se pudo atribuir a un actor concreto (validación
   * histórica/huérfana) — con 1 solo actor por lado (caso mayoritario) siempre trae `1`.
   */
  ordinal?: number | null;
  /**
   * Bug #12376, defecto 3 — correo CON EL QUE SE CREÓ el registro (inmutable): el tracking lo usa para
   * seguir mostrando el correo original aunque `email` haya cambiado por un reenvío administrativo.
   * `null`/ausente en filas anteriores a este campo — el consumidor cae a `email`.
   */
  registeredEmail?: string | null;
  /**
   * Épica #13202 (HU-C8) — cómo se aprobó la validación: `automatica` (Kyverum) o `manual` (revisión del
   * Super Admin). `null`/ausente = no aprobada o respuesta anterior a este campo: la UI no muestra la fila.
   * Nunca trae el nombre del revisor.
   */
  approvalOrigin?: 'automatica' | 'manual' | null;
  /**
   * HU #14303 — true solo si la validación es manual, está aprobada y su carta ya se generó. Ausente/false en
   * manual aprobada = «certificado en preparación». No aplica a Kyverum (su certificado no cambia).
   */
  cartaDisponible?: boolean;
  /**
   * Ajustes 2026-11-10 — id de la verificación en Kyverum Verify (soporte con el proveedor).
   * `null`/ausente si la validación no llegó a Verify (manual, simulada) o la respuesta es anterior al campo.
   */
  kyverumVerificationId?: string | null;
  /**
   * Bug #15020 — id de la verificación de Kyverum que se canceló al activar el flujo manual (el backend ya no
   * borra el id). `null`/ausente si no hubo cancelación o la respuesta es anterior al campo.
   */
  kyverumVerificationIdPrevious?: string | null;
  /** Bug #15020 — true si el Super Admin puede pulsar «Actualizar desde Kyverum» (hay verificación previa por consultar). */
  kyverumRecuperable?: boolean;
  /** Bug #15224 — un administrador venció a mano esta aprobación. */
  vencidaPorAdminAt?: string | null;
  /** Bug #15279 — identidad vencida en un trámite sin firma: se ofrece «Reenviar validación». */
  puedeRevalidar?: boolean;
  /** Bug #15224 — fin de la vigencia de una aprobación (medianoche de Colombia). */
  vigenciaHasta?: string | null;
  /**
   * HU #14952 (backend #14951) — estado de las 4 capturas del certificado. Ausente en respuestas anteriores.
   * Abrir el detalle (`GET .../biometric-validations/{id}`) dispara el backfill en el backend.
   */
  imagenes?: IdentityImagesStatus | null;
}

/** `no_devuelta`: el proveedor respondió pero el certificado no trae esa captura. */
export type IdentityImageState = 'disponible' | 'no_devuelta';

export interface IdentityImagesStatus {
  rostro: IdentityImageState;
  anverso: IdentityImageState;
  reverso: IdentityImageState;
  firma: IdentityImageState;
}

/**
 * Resultado de reconciliar una validación con el proveedor (POST .../biometric/{id}/reconcile):
 * consulta el estado real en Kyverum y lo aplica si ya es terminal. `updated` = hubo cambio.
 */
export interface ReconcileIdentityResult {
  status: BiometricEstado;
  updated: boolean;
}

/**
 * HU #13288 (Épica #13202) — respuesta de POST /api/v1/tramites/biometric-validations/{id}/activate-manual
 * (espejo de `ActivarIdentidadManualResult`). El token del enlace NO viaja: se entrega por correo.
 */
/** Bug #15020 — respuesta de `POST .../biometric-validations/{id}/sync-kyverum`. */
export interface SincronizarKyverumResult {
  resultado: 'aprobada' | 'sin_cambios';
  kyverumStatus: string;
  status: string;
  provider: string;
}

export interface ActivarIdentidadManualResult {
  validationId: string;
  tenantId: string;
  procedureInstanceId: string | null;
  provider: string;
  status: BiometricEstado;
  expiresAt: string;
  activatedAt: string;
  kyverumCancelado: boolean;
  origin: string;
  /** false = el correo no salió (p. ej. el titular no tiene correo válido): la activación SÍ quedó hecha. */
  emailEnviado: boolean;
}

/** Respuesta de POST .../biometric-validations/{id}/regenerate-manual-link (`RegenerarEnlaceManualResult`). */
export interface RegenerarEnlaceManualResult {
  validationId: string;
  tenantId: string;
  procedureInstanceId: string | null;
  provider: string;
  status: BiometricEstado;
  expiresAt: string;
  activatedAt: string;
  emailEnviado: boolean;
}

/** Respuesta de POST .../biometric-validations/{id}/manual-link/copy (HU #14306). El `url` NO se guarda en ningún estado persistente. */
export interface CopiarEnlaceManualResult {
  url: string;
  expiresAt: string;
}

/**
 * Un evento de la bitácora (solo lectura) del ciclo de una validación de identidad: envío, llegada del
 * webhook, si descifró el secreto, firma, resultado y reconciliaciones. Sin PII ni secretos. Espejo de
 * IdentityAuditEventDto del backend. Diagnóstico de "qué pasó" sin entrar a la BD/pod (solo soporte).
 */
export interface IdentityAuditEvent {
  occurredAt: string;
  stage: string;
  outcome: string;
  /** Bug #15279 — solo en `identidad_vencida`: el trámite conserva la firma; `null` sin trámite. */
  conservaFirma?: boolean | null;
  /** Bug #15279 — el hito es de una aprobación ANTERIOR de la persona (repetido en la bitácora de la nueva). */
  validacionAnteriorId?: string | null;
  httpStatus: number | null;
  signaturePresent: boolean | null;
  secretPresent: boolean | null;
  decryptOk: boolean | null;
  providerStatus: string | null;
  errorType: string | null;
  message: string | null;
  // Bug #14634 — motivo YA homologado (lista cerrada, HU #13299) de ESTE evento de rechazo manual
  // puntual: a diferencia de BiometricValidation.rejectionReason (que la siguiente captura borra),
  // este queda fijo en la bitácora. Ya es texto seguro, se ve igual para todos.
  rejectionReasonLabel?: string | null;
  /** Quién activó (manual_activado) o aprobó/rechazó (manual_aprobado/manual_rechazado); solo para el Super Admin FLIT. */
  revisor?: { name: string | null; email: string | null; role: string | null } | null;
  /**
   * Épica #14913 — qué significa este evento para el gestor. Opcional: una respuesta vieja no lo trae y la
   * lectura lo deriva de stage/outcome/providerStatus (`resultadoDeEvento`).
   */
  resultado?: 'aprobado' | 'rechazado' | 'intento_rechazado' | 'nueva_validacion' | 'solicitud_revision' | 'expirado' | null;
  /** Quién reenvió el enlace; solo llega al Super Admin FLIT. Sin él no se muestra autor. */
  autor?: string | null;
  /** Qué hacer ante el rechazo, redactado por el backend (ahora también para Kyverum). */
  accionSugerida?: string | null;
}

/** Respuesta de GET .../biometric/{validationId}/audit (espejo de IdentityAuditResponse). */
export interface IdentityAuditResponse {
  validationId: string;
  events: IdentityAuditEvent[];
  /**
   * true cuando la identidad está reutilizada de otro trámite del mismo cliente (HU #10350): la
   * bitácora es la real de esa validación, pero corresponde al trámite donde se realizó. La UI lo
   * explica en vez de mostrar un error.
   */
  referencedFromOtherProcedure?: boolean;
  /** Bug #15224 — vista de soporte; solo llega al Super Admin FLIT. */
  soporte?: IdentityAuditSoporte | null;
}

export type SoporteTono = 'ok' | 'info' | 'atencion' | 'fallo';
export type SoporteAccion = 'enviar_enlace' | 'activar_manual' | 'regenerar_manual' | 'actualizar_estado';
export type SoporteEstadoPaso = 'bien' | 'esperando' | 'atencion' | 'fallo';

export interface SoporteDiagnostico {
  titulo: string;
  explicacion: string;
  responsable: string | null;
  tono: SoporteTono;
  acciones: SoporteAccion[];
}

export interface SoportePaso {
  desde: string;
  hasta: string;
  veces: number;
  quien: string;
  descripcion: string;
  estado: SoporteEstadoPaso;
  detalleTecnico: string | null;
}

/** Textos ya redactados por el backend (los mismos del PDF): la pantalla solo los muestra. `pasos`: más reciente primero. */
export interface IdentityAuditSoporte {
  diagnostico: SoporteDiagnostico;
  pasos: SoportePaso[];
}

/**
 * Entrada para iniciar una biométrica (espejo de IniciarBiometriaInput). Los datos del sujeto son
 * OPCIONALES: si no se envían, el backend los resuelve desde el actor de la parte registrado en el
 * trámite (el wizard envía solo `parte`). Enviarlos los usa como override (API/Postman directo).
 */
export interface IniciarBiometriaInput {
  parte?: BiometricParte | null;
  nombre?: string;
  tipoDoc?: string;
  documento?: string;
  email?: string;
}

/**
 * Resultado de iniciar. Mock → token CRUDO + magicLinkPath (3 fotos). Kyverum → captureUrl
 * (captura remota); token/magicLinkPath ausentes. En ambos, validation.captureUrl también trae la URL
 * cuando aplica.
 */
export interface IniciarBiometriaResult {
  validation: BiometricValidation;
  token?: string;
  magicLinkPath?: string;
  captureUrl?: string;
}

/** Respuesta de GET /instances/{id}/biometric. `provider` = proveedor configurado (mock|kyverum). */
export interface BiometricValidationsResponse {
  validations: BiometricValidation[];
  provider: string;
  /**
   * HU #11014 (ADR-0025 §4) — partes cuya identidad queda cubierta por la FIRMA DEL BAÚL en vez de por
   * una validación biométrica. Se rotulan como «firmado desde el baúl»: no hay certificado que mostrar.
   */
  /** Bug #15279 — actores con la identidad vencida (incluye copropietarios); `null` si no hay. */
  identidadVencidaActores?: { parte: string; documento: string; ordinal: number }[] | null;
  firmaBaulPartes?: string[] | null;
  /**
   * HU #11665 — por qué NO se envió la validación de identidad a una parte jurídica. Derivado al
   * vuelo por el backend (`EnvioValidacionBloqueoRules`), nunca persistido: desaparece en cuanto el
   * gestor corrige el dato. `null`/ausente cuando no hay ningún motivo que reportar.
   */
  motivosNoEnvio?: EnvioValidacionMotivo[] | null;
  /**
   * ADR-0053 (Múltiple Propietario) — cobertura del baúl POR ACTOR específico (documento del
   * representante legal + ordinal), aditivo a `firmaBaulPartes`. `firmaBaulPartes` sigue existiendo
   * intacto pero es IMPRECISO A PROPÓSITO con 2+ actores del mismo rol (rol presente si AL MENOS un
   * actor está cubierto) — usar `firmaBaulActores` para la cobertura exacta por actor. Null cuando
   * ningún actor está cubierto por el baúl.
   */
  firmaBaulActores?: FirmaBaulActorCoberturaDto[] | null;
}

/**
 * ADR-0053 (Múltiple Propietario) — cobertura del baúl de UN actor específico dentro de su rol.
 * `documentNumber` es el documento del SUJETO de identidad (el representante legal — el baúl solo
 * aplica a persona jurídica), NO el NIT de la compañía. `ordinal` es la clave de correlación
 * recomendada: evita depender de esa distinción documento-de-actor vs. documento-del-RL.
 */
export interface FirmaBaulActorCoberturaDto {
  parte: BiometricParte;
  documentNumber: string;
  ordinal: number;
}

/**
 * HU #11665 — motivo tipificado de no envío, por parte (espejo de `EnvioValidacionMotivoDto`).
 *
 * `codigo` se deja como `string` a propósito: el backend puede tipificar un motivo nuevo antes de
 * que esta pantalla lo conozca y eso no debe romper el tipado ni la vista (ver
 * `presentarMotivoNoEnvio`). `informativo: true` NO es un fallo — explica una ausencia legítima
 * (la parte ya está cubierta) y la UI no debe pintarlo como bloqueo.
 */
export interface EnvioValidacionMotivo {
  /** Rol de la parte: `comprador` | `vendedor`. */
  parte: string;
  /** Código estable del motivo (`proveedor_no_envia`, `rl_sin_documento`, …). */
  codigo: string;
  informativo: boolean;
}

export interface LinkedProcedureRef {
  instanceId: string;
  referenceNumber: string;
  status: string;
  /** Modalidad del trámite (traspaso / matricula_inicial). HU #11069. */
  modalidad?: string | null;
}

/**
 * Espejo de TenantBiometricValidationDto (HU #10234): fila de la vista transversal del submódulo
 * "Validaciones de Identidad". Incluye el trámite al que pertenece (para navegar). Sin email ni
 * captureUrl (vista de monitoreo, no de gestión de la captura).
 *
 * HU #10869 — Feature #10864: instanceId, referenceNumber y modalidad son nullable para soportar
 * prevalidaciones standalone (sin trámite asociado). Los campos null se muestran como "—" en la
 * tabla y la navegación al trámite se condiciona a instanceId != null.
 */
export interface TenantBiometricValidation {
  /** Bug #15279 — identidad vencida en un trámite sin firma: se ofrece «Reenviar validación». */
  puedeRevalidar?: boolean;
  /**
   * Validación PROPIA de un mandatario: se lista aparte y solo se consulta (no se apalanca con el trámite ni
   * la prevalidación del mismo documento; se gestiona desde la ficha del mandatario).
   */
  esMandatario?: boolean;
  /**
   * HU #12706 — compañía dueña del registro (columna «Compañía» del SuperAdmin y de la red de la cabeza).
   * Opcional: aditivo en el contrato; las acciones de la fila viajan con esta compañía.
   */
  tenantId?: string;
  tenantName?: string | null;
  id: string;
  /** HU #10869 — null para prevalidaciones standalone (sin trámite). */
  instanceId: string | null;
  /** HU #10869 — null para prevalidaciones standalone (sin trámite). */
  referenceNumber: string | null;
  /** HU #10869 — null para prevalidaciones standalone (sin trámite). */
  modalidad: string | null;
  // string (no BiometricParte): el contrato declara partyRole como string libre y el backend lo expone
  // como string? — la vista transversal solo lo pinta como texto, nunca discrimina por rol.
  partyRole: string | null;
  name: string;
  documentType: string;
  documentNumber: string;
  status: BiometricEstado;
  score: number | null;
  provider: string;
  expired: boolean;
  rejectionReason?: string | null;
  /** Bug #15314 — motivo de la revisión manual; la vista de listado no lo envía. */
  rejectionReasonCode?: string | null;
  /** Fecha de registro (creación) de la validación. */
  createdAt: string;
  /** Fecha de aprobación (null si aún no se aprobó). */
  validatedAt: string | null;
  /** Fecha de fin de vigencia (aprobación + 30 días). Null si no hay aprobación. */
  validUntil: string | null;
  /** Días calendario de vigencia restantes (0 si venció). Null si no hay aprobación. */
  daysRemaining: number | null;
  /**
   * CF-05 (HU #10886, AC2) — enlace de captura VIGENTE, para reenviarlo por otros medios. Null cuando
   * no hay nada que compartir: proveedor sin enlace (mock), estado terminal o enlace ya vencido.
   */
  captureUrl: string | null;
  /** Vencimiento del ENLACE de captura (distinto de `validUntil`, que es la vigencia de la identidad). */
  linkExpiresAt: string | null;
  /**
   * CF-05 (Feature #11004, HU #11006) — correo de la validación, vista autenticada del gestor del
   * tenant (D3): completo, sin enmascarar. `null` si el backend aún no lo envía (HU #11005 en curso
   * en paralelo) — se muestra "—" sin romper la tabla.
   */
  email: string | null;
  /**
   * Feature #11066 — otros trámites del tenant con la misma identidad documental
   * (excluye el trámite primario `instanceId` si existe).
   */
  linkedProcedures?: LinkedProcedureRef[];
  /**
   * HU #11505 — intentos consumidos por la validación (mismo criterio de lectura que
   * `BiometricValidation.intentos`, ver PersonIdentityDetailDrawer). Opcional: el backend de esta vista
   * transversal aún no lo envía (HU #11504 en curso en paralelo); si falta, la grilla omite el contador
   * sin romper la fila.
   */
  intentos?: number;
  /** HU #11505 — tope de intentos de la validación. Opcional por el mismo motivo que `intentos`. */
  maxIntentos?: number;
  /** Bug #14720 — ronda vigente, copiada desde la fila agrupada. */
  rondas?: number;
  /** Bug #14720 — máximo de rondas, copiado desde la fila agrupada. */
  rondasMaximas?: number;
  /** Épica #14777 — si el tope de esa validación estaba activo al crearla. */
  limiteRondasActivo?: boolean;
}

/** KPIs agregados del submódulo de Validaciones (espejo de BiometricValidationStatsDto). */
export interface BiometricValidationStats {
  total: number;
  aprobadas: number;
  enProceso: number;
  rechazadas: number;
  expiradas: number;
}

/** Respuesta de GET /tramites/biometric-validations: filas de la página + KPIs + metadatos de paginación. */
export interface TenantBiometricValidationsResponse {
  validations: TenantBiometricValidation[];
  stats: BiometricValidationStats;
  /** Página devuelta (1-based). */
  page: number;
  /** Filas por página efectivas (acotadas a [10, 50]). */
  pageSize: number;
  /** Total del conjunto filtrado completo (para calcular el nº de páginas). */
  total: number;
}

/**
 * Filtros del listado transversal de validaciones (HU #10348 → query params del backend HU #10347).
 * Todos opcionales; los vacíos/undefined no se envían como query param. El backend combina con AND y
 * devuelve filas + KPIs del mismo subconjunto. `motivoRechazo` solo aplica a rechazadas (filtrado en
 * memoria sobre el texto sanitizado). Fechas en ISO-8601. Puede responder 400 si `estado/provider/parte`
 * está fuera de catálogo, `scoreMin > scoreMax` o `createdFrom > createdTo`.
 */
export interface TenantBiometricValidationFilters {
  referenceNumber?: string;
  modalidad?: WizardModalidad;
  name?: string;
  partyRole?: BiometricParte;
  documentType?: string;
  documentNumber?: string;
  status?: BiometricEstado;
  provider?: BiometricProvider;
  scoreMin?: number;
  scoreMax?: number;
  createdFrom?: string;
  createdTo?: string;
  rejectionReason?: string;
  /** Estado de vigencia de la identidad aprobada: vigente | por_vencer | vencida. */
  vigenciaEstado?: BiometricVigenciaEstado;
  /** Fin de vigencia (aprobación + 30 días) desde / hasta, en ISO-8601. */
  expiraDesde?: string;
  expiraHasta?: string;
  /** "Vence en ≤ N días": identidades vigentes que vencen en N días calendario o menos. */
  venceEnDias?: number;
  /** Página (1-based). */
  page?: number;
  /** Filas por página (10–50). */
  pageSize?: number;
  /**
   * CF-02 (Feature #11004, HU #11006) — true = solo prevalidaciones standalone (sin trámite);
   * false = solo ligadas a trámite; omitido = todas (comportamiento de Validaciones — CF-03).
   */
  standalone?: boolean;
}

/**
 * Fila agrupada por persona (HU #11270 / #11271, ADR-0040): estado de la más reciente + contador +
 * peor alerta. Espejo de TenantBiometricPersonDto.
 */
export interface TenantBiometricPerson {
  /** Fila de la validación PROPIA de un mandatario (persona aparte; ver `TenantBiometricValidation.esMandatario`). */
  esMandatario?: boolean;
  /**
   * HU #12706 — compañía dueña del registro (columna «Compañía» del SuperAdmin y de la red de la cabeza).
   * Opcional: aditivo en el contrato; las acciones de la fila viajan con esta compañía.
   */
  tenantId?: string;
  tenantName?: string | null;
  documentType: string;
  documentNumber: string;
  name: string;
  status: BiometricEstado;
  validationCount: number;
  worstAlertKind: IdentityValidationAlertKind | null;
  latestValidationId: string;
  /** Bug #15279 — identidad vencida en un trámite sin firma: se ofrece «Reenviar validación». */
  puedeRevalidar?: boolean;
  instanceId: string | null;
  referenceNumber: string | null;
  modalidad: string | null;
  partyRole: string | null;
  email: string;
  provider: BiometricProvider;
  score: number | null;
  /** URL de captura de la validación más reciente (null si aún no hay enlace). */
  captureUrl: string | null;
  expired: boolean;
  createdAt: string;
  validatedAt: string | null;
  validUntil: string | null;
  daysRemaining: number | null;
  linkExpiresAt: string | null;
  /**
   * HU #11505 — intentos consumidos por la validación MÁS RECIENTE de la persona (mismo criterio de
   * lectura que `BiometricValidation.intentos`, ya usado en PersonIdentityDetailDrawer). Opcional a
   * propósito: el backend aún no los envía en esta vista agrupada (queda para la capa backend de esta
   * misma HU); si faltan, la grilla omite el contador sin romper la fila (AC4).
   */
  intentos?: number;
  /** HU #11505 — tope de intentos de la validación más reciente. Opcional por el mismo motivo. */
  maxIntentos?: number;
  /** Bug #14720 — ronda vigente (1 + reenvíos). Aparte de `intentos`, que son los del enlace. */
  rondas?: number;
  /** Bug #14720 — máximo de rondas congelado en la validación más reciente de la persona. */
  rondasMaximas?: number;
  /** Épica #14777 — si ese tope estaba activo al crear la validación. */
  limiteRondasActivo?: boolean;
}

/** Respuesta de GET /biometric-validations/by-person. `total` = personas; `stats` = validaciones. */
export interface TenantBiometricPersonsResponse {
  persons: TenantBiometricPerson[];
  stats: BiometricValidationStats;
  page: number;
  pageSize: number;
  total: number;
}

/** Filtros del listado agrupado (solo semántica de persona). */
export interface TenantBiometricPersonFilters {
  name?: string;
  documentType?: string;
  documentNumber?: string;
  /** Ajuste 2026-11-10 (D1=a) — radicado (FT…), coincidencia parcial en servidor. */
  referenceNumber?: string;
  /** Uno o varios estados separados por coma: la franja de Identidad pide «enviado,en_proceso» para «En proceso». */
  status?: BiometricEstado | 'enviado,en_proceso';
  createdFrom?: string;
  createdTo?: string;
  vigenciaEstado?: BiometricVigenciaEstado;
  expiraDesde?: string;
  expiraHasta?: string;
  venceEnDias?: number;
  page?: number;
  pageSize?: number;
  standalone?: boolean;
}

/**
 * Historial multi-validación por persona (HU #11272 / #11273). Espejo de
 * PersonBiometricValidationsResponse. `allTerminal` detiene el polling del drawer.
 */
export interface PersonBiometricValidationsResponse {
  documentType: string;
  documentNumber: string;
  name: string | null;
  validations: BiometricValidation[];
  page: number;
  pageSize: number;
  total: number;
  allTerminal: boolean;
}

/** Cola en dead-letter de una validación atascada. `envio` = el envío al proveedor (Kyverum) agotó
 * reintentos (estado error_envio); `encadenamiento` = el encadenamiento async firma/FUR agotó reintentos. */
export type StuckIdentityValidationKind = 'envio' | 'encadenamiento';

/**
 * Validación de identidad ATASCADA (dead-letter): agotó los reintentos automáticos de su cola — el ENVÍO al
 * proveedor (kind=envio) o el ENCADENAMIENTO async firma/FUR (kind=encadenamiento). Espejo de
 * StuckIdentityValidationDto (HU #10349). Sin PII.
 */
export interface StuckIdentityValidation {
  /**
   * HU #12706 — compañía dueña del registro (columna «Compañía» del SuperAdmin y de la red de la cabeza).
   * Opcional: aditivo en el contrato; las acciones de la fila viajan con esta compañía.
   */
  tenantId?: string;
  tenantName?: string | null;
  id: string;
  validationId: string;
  eventType: string;
  attempts: number;
  occurredAt: string;
  createdAt: string;
  // Persona validada (la UI muestra nombre + últimos 4 del documento). Null si la validación ya no existe.
  name: string | null;
  documentType: string | null;
  documentNumber: string | null;
  // Qué cola se atascó (para etiquetar la fila). Backend siempre lo envía; opcional por tolerancia a
  // un backend en transición que aún no lo exponga (default 'encadenamiento' en la UI).
  kind?: StuckIdentityValidationKind;
}

/** Respuesta de GET /identity-validation/stuck: eventos atascados + total + tope de reintentos. */
export interface StuckIdentityValidationsResponse {
  stuck: StuckIdentityValidation[];
  total: number;
  maxDeliveryAttempts: number;
}

/**
 * Categoría de alerta ACCIONABLE de una validación de identidad (HU #10873/#10875). Espejo de
 * `IdentityValidationAlertKinds` del backend. `null` (fuera de este union) = sin alerta, solo puede
 * traer recordatorio de reenvío (`RequiresResendReminder`).
 */
export type IdentityValidationAlertKind = 'rechazada' | 'expirada' | 'por_vencer' | 'atascada';

/**
 * Fila de alerta/recordatorio de validación de identidad (HU #10873, AC1/AC2). Espejo de
 * `IdentityValidationAlertDto`. Consumida por la vista consolidada del trámite (HU #10875, POR PULL —
 * sin campana ni push).
 */
export interface IdentityValidationAlert {
  id: string;
  /** null en prevalidaciones standalone (Feature #10864): la validación no cuelga de ningún trámite. */
  instanceId: string | null;
  referenceNumber: string;
  recipientUserId: string;
  // string (no BiometricParte): el DTO del backend no acota el rol a comprador/vendedor — futuro-proof.
  partyRole: string | null;
  name: string;
  documentType: string;
  documentNumber: string;
  status: BiometricEstado;
  alertKind: IdentityValidationAlertKind | null;
  requiresResendReminder: boolean;
  daysRemainingVigencia: number | null;
  expiresAt: string | null;
  createdAt: string;
}

/** Respuesta de GET .../identity-validation/alerts (tenant o por instancia). Espejo de IdentityValidationAlertsResponse. */
export interface IdentityValidationAlertsResponse {
  alerts: IdentityValidationAlert[];
  total: number;
}

/** Vista PÚBLICA por token (sin PII sensible). Espejo de BiometriaPublicViewDto. */
export interface BiometriaPublicView {
  estado: BiometricEstado;
  parte: BiometricParte | null;
  nombre: string;
  intentos: number;
  maxIntentos: number;
  expired: boolean;
}

/** Resultado de completar la biométrica (espejo de CompletarBiometriaResult). */
export interface CompletarBiometriaResult {
  estado: BiometricEstado;
  score: number;
  motivo: string;
}

/**
 * HU #10350 — desenlace de "asegurar identidad" de una parte al guardarla (espejo de
 * EnsureIdentityResult). El backend reutiliza una validación vigente o indica que se requiere validar.
 */
export type EnsureIdentityOutcome =
  | 'ya_vigente'           // el trámite ya tiene una validación aprobada y vigente
  | 'en_proceso'           // ya hay una validación en curso
  | 'reusada'              // se clonó una validación vigente de la persona (identidad aprobada)
  | 'firma_baul'           // HU #10646 — actor jurídico (NIT) con firma electrónica vigente en el baúl:
                           // la identidad queda satisfecha server-side, sin biométrica (validationId null)
  | 'identidad_vencida'    // Bug #15279 — venció: no se envía nada solo; lo decide el gestor
  | 'requiere_validacion'  // no hay vigente → el front dispara la validación automáticamente
  | 'sin_actor';           // la parte aún no tiene actor con documento

export interface EnsureIdentityResult {
  outcome: EnsureIdentityOutcome;
  validationId?: string | null;
}

// ── Firma electrónica (Slice 7A) ────────────────────────────────────
// Contrato FIJO acordado con backend:
//   POST /api/v1/tramites/instances/{id}/signatures            -> SignatureDto (201)
//   GET  /api/v1/tramites/instances/{id}/signatures            -> { signatures }
//   POST /api/v1/tramites/instances/{id}/signatures/{sigId}/simulate -> SimularFirmaResult
// La firma de la compraventa SOLO aplica a traspaso (matrícula → 409 no_aplica).

/** Parte que firma la compraventa. */
export type SignatureParte = 'comprador' | 'vendedor';

/** Estados de una firma electrónica (espejo de SignatureEstados). */
export type SignatureEstado =
  | 'pendiente_envio'
  | 'enviada'
  | 'firmada'
  | 'rechazada';

/** Espejo de SignatureDto (vista del gestor autenticado). */
export interface Signature {
  id: string;
  parte: string;
  docTipo: string;
  proveedor: string;
  estado: string;
  envelopeId: string | null;
  signUrl: string | null;
  firmada: boolean;
  solicitadoAt: string;
  firmadoAt: string | null;
}

/** Respuesta de GET /instances/{id}/signatures. */
export interface SignaturesResponse {
  signatures: Signature[];
}

/** Entrada para solicitar la firma de una parte (espejo de SolicitarFirmaInput). */
export interface SolicitarFirmaInput {
  parte: string;
  docTipo?: string | null;
}

/** Resultado de simular la firma (mock complete). */
export interface SimularFirmaResult {
  id: string;
  estado: string;
  pdfPath: string | null;
  sha256: string | null;
}

// ── FUR / compraventa (Slice 7A) ────────────────────────────────────
// Contrato FIJO acordado con backend:
//   POST /api/v1/tramites/instances/{id}/fur -> { documents } (201)
//   409 biometria_gate si la biométrica requerida no está aprobada.
// Los documentos generados se listan/descargan vía el endpoint de adjuntos
// (GET /instances/{id}/attachments — tipos 'fur' / 'compraventa').

/** Un documento generado (FUR / compraventa) referenciado al adjunto persistido. */
export interface FurDocument {
  attachmentId: string;
  tipo: string;
  filename: string;
  sha256: string;
}

/** Respuesta de POST /instances/{id}/fur. */
export interface GenerarFurResult {
  documents: FurDocument[];
}

/**
 * Respuesta de GET /instances/{id}/fur/template-format (HU #10924): plantilla de FUR que aplica según
 * la clasificación del vehículo. `format` ∈ 'AUTOMOTOR' | 'MAQUINARIA' | 'REMOLQUES'.
 */
export interface FurTemplateFormatResult {
  format: string;
  vehicleClass: string | null;
}

// ── Impronta integrada al trámite (paso FUR) ─────────────────────────
// POST /api/v1/tramites/instances/{id}/attachments/generate-impronta -> GenerarImprontaAttachmentResult (201)
// Genera el Certificado de Improntas Digitales (Kyverum RUNT) con los datos del trámite y lo
// adjunta como documento tipo 'impronta' (mismo flujo que una subida manual).

/** Respuesta de POST /instances/{id}/attachments/generate-impronta. */
export interface GenerarImprontaAttachmentResult {
  attachmentId: string;
  filename: string;
  sha256: string;
  radicado: string;
  hash: string;
}

// ── Expediente consolidado (matrícula inicial) ───────────────────────
// POST /api/v1/tramites/instances/{id}/consolidado -> { document } (201)
// Fusiona FUR + certificado de identidad + adjuntos del trámite en un PDF único.

export interface ConsolidadoDocument {
  attachmentId: string;
  tipo: string;
  filename: string;
  sha256: string;
}

export interface GenerarConsolidadoResult {
  document: ConsolidadoDocument;
  /**
   * HU #11017 — el consolidado ya no se bloquea por documentos obligatorios faltantes: se genera y se
   * marca. `incompleto` avisa al gestor y `documentosFaltantes` dice exactamente qué falta.
   */
  incompleto?: boolean;
  documentosFaltantes?: string[] | null;
  /**
   * HU #11050 (AC3) — documentos de la cascada que NO se pudieron generar, con su motivo
   * (`"impronta: provider_unavailable"`). Antes el fallo se descartaba en silencio y el consolidado
   * salía sin ese documento sin que el gestor supiera por qué. No bloquea: el consolidado se entrega.
   */
  avisosCascada?: string[] | null;
  /**
   * HU #12785/#12786 — true si el PDF se reconstruyó en esta petición. Las rutas POST de generación
   * y la ruta GET de entrega lo devuelven; en la entrega, `false` significa que se sirvió el cacheado.
   */
  regenerado?: boolean;
  /**
   * HU #12785/#12786 (AC4) — el trámite está en estado final (aprobado/anulado/revocado): el PDF es
   * la documentación definitiva y no se regenera. La UI lo avisa como «documento final».
   */
  definitivoPorEstadoFinal?: boolean;
  /** HU #12785 — cómo se resolvió la entrega. `null` en las rutas POST de generación. */
  modo?: ConsolidadoEntregaModo | null;
}

/**
 * HU #12785 — modos de `GET …/consolidado/entrega` (schema `ConsolidadoEntregaResponse.modo`).
 * - `vigente`: bandera arriba, se sirvió el adjunto cacheado sin escribir.
 * - `regenerado`: bandera abajo (o sin PDF), se reconstruyó en esta petición.
 * - `definitivo_estado_final` / `migrado_solo_lectura`: estado final, PDF definitivo sin regenerar.
 * - `cargado_por_usuario`: PDF cargado por el SuperAdmin (Source="user"), nunca se pisa.
 * - `solo_lectura`: `?soloLectura=true` o un OT que no puede generar; adjunto tal cual.
 * - `radicado_fijo`: el maestro ya se radicó en Quipux y se sirve el radicado tal cual (HU #12787
 *   AC2, «maestro radicado, fijo»): nunca se regenera, así que no hay fallo ni vigencia que refrescar.
 */
export type ConsolidadoEntregaModo =
  | 'vigente'
  | 'regenerado'
  | 'definitivo_estado_final'
  | 'migrado_solo_lectura'
  | 'cargado_por_usuario'
  | 'solo_lectura'
  | 'radicado_fijo';

/**
 * HU #12791 (Épica #12760) — vigencia de un consolidado (wizard o maestro) tal como la exponen el
 * listado y el detalle del trámite (gestor y OT).
 * - `estado`: `vigente` (el PDF refleja el expediente), `desactualizado` (la bandera bajó: la
 *   próxima entrega lo reconstruye) o `inexistente` (nunca se generó).
 * - `generadoEn`: ISO UTC del sello de generación; `null` si no existe.
 * - `origen`: `system` (generado) o `user` (cargado por el SuperAdmin); `null` si no existe.
 * - `definitivo`: el trámite está en estado final y el PDF ya no se regenera.
 * - `modo`: cómo se resolvería la entrega en estado final o carga manual; `null` en el caso normal.
 */
export interface ConsolidadoVigencia {
  estado: 'vigente' | 'desactualizado' | 'inexistente';
  generadoEn: string | null;
  origen: 'system' | 'user' | null;
  definitivo: boolean;
  modo: 'definitivo_estado_final' | 'migrado_solo_lectura' | 'cargado_por_usuario' | null;
}

/** HU #12785 — tipo de PDF que se pide a la ruta de entrega. */
export type ConsolidadoEntregaTipo = 'consolidado' | 'consolidado_maestro';

/** HU #12785 — query de `GET …/consolidado/entrega`. Omitidos = comportamiento normal. */
export interface ConsolidadoEntregaParams {
  tipo?: ConsolidadoEntregaTipo;
  force?: boolean;
  soloLectura?: boolean;
}

/**
 * HU #12785 — respuesta de la ruta de entrega (`ConsolidadoEntregaResponse`): mismo shape que la
 * generación. El binario se baja por la descarga / `preview-url` de `document.attachmentId`.
 */
export type ConsolidadoEntregaResult = GenerarConsolidadoResult;

// ── Participantes del portal (Slice 7B) — lado gestor autenticado ───
// Contrato FIJO acordado con backend:
//   POST /api/v1/tramites/instances/{id}/participants               -> InvitarParticipanteResult (201)
//   GET  /api/v1/tramites/instances/{id}/participants               -> { participants }
//   POST /api/v1/tramites/instances/{id}/participants/{pid}/reinvite -> InvitarParticipanteResult

/** Roles admitidos para un participante del portal. */
export type ParticipantRol = 'comprador' | 'vendedor' | 'mandatario';

/** Espejo de ParticipantDto (vista del gestor autenticado). */
export interface Participant {
  id: string;
  rol: string;
  nombre: string;
  email: string;
  telefono: string | null;
  whatsappOptIn: boolean;
  consentDado: boolean;
  consentVersion: string | null;
  consent1581At: string | null;
  expiresAt: string;
  completedAt: string | null;
  lastReminderAt: string | null;
  expirado: boolean;
  completado: boolean;
}

/** Resultado de invitar/reinvitar: incluye el token CRUDO (solo aquí). */
export interface InvitarParticipanteResult {
  participant: Participant;
  token: string;
  magicLinkPath: string;
}

/** Respuesta de GET /instances/{id}/participants. */
export interface ParticipantsResponse {
  participants: Participant[];
}

/** Entrada para invitar a un participante (espejo de InvitarParticipanteInput). */
export interface InvitarParticipanteInput {
  rol: string;
  nombre: string;
  email: string;
  telefono?: string | null;
  whatsappOptIn: boolean;
}

// ── Portal público del participante (Slice 7B) ───────────────────────
// Contrato FIJO acordado con backend (sin auth, token = credencial):
//   GET  /api/v1/public/portal/{token}              -> PortalViewDto
//   POST /api/v1/public/portal/{token}/consent      -> AceptarConsentimientoResult
//   POST /api/v1/public/portal/{token}/documentos   (multipart file+tipo) -> AttachmentDto
//   GET  /api/v1/public/portal/{token}/firma        -> PortalFirmaUrlDto
//   POST /api/v1/public/portal/{token}/firma/simulate -> SimularFirmaResult
//   POST /api/v1/public/portal/{token}/finalizar    -> FinalizarPortalResult
// SEGURIDAD: token inválido/expirado/usado → 404 not_found genérico.

/** Resumen mínimo de la instancia para el portal. */
export interface PortalInstanceSummary {
  referencia: string;
  modalidadEntrada: string;
  tipologiaCodigo: string | null;
  tipologiaNombre: string | null;
}

/** Estado de un documento requerido para el rol del participante. */
export interface PortalDocumentoStatus {
  tipo: string;
  label: string;
  obligatorio: boolean;
  subido: boolean;
}

/** Paso de biométrica del participante. */
export interface PortalBiometricaStatus {
  existe: boolean;
  estado: string | null;
  pendiente: boolean;
}

/** Paso de firma del participante. */
export interface PortalFirmaStatus {
  aplica: boolean;
  existe: boolean;
  estado: string | null;
  firmada: boolean;
}

/** Pasos pendientes agregados para el rol del participante. */
export interface PortalPasosPendientes {
  consentDado: boolean;
  documentos: PortalDocumentoStatus[];
  biometrica: PortalBiometricaStatus;
  firma: PortalFirmaStatus;
  completado: boolean;
}

/** Vista PÚBLICA del portal (espejo de PortalViewDto). */
export interface PortalView {
  rol: string;
  nombre: string;
  consentDado: boolean;
  consentVersion: string;
  consentText: string;
  expirado: boolean;
  completado: boolean;
  instancia: PortalInstanceSummary;
  pasosPendientes: PortalPasosPendientes;
}

/** Resultado de aceptar el consentimiento Ley 1581. */
export interface AceptarConsentimientoResult {
  consentVersion: string;
  consent1581At: string;
}

/** Estado/URL de firma del participante en el portal (espejo de PortalFirmaUrlDto). */
export interface PortalFirmaUrl {
  aplica: boolean;
  signatureId: string | null;
  estado: string | null;
  signUrl: string | null;
  firmada: boolean;
}

/** Resultado de finalizar la participación. */
export interface FinalizarPortalResult {
  completedAt: string;
}

// ── Prevalidación de identidad standalone (Feature #10864 — HU #10868) ──────
// POST /api/v1/tramites/biometric-validations (sin instanceId)
// Crea una validación biométrica sin trámite previo. El enlace de captura
// se devuelve en captureUrl para que el operador lo comparta.

/**
 * Tipo de persona para prevalidación standalone. 'natural' → valida al titular;
 * 'juridical' → valida al representante legal (datos legalRep* requeridos).
 */
export type PrevalidacionPersonType = 'natural' | 'juridical';

/**
 * Cuerpo del POST /api/v1/tramites/biometric-validations (sin trámite).
 * Espejo de IniciarPrevalidacionRequest del contrato OpenAPI (§5.2 del diseño).
 */
export interface IniciarPrevalidacionRequest {
  documentType: string;
  documentNumber: string;
  name: string;
  email: string;
  personType?: PrevalidacionPersonType;
  legalRepDocumentType?: string | null;
  legalRepDocumentNumber?: string | null;
  legalRepName?: string | null;
  legalRepEmail?: string | null;
}

/**
 * Resultado del POST /api/v1/tramites/biometric-validations (201/202).
 * Espejo de IniciarKyverumVerifyResult del contrato OpenAPI (§5.1 del diseño).
 */
export interface IniciarPrevalidacionResult {
  validationId: string;
  captureUrl: string | null;
  status: BiometricEstado;
  /** 201 = creada de inmediato; 202 = encolada (fallo transitorio del proveedor). */
  enqueued?: boolean;
}

// ── HU #10944 (Feature #10864, CF-03) — editar y reenviar prevalidación ─────

/**
 * Cuerpo del PATCH /api/v1/tramites/biometric-validations/{id} — HU #10943/#10944, D7.
 * Todos los campos son opcionales: solo se envían los que el operador cambió. El tipo/número
 * de documento (titular o RL) NUNCA se envían desde esta pantalla — no son editables (D7); el
 * backend los acepta solo para DETECTAR un intento de cambio (422 documento_no_editable).
 */
export interface EditarPrevalidacionRequest {
  name?: string;
  email?: string;
  legalRepName?: string;
  legalRepEmail?: string;
}

/**
 * Resultado del PATCH — espejo de EditarPrevalidacionResult del contrato OpenAPI.
 * `resent=true` ⟺ el cambio de correo disparó el reenvío automático (D8); `captureUrl` solo viene
 * poblado si `resent=true` y el envío no quedó encolado (fallo transitorio del proveedor).
 */
export interface EditarPrevalidacionResult {
  validation: BiometricValidation;
  captureUrl: string | null;
  resent: boolean;
  /**
   * Bug #15314 — solo validación manual con enlace nuevo emitido: `true` si el correo salió. En ese caso
   * `captureUrl` es null. `false` = no salió y el enlace anterior ya no vale.
   */
  enlaceManualEnviado?: boolean | null;
}

/**
 * Resultado del POST .../resend (reenvío manual) — espejo de ReenviarPrevalidacionResult del
 * contrato OpenAPI. `queued=true` (HTTP 202) ⟺ el proveedor falló transitoriamente; el reenvío
 * YA consumió cupo del tope (D10) aunque el envío no se completó.
 */
export interface ReenviarPrevalidacionResult {
  validation: BiometricValidation;
  captureUrl: string;
  queued?: boolean;
  /** Bug #15314 — solo validación manual (`captureUrl` viene vacío): `true` si el correo con el enlace nuevo salió. */
  enlaceManualEnviado?: boolean | null;
}

/** Bug #15314 — parte cuyo enlace manual se reemplazó al corregir su correo desde el trámite. */
export interface EnlaceManualActualizado {
  rol: 'comprador' | 'vendedor' | 'locatario';
  ordinal: number;
  validationId: string;
  /** `false` = el correo no salió y el enlace anterior ya no vale. */
  enviado: boolean;
}

/** Respuesta de `PUT .../actors` (solo se consume lo aditivo del Bug #15314). */
export interface GuardarActoresResult {
  enlacesManuales?: EnlaceManualActualizado[] | null;
}

// ── HU-2 (N03, RF05) — historial de transiciones de estado ─────────────────

/** Fila del historial de transiciones (GET /instances/{id}/status-history). */
export interface StatusHistoryItem {
  id: string;
  fromStatus: string | null;
  toStatus: string;
  changedAt: string;
  changedByUserId: string | null;
  changedByName: string | null;
  reason: string | null;
  /**
   * HU #12184 — compañía a la que pertenecía quien ejecutó el movimiento. No es la compañía dueña
   * del trámite (esa es la misma en todos los movimientos): es quién hizo cada paso. `null` cuando
   * lo movió un proceso automático o en movimientos anteriores a esa HU.
   */
  changedByCompania?: string | null;
}

/** Página del historial: más reciente primero. */
export interface StatusHistoryPage {
  items: StatusHistoryItem[];
  total: number;
  page: number;
  pageSize: number;
  /**
   * HU #14181 — modificaciones de datos del expediente, en el orden del API
   * (más reciente primero). `null` cuando esta página no trae ninguna.
   */
  modificaciones?: StatusHistoryModification[] | null;
  /** Total de modificaciones del trámite, no solo las de esta página. */
  modificacionesTotal?: number;
}

/** HU #14181 — un cambio de dato dentro del expediente abierto. */
export interface StatusHistoryModification {
  id: string;
  etiqueta: string;
  campo: string;
  anterior: string;
  nuevo: string;
  changedAt: string;
  changedByUserId: string | null;
  changedByName: string | null;
  changedByCompania: string | null;
  /** Bug #14604 — solo en «documento actualizado por el administrador»: adjuntos nuevo y anterior. */
  documento?: DocumentoActualizado | null;
  /** Bug #14820 — motivo del paso de estado; null en el resto de modificaciones. */
  motivo?: string | null;
  /** Bug #14820 — correo de quien hizo el paso de estado. */
  changedByEmail?: string | null;
  /** HU #15256 — «Super Admin» en los cambios de documento hechos con ese rol; `null` en el resto. */
  changedByRol?: string | null;
}

/** Bug #14604 — documento que el administrador actualizó; los ids son adjuntos del mismo trámite. */
export interface DocumentoActualizado {
  tipo: string;
  /** HU #15252 — `null` sin rol Super Admin cuando ese archivo ya no es el vigente. */
  attachmentId: string | null;
  filename: string;
  anteriorAttachmentId?: string | null;
  anteriorFilename?: string | null;
  /** HU #15255 — `true`: ese archivo se abre por los endpoints de versiones (solo Super Admin). */
  esVersion?: boolean;
  anteriorEsVersion?: boolean;
}

/** HU #15255 — `GET /admin/tramites/{id}/documentos/versiones` (solo Super Admin). */
export interface DocumentoVersionAnterior {
  versionId: string;
  tipo: string;
  nombre: string;
  filename: string;
  mimetype: string;
  sizeBytes: number;
  replacedAt: string;
  replacedByUserId?: string | null;
  replacedByName?: string | null;
  motivo: string;
  /** `null` = retiro sin reemplazo. */
  replacementAttachmentId?: string | null;
  uploadedAt: string;
}

/** HU #11470 — fila de despacho de correo (dirección enmascarada). */
export interface NotificationDispatchItem {
  id: string;
  recipientRole: string;
  recipientKind: string;
  recipientMasked: string | null;
  recipientName: string | null;
  templateKey: string;
  status: string;
  failureReason: string | null;
  attempts: number;
  queuedAt: string;
  processedAt: string | null;
}

export interface NotificationDispatchesResponse {
  items: NotificationDispatchItem[];
}

/**
 * HU #13145 / #13146 (ADR-0066) — firmante previsto del mandato, de solo lectura. Lo calcula el mismo
 * evaluador que el gate de radicación. Nunca trae documento de identidad ni ruta de la firma.
 */
export type MandateSignerPrevistoEstado =
  | 'valido'
  | 'sin_mandatario'
  | 'firma_invalida'
  | 'no_aplica'
  | 'pendiente_organismo'
  | 'pendiente_eleccion_ot';

export type MandateSignerNivel =
  | 'mandatario_flit'
  | 'explicita'
  | 'ot_para_compania'
  | 'propio_de_compania'
  | 'asociado_de_otra_compania'
  | 'default_del_ot';

export interface MandateSignerPrevisto {
  estado: MandateSignerPrevistoEstado;
  /** Solo con `estado = valido`. */
  nombre?: string | null;
  /** Solo con `estado = valido`. */
  formaFirma?: 'baul' | 'biometria' | null;
  /**
   * HU #13180/#13183 — nivel de la prelación que eligió al mandatario (solo con `estado = valido`):
   * `mandatario_flit`, `explicita`, `ot_para_compania`, `propio_de_compania`, `asociado_de_otra_compania` o
   * `default_del_ot`. Nunca trae la compañía de origen.
   */
  nivel?: MandateSignerNivel | null;
  /** Vocabulario estable de ADR-0066 (p. ej. `sin_validacion_aprobada`). */
  motivo?: string | null;
  /** Modo vigente de la validación al radicar. */
  modo: 'block' | 'warn' | 'off';
}

/** Respuesta de POST /instances/{id}/forzar-matricula (paridad FLIT 1). */
export interface ForzarMatriculaResult {
  id: string;
  forzada: boolean;
}

/** HU #14949/#14950 — respuesta de `PUT /instances/{id}/fur-observaciones`. */
export interface FurObservacionesResult {
  observacion: string | null;
  cambio: boolean;
  /** `false`: la observación quedó guardada pero el FUR no se regeneró. */
  furRegenerado: boolean;
  errorRegeneracion?: string | null;
}

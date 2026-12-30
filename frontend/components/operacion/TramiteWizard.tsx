'use client';

import { ModuleTitle } from '@/components/atom/modules/ModuleTitle';
import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type ReactNode,
  type RefObject,
} from 'react';
import { useRouter } from 'next/navigation';
import { Wrench } from "lucide-react";
import { Icono } from "@flit/ui/Icono";
import { resolveActorRole, resolveStepBody } from './sectionRendererRegistry';
import {
  capacidadesEfectivas,
  decisionesDelTipoDePrenda,
  esPrendaDeAccionUnica,
  esTipoDePrenda,
  familiaDelTipo,
  modalidadPorEntrada,
  modalidadPorPartes,
  permiteAccionComplementaria,
  rolesDeActoresEnPantalla,
  runtAvisoGravamenVariant,
  transformacionDelTipo,
  type CapacidadesEfectivas,
} from './wizardCapabilities';

/**
 * HU #14482 — ilustración del encabezado del asistente. Manda lo mismo que decide la frase del
 * encabezado (las capacidades del tipo: pide vendedor = traspaso, entra por VIN = matrícula); si no
 * lo dicen, el código del tipo (`TRASPASO_STANDARD`…) y por último la familia. Antes solo miraba la
 * familia, que en /tramites/nuevo/TRASPASO_STANDARD no llegaba como TRASPASO y caía en la genérica.
 */
export function ilustracionDelAsistente({
  pideVendedor,
  entraPorVin,
  tipoCodigo,
  familia,
}: {
  pideVendedor: boolean;
  entraPorVin: boolean;
  tipoCodigo: string;
  familia: string;
}): string {
  if (pideVendedor) return 'traspaso';
  if (entraPorVin) return 'matricula';
  for (const v of [tipoCodigo, familia]) {
    const f = v.toUpperCase();
    if (f.startsWith('TRASP')) return 'traspaso';
    if (f.startsWith('MATR')) return 'matricula';
  }
  return 'tramites';
}

/** Bug #14631 — tope de espera del cliente para el consolidado al radicar (menor al corte de nginx). */
const CONSOLIDADO_TIMEOUT_MS = 30_000;

// Bug #14672 — OT con canal Quipux: /submit responde `preparado` y el worker radica después.
const MENSAJE_RADICACION_EN_COLA =
  'El trámite quedó en cola para radicarse por Quipux ante el organismo de tránsito. Cambiará de estado cuando Quipux confirme la radicación.';

/** Rótulo del acordeón cuando el cambio ES el trámite (familia OTROS). */
const TITULO_CAMBIO_BASE = {
  color: 'Cambio de color',
  carroceria: 'Cambio de carrocería',
  combustible: 'Conversión de combustible',
} as const;
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { useProcedureInstance } from '@/hooks/useProcedureInstance';
import { useWizard } from '@/hooks/useWizard';
import { useWizardTelemetry } from '@/hooks/useWizardTelemetry'; // Reportes2 HU-A
import { PreflightPanel, preflightOverall } from './PreflightPanel';
import { TransitOfficeSearchPicker } from './TransitOfficeSearchPicker';
import { ActorsForm } from './ActorsForm';
import {
  DocumentChecklist,
  DocumentUploadModeToggle,
  improntaObligatoriaEnChecklist,
  type DocumentUploadMode,
} from './DocumentChecklist';
import { CommercialForm } from './CommercialForm';
import { PrendaForm, traspasoDecisions } from './PrendaForm';
import { furObservationsPreview, furObservacionesDisponibles } from './fur-auto-observations';
import { SubsanacionPanel } from './SubsanacionPanel';
import type { WizardStepFormHandle } from './wizard-step-form';
import { BiometricStep } from './BiometricStep';
import { FirmaFurStep } from './FirmaFurStep';
import type { ResolverEdicion, SeccionResumen } from './MatriculaResumen';
import {
  blockerCopy,
  FIRMA_EXENTA_AVISO,
  identidadAutomaticaCopy,
  stepLabelCopy,
} from './wizard-copy';
import {
  MANDATARIO_ALERTA_ID,
  MandatarioFirmaIndicator,
  mandatarioBloqueaRadicacion,
  mensajeRechazoMandatario,
  useMandatarioPrevisto,
} from './MandatarioFirmaIndicator';
import { canNavigateToStep, frontierIndex } from './wizard-navigation';
import { WizardReadOnlyProvider, useWizardReadOnly } from './WizardReadOnlyContext';
import { DeclaracionesTramite } from './DeclaracionesTramite';
import { VehicleTransformationsCard } from './VehicleTransformationsCard';
import { BlindajeDeclaracionCard } from './BlindajeDeclaracionCard';
import { CancelacionCausalCard } from './CancelacionCausalCard';
import {
  type CancelacionCausal,
  esCancelacionDeMatricula,
} from '@/lib/catalogs/cancelacion';
import { WizardStepTracker } from './WizardStepTracker';
import { buttonClass } from '@flit/ui/Button';
import { Modal } from '@/components/atom/Modal';
import { StatusBadge } from '@/components/atom/StatusBadge';
import {
  esPasoDeActoresUnificado,
  nextIndexAfterUnifiedActores,
} from './wizard-actores-coalesce';
import { useToast } from '@/components/admin/Toast';
import { formatDateOnly } from '@/lib/format/date-only';
import { formatFechaHora } from '@/lib/format/date';
import {
  tramitesClient,
  getDuplicateActiveProcedureId,
  getOrganismoRuntNoHabilitado,
  getVehicleStateBlock,
  isTransitOfficeUnavailable,
  isVehicleBodyTypeMissing,
  type VehicleStateBlockInfo,
} from '@/lib/api/tramites-client';
import { getToken } from '@/lib/api/client';
import { COPY } from '@/lib/copy/copy-catalog';
import { decodeJwtPayload } from '@/lib/auth/jwt';
import {
  isTenantOwnDocument,
  normalizeNitDigits,
  OWNER_NOT_TENANT_MESSAGE,
} from '@/lib/tramites/vehicleOwnership';
// HU #11628 — gate + traducción de UI del dígito de preferencia de placa, aisladas en funciones
// puras para no duplicar la lógica entre el gate de "Continuar" y el `<select>` del paso.
import {
  isPlateDigitDecisionRequired,
  isPlateDigitUndecided,
  placaQueFijaSecretaria,
  PLATE_SOURCE_ICT,
  toPlateDigitFieldValues,
  toPlateDigitUiValue,
} from '@/lib/tramites/plate-digit-preference';
import { grupoPlacaPideDigito, resolverGrupoPlaca } from '@/lib/tramites/plate-format';
import {
  sanitizeVinOSerie,
  validateVinOSerie,
  clasificarVinOSerie,
  sanitizePlate,
  validatePlate,
  sanitizeDocNumber,
  validateDocNumber,
} from '@/lib/validation/fieldRules';
import type {
  ActiveRevocationRequest,
  ActorDocumentType,
  ActorRol,
  BiometricParte,
  FieldValue,
  FieldValueInput,
  InstanceStatus,
  MatriculaRuta,
  PreflightPreviewTransitOffice,
  PreflightSnapshot,
  ProcedureConfiguration,
  ProcedureInstanceSummary,
  StatusHistory,
  TransitOfficeOption,
  WizardModalidad,
  WizardStep,
} from '@/lib/api/types/procedure-runtime';
import {
  WIZARD_BTN,
  WIZARD_CTA_GRADIENT,
  WIZARD_INPUT,
  WIZARD_SELECT,
  WIZARD_LABEL,
} from './wizard-field-styles';
import { WizardAccordion, WizardAccordionRow } from './WizardAccordion';
import { WizardHelpRail } from './WizardHelpRail';
import { WizardModal } from './WizardModal';
import { NuevoTramiteSelector } from './NuevoTramiteSelector';
import { estadoLabel, revocationRequestLabel } from '@/lib/tramites/estados';
import { WizardCardHeader, WizardPair } from './wizard-atoms';
import { CarLoaderModal } from '@/components/atom/CarLoader';
import { InlineAlert } from '@/components/atom/InlineAlert';
import {
  ForzarMatriculaModal,
  esVehiculoYaMatriculado,
  mensajeErrorForzar,
  rutaTraspasoNuevo,
} from './ForzarMatriculaModal';
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";

/**
 * El wizard es server-driven: una vez creada la instancia, GET /wizard decide
 * modalidad/pasos/status. Por eso solo necesita saber CÓMO obtener la instancia.
 *
 * - Instancia existente (Track B): `existingInstanceId` — el wizard opera sobre
 *   un draft ya creado (ruta /tramites/[instanceId]). NO crea nada.
 * - Entrada por modalidad (M0 + CF-02): `modalidad` + `title` — NO crea nada al
 *   montar. El paso 1 (consulta del vehículo) opera sin instancia y el trámite
 *   se crea al avanzar al paso 2, avisando por `onCreated`.
 * - Entrada legacy por tipo publicado: `configuration` + `procedureTypeId` —
 *   conserva el auto-create al montar (selector de tipos publicados).
 *
 * Exactamente una de las tres vías debe estar presente.
 */
type Props = {
  onExit: () => void;
} & (
  | { existingInstanceId: string; family?: undefined; procedureTypeCode?: undefined; title?: undefined; configuration?: undefined; procedureTypeId?: undefined; onCreated?: undefined; seedVin?: undefined; seedPlaca?: undefined }
  | {
      /**
       * ADR-0050 — familia del tipo elegido. Ya no gobierna el render (eso lo hacen las capacidades
       * que publica el estado del asistente): queda para el bloqueo por compañía, que se evalúa por
       * familia, y como respaldo mientras el trámite no existe.
       */
      family: ProcedureFamily;
      title: string;
      /** `code` del tipo elegido. Con él se pide el esqueleto de pasos y se crea el trámite. */
      procedureTypeCode: string;
      /** CF-02 — el trámite acaba de crearse al avanzar al paso 2; la página navega a su ruta. */
      onCreated?: (summary: ProcedureInstanceSummary) => void;
      /** R3 (HU #10539) — vehículo sembrado desde el CTA "Iniciar traspaso": solo prellena el paso 1. */
      seedVin?: string;
      seedPlaca?: string;
      existingInstanceId?: undefined;
      configuration?: undefined;
      procedureTypeId?: undefined;
    }
  | { configuration: ProcedureConfiguration; procedureTypeId: string; existingInstanceId?: undefined; family?: undefined; procedureTypeCode?: undefined; title?: undefined; onCreated?: undefined; seedVin?: undefined; seedPlaca?: undefined }
);

/**
 * CF-02 — consulta del paso 1 resuelta SIN trámite creado: lo que hace falta para dar de alta el
 * registro al avanzar al paso 2. `previewToken` evita repetir la consulta al RUNT en la creación.
 */
type PendingConsulta = {
  previewToken: string;
  vin?: string;
  plate?: string;
  ownerDocumentType?: string;
  ownerDocumentNumber?: string;
  /** HU #11199 — secretaría elegida en el paso 1 (solo matrícula inicial). */
  transitOfficeId?: string;
  /**
   * Resultado del pre-vuelo de ESTA consulta, para que el shell pueda gatear "Continuar" sin
   * trámite creado (sin instancia no hay gates de backend que evaluar).
   * - `hardBlocked`: el vehículo no existe en el RUNT o la consulta no se pudo verificar. No es
   *   subsanable con "asumo el riesgo": sin vehículo verificado no hay trámite.
   * - `red`: bloqueos críticos subsanables (SOAT/RTM/comparendos) que sí admiten aceptar el riesgo.
   */
  hardBlocked?: boolean;
  red?: boolean;
  /** Paridad FLIT 1 — el Admin FLIT forzó la matrícula de un vehículo ya matriculado: viaja a la creación. */
  forzarMatricula?: boolean;
};

/**
 * HU #11199 (AC3) — el listado solo trae los organismos ACTIVOS en FLIT y habilitados para la
 * compañía, así que hay que decir qué hacer cuando el que se busca no aparece: de otro modo el
 * gestor concluye que FLIT no lo cubre y abandona el trámite.
 */
const SECRETARIA_LISTA_AVISO =
  '¿No encuentras el organismo? Solicita al administrador la activación del convenio.';

/** HU #12351 AC4 — lista efectiva vacía: no se puede continuar ni escribir otro OT. */
const SECRETARIA_LISTA_VACIA =
  'Tu compañía no tiene organismos de tránsito habilitados para radicar. Si perteneces a una red, contacta al administrador de la Concesión o Marca Blanca; de lo contrario, solicita la habilitación en la plataforma.';

/**
 * HU #11200 (AC2/AC3) — el vehículo está matriculado en un organismo donde la compañía no puede
 * radicar. Se avisa en el paso 1, no al final: avanzar el trámite entero para descubrirlo al radicar
 * es trabajo perdido.
 */
/**
 * Cómo se nombra el trámite en el copy corrido del asistente: «el trámite de cambio de carrocería»,
 * «el trámite de traspaso». Sin nombre resuelto cae a «el trámite», que nunca miente.
 *
 * <p>Existe porque el asistente nombraba el trámite a partir de la rama de entrada (VIN o placa), y
 * con veintiún tipos esa bifurcación ya no alcanza: todo lo que entra por placa —la familia OTROS
 * entera— heredaba el texto del traspaso.</p>
 */
function nombreDelTramite(tipoNombre: string | null | undefined): string {
  const nombre = tipoNombre?.trim();
  return nombre ? `el trámite de ${nombre.toLowerCase()}` : 'el trámite';
}

/**
 * Epic #12550 — Ruta Corta ante un organismo que la compañía no tiene habilitado. Se nombra el
 * organismo porque es lo único accionable: pedir la habilitación de ESE convenio.
 */
function organismoRuntNoHabilitadoMensaje(organismo: string): string {
  return `El vehículo tiene la placa preasignada ante «${organismo}» y tu compañía no tiene habilitado ese organismo de tránsito. No es posible crear la matrícula hasta que se habilite el convenio.`;
}

const ORGANISMO_NO_DISPONIBLE =
  'No puedes radicar en este organismo de tránsito. El vehículo está matriculado en un organismo que no está activo en FLIT o no está habilitado para tu compañía. Solicita al administrador que lo active y lo habilite para tu compañía antes de continuar con el trámite.';

/**
 * Cambio de carrocería sobre un vehículo que el RUNT no reporta con ninguna. No es subsanable desde
 * el trámite —lo que falta no es un documento, es el atributo que el trámite viene a sustituir—, así
 * que el aviso dice qué hacer en su lugar: escoger otro tipo.
 */
const CARROCERIA_NO_REGISTRADA =
  'Este vehículo no tiene carrocería registrada en el RUNT, así que no hay carrocería que cambiar. No es posible radicar un cambio de carrocería: verifica la placa o selecciona el tipo de trámite que corresponda.';

/**
 * Subtítulo descriptivo por paso, mostrado UNA sola vez bajo el `h2` (título
 * canónico del paso = `activeStep.label`). Centraliza aquí el copy de ayuda que
 * antes vivía duplicado en los `h4` internos de cada hijo; al subirlo evitamos
 * el doble título (uno en la shell, otro en el box). Keys sin entrada no pintan
 * subtítulo. El paso `fur` no pinta título/subtítulo aquí (el resumen tiene su propio encabezado).
 */
const STEP_SUBTITLE: Record<string, string> = {
  identidad: 'Verificación de autenticidad de las partes involucradas.',
};

/**
 * Paso del asistente donde se captura cada sección del Resumen (botón «Editar» de sus tarjetas).
 * Se resuelve por el CUERPO del paso, no por su clave, porque los tipos parametrizados nombran sus
 * pasos con el código de sección: vehículo y transformaciones viven en la consulta inicial, la
 * prenda dentro de Requisitos y cada parte en el paso de actores de su rol. -1 si no existe.
 */
function indicePasoDeSeccion(steps: WizardStep[], seccion: SeccionResumen): number {
  switch (seccion) {
    case 'vehiculo':
      return steps.findIndex((s) => resolveStepBody(s) === 'consulta');
    // Transformaciones, prenda y documentos se capturan en Requisitos (el resumen lee de ahí las
    // transformaciones declaradas, ver `FirmaFurStep`).
    case 'transformaciones':
    case 'prenda':
    case 'documentos':
      return steps.findIndex((s) => {
        const body = resolveStepBody(s);
        return body === 'documentos' || body === 'prenda';
      });
    default:
      return steps.findIndex((s) => resolveStepBody(s) === 'actores' && resolveActorRole(s) === seccion);
  }
}


/**
 * ¿La validación de identidad está aprobada? (HU #10350) Se deriva del estado server-driven de los
 * pasos, sin recálculo en cliente: en matrícula el paso `identidad` queda `complete` cuando la
 * biométrica del comprador está aprobada; en traspaso la biométrica vive dentro del paso `fur`, que
 * lista `pendiente_biometria` mientras falte alguna parte. `locked` ⇒ aún no alcanzable ⇒ no aprobada.
 */
function isIdentityApproved(steps: WizardStep[]): boolean {
  // ADR-0050 — la pregunta es DÓNDE vive la biométrica en este recorrido, y eso lo dicen los pasos,
  // no la modalidad: donde hay sección `biometric` manda su estado; donde no la hay, la biométrica
  // se resolvió dentro del paso de firma y lo dice su razón. Antes se preguntaba si era un traspaso,
  // lo que daba por hecho que solo el traspaso pliega la identidad dentro del FUR.
  const identidad = steps.find((s) => s.sectionType === 'biometric' || s.key === 'identidad');
  if (identidad) return identidad.status === 'complete';

  const firma = steps.find((s) => s.sectionType === 'signature_fur' || s.key === 'fur');
  if (firma) {
    if (firma.status === 'locked') return false;
    return !firma.reasons.includes('pendiente_biometria');
  }

  // Sin paso de identidad ni de firma: el recorrido no tiene dónde capturarla, así que el cliente no
  // la exige (el gate de firma del backend sigue mandando al radicar). Bug #13194 (P4): el paso de
  // identidad ya NO se oculta por la configuración del OT (useWizard), así que esta rama dejó de
  // cubrir el caso «OT sin validación de identidad».
  return true;
}

/**
 * Aviso del detalle en los estados no editables (HU #11053).
 *
 * Antes se imprimía un texto fijo —«Enviado a tránsito … aún puedes generar o descargar el FUR y el
 * expediente consolidado»— para CUALQUIER estado no editable, así que un trámite aprobado, rechazado o
 * anulado anunciaba un envío a tránsito que ya no era su situación y ofrecía una generación que, desde
 * la HU #11051, el backend rechaza en estado final. Ahora el mensaje se deriva del estado real y solo
 * menciona generar donde de verdad se puede.
 */
interface ReadOnlyNoticeStyle {
  titulo: string;
  detalle: string;
  border: string;
  bg: string;
  /** Tinta legible del texto/icono cuando difiere del borde (verdes de marca — HU consolidación). */
  ink?: string;
}

const READ_ONLY_NOTICE: Record<string, ReadOnlyNoticeStyle> = {
  entregado: {
    titulo: 'Enviado a tránsito — solo visualización.',
    detalle:
      'Este trámite ya no puede editarse, pero aún puedes generar o descargar el expediente consolidado.',
    border: 'var(--color-flit-brand)',
    bg: 'color-mix(in srgb, var(--color-flit-brand) 6%, transparent)',
  },
  aprobado: {
    titulo: 'Trámite aprobado — solo visualización.',
    detalle:
      'El organismo de tránsito lo aprobó. Su documentación es definitiva: puedes consultarla y descargarla. Solo cambia si un administrador actualiza un documento.',
    // El borde/fondo conservan el verde de marca crudo (relleno tintado); el texto/icono usan la
    // tinta legible unificada (`--flit-success-ink`, consolidación de verdes de texto).
    border: 'var(--badge-success-border)',
    bg: 'var(--badge-success-bg)',
    ink: 'var(--flit-success-ink)',
  },
  rechazado: {
    titulo: 'Trámite rechazado — solo visualización.',
    detalle:
      'El organismo de tránsito lo rechazó. Revisa el motivo para saber qué corregir; mientras no se active la subsanación no puede editarse.',
    border: 'var(--badge-danger-fg)',
    bg: 'var(--badge-danger-bg)',
  },
  anulado: {
    titulo: 'Trámite anulado — solo visualización.',
    detalle:
      'Este trámite quedó sin efecto. Puedes consultar y descargar su documentación, pero no editarlo ni regenerarlo.',
    border: 'var(--badge-danger-fg)',
    bg: 'var(--badge-danger-bg)',
  },
  preparado: {
    titulo: 'Borrador preparado — solo visualización.',
    detalle:
      'Los datos quedaron en firme. Desde el paso de decisión puedes radicar el trámite a tránsito.',
    border: 'var(--badge-warning-fg)',
    bg: 'var(--badge-warning-bg)',
  },
};

/** Fallback para un estado no editable no contemplado (nunca debería ocurrir con los estados de N 03). */
const READ_ONLY_NOTICE_FALLBACK: ReadOnlyNoticeStyle = {
  titulo: 'Solo visualización.',
  detalle: 'Este trámite no puede editarse en su estado actual.',
  border: 'var(--color-flit-brand)',
  bg: 'color-mix(in srgb, var(--color-flit-brand) 6%, transparent)',
};

function ReadOnlyStateNotice({
  estado,
  action,
}: {
  estado: InstanceStatus | null;
  /**
   * Salida del propio bloqueo (hoy: "Subsanar" sobre `rechazado`). Vive DENTRO del aviso que
   * explica por qué el trámite no se edita —mismo patrón que "Descartar lo capturado" dentro de
   * su InlineAlert— para no abrir una superficie visual nueva ni una barra de acciones paralela.
   */
  action?: ReactNode;
}) {
  const notice = (estado && READ_ONLY_NOTICE[estado]) || READ_ONLY_NOTICE_FALLBACK;
  const ink = notice.ink ?? notice.border;
  return (
    <div
      className="rounded-xl p-3 text-xs border shrink-0 flex items-start gap-2"
      style={{ borderColor: notice.border, background: notice.bg, color: 'var(--color-flit-primary)' }}
      role="status"
      aria-live="polite"
    >
      <Icono nombre="ojo" className="h-4 w-4 shrink-0 mt-0.5" style={{ color: ink }} />
      <div className="min-w-0 flex-1">
        <span>
          <span className="font-semibold" style={{ color: ink }}>
            {notice.titulo}
          </span>{' '}
          {notice.detalle}
        </span>
        {action ? <div className="mt-2.5">{action}</div> : null}
      </div>
    </div>
  );
}

/**
 * Cómo llama el CATÁLOGO a cada parte, leyendo el `label` de los pasos que las capturan.
 *
 * <p>El rol persistido no siempre se llama como la parte real —en `TRASPASO_UNILATERAL` el locatario
 * del leasing se guarda con el rol `comprador`— y el nombre bueno vive en el paso, que es lo que el
 * tipo parametriza. Esto lo recoge una sola vez para que el paso de Actores y el Resumen no puedan
 * discrepar sobre cómo se llama la misma persona.</p>
 *
 * <p>Solo mira los pasos de actores; un rol sin paso propio no aparece y el consumidor cae a su
 * nombre de siempre.</p>
 */
function rotulosDeActores(
  steps: WizardStep[],
): Partial<Record<ActorRol, string>> {
  const rotulos: Partial<Record<ActorRol, string>> = {};
  for (const step of steps) {
    if (resolveStepBody(step) !== 'actores') continue;
    const label = step.label?.trim();
    if (label) rotulos[resolveActorRole(step)] = label;
  }
  return rotulos;
}

/** Icono/marcador por status del paso — ver WizardStepTracker. */

/**
 * Shell del wizard diferenciado, server-driven por GET /wizard. El backend
 * decide modalidad, pasos, status, razones y blockers; la shell renderiza el
 * cuerpo del paso activo según modalidad+key. Tras cada acción que mueva gates
 * (actor, documento, preflight, comercial) se llama `refresh()` para re-consultar
 * el estado autoritativo.
 */
export function TramiteWizard(props: Props) {
  const {
    procedureTypeId,
    family: entryFamily,
    procedureTypeCode: entryProcedureTypeCode,
    // Nombre del tipo que eligió el gestor. Es el título mientras el trámite no existe y el estado
    // del asistente todavía no puede traer el nombre del catálogo.
    title: entryTitle,
    existingInstanceId,
    onCreated,
    seedVin,
    seedPlaca,
    onExit,
  } = props;
  const { state, start } = useProcedureInstance();
  // Con instancia existente (Track B) no se crea nada: el id viene por prop.
  // En la vía legacy por tipo publicado el id lo produce `start()` → state.instanceId.
  const instanceId = existingInstanceId ?? state.instanceId;

  // CF-02 (HU #10883, AC3) — entrada por modalidad: el trámite NO existe todavía. El paso 1 corre
  // contra la consulta desacoplada y el registro se crea al avanzar al paso 2 (AC4). Solo aplica
  // mientras no haya instancia: en cuanto se crea, el wizard es el de siempre.
  const deferredCreation = !existingInstanceId && !!entryFamily && !instanceId;
  // Consulta resuelta en el paso 1 (token + identificadores) a la espera de crear el trámite.
  const [pendingConsulta, setPendingConsulta] = useState<PendingConsulta | null>(null);
  const [submitError, setSubmitError] = useState<string | null>(null);
  // Condiciones marcadas en el paso 1 antes de que el trámite exista (leasing, carrocería, paz y
  // salvo, riesgo aceptado, transformaciones). Se persisten en el mismo acto de la creación, para
  // que el paso 1 ofrezca lo MISMO que antes y solo cambie el momento del guardado.
  const pendingFieldValuesRef = useRef<Map<string, string>>(new Map());
  // El riesgo aceptado además vive en estado (no solo en el ref) porque el gate de "Continuar" del
  // paso 1 depende de él: con ref puro el botón no se re-evaluaría al marcar el checkbox.
  const [pendingRiesgoAceptado, setPendingRiesgoAceptado] = useState(false);
  const collectPendingFieldValues = useCallback(
    (items: { fieldKey: string; valueText: string }[]) => {
      for (const item of items) pendingFieldValuesRef.current.set(item.fieldKey, item.valueText);
      const riesgo = items.find((i) => i.fieldKey === 'riesgo_aceptado');
      if (riesgo) setPendingRiesgoAceptado(riesgo.valueText === 'true');
    },
    [],
  );
  // Editar el identificador invalida la consulta (onPreviewDone(null)); la aceptación de riesgo se
  // refiere a ESA consulta, así que no puede sobrevivir a la siguiente.
  const handlePreviewDone = useCallback((consulta: PendingConsulta | null) => {
    setPendingConsulta(consulta);
    if (!consulta) {
      setPendingRiesgoAceptado(false);
      pendingFieldValuesRef.current.delete('riesgo_aceptado');
      // El error de la creación hablaba del vehículo anterior.
      setSubmitError(null);
    }
  }, []);

  // HU #10536 — prioridad marcada en el paso 1. No es un field_value (vive en una columna del
  // expediente, y su endpoint necesita el id), así que no puede viajar en `pendingFieldValuesRef`:
  // se recuerda aquí y se aplica con `setPriority` en cuanto la creación devuelve el trámite.
  const [pendingPrioritario, setPendingPrioritario] = useState(false);

  // Tipo de servicio (casilla 18 del FUR): completo o no, tal como lo reporta el paso de requisitos,
  // que es donde se captura desde el rediseño. Arranca en `true` — mientras el paso no se monta no
  // hay nada que gatear — y `DeclaracionesTramite` lo corrige en cuanto se abre.
  const [tipoServicioGateOk, setTipoServicioGateOk] = useState(true);

  // HU #11628 — dígito de preferencia de placa: mientras el selector esté visible, habilitado y sin
  // preasignación cerrada por otra vía, el gestor debe declarar explícitamente un dígito o "sin
  // preferencia" antes de continuar. Arranca en `true` (gate abierto): mientras el paso no se monta,
  // o no aplica (traspaso, VIN con placa RUNT, organismo sin preasignación activa), no hay nada que
  // exigir. `ConsultaStep` es quien decide si aplica y en qué momento cierra el gate.
  const [digitoPlacaGateOk, setDigitoPlacaGateOk] = useState(true);
  const [secretariaListaGateOk, setSecretariaListaGateOk] = useState(true);

  // Estado de la instancia existente + sello de borrador finalizado (HU #10350). Se derivan
  // de ellos los tres modos del wizard (ver más abajo). Los trámites nuevos arrancan editables.
  const [instanceStatus, setInstanceStatus] = useState<InstanceStatus | null>(null);
  const [draftFinalizedAt, setDraftFinalizedAt] = useState<string | null>(null);
  // Sección del Resumen por la que el gestor salió con «Editar». Mientras exista, el pie ofrece
  // «Volver al resumen» y, al llegar al paso, la pantalla baja hasta esa sección. Se limpia al
  // volver al Resumen.
  // `'pasos'`: salió del Resumen por la barra de pasos o «Anterior» (sin sección a la que bajar).
  const [regresoAResumen, setRegresoAResumen] = useState<SeccionResumen | 'pasos' | null>(null);
  // HU #13403 — la compañía puede tener la generación automática de improntas deshabilitada. El flag
  // viene en el detalle del trámite; ausente/undefined ⇒ true (comportamiento histórico).
  const [improntaGenInstancia, setImprontaGeneracionHabilitada] = useState(true);
  // HU #12575 (Feature #12565, AC1) — sub-estado ACTIVO de revocatoria (badge secundario en la franja
  // de identidad), ORTOGONAL a `estadoTramite` (que sigue 'aprobado', ADR-0022). Se lee con el resto
  // del detalle inicial. (El botón "Solicitar revocatoria"/AC1-AC3, HU #12573-#12574, ya no vive en
  // el wizard — ver `TramiteDetalleModal.tsx` — así que no hace falta releer nada aquí tras un envío.)
  const [activeRevocationRequest, setActiveRevocationRequest] = useState<ActiveRevocationRequest | null>(null);
  // HU #10874 (AC1) — historial de estados de la instancia: fuente única de datos del panel de
  // subsanación (motivo/checklist de la última transición a `subsanacion`). Loading/error propios
  // (no el `.catch` silencioso de arriba) porque sin ellos el panel no podría distinguir "cargando"
  // de "sin observación" (4 estados de UI).
  const [statusHistory, setStatusHistory] = useState<StatusHistory[]>([]);
  // Estado inicial derivado de `existingInstanceId` (prop estable durante el ciclo de vida del
  // wizard: la página lo remonta por `key` en cada refresh) para no llamar setState de forma
  // síncrona dentro del efecto (react-hooks/set-state-in-effect).
  const [instanceDetailLoading, setInstanceDetailLoading] = useState(!!existingInstanceId);
  const [instanceDetailError, setInstanceDetailError] = useState<string | null>(null);
  const [referenceNumber, setReferenceNumber] = useState<string | null>(
    () => state.detail?.referenceNumber ?? null,
  );
  // Datos de la franja azul (placa, VIN, organismo, dígito y fecha de radicación) del mismo
  // `getInstance`. El detalle del reducer (`state.detail`) solo existe tras guardar algo en esta
  // sesión: al reabrir un trámite estaba vacío y la franja no tenía de dónde leer.
  const [franjaDetalle, setFranjaDetalle] = useState<{
    fieldValues: { fieldKey: string; valueText?: string | null }[];
    submittedAt: string | null;
  } | null>(null);
  useEffect(() => {
    const fromDetail = state.detail?.referenceNumber;
    if (!fromDetail) return;
    // Sincroniza referencia cuando el detalle del reducer llega después del mount.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setReferenceNumber(fromDetail);
  }, [state.detail?.referenceNumber]);
  useEffect(() => {
    if (!existingInstanceId) return;
    let active = true;
    tramitesClient
      .getInstance(existingInstanceId)
      .then((d) => {
        if (!active) return;
        setInstanceStatus(d.status ?? null);
        setDraftFinalizedAt(d.draftFinalizedAt ?? null);
        setImprontaGeneracionHabilitada(d.improntaGeneracionHabilitada !== false);
        setStatusHistory(d.statusHistory ?? []);
        setReferenceNumber(d.referenceNumber ?? null);
        setFranjaDetalle({ fieldValues: d.fieldValues ?? [], submittedAt: d.submittedAt ?? null });
        setActiveRevocationRequest(d.activeRevocationRequest ?? null);
        setInstanceDetailError(null);
      })
      .catch((err) => {
        if (!active) return;
        setInstanceDetailError(
          err instanceof Error ? err.message : 'No se pudo cargar el detalle del trámite.',
        );
      })
      .finally(() => {
        if (active) setInstanceDetailLoading(false);
      });
    return () => {
      active = false;
    };
  }, [existingInstanceId]);

  // Los modos del wizard se derivan más abajo (tras useWizard): el estado de negocio autoritativo
  // llega en GET /wizard y se re-lee en cada refresh — necesario para que "Preparar" (N 03)
  // actualice el modo sin re-consultar la instancia.

  // Clave estable de creación (modalidad o procedureTypeId) para el guard.
  const startKey = entryFamily ?? procedureTypeId ?? '';

  // Guardia anti doble-create: StrictMode re-invoca los efectos en dev, lo que
  // dispararía DOS POST /instances casi simultáneos → choque UNIQUE de
  // reference_number → 500 y wizard sin instanceId (luego 404 en silencio).
  // El ref persiste entre la doble invocación del mismo montaje y garantiza
  // que `start()` corra UNA sola vez por entrada.
  const startedForRef = useRef<string | null>(null);

  // Crea la instancia draft al montar SOLO en la vía legacy por tipo publicado. Con instancia
  // existente no hay nada que crear, y en la entrada por modalidad la creación se difiere al avance
  // al paso 2 (CF-02): entrar al wizard ya no da de alta ningún registro.
  useEffect(() => {
    if (existingInstanceId || entryFamily) return;
    if (startedForRef.current === startKey) return;
    startedForRef.current = startKey;
    void start({ procedureTypeId: procedureTypeId! });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [startKey, existingInstanceId, entryFamily]);

  const {
    wizard,
    steps,
    canSubmit,
    blockers,
    loading: wizardLoading,
    error: wizardError,
    refresh,
  } = useWizard(instanceId, undefined, deferredCreation ? entryProcedureTypeCode : undefined);

  // HU #13403 — deshabilitada si CUALQUIERA de las dos lecturas del detalle lo dice (la inicial de la
  // instancia existente o la del reducer, que cubre también el trámite recién creado en esta sesión).
  const improntaGeneracionHabilitada =
    improntaGenInstancia && state.detail?.improntaGeneracionHabilitada !== false;
  const improntaGeneracionRef = useRef(true);
  useEffect(() => {
    improntaGeneracionRef.current = improntaGeneracionHabilitada;
  }, [improntaGeneracionHabilitada]);

  // N 03 — estado de negocio del trámite: manda el del wizard (se refresca tras cada acción);
  // fallback al fetch inicial de la instancia existente mientras el wizard carga.
  const estadoTramite = (wizard?.status ?? instanceStatus) as InstanceStatus | null;

  // Modos del wizard (HU #10350 + N 03 radicación en dos pasos):
  //  • Editable: borrador SIN finalizar (o trámite nuevo) → captura completa de datos.
  //  • Borrador finalizado (`borrador` + draftFinalizedAt): datos en solo lectura, pero el paso de
  //    Identidad sigue operable (el cliente valida async). "Preparar" solo cuando el wizard
  //    reporte canSubmit + identidad aprobada.
  //  • Preparado: solo lectura, con la acción "Radicar trámite" (preparado→entregado) en el
  //    paso de decisión.
  //  • Solo visualización (Track C): estados posteriores (entregado, aprobado, rechazado, anulado).
  // Subsanación: flag sobre rechazado (o legado status `subsanacion`) reabre la edición COMPLETA.
  const inSubsanacion =
    estadoTramite === 'subsanacion' ||
    (estadoTramite === 'rechazado' && !!wizard?.subsanacionActiva);
  const fullReadOnly =
    !!estadoTramite &&
    estadoTramite !== 'borrador' &&
    !inSubsanacion;
  // Rechazado sin subsanación activa: el único estado con salida hacia la edición. La acción se
  // ofrece en el aviso de solo lectura, que es donde se explica el bloqueo (`READ_ONLY_NOTICE`).
  const puedeActivarSubsanacion =
    !!instanceId && estadoTramite === 'rechazado' && !wizard?.subsanacionActiva;
  const draftFinalized = estadoTramite === 'borrador' && !!draftFinalizedAt;
  // Captura de datos deshabilitada en todos los modos no-editables (provider de solo lectura).
  const editLocked = fullReadOnly || draftFinalized;
  // Navegación: en visualización pura solo se recorren los pasos completos; en borrador finalizado
  // se respeta la regla de frontera (para poder llegar al paso de Identidad, que es la frontera).
  const navViewOnly = fullReadOnly;
  // N 03 — "Radicar trámite" disponible en `preparado` (o desde borrador encadenando) si la máquina lo permite
  // (el backend manda vía allowedTransitions).
  const canEntregar =
    estadoTramite === 'preparado' &&
    (wizard?.allowedTransitions?.includes('entregado') ?? false);

  const [activeIndex, setActiveIndex] = useState(0);
  // Reanudar (Track B): al abrir una instancia existente queremos caer en el
  // paso donde quedó el usuario (la frontera), no en el paso 1. Este ref marca
  // que ya inicializamos el paso desde el primer `steps` del server, para NO
  // re-saltar en cada refresh posterior (p.ej. tras "Guardar y continuar").
  const stepInitializedRef = useRef(false);
  const [submitting, setSubmitting] = useState(false);
  /**
   * Trámite radicado → modal de acuse del diseño. La placa puede no existir todavía: en matrícula
   * inicial la asigna el organismo, así que el modal cae al radicado, que siempre está.
   */
  const [radicado, setRadicado] = useState<{
    placa: string | null;
    referencia: string | null;
    /** Estado real tras radicar (ADR-0059): `preasignacion` en Ruta Larga, `entregado` en el resto. */
    estado: string | null;
  } | null>(null);
  // Paridad FLIT 1 — «Vehículo ya matriculado» devuelto al crear el trámite (from-consulta) o al
  // radicar (submit). Solo se llena si el backend marcó `canForce` (Admin FLIT); `origen` decide cómo
  // se fuerza: repetir la creación con la marca, o POST /forzar-matricula y reintentar la radicación.
  const router = useRouter();
  const [forzarOuter, setForzarOuter] = useState<{
    block: VehicleStateBlockInfo;
    origen: 'consulta' | 'submit';
  } | null>(null);
  const [forzarOuterBusy, setForzarOuterBusy] = useState(false);
  const [forzarOuterError, setForzarOuterError] = useState<string | null>(null);
  /**
   * Observación de code review (Bug #11614) — salida de emergencia. Bloquear el cambio de paso
   * cuando el guardado falla es correcto (desmontar el formulario perdería lo capturado, así que
   * navegar avisando disfrazaría la pérdida en vez de evitarla), pero sin escape el gestor queda
   * encerrado: con datos que el backend rechaza no puede ni avanzar ni retroceder, y su única
   * salida sería recargar la página. Cuando el guardado falla se recuerda a dónde quería ir para
   * ofrecerle, en el MISMO aviso, descartar lo capturado y salir — perder los datos deja de ser un
   * accidente silencioso y pasa a ser una decisión suya, explícita.
   */
  const [descarteDisponible, setDescarteDisponible] = useState<{
    index: number;
    label: string;
  } | null>(null);
  // Confirmación de "Anular trámite" (propuesta): salir pierde lo no guardado, y el botón vive
  // junto al de avance, donde un clic de más es fácil.
  const [confirmCancel, setConfirmCancel] = useState(false);
  // El motivo es OBLIGATORIO para anular: no es política de esta pantalla sino de la máquina de
  // estados (RF05 — `ITramiteLifecycleService`), que rechaza la transición a `anulado` sin él.
  const [motivoAnulacion, setMotivoAnulacion] = useState('');
  const [anulando, setAnulando] = useState(false);
  const [errorAnulacion, setErrorAnulacion] = useState<string | null>(null);
  // Confirmación de "Finalizar y enviar trámite" (propuesta, MatriculaInicial.tsx:1111-1121): la
  // acción terminal ya no radica al primer clic — abre "Confirmar radicación" y el radicado real
  // ocurre solo tras "Sí, radicar trámite".
  const [confirmRadicar, setConfirmRadicar] = useState(false);

  // Feature #11066 — estado informativo del paquete (FUR/certs/impronta). No bloquea Preparar.
  const [paqueteDocsStatus, setPaqueteDocsStatus] = useState<
    'idle' | 'loading' | 'ready' | 'error'
  >('idle');
  // HU #10646 — partes (NIT/jurídicas) cuya identidad quedó cubierta por la firma electrónica del baúl.
  // El backend no expone un flag "cubierto por baúl" por parte en el estado biométrico, así que la señal
  // se captura del outcome `firma_baul` que devuelve ensureIdentity al guardar la parte, y desde aquí se
  // propaga a BiometricStep para pintar el estado "cubierto por el baúl" (sin botones de biométrica).
  const [vaultCoveredPartes, setVaultCoveredPartes] = useState<BiometricParte[]>([]);
  const { show } = useToast();
  // Guardar+continuar de los pasos con form embebido (actores y comercial): la
  // shell dispara save() vía ref desde el footer "Guardar y continuar".
  const stepFormRef = useRef<WizardStepFormHandle>(null);
  /** Prenda embebida en documentos (matrícula) o comercial (traspaso): save implícito al Continuar. */
  const prendaFormRef = useRef<WizardStepFormHandle>(null);
  const [continuing, setContinuing] = useState(false);
  /**
   * Observación de code review (Bug #11614) — `handleContinue` envuelve a `navigateToStep`, y ambos
   * marcaban ocupado: al terminar el interno el botón se rehabilitaba mientras el externo seguía
   * trabajando (identidad, refresh, avance), abriendo una ventana para el doble clic. Con un
   * contador de profundidad, "ocupado" solo se apaga cuando se cierra la operación más externa.
   */
  const continuingDepthRef = useRef(0);
  const beginContinuing = () => {
    continuingDepthRef.current += 1;
    setContinuing(true);
  };
  const endContinuing = () => {
    continuingDepthRef.current = Math.max(0, continuingDepthRef.current - 1);
    if (continuingDepthRef.current === 0) setContinuing(false);
  };
  /**
   * Pasos comprador/vendedor: Continuar solo si la consulta RUNT/RUES del actor fue exitosa.
   * El formulario notifica el gate; al salir del paso se resetea.
   */
  const [actorsConsultationReady, setActorsConsultationReady] = useState(false);
  /** Partes sin consulta de identidad, por su nombre en pantalla (aviso del pie). */
  const [consultaPendientes, setConsultaPendientes] = useState<string[]>([]);
  const onActorsConsultationGate = useCallback((ok: boolean, partesPendientes: string[]) => {
    setActorsConsultationReady(ok);
    setConsultaPendientes(partesPendientes);
  }, []);
  /**
   * Escritura del representante legal: Continuar solo si toda parte jurídica cuyo representante NO
   * está en el módulo de representantes de la compañía ya adjuntó la escritura que lo acredita.
   *
   * Arranca en `true` (gate abierto) como el resto: mientras el paso de actores no se monta no hay
   * nada que exigir, y `ActorsForm` lo corrige en cuanto resuelve el directorio.
   */
  const [escrituraRlGateOk, setEscrituraRlGateOk] = useState(true);
  /**
   * HU #12777 — certificado de Cámara de Comercio OBLIGATORIO de alguna parte jurídica sin cargar.
   * Arranca en `true` por el mismo motivo que el de la escritura: mientras el paso no se monta no
   * hay nada que exigir, y `ActorsForm` lo corrige en cuanto el backend resuelve los requisitos.
   */
  const [camaraComercioGateOk, setCamaraComercioGateOk] = useState(true);
  /**
   * Campos obligatorios de las partes del paso de actores. Arranca en `false`: hasta que
   * `ActorsForm` monte y diga lo contrario, lo correcto es no dejar avanzar — al revés, el botón
   * quedaría habilitado en el instante en que el paso todavía no ha dicho nada.
   */
  const [actoresCamposGateOk, setActoresCamposGateOk] = useState(false);
  /**
   * Certificado de prenda: Continuar solo si no falta un adjunto obligatorio
   * (política compañía+OT + decisión que exige documento).
   */
  const [prendaDocGateOk, setPrendaDocGateOk] = useState(true);
  /**
   * Trámites simultáneos activos: Continuar solo si cada uno tiene valor nuevo + adjunto.
   * Sin subtrámites activos el gate queda en true.
   */
  const [simultaneosGateOk, setSimultaneosGateOk] = useState(true);
  /** Feature #11066 — cambios locales pendientes de Guardar (docs/forms). */
  const [hasUnsavedChanges, setHasUnsavedChanges] = useState(false);
  /**
   * Subsanación: se pone en true tras un Guardar y continuar exitoso (tras haber editado).
   * Habilita Re-radicar solo cuando además no hay dirty pendiente.
   */
  const [subsanacionSavedEdits, setSubsanacionSavedEdits] = useState(false);
  /**
   * Checklist del OT resuelto (o inexistente), reportado por `SubsanacionPanel`. El checklist es
   * suyo, pero el botón que depende de él —Re-radicar— vive en el PIE, con el resto de acciones
   * del asistente, así que la señal tiene que subir hasta aquí.
   */
  const [checklistResuelto, setChecklistResuelto] = useState(false);
  const [reradicando, setReradicando] = useState(false);
  const [cancelandoSubsanacion, setCancelandoSubsanacion] = useState(false);
  /**
   * Activación de la subsanación (POST /subsanar) desde el aviso de trámite rechazado. Es lo
   * ÚNICO que reabre la edición de un rechazado; sin este control el estado no tiene salida.
   */
  const [activandoSubsanacion, setActivandoSubsanacion] = useState(false);
  const [subsanarError, setSubsanarError] = useState<string | null>(null);
  /**
   * Enciende el flag de subsanación y RELEE el asistente. El `refresh()` no es opcional: el flag
   * vive en GET /wizard (`subsanacionActiva`) y de él cuelgan `inSubsanacion` → `fullReadOnly`, así
   * que sin releer el aviso seguiría en solo lectura y el panel de subsanación no aparecería.
   * Activar el flag no cambia el status ni escribe historial, por eso el detalle (motivo y
   * checklist del organismo, ya cargados al abrir) no necesita re-consultarse.
   */
  const activarSubsanacion = useCallback(async () => {
    if (!instanceId || activandoSubsanacion) return;
    setActivandoSubsanacion(true);
    setSubsanarError(null);
    try {
      await tramitesClient.startSubsanacion(instanceId);
      await refresh();
      show('Subsanación activada: ya puedes corregir el trámite.', 'success');
    } catch (err) {
      setSubsanarError(
        err instanceof Error ? err.message : 'No se pudo iniciar la subsanación.',
      );
    } finally {
      setActivandoSubsanacion(false);
    }
  }, [instanceId, activandoSubsanacion, refresh, show]);

  /**
   * Cabecera compacta al hacer scroll: el título y su descripción se pliegan y el seguimiento de
   * pasos se queda. Es información que solo hace falta al llegar —una vez dentro, lo que el gestor
   * necesita ver es en qué paso está—, y en pantallas de portátil el bloque completo se comía un
   * tercio del alto útil del formulario.
   *
   * Se resuelve con un centinela y un IntersectionObserver en vez de escuchar el scroll: el
   * observador no corre en cada píxel movido, solo cuando el centinela cruza el borde.
   */
  const centinelaCabeceraRef = useRef<HTMLDivElement | null>(null);
  const [cabeceraCompacta, setCabeceraCompacta] = useState(false);

  useEffect(() => {
    const centinela = centinelaCabeceraRef.current;
    if (!centinela || typeof IntersectionObserver === 'undefined') return;
    // El scroll no es el de la ventana: el contenido vive dentro del contenedor del Shell.
    const contenedor = document.querySelector('[data-shell-scroll]');
    const observador = new IntersectionObserver(
      ([entrada]) => setCabeceraCompacta(!entrada.isIntersecting),
      { root: contenedor ?? null },
    );
    observador.observe(centinela);
    return () => observador.disconnect();
  }, []);

  // Preflight local (semáforo) para los pasos consulta/validación.
  const [preflight, setPreflight] = useState<PreflightSnapshot | null>(null);
  const [preflightLoading, setPreflightLoading] = useState(false);
  // Bug #13304 — expediente cuyo snapshot ya se hidrató, y expediente cuya consulta se corrió en esta
  // sesión (su resultado no se pisa con el GET de hidratación).
  const preflightHydratedForRef = useRef<string | null>(null);
  const preflightRanForRef = useRef<string | null>(null);

  // Familia vigente. El campo `modalidad` del estado transporta `procedure_types.family` desde
  // ADR-0050; el nombre es heredado y solo sobrevive en el contrato.
  const familia: ProcedureFamily | WizardModalidad =
    wizard?.modalidad ?? entryFamily ?? 'MATRICULAS';
  const activeStep: WizardStep | undefined = steps[activeIndex];

  // Reportes2 HU-A — telemetría de uso del wizard (fire-and-forget; emite
  // wizard_step_view al cambiar activeStep?.key y expone los demás eventos).
  const telemetry = useWizardTelemetry(instanceId, activeStep?.key);

  /**
   * Anula el trámite DE VERDAD y solo entonces sale del asistente.
   *
   * Hasta ahora "Sí, anular" únicamente llamaba a `onExit()`: el trámite se quedaba en `borrador`
   * y reaparecía intacto en el listado, así que el gestor creía haberlo anulado y no era cierto.
   * Anular es una transición de estado (`borrador → anulado`, terminal), no una forma de salir.
   *
   * Dos caminos, y la diferencia importa:
   *
   * - CON `instanceId` — se pide la transición y el asistente NO se cierra si falla. Cerrarlo ante
   *   un error reproduciría el mismo engaño que se está corrigiendo, esta vez en silencio.
   * - SIN `instanceId` — creación diferida (CF-02): en el paso 1 el trámite todavía no existe en
   *   el servidor, así que no hay nada que anular y salir es exactamente lo correcto. El diálogo
   *   dice otra cosa en ese caso; ver el modal.
   */
  const handleAnular = useCallback(async () => {
    if (anulando) return;
    if (!instanceId) {
      telemetry.trackAbandon();
      onExit();
      return;
    }

    const motivo = motivoAnulacion.trim();
    if (!motivo) {
      setErrorAnulacion('Indica el motivo de la anulación.');
      return;
    }

    setAnulando(true);
    setErrorAnulacion(null);
    try {
      await tramitesClient.transitionInstance(instanceId, 'anulado', motivo);
      // La telemetría de abandono se mantiene: para Reportes2 sigue siendo una salida sin radicar.
      telemetry.trackAbandon();
      show('Trámite anulado.', 'success');
      onExit();
    } catch (err) {
      setErrorAnulacion(
        err instanceof Error ? err.message : 'No se pudo anular el trámite. Inténtalo de nuevo.',
      );
    } finally {
      setAnulando(false);
    }
  }, [anulando, instanceId, motivoAnulacion, telemetry, show, onExit]);

  /**
   * Re-radicar (rechazado → entregado vía submit): acción TERMINAL de la subsanación. Vive junto a
   * las demás acciones del pie —no dentro del panel informativo— porque es el cierre del asistente,
   * igual que "Finalizar y enviar trámite" lo es del flujo normal. El fallo se reporta por
   * `submitError`, el mismo canal que el resto de envíos.
   */
  const reradicar = useCallback(async () => {
    if (!instanceId || reradicando) return;
    setReradicando(true);
    setSubmitError(null);
    try {
      await tramitesClient.submitInstance(instanceId);
      telemetry.trackComplete();
      show('Trámite re-radicado a tránsito correctamente.', 'success');
      onExit();
    } catch (err) {
      setSubmitError(
        mensajeRechazoMandatario(err) ??
          (err instanceof Error ? err.message : 'No se pudo re-radicar el trámite.'),
      );
      setReradicando(false);
    }
  }, [instanceId, reradicando, telemetry, show, onExit]);

  /**
   * Cancelar la subsanación: apaga el flag y el trámite vuelve a `rechazado` no editable. Es la
   * OTRA salida —la que renuncia a corregir— y por eso ocupa el enlace de salida de la cabecera,
   * el mismo sitio donde en cualquier otro estado está «← Cancelar» / «← Volver al listado».
   *
   * Solo con el flag encendido: el estado legado `subsanacion` no tiene flag que apagar, así que
   * ahí el enlace sigue siendo la salida de siempre.
   */
  const puedeCancelarSubsanacion =
    estadoTramite === 'rechazado' && !!wizard?.subsanacionActiva && !!instanceId;

  // Sin `useCallback`: solo la consume el onClick del enlace, y memoizarla obligaba a listar los
  // setters de estado que el compilador infiere como dependencias.
  const cancelarSubsanacion = async () => {
    if (!instanceId || cancelandoSubsanacion) return;
    setCancelandoSubsanacion(true);
    setSubmitError(null);
    try {
      await tramitesClient.cancelSubsanacion(instanceId);
      setHasUnsavedChanges(false);
      setSubsanacionSavedEdits(false);
      show('Subsanación cancelada. El trámite sigue rechazado.', 'success');
      await refresh();
      onExit();
    } catch (err) {
      setSubmitError(
        err instanceof Error ? err.message : 'No se pudo cancelar la subsanación.',
      );
      setCancelandoSubsanacion(false);
    }
  };

  // HU #13146 — quién firmará el mandato (solo lectura) y gate de radicación en modo block. Solo se
  // consulta en el paso de decisión; un fallo de consulta no bloquea (decide el backend al radicar).
  const { data: mandatarioPrevisto, loading: mandatarioCargando } = useMandatarioPrevisto(
    instanceId,
    activeStep?.key === 'fur',
    `${instanceStatus ?? ''}|${
      state.detail?.fieldValues?.find((f) => f.fieldKey === 'transit_office_name')?.valueText ?? ''
    }`,
  );
  const mandatarioBloquea = mandatarioBloqueaRadicacion(mandatarioPrevisto);

  // Gate de Re-radicar (Feature #11066): checklist del OT resuelto + al menos una edición guardada
  // y sin cambios sueltos. Los tres motivos se explican en el `title` del botón, no solo con el gris.
  const reradicarHabilitado =
    !mandatarioBloquea &&
    !!instanceId &&
    inSubsanacion &&
    checklistResuelto &&
    subsanacionSavedEdits &&
    !hasUnsavedChanges &&
    !continuing &&
    !reradicando;

  // Identidad aprobada (deriva del estado server-driven del paso): matrícula → paso 'identidad'
  // complete; traspaso → el paso 'fur' (que envuelve la biométrica) ya no reporta pendiente_biometria.
  // canRadicar gobierna el botón "Preparar" (N 03: borrador→preparado): el gate RF03 exige identidad,
  // mientras que canSubmit (matrícula) trata la identidad como diferida → no basta canSubmit.
  // Excepción: matrícula inicial por preasignación sin placa (`firmaExentaPorPreasignacion`, la decide
  // el backend): se envía sin la firma y esta se pide cuando el organismo asigna la placa.
  const identityApproved = isIdentityApproved(steps);
  const firmaExenta = wizard?.firmaExentaPorPreasignacion === true;
  const canRadicar = canSubmit && (identityApproved || firmaExenta);
  const avisoFirmaExenta = firmaExenta && !identityApproved;

  // ADR-0050 — capacidades del tipo. Sustituyen a `modalidad === 'traspaso'` como discriminante:
  // con dos modalidades las dos ramas agotaban el catálogo, con veintiún tipos ya no. Un blindaje
  // entraba por la rama de matrícula y pedía un comprador que no existe, sin que nada fallara.
  const caps = capacidadesEfectivas(wizard?.capabilities, familia);
  // HU #14225 / ADR-0051 — `revealSellerForm` es por instancia (p. ej. TRASPASO_UNILATERAL). Los
  // roles en pantalla pueden incluir vendedor aunque `rolesDeActores(caps)` no lo traiga.
  const revealSellerFormWizard = steps.some((s) => s.sectionConfig?.revealSellerForm === true);
  const rolesActoresPantalla = rolesDeActoresEnPantalla(caps, revealSellerFormWizard);
  // `tipologiaCodigo` ES el `code` canónico del catálogo desde ADR-0050; mientras el trámite no
  // existe, el code lo trae la ruta.
  const tipoCodigo = wizard?.tipologiaCodigo?.trim() || entryProcedureTypeCode || '';

  // Header en la forma de la propuesta: el título ES el trámite, con una frase que dice qué hace, y
  // la identidad del expediente (referencia, tipo, identificador, estado) baja a su propia franja.
  //
  // El título es el nombre del tipo en el catálogo. Antes era uno de dos literales, así que un
  // levantamiento de prenda se anunciaba al gestor como «Matrícula Inicial».
  const modalidadLabel =
    wizard?.typeName?.trim() || entryTitle?.trim() || (caps.pideVendedor ? 'Traspaso Estándar' : 'Matrícula Inicial');
  const displayTitle = modalidadLabel;
  const displaySubtitle = caps.pideVendedor
    ? 'Traspasa la propiedad del vehículo ante el organismo de tránsito.'
    : caps.entraPorVin
      ? 'Radica el registro inicial del vehículo ante el organismo de tránsito.'
      : 'Registra el cambio sobre el vehículo ante el organismo de tránsito.';
  const refLabel = referenceNumber ?? state.detail?.referenceNumber ?? null;
  // Identificador del expediente: el dato por el que el tipo consulta el vehículo. Un trámite que
  // entra por VIN es uno cuyo vehículo aún no tiene placa; el resto entra por placa.
  // Primero lo guardado en esta sesión (más reciente); si no hay, lo que trajo `getInstance` al abrir.
  const fvOf = (key: string) =>
    (state.detail?.fieldValues ?? franjaDetalle?.fieldValues)
      ?.find((f) => f.fieldKey === key)
      ?.valueText?.trim() || null;
  // Organismo real del trámite, para el texto del modal "Confirmar radicación" (propuesta:
  // MatriculaInicial.tsx:1114) — nunca un literal de maqueta.
  const organismoNombre = fvOf('transit_office_name');
  const identificador = caps.entraPorVin
    ? (fvOf('vin') ?? fvOf('plate'))
    : (fvOf('plate') ?? fvOf('vin'));

  // Datos del expediente en la franja azul (placa, VIN, organismo, fecha y, en matrícula, la
  // preasignación). Placa y VIN van por separado: el antiguo «Identificador» repetía uno de los dos.
  // `familia` puede llegar aún con el valor heredado de la modalidad (`matricula_inicial`).
  const esMatricula = familia === 'MATRICULAS' || familia === 'matricula_inicial';
  const placaStrip = fvOf('plate');
  const vinStrip = fvOf('vin');
  // Preasignación (solo matrícula): el trámite va por ella cuando no tiene placa (la asigna el
  // organismo) o cuando el gestor dejó el dígito de preferencia (HU #10805). Con placa y dígito se
  // muestran las dos; con placa y sin dígito, solo la placa; sin placa, solo la preasignación.
  const digitoPreferencia = fvOf('plate_preferred_last_digit');
  const preasignacionStrip =
    esMatricula && (!placaStrip || digitoPreferencia)
      ? digitoPreferencia
        ? `Dígito ${digitoPreferencia}`
        : 'Sin dígito de preferencia'
      : null;
  // La placa se ve si existe; sin placa y sin preasignación (otros tipos) queda el guion.
  const mostrarPlaca = !!placaStrip || !preasignacionStrip;
  // Fecha de radicación; mientras no se ha radicado, la de hoy (la que llevaría si se radica ya).
  const fechaStrip = formatFechaHora(
    state.detail?.submittedAt ?? franjaDetalle?.submittedAt ?? new Date(),
  );

  // AC1 (HU #10883) — autosave del paso: al AVANZAR (no al retroceder) persiste la `key` del paso
  // destino vía PATCH /instances/{id}/current-step (HU #10879), para retomar ahí al reabrir el
  // borrador (AC2). Fire-and-forget: el backend valida internamente (borrador + vehículo consultado,
  // HU #10879) y un 409/400 no debe bloquear la navegación del wizard — el autosave es best-effort.
  const persistCurrentStep = useCallback(
    (stepKey: string) => {
      if (!instanceId) return;
      void tramitesClient.setCurrentStep(instanceId, stepKey).catch(() => {
        // Silencioso a propósito: p.ej. aún no se consultó el vehículo (409) o el trámite ya no es
        // borrador. No es una acción explícita del usuario, así que no se interrumpe ni se avisa.
      });
    },
    [instanceId],
  );

  // Navegación en cascada: solo a pasos completos o a la frontera (primer
  // incompleto). No basta con que el paso no esté 'locked'.
  const scrollWizardToTop = useCallback(() => {
    const scrollEl = (el: HTMLElement | null) => {
      if (!el) return;
      try {
        if (typeof el.scrollTo === 'function') {
          el.scrollTo({ top: 0, behavior: 'auto' });
        } else {
          el.scrollTop = 0;
        }
      } catch {
        el.scrollTop = 0;
      }
    };
    const run = () => {
      // Scroll completo en `main` ([data-shell-scroll]); el tracker queda sticky al tope.
      scrollEl(document.querySelector<HTMLElement>('[data-shell-scroll]'));
      try {
        window.scrollTo({ top: 0, behavior: 'auto' });
      } catch {
        /* jsdom stub */
      }
      const root = document.getElementById('tramite-wizard-root');
      try {
        root?.scrollIntoView({ block: 'start', behavior: 'auto' });
      } catch {
        /* jsdom stub */
      }
    };
    // Doble rAF: espera a que el cuerpo del nuevo paso pinte (layout puede crecer/encoger).
    requestAnimationFrame(() => requestAnimationFrame(run));
  }, []);

  // Al cambiar de paso, si el usuario estaba abajo, volver al tope del Shell.
  useEffect(() => {
    scrollWizardToTop();
  }, [activeIndex, scrollWizardToTop]);

  /**
   * Bug #11614 — guarda lo capturado en el paso ACTIVO antes de abandonarlo.
   *
   * Los formularios embebidos (`ActorsForm`, `CommercialForm`, `PrendaForm`) solo persisten a través
   * del `save()` que exponen por ref, y hasta ahora ese `save` únicamente lo disparaba "Continuar":
   * cambiar de paso por el stepper superior (o por "Anterior") desmontaba el formulario y tiraba a la
   * basura lo escrito. Aquí se cierra esa vía — para TODOS los formularios del paso, no solo la prenda.
   *
   * Solo guarda lo que tenga captura pendiente (`hasPendingChanges`): un paso que se abrió para mirar
   * no paga una llamada de red ni choca contra las validaciones del formulario al navegar.
   *
   * Devuelve `'fallo'` si algo quedó sin persistir: el llamador NO debe cambiar de paso en ese caso.
   */
  const persistPendingStepForms = async (): Promise<'sin-cambios' | 'guardado' | 'fallo'> => {
    const pendientes = [stepFormRef.current, prendaFormRef.current].filter(
      (form): form is WizardStepFormHandle => !!form && form.hasPendingChanges(),
    );
    if (pendientes.length === 0) return 'sin-cambios';
    for (const form of pendientes) {
      let ok = false;
      try {
        ok = await form.save();
      } catch {
        // El formulario ya pinta su propio error de detalle; aquí solo interesa que NO persistió.
        ok = false;
      }
      if (!ok) return 'fallo';
    }
    return 'guardado';
  };

  /** Cambio de paso propiamente dicho (telemetría + autosave del punto de retoma + índice). */
  const commitStep = (index: number) => {
    // Al cambiar de paso, la oferta de descarte pierde sentido (era del paso que se abandona).
    setDescarteDisponible(null);
    // Reportes2 HU-A — retroceso o salto de paso = wizard_step_exit con duración
    // de permanencia (el avance +1 con éxito lo reporta handleContinue como complete).
    if (index < activeIndex || index > activeIndex + 1) telemetry.trackStepExit();
    // AC1 (HU #10883) — solo se persiste al avanzar (index > activeIndex), no al retroceder ni al
    // reabrir un paso ya visitado: retroceder a revisar un paso no debe mover el punto de retoma.
    if (index > activeIndex && steps[index]) persistCurrentStep(steps[index].key);
    // De vuelta en el Resumen (por «Volver al resumen» o por la barra de pasos) ya no hay regreso
    // pendiente que ofrecer en el pie.
    if (steps[index]?.key === 'fur') setRegresoAResumen(null);
    // Sale del Resumen de un borrador editable por la barra de pasos o «Anterior»: el aviso del
    // Resumen promete «Volver al resumen» por cualquier camino, no solo por «Editar» (que ya dejó
    // su sección anotada antes de navegar).
    else if (steps[activeIndex]?.key === 'fur' && estadoTramite === 'borrador' && !editLocked)
      setRegresoAResumen((prev) => prev ?? 'pasos');
    setActiveIndex(index);
  };

  /**
   * Bug #11614 — navegación entre pasos: persiste primero lo capturado en el paso activo y solo
   * entonces cambia de paso. Si el guardado falla NO se navega y se avisa: el formulario sigue
   * montado con los datos en pantalla, que es la única forma de no perderlos (cambiar de paso lo
   * desmontaría y la rehidratación traería del backend lo viejo). El guardado del contenido, a
   * diferencia del autosave del punto de retoma, NO puede ser fire-and-forget.
   */
  const navegandoRef = useRef(false);
  /** Contenedor del asistente: destino del foco tras descartar y salir de un paso bloqueado. */
  const wizardRootRef = useRef<HTMLDivElement>(null);
  const navigateToStep = async (index: number): Promise<boolean> => {
    if (!canNavigateToStep(steps, index, navViewOnly)) return false;
    if (index === activeIndex) return true;
    // Un doble clic en el stepper no debe lanzar dos guardados del mismo paso.
    if (navegandoRef.current) return false;
    // En solo lectura no hay captura que guardar: la navegación no paga nada.
    if (!editLocked) {
      navegandoRef.current = true;
      beginContinuing();
      setSubmitError(null);
      setDescarteDisponible(null);
      let resultado: 'sin-cambios' | 'guardado' | 'fallo' = 'sin-cambios';
      try {
        resultado = await persistPendingStepForms();
      } finally {
        navegandoRef.current = false;
        endContinuing();
      }
      if (resultado === 'fallo') {
        const destino = steps[index]?.label ?? `paso ${index + 1}`;
        setSubmitError(
          'No se pudo guardar lo capturado en este paso, así que no se cambió de paso. Revisa los datos marcados y vuelve a intentarlo: la información sigue en pantalla. Si prefieres salir sin guardar, descarta lo capturado con el botón de abajo.',
        );
        // La salida de emergencia: el gestor puede irse a conciencia, perdiendo lo de este paso.
        setDescarteDisponible({ index, label: destino });
        show('No se pudo guardar: sigues en el mismo paso y la información está en pantalla.', 'error');
        return false;
      }
      if (resultado === 'guardado') setHasUnsavedChanges(false);
    }
    commitStep(index);
    return true;
  };

  const goToStep = (index: number) => {
    void navigateToStep(index);
  };

  /**
   * HU #11666 — acción correctiva de los motivos de no envío de la validación de identidad
   * (`rl_sin_documento`, `rl_sin_correo`, `sujeto_no_es_representante`): lleva al paso de actores de
   * ESA parte, que es donde se capturan los datos del representante legal. En traspaso vendedor y
   * comprador son pasos distintos del servidor (se unifican solo en el rótulo del asistente), así
   * que se busca por la clave del rol; en matrícula inicial solo existe `comprador`. Si ninguna
   * clave aparece —flujo sin paso de actores— no se navega a ciegas.
   */
  const irAPasoActor = (parte: BiometricParte) => {
    const index = steps.findIndex((s) => s.key === parte);
    const destino =
      index >= 0 ? index : steps.findIndex((s) => s.key === 'comprador' || s.key === 'vendedor');
    if (destino >= 0) goToStep(destino);
  };

  /**
   * Botón «Editar» de las tarjetas del Resumen: lleva al paso donde se captura esa sección, con la
   * misma navegación del asistente (guarda lo pendiente antes de salir). Solo en un borrador que aún
   * se puede editar; en cualquier otro estado los datos están bloqueados y el botón no se pinta.
   */
  const resolverEdicionResumen: ResolverEdicion | undefined =
    estadoTramite === 'borrador' && !editLocked
      ? (seccion) => {
          const index = indicePasoDeSeccion(steps, seccion);
          if (index < 0 || index === activeIndex || !canNavigateToStep(steps, index, navViewOnly)) {
            return null;
          }
          const paso = steps[index];
          return {
            pasoLabel: esPasoDeActoresUnificado(steps, index)
              ? stepLabelCopy('actores', 'Actores')
              : stepLabelCopy(paso.key, paso.label),
            ir: () => {
              setRegresoAResumen(seccion);
              void navigateToStep(index).then((ok) => {
                if (!ok) setRegresoAResumen(null);
              });
            },
          };
        }
      : undefined;

  /** Índice del Resumen (paso de decisión): destino de «Volver al resumen». */
  const resumenIndex = steps.findIndex((s) => s.key === 'fur');
  // Mismo criterio que `isDecisionStep`, que se declara más abajo.
  const enResumen = activeStep?.key === 'fur';
  const puedeVolverAResumen =
    regresoAResumen !== null &&
    !enResumen &&
    resumenIndex >= 0 &&
    canNavigateToStep(steps, resumenIndex, navViewOnly);

  // Al llegar por «Editar», baja hasta la sección que se quiere corregir. Solo las que viven a mitad
  // de Requisitos lo necesitan; vehículo y actores ya quedan arriba del paso. El contenido del paso
  // carga en diferido, así que se reintenta un rato corto en vez de rendirse al primer intento.
  useEffect(() => {
    const titulo =
      regresoAResumen === 'documentos'
        ? 'Gestión de documentos'
        : regresoAResumen === 'prenda'
          ? 'Asignación de Prenda / Limitación a la Propiedad'
          : regresoAResumen === 'transformaciones'
            ? 'Trámites Simultáneos — Transformaciones del Vehículo'
            : null;
    if (!titulo || enResumen) return;
    let intentos = 0;
    const timer = window.setInterval(() => {
      intentos += 1;
      const encabezado = Array.from(document.querySelectorAll('h2, h3, h4')).find(
        (el) => el.textContent?.trim() === titulo,
      );
      if (encabezado || intentos >= 20) {
        window.clearInterval(timer);
        if (encabezado instanceof HTMLElement) {
          // La barra de pasos queda fija arriba: sin este margen el título quedaba tapado por ella.
          encabezado.style.scrollMarginTop = '180px';
          encabezado.scrollIntoView({ behavior: 'smooth', block: 'start' });
        }
      }
    }, 150);
    return () => window.clearInterval(timer);
  }, [regresoAResumen, activeIndex, enResumen]);

  /**
   * Salida de emergencia del paso cuyo guardado falla (observación de code review, Bug #11614).
   * NO reintenta guardar: cambia de paso a sabiendas de que lo capturado en el formulario se pierde
   * al desmontarse. Solo se ofrece tras un fallo explícito y siempre nombrando el destino, para que
   * nadie lo confunda con «guardar y salir».
   */
  const descartarCambiosYSalir = () => {
    if (!descarteDisponible) return;
    const { index, label } = descarteDisponible;
    setSubmitError(null);
    setHasUnsavedChanges(false);
    show(`Se descartó lo capturado en ese paso. Ahora estás en «${label}».`, 'success');
    commitStep(index);
    // El botón pulsado desaparece con el aviso: sin esto el foco caería al <body> y el gestor
    // perdería el punto de lectura (WCAG 2.1 AA, 2.4.3). El contenedor del asistente es
    // focalizable por programa (tabIndex -1) y no entra en el orden de tabulación.
    wizardRootRef.current?.focus();
  };

  // Reanudar en el paso donde quedó el usuario: cuando los pasos llegan del
  // server por primera vez para una instancia existente, posiciona el paso
  // activo en la frontera (primer incompleto; o el último si todo está
  // completo). Solo una vez (ref): en creación nueva la frontera es el paso 1,
  // y en refreshes posteriores no debe re-saltar.
  useEffect(() => {
    if (stepInitializedRef.current) return;
    if (steps.length === 0) return;
    stepInitializedRef.current = true;
    if (existingInstanceId) {
      // AC2 (HU #10883) — el paso persistido (autosave, HU #10879) PRIMA como punto de retoma: si el
      // wizard trae `persistedCurrentStep`, corresponde a un paso visible Y sigue siendo alcanzable por
      // la cascada (`canNavigateToStep`: por construcción el paso solo se persistió al avanzar, cuando
      // SÍ era navegable — ver `persistCurrentStep`/`goToStep`), arranca ahí. Se revalida la cascada aquí
      // (y no solo la existencia del paso) para no pelear con el efecto de corrección de abajo si algún
      // gate previo retrocedió entre la persistencia y la reapertura (p.ej. se eliminó un documento): en
      // ese caso cae al primer paso incompleto derivado de los gates (comportamiento previo, sin
      // regresión — el backend #10879 ya provee ese mismo fallback null-safe cuando no hay paso persistido).
      const persistedKey = wizard?.persistedCurrentStep;
      const persistedIndex = persistedKey ? steps.findIndex((s) => s.key === persistedKey) : -1;
      const persistedNavigable =
        persistedIndex !== -1 && canNavigateToStep(steps, persistedIndex, navViewOnly);
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setActiveIndex(persistedNavigable ? persistedIndex : frontierIndex(steps));
    }
  }, [steps, existingInstanceId, wizard?.persistedCurrentStep, navViewOnly]);

  // Tras refrescar el estado, si el paso activo dejó de ser navegable (p.ej. un
  // gate previo cambió y el flujo retrocedió), reubica en la frontera del flujo.
  // En solo lectura no hay edición que regrese gates, así que no reposiciona.
  useEffect(() => {
    if (navViewOnly) return;
    if (steps.length === 0) return;
    if (!canNavigateToStep(steps, activeIndex)) {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setActiveIndex(frontierIndex(steps));
    }
  }, [steps, activeIndex, navViewOnly]);

  const runPreflight = async () => {
    if (!instanceId) return;
    setPreflightLoading(true);
    try {
      const snap = await tramitesClient.runPreflight(instanceId);
      preflightRanForRef.current = instanceId;
      setPreflight(snap);
      await refresh();
    } finally {
      setPreflightLoading(false);
    }
  };

  // Bug #13304 — hidrata el último preflight PERSISTIDO (GET /instances/{id}/preflight) una vez por
  // expediente, sin depender del paso activo: un borrador creado por ICT abre en la frontera (paso
  // posterior a la consulta) y aun así Requisitos necesita el check `gravamenes` para el aviso de
  // prenda del RUNT. Solo lee el snapshot: NUNCA re-ejecuta la consulta a proveedores. Un 404 (null)
  // o un error se ignoran en silencio. Si el gestor corrió la consulta en esta sesión, su resultado
  // prima sobre un GET que resuelva después; al cambiar de expediente se descarta el del anterior.
  useEffect(() => {
    if (!instanceId || preflightHydratedForRef.current === instanceId) return;
    const anterior = preflightHydratedForRef.current;
    preflightHydratedForRef.current = instanceId;
    if (anterior !== null) setPreflight(null);
    tramitesClient
      .getPreflight(instanceId)
      .then((snap) => {
        if (!snap) return;
        if (preflightHydratedForRef.current !== instanceId) return;
        if (preflightRanForRef.current === instanceId) return;
        setPreflight(snap);
      })
      .catch(() => {});
  }, [instanceId]);

  // Feature #11066 — genera FUR/impronta/consolidado sin bloquear la UI de negocio.
  // Bug #14631 — UN solo intento (sin reintentos ni backoff) y consolidado SIN force: la transición
  // a preparado ya invalida los consolidados en backend, así que igual se reconstruye, y si hay uno
  // vigente se reutiliza. La llamada tiene tope de espera en el cliente (antes del corte de nginx).
  // `bloqueo` solo se llena si el consolidado respondió incompleto (regla de negocio); una falla
  // técnica (timeout, red, 5xx) NO bloquea: el backend regenera el consolidado al radicar.
  const ensureExpedienteDocs = useCallback(
    async (id: string): Promise<{ bloqueo: string | null; fallaTecnica: boolean }> => {
      setPaqueteDocsStatus('loading');
      const controller = new AbortController();
      const timer = setTimeout(() => controller.abort(), CONSOLIDADO_TIMEOUT_MS);
      // El tope cubre TODO el bloque (FUR + impronta + consolidado): la impronta pasa por Kyverum
      // y su timeout de servidor es mayor que el de nginx.
      const generar = async () => {
        try {
          await tramitesClient.generarFur(id);
        } catch {
          // Puede existir ya; el consolidado fallará si realmente falta.
        }
        // Solo si el checklist la marca obligatoria. Opcional: el gestor la genera con el clic
        // de la casilla; aquí un 409 o un fallo de Kyverum no debe ni intentarse.
        if (improntaGeneracionRef.current) {
          let improntaObligatoria = false;
          try {
            const chk = await tramitesClient.getChecklist(id);
            improntaObligatoria = improntaObligatoriaEnChecklist(chk.items);
          } catch {
            improntaObligatoria = false;
          }
          if (improntaObligatoria) {
            try {
              await tramitesClient.generarImpronta(id);
            } catch {
              // Best-effort: sin impronta no bloquea el consolidado en backend (HU #11017).
            }
          }
        }
        return tramitesClient.generarConsolidado(id, undefined, false, controller.signal);
      };
      try {
        const result = await Promise.race([
          generar(),
          new Promise<never>((_, reject) => {
            controller.signal.addEventListener(
              'abort',
              () => reject(new Error('Tiempo de espera agotado generando el expediente.')),
              { once: true },
            );
          }),
        ]);
        if (!result.incompleto) {
          setPaqueteDocsStatus('ready');
          return { bloqueo: null, fallaTecnica: false };
        }
        const faltantes = (result.documentosFaltantes ?? []).filter(Boolean).join(', ');
        setPaqueteDocsStatus('error');
        return {
          bloqueo: faltantes
            ? `Expediente incompleto: faltan ${faltantes}.`
            : 'Expediente incompleto: faltan documentos obligatorios.',
          fallaTecnica: false,
        };
      } catch (err) {
        setPaqueteDocsStatus('error');
        // Un 4xx (salvo 408/429) es una regla de negocio del expediente —adjunto no disponible,
        // formato no soportado, estado final…—: sigue bloqueando con el detalle del backend. Solo
        // timeout/abort, red caída y 5xx cuentan como falla técnica. Duck typing por `status`
        // (misma forma que TramitesApiError), como el resto del wizard.
        const status = (err as { status?: unknown } | null)?.status;
        if (typeof status === 'number' && status >= 400 && status < 500 && status !== 408 && status !== 429) {
          return {
            bloqueo:
              err instanceof Error && err.message
                ? err.message
                : 'No se pudieron generar los documentos del expediente.',
            fallaTecnica: false,
          };
        }
        return { bloqueo: null, fallaTecnica: true };
      } finally {
        clearTimeout(timer);
      }
    },
    [],
  );

  // N 03 — Radicar trámite (un solo click): encadena APIs existentes sin cambiar backend.
  // En borrador: borrador→preparado y luego preparado→entregado.
  // En preparado: solo preparado→entregado (misma validación de consolidado).
  const handleRadicarTramite = async () => {
    if (!instanceId) return;
    const status = (instanceStatus ?? wizard?.status) as InstanceStatus | null;
    const fromBorrador = canRadicar && status === 'borrador';
    const fromPreparado = canEntregar;
    if (!fromBorrador && !fromPreparado) return;

    setSubmitting(true);
    setSubmitError(null);
    try {
      if (fromBorrador) {
        await tramitesClient.transitionInstance(instanceId, 'preparado');
        setInstanceStatus('preparado');
      }

      const docs = await ensureExpedienteDocs(instanceId);
      if (docs.bloqueo) {
        setSubmitError(`No se puede radicar: ${docs.bloqueo}`);
        setSubmitting(false);
        return;
      }

      // ADR-0059 — el destino de la radicación lo decide el backend (`/submit`): Entregado si el
      // trámite lleva placa, Preasignación si es matrícula inicial sin placa (Ruta Larga). Pedir
      // `entregado` a secas dejaba la Ruta Larga en 422 (`transicion_requiere_placa`).
      const radicada = await tramitesClient.submitInstance(instanceId);
      telemetry.trackComplete();
      if (docs.fallaTecnica) {
        // Bug #14631 — no bloqueante: el backend encola la regeneración del consolidado al radicar.
        show(
          radicada.status === 'preparado'
            ? 'El expediente consolidado se está generando y estará disponible en unos minutos.'
            : 'Trámite enviado al OT. El expediente consolidado se está generando y estará disponible en unos minutos.',
          'success',
        );
      }
      // Flujo del diseño: al radicar se abre el modal de trámite completado en vez de salir de
      // golpe con un toast. El gestor confirma qué quedó radicado y sale desde el CTA. La
      // transición ya ocurrió: el modal es acuse de recibo, no un paso más que haya que aprobar.
      const placaRadicada =
        state.detail?.fieldValues?.find((f) => f.fieldKey === 'placa')?.valueText?.trim() || null;
      setRadicado({
        placa: placaRadicada,
        referencia: referenceNumber ?? state.detail?.referenceNumber ?? null,
        estado: radicada.status,
      });
      setSubmitting(false);
    } catch (err) {
      const bloqueo = getVehicleStateBlock(err);
      if (bloqueo && esVehiculoYaMatriculado(bloqueo)) {
        setForzarOuterError(null);
        setForzarOuter({ block: bloqueo, origen: 'submit' });
        setSubmitting(false);
        return;
      }
      setSubmitError(
        mensajeRechazoMandatario(err) ??
          (err instanceof Error ? err.message : 'Error al enviar el trámite'),
      );
      setSubmitting(false);
    }
  };

  // Paridad FLIT 1 — acciones del modal «Vehículo ya matriculado» del Admin FLIT (creación/radicación).
  const handleForzarOuter = async () => {
    if (!forzarOuter) return;
    const { origen } = forzarOuter;
    setForzarOuterBusy(true);
    setForzarOuterError(null);
    try {
      if (origen === 'submit') {
        if (!instanceId) return;
        await tramitesClient.forzarMatricula(instanceId);
        setForzarOuter(null);
        await handleRadicarTramite();
      } else {
        setForzarOuter(null);
        await handleContinue(true);
      }
    } catch (err) {
      setForzarOuterError(mensajeErrorForzar(err));
    } finally {
      setForzarOuterBusy(false);
    }
  };
  const handleIrATraspasoOuter = async () => {
    setForzarOuterBusy(true);
    try {
      router.push(await rutaTraspasoNuevo());
    } finally {
      setForzarOuterBusy(false);
    }
  };

  // Finalizar borrador (AC1): datos completos pero identidad aún pendiente. Sella draftFinalizedAt
  // SIN radicar; la firma se dispara async cuando el cliente valida su identidad. Distinto de submit.
  const handleFinalizeDraft = async () => {
    if (!instanceId || !canSubmit) return;
    setSubmitting(true);
    setSubmitError(null);
    try {
      await tramitesClient.finalizeDraft(instanceId);
      show(
        'Trámite guardado en borrador — pendiente validación del cliente.',
        'success',
      );
      onExit();
    } catch (err) {
      setSubmitError(
        err instanceof Error ? err.message : 'No se pudo finalizar el borrador.',
      );
      setSubmitting(false);
    }
  };

  // Paso de decisión terminal (HU #10350): el ÚLTIMO paso del wizard ('fur' en ambas modalidades),
  // donde el gestor finaliza el borrador o radica. El paso de Identidad ya NO es terminal: desde él se
  // "Continúa" al paso FUR (el FUR es alcanzable aunque la identidad esté pendiente — backend #10350).
  const isDecisionStep = activeStep?.key === 'fur';
  // Pasos con form embebido (actores y Requisitos de traspaso): el footer "Continuar" guarda
  // y luego avanza, así que se habilita aunque el paso aún esté incomplete (el
  // save lo completa).
  //
  // Requisitos de traspaso ENTRA aquí desde que los datos comerciales dejaron de tener paso propio:
  // `CommercialForm` se monta ahí con `embeddedInWizard` (sin botón propio) y su único disparador de
  // guardado es este pie. Mientras la clave siguió siendo la del paso viejo, el formulario quedaba
  // sin vía de persistencia y el gate `comercial_valor` del backend no se podía satisfacer nunca:
  // el valor de venta solo se guarda al Continuar, y Continuar solo se habilitaba con el valor ya
  // guardado. `comercial` se conserva porque un borrador antiguo puede seguir apuntando ahí y
  // `StepBody` lo normaliza a Requisitos: mismo cuerpo, mismo guardado.
  //
  // ADR-0050: lo que hace guardable ese paso es que lleve datos comerciales, no que sea un traspaso.
  //
  // ADR-0050 — estos predicados miran el CUERPO del paso, no su clave. Con las claves literales de
  // matrícula y traspaso, el paso de actores de la familia OTROS —que se llama `propietario`— no era
  // «guardable»: Continuar navegaba sin llamar a `ActorsForm.save()` y el titular no se persistía
  // nunca. El registry ya traduce cada `section_type` a su cuerpo; usarlo aquí es lo que hace que un
  // tipo nuevo funcione en cuanto está parametrizado, que es el punto del ADR.
  const stepBody = activeStep ? resolveStepBody(activeStep) : null;
  const isRequisitosConComercialStep = caps.pideValorComercial && stepBody === 'documentos';
  const isActorStep = stepBody === 'actores';
  const isSavableStep = isActorStep || isRequisitosConComercialStep;
  // La prenda vive en Requisitos en AMBAS modalidades: gate con decisiones de gestión en las dos
  // (HU #11592 invirtió la HU #10596 — matrícula deja de ser declarativa/informativa y también
  // bloquea sin decisión de prenda), así que su gate de documento aplica en el mismo paso para las dos.
  // En la familia OTROS el tipo prendario tiene paso PROPIO de decisión: el gate lo acompaña ahí.
  const isPrendaStep = stepBody === 'documentos' || stepBody === 'prenda';
  // El siguiente paso es navegable (no hay paso de datos incompleto por delante). Permite "Continuar"
  // desde un paso diferido incompleto (Identidad) hacia el FUR para finalizar/radicar.
  const nextStepNavigable = canNavigateToStep(steps, activeIndex + 1, navViewOnly);
  const continueDisabled =
    !activeStep ||
    activeIndex >= steps.length - 1 ||
    continuing ||
    // Sin consulta RUNT/RUES exitosa no se avanza en pasos de actores.
    (isActorStep && !actorsConsultationReady) ||
    // Representante legal fuera del módulo de representantes y sin la escritura que lo acredita: no
    // se pasa a Requisitos. El documento se carga en el propio paso, junto a los datos del
    // representante, y `ActorsForm` es quien decide si aplica.
    (isActorStep && !escrituraRlGateOk) ||
    // Parte jurídica sin su certificado de Cámara de Comercio cuando es obligatorio (no tiene ni
    // firma precargada ni escritura vigente). Gate separado del de la escritura a propósito: son
    // dos documentos distintos y el gestor tiene que poder ver cuál le falta.
    (isActorStep && !camaraComercioGateOk) ||
    // Campos obligatorios de las partes sin completar: no Continuar. Es la misma validación que
    // aplicaba `ActorsForm.save()` tras el clic, adelantada al estado del botón.
    (isActorStep && !actoresCamposGateOk) ||
    // Certificado de prenda obligatorio sin adjuntar: no Continuar.
    (isPrendaStep && !prendaDocGateOk) ||
    // HU #11628 — dígito de preferencia de placa sin declarar (ni dígito ni "sin preferencia") con
    // preasignación activa: no Continuar. `digitoPlacaGateOk` ya contempla los casos donde no aplica.
    (activeStep?.key === 'consulta_vin' && !digitoPlacaGateOk) ||
    (activeStep?.key === 'consulta_vin' && !secretariaListaGateOk) ||
    // Trámites simultáneos incompletos (valor vacío o sin soporte): no Continuar.
    (isPrendaStep && !simultaneosGateOk) ||
    // Tipo de servicio: sin tipo elegido no se avanza del paso de requisitos. La empresa vinculadora
    // (casilla 19) es opcional con PÚBLICO desde el Bug #13194 (aviso normativo, no bloquea).
    // ADR-0050 — se ata a `caps.entraPorVin` (trámites que matriculan), no a «no es traspaso».
    (activeStep?.key === 'documentos' && caps.entraPorVin && !tipoServicioGateOk) ||
    // CF-02 — sin trámite creado, "Continuar" es justamente lo que lo crea: se habilita en cuanto la
    // consulta del vehículo salió bien (sin bloqueos), que es el único requisito del paso 1.
    // Sin instancia no hay gates de backend que evaluar (WizardStateQuery necesita la instancia), así
    // que el mismo bloqueo se replica aquí: de lo contrario se crearía el trámite y quedaría atascado
    // en el paso 1, que es peor que impedirlo antes de crearlo.
    (deferredCreation
      ? !pendingConsulta ||
        // Vehículo inexistente en RUNT o consulta no verificable: bloqueo DURO, sin escape.
        pendingConsulta.hardBlocked === true ||
        // Rojo subsanable (SOAT/RTM/comparendos): solo se avanza aceptando el riesgo.
        (pendingConsulta.red === true && !pendingRiesgoAceptado)
      : !isSavableStep && activeStep.status !== 'complete' && !nextStepNavigable);

  // "Guardar y continuar" para pasos con form embebido: valida + persiste (vía
  // ref), refresca el wizard y avanza solo si el paso quedó complete. Otros
  // pasos: navegación directa al siguiente.
  const handleContinue = async (forzar = false) => {
    // CF-02 (HU #10883, AC4) — avance del paso 1 al paso 2 SIN trámite todavía: aquí y solo aquí
    // nace el registro, con el vehículo ya consultado. Si la creación falla no se avanza y no queda
    // nada persistido; el operador puede reintentar sobre la misma consulta.
    if (deferredCreation) {
      if (!pendingConsulta || !entryFamily) return;
      beginContinuing();
      setSubmitError(null);
      try {
        const created = await tramitesClient.createInstanceFromConsulta({
          // La familia gobierna el bloqueo por compañía; el `code` gobierna QUÉ trámite se crea.
          modalidad: entryFamily,
          procedureTypeCode: entryProcedureTypeCode,
          vin: pendingConsulta.vin,
          plate: pendingConsulta.plate,
          ownerDocumentType: pendingConsulta.ownerDocumentType,
          ownerDocumentNumber: pendingConsulta.ownerDocumentNumber,
          previewToken: pendingConsulta.previewToken,
          // HU #11199 — la secretaría elegida en el paso 1 queda escrita con el trámite.
          transitOfficeId: pendingConsulta.transitOfficeId,
          ...(pendingConsulta.forzarMatricula || forzar ? { forzarMatricula: true } : {}),
          // El tipo de servicio (casilla 18) ya no viaja aquí: se captura en el paso de requisitos,
          // contra el trámite ya creado. El backend lo sigue aceptando (opcional) por compatibilidad
          // con clientes anteriores; sin él simplemente no escribe `vehicle_service` al crear.
        });

        // Condiciones marcadas en el paso 1 (leasing, carrocería, paz y salvo, riesgo,
        // transformaciones): se persisten ahora, contra el trámite recién creado, para que el
        // resultado sea idéntico al del flujo anterior — donde cada casilla hacía su PATCH al
        // instante. Best-effort: un fallo aquí no debe atrapar al operador en el paso 1 (las
        // casillas siguen editables en el paso 1 del trámite ya creado).
        const extras = [...pendingFieldValuesRef.current.entries()].map(([fieldKey, valueText]) => ({
          formFieldId: null,
          fieldKey,
          valueText,
          valueJson: null,
        }));
        if (extras.length > 0) {
          try {
            await tramitesClient.patchFieldValues(created.instance.id, extras, created.instance.tenantId);
          } catch {
            // Silencioso: el trámite ya existe y el operador puede re-marcarlas en el paso 1.
          }
        }
        pendingFieldValuesRef.current.clear();

        // HU #10536 — la prioridad marcada en el paso 1, ya con el id del trámite. Va aparte del
        // patch de arriba porque no es un field_value: es una columna del expediente con su propio
        // endpoint. Solo se llama si se marcó (el default de la columna ya es `false`) y en modo
        // best-effort: es una preferencia de orden en la bandeja del OT, no un requisito para
        // avanzar, y sigue siendo alternable desde el listado.
        if (pendingPrioritario) {
          try {
            await tramitesClient.setPriority(created.instance.id, true, created.instance.tenantId);
          } catch {
            // Silencioso: el trámite ya existe y la prioridad se puede marcar desde el listado.
          }
          setPendingPrioritario(false);
        }

        telemetry.trackStepComplete();
        // AC1 (HU #10883) — el paso de retoma queda en el segundo paso, que es donde continúa el
        // operador. Best-effort, igual que el resto del autosave: no bloquea la navegación.
        const nextKey = steps[1]?.key;
        if (nextKey) {
          void tramitesClient
            .setCurrentStep(created.instance.id, nextKey, created.instance.tenantId)
            .catch(() => {});
        }
        onCreated?.(created.instance);
      } catch (err) {
        const bloqueo = getVehicleStateBlock(err);
        if (bloqueo && esVehiculoYaMatriculado(bloqueo)) {
          setForzarOuterError(null);
          setForzarOuter({ block: bloqueo, origen: 'consulta' });
        } else {
          setSubmitError(
            err instanceof Error ? err.message : 'No se pudo crear el trámite. Reintenta.',
          );
        }
      } finally {
        endContinuing();
      }
      return;
    }

    if (!isSavableStep) {
      // Sin datos comerciales el paso no es "guardable", pero la prenda sigue viviendo ahí y se
      // persiste al Continuar (sin botón aparte). En la familia OTROS el tipo prendario la tiene en
      // su propio paso: mismo Continuar, misma persistencia, sin botón dedicado.
      if ((stepBody === 'documentos' && !caps.pideValorComercial) || stepBody === 'prenda') {
        beginContinuing();
        setSubmitError(null);
        try {
          const okPrenda = await prendaFormRef.current?.save();
          if (okPrenda === false) {
            setSubmitError('No se pudo guardar la decisión de prenda. Por favor, reintenta.');
            return;
          }
          if (canNavigateToStep(steps, activeIndex + 1, navViewOnly)) telemetry.trackStepComplete();
          await navigateToStep(activeIndex + 1);
          if (inSubsanacion) {
            setHasUnsavedChanges(false);
            setSubsanacionSavedEdits(true);
            show('Cambios guardados. Ya puedes re-radicar cuando termines.', 'success');
          }
        } finally {
          endContinuing();
        }
        return;
      }
      // Reportes2 HU-A — avance con éxito desde un paso sin form embebido.
      if (canNavigateToStep(steps, activeIndex + 1, navViewOnly)) telemetry.trackStepComplete();
      await navigateToStep(activeIndex + 1);
      // Subsanación: docs/checklist ya persisten al editar; Continuar confirma y habilita Re-radicar.
      if (inSubsanacion) {
        setHasUnsavedChanges(false);
        setSubsanacionSavedEdits(true);
        show('Cambios guardados. Ya puedes re-radicar cuando termines.', 'success');
      }
      return;
    }
    beginContinuing();
    setSubmitError(null);
    try {
      const ok = await stepFormRef.current?.save();
      if (!ok) {
        setSubmitError(
          isActorStep
            ? 'Consulta RUNT o RUES con éxito antes de continuar. Sin datos de la consulta no se puede avanzar.'
            : isRequisitosConComercialStep
              // El save de los datos comerciales devuelve false por dato faltante, no por fallo de
              // red: "reintenta" mandaba a repetir un clic que iba a fallar igual. La tarjeta ya
              // marca los campos; el pie dice cuál es el bloqueo y dónde está.
              ? 'Faltan datos comerciales: ingresa el valor de venta en esta misma pantalla.'
              : 'No se pudo guardar. Por favor, reintenta.',
        );
        return;
      }

      // Donde hay datos comerciales, la prenda va en el mismo paso de Requisitos — mismo Continuar,
      // sin botón dedicado. Con el gravamen en warn el backend exige decisión vigente para preparar o
      // radicar, así que dejarla sin persistir aquí solo aplaza el bloqueo hasta el final del flujo.
      if (isRequisitosConComercialStep) {
        const okPrenda = await prendaFormRef.current?.save();
        if (okPrenda === false) {
          setSubmitError('No se pudo guardar la decisión de prenda. Por favor, reintenta.');
          return;
        }
      }

      // HU #10350 — al guardar la parte (comprador/vendedor), asegura su identidad sin esperar el clic
      // en "Validar identidad". En traspaso unificado se asegura ambas partes en el mismo Continuar.
      // ADR-0050: se aseguran las partes que el TIPO declara. Un paso de actores unificado captura
      // las dos a la vez; donde no hay parte vendedora, asegurar «vendedor» crearía una validación
      // de identidad para alguien que no interviene en el trámite.
      // ADR-0050 — la parte la resuelve el ROL del paso, no su clave: el paso de la familia OTROS se
      // llama `propietario` y su titular se persiste como comprador, así que comparar contra la
      // clave literal dejaba a ese trámite sin asegurar la identidad de nadie.
      // En una pantalla unificada se aseguran TODAS sus partes en el mismo Continuar (el gestor las
      // llenó juntas); en una pantalla de una sola parte, solo esa.
      const rolesDelPasoActivo: ActorRol[] = !isActorStep || !activeStep
        ? []
        : esPasoDeActoresUnificado(steps, activeIndex)
          ? rolesActoresPantalla
          : [resolveActorRole(activeStep)];
      // ADR-0051 — y de esas partes, solo las que el TIPO declara como firmantes (`biometricActors`).
      //
      // Descartar el rol `locatario` no bastaba, y esa era la trampa: en `TRASPASO_UNILATERAL` el
      // locatario NO se persiste con ese rol —no existe un rol propio para una única parte entrante—
      // sino como `comprador`. El filtro por nombre de rol lo dejaba pasar, así que al Continuar se
      // le aseguraba la identidad y le salía el correo de validación de Kyverum: exactamente la
      // persona que en este trámite no firma (art. 5.3.2.2).
      //
      // El criterio correcto no es cómo se llama el rol sino a quién declara el tipo que valida, que
      // es lo mismo que decide qué tarjetas pinta el paso de Identidad. Un solo origen para las dos.
      const partesIdentidad: BiometricParte[] = rolesDelPasoActivo
        .filter((r): r is BiometricParte => r !== 'locatario')
        .filter((r) => caps.partesBiometricas.includes(r));
      if (partesIdentidad.length > 0 && instanceId) {
        for (const parteIdentidad of partesIdentidad) {
          // Qué se estaba haciendo cuando falló. El catch de abajo cubre CUATRO llamadas y hasta
          // ahora las aplastaba todas en un mismo mensaje sin código de estado: con el toast delante
          // era imposible saber si el correo de Kyverum no salió porque el actor no tiene email
          // (400), porque esa persona ya tiene un envío en vuelo (409, que es una decisión
          // deliberada y no un fallo) o porque el proveedor rechazó (502/503).
          let etapa: 'asegurar' | 'proveedor' | 'iniciar' | 'simular' = 'asegurar';
          try {
            const ensured = await tramitesClient.ensureIdentity(instanceId, parteIdentidad);
            // HU #10646 — actor jurídico (NIT) cubierto por la firma del baúl: NO se lanza biométrica.
            // El backend ya deja el paso de identidad completo y la parte aprobada; aquí solo registramos
            // la cobertura por baúl para que BiometricStep muestre el estado "cubierto por el baúl".
            if (ensured.outcome === 'firma_baul') {
              setVaultCoveredPartes((prev) =>
                prev.includes(parteIdentidad) ? prev : [...prev, parteIdentidad],
              );
            } else {
              // Si la parte deja de estar cubierta (p.ej. se reemplazó el NIT por una persona natural),
              // se limpia la marca para no arrastrar el estado del baúl de un guardado anterior.
              setVaultCoveredPartes((prev) => prev.filter((p) => p !== parteIdentidad));
              // Bug #15279 — venció: nada se envía solo, pero el gestor tiene que saberlo.
              if (ensured.outcome === 'identidad_vencida') {
                show(
                  `La identidad del ${parteIdentidad} venció y no se envió ninguna validación. Envíala desde el paso de Identidad.`,
                  'error',
                );
              }
              if (ensured.outcome === 'requiere_validacion') {
                etapa = 'proveedor';
                const { provider } = await tramitesClient.getBiometricState(instanceId);
                if (provider === 'kyverum') {
                  etapa = 'iniciar';
                  await tramitesClient.iniciarBiometric(instanceId, { parte: parteIdentidad });
                } else {
                  etapa = 'simular';
                  await tramitesClient.simulateBiometric(instanceId, { parte: parteIdentidad });
                }
              }
            }
          } catch (ensureErr) {
            // No se traga en silencio (HU #10350): asegurar/iniciar la identidad falló. No bloquea el
            // avance —el gestor puede iniciarla manualmente en el paso de Identidad— pero SÍ se avisa para
            // que no continúe creyendo que la identidad quedó encaminada, y se deja traza para observabilidad.
            const status = (ensureErr as { status?: number } | null)?.status;
            console.warn('[tramite-wizard] identidad automática falló', {
              instanceId,
              parte: parteIdentidad,
              etapa,
              status,
              error: ensureErr,
            });
            const { message, tone } = identidadAutomaticaCopy(etapa, status);
            show(
              tone === 'error'
                ? `${message} Continúa y, si es necesario, iníciala en el paso de Identidad.`
                : message,
              tone,
            );
          }
        }
      }

      const fresh = await refresh();
      const freshSteps = fresh?.steps ?? steps;
      const currentComplete = freshSteps[activeIndex]?.status === 'complete';
      // Actores unificados: también avanzar si TODA la tanda quedó complete aunque el índice activo
      // sea el de la primera parte (las demás se completan server-side en el mismo save).
      const actoresBothComplete =
        esPasoDeActoresUnificado(freshSteps, activeIndex) &&
        freshSteps
          .filter((_, i) => esPasoDeActoresUnificado(freshSteps, i))
          .every((s) => s.status === 'complete');
      if (currentComplete || actoresBothComplete) {
        // Reportes2 HU-A — guardado + avance con éxito = wizard_step_complete.
        telemetry.trackStepComplete();
        const nextIndex = nextIndexAfterUnifiedActores(freshSteps, activeIndex);
        // AC1 (HU #10883) — mismo autosave de `goToStep`, pero este avance mueve `activeIndex`
        // directamente (no pasa por `goToStep`) porque primero guarda el formulario embebido.
        if (nextIndex > activeIndex && freshSteps[nextIndex]) persistCurrentStep(freshSteps[nextIndex].key);
        setActiveIndex(nextIndex);
      }
      setHasUnsavedChanges(false);
      if (inSubsanacion) {
        setSubsanacionSavedEdits(true);
        show('Cambios guardados. Ya puedes re-radicar cuando termines.', 'success');
      } else {
        show('Cambios guardados en el borrador.', 'success');
      }
    } catch (err) {
      setSubmitError(
        err instanceof Error ? err.message : 'No se pudo guardar. Por favor, reintenta.',
      );
    } finally {
      endContinuing();
    }
  };

  return (
   <WizardReadOnlyProvider readOnly={editLocked}>
    <div
      id="tramite-wizard-root"
      ref={wizardRootRef}
      tabIndex={-1}
      // UI Kit 2026 (`.asistente` de una columna): los pasos van en horizontal arriba del formulario a
      // cualquier ancho; ya no hay columna lateral de 280px. Solo CSS: el orden del DOM —y con él el
      // del lector de pantalla y el del Tab— no cambia.
      className="flex w-full flex-col gap-3 pb-2 focus:outline-none"
    >
      {/* Radicar es la espera más larga del flujo y la que más ansiedad genera: mientras dura, el
          velo impide el doble envío y el mensaje nombra al organismo de tránsito, para que la
          demora se lea como lo que es —un tercero respondiendo— y no como un cuelgue. */}
      {submitting && <CarLoaderModal mode="radicacion" />}
      {/* HU #14482 — encabezado de la propuesta (page-header de #traspaso) con el tipo de trámite: el
          mismo título y la misma frase que antes iban en sr-only. Ocupa las dos columnas de la
          rejilla, encima de los pasos; va antes del centinela, así la cabecera de pasos se compacta
          cuando el encabezado ya salió de vista. Sin datos del vehículo hasta que haya consulta. */}
      <div>
        <ModuleTitle
          title={displayTitle}
          subtitle={displaySubtitle}
          ilustracion={ilustracionDelAsistente({
            pideVendedor: caps.pideVendedor,
            entraPorVin: caps.entraPorVin,
            tipoCodigo,
            familia,
          })}
        />
      </div>
      {/* Centinela del colapso: mientras se ve, la cabecera va completa; al salir de cuadro el
          asistente ya está en marcha y el título deja sitio a los pasos. Va FUERA del bloque
          sticky —si estuviera dentro nunca saldría de vista— y mide un píxel: no ocupa hueco. */}
      <div ref={centinelaCabeceraRef} aria-hidden="true" className="h-px" />
      {/* Título + seguimiento fijos al scroll de main; fondo sólido app-bg (no transparente). */}
      {/* Al condensar también se aprieta el propio contenedor: la separación entre tarjeta, pasos y
          franja de identidad estaba calculada para la cabecera completa. */}
      <div
        className={`sticky top-0 z-30 -mx-1 bg-flit-bg px-1 pt-1 transition-[padding] duration-200 motion-reduce:transition-none ${
          cabeceraCompacta ? 'space-y-1.5 pb-1.5' : 'space-y-3 pb-3'
        }`}
      >
        <div className="flex items-start justify-between gap-3">
          <div className="min-w-0 flex-1">
            {steps.length === 0 ? (
              <p className="text-xs opacity-60">
                {wizardLoading ? 'Cargando pasos…' : 'Sin pasos disponibles.'}
              </p>
            ) : (
              <WizardStepTracker
                steps={steps}
                activeIndex={activeIndex}
                onGoToStep={goToStep}
                viewOnly={navViewOnly}
                coalesceActores={rolesActoresPantalla.length > 1}
                compacto={cabeceraCompacta}
              />
            )}
          </div>
          {/* Enlace de salida. En subsanación NO es una salida cualquiera: cancela la subsanación
              (apaga el flag) y devuelve el trámite a rechazado no editable. El rótulo lo dice —
              «Cancelar» a secas escondería que el trámite deja de poder editarse— y el color pasa al
              naranja de alerta, porque aquí sí hay consecuencia sobre el trámite. */}
          <button
            type="button"
            onClick={() => {
              if (puedeCancelarSubsanacion) {
                void cancelarSubsanacion();
                return;
              }
              if (!fullReadOnly) telemetry.trackAbandon();
              onExit();
            }}
            disabled={cancelandoSubsanacion}
            className="mt-1 shrink-0 rounded-md text-xs font-medium hover:opacity-100 disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-flit-brand"
            style={{ color: puedeCancelarSubsanacion ? 'var(--destructive)' : 'var(--muted-foreground)' }}
            aria-label={
              puedeCancelarSubsanacion
                ? 'Cancelar la subsanación y volver al listado'
                : editLocked
                  ? 'Volver al listado'
                  : 'Cancelar y volver al selector'
            }
            title={
              puedeCancelarSubsanacion
                ? 'Sales de la subsanación sin re-radicar: el trámite vuelve a quedar rechazado y no editable'
                : undefined
            }
          >
            {puedeCancelarSubsanacion
              ? cancelandoSubsanacion
                ? 'Cancelando…'
                : '← Cancelar subsanación'
              : editLocked
                ? '← Volver al listado'
                : '← Cancelar'}
          </button>
        </div>

        {/* Franja de identidad del expediente (prototipo Lovable MatriculaInicial / Traspaso):
            pastilla azul sólido `var(--color-flit-brand)`, rótulos white/80, valores blancos, chip de estado
            glass (border-white/30 + bg-white/15). Autoridad visual: prototipo + captura de
            referencia del PO — no sustituir por tinte claro. */}
        {(refLabel || identificador) && (
          <div
            // UI Kit 2026 (`.pildora-tramite`): píldora centrada de 22 px de radio (9 px en celular) en el azul de
            // botones —lleva texto, así que #1D53FF y no #557EFF— con texto blanco, igual en claro y en oscuro.
            className="mx-auto mt-2 flex w-fit max-w-[calc(100%-32px)] flex-wrap items-center justify-center gap-x-6 gap-y-1.5 rounded-[22px] px-5 py-2 text-white max-sm:rounded-[9px]"
            style={{ background: 'var(--kit-azul-relleno)' }}
            data-testid="tramite-identity-strip"
          >
            {refLabel && (
              <p className="text-[12px]">
                <span className="font-medium uppercase text-white/80">ID trámite: </span>
                <span className="font-semibold">{refLabel}</span>
              </p>
            )}
            <p className="text-[12px]">
              <span className="font-medium uppercase text-white/80">Tipo: </span>
              <span className="font-semibold">{modalidadLabel}</span>
            </p>
            {preasignacionStrip && (
              <p className="text-[12px]" data-testid="tramite-preasignacion">
                <span className="font-medium uppercase text-white/80">Preasignación: </span>
                <span className="font-semibold">{preasignacionStrip}</span>
              </p>
            )}
            {/* Placa y preasignación: sin placa solo la preasignación, con placa y sin dígito solo la
                placa, y con las dos (placa y dígito) ambas. */}
            {mostrarPlaca && (
              <p className="text-[12px]" data-testid="tramite-placa">
                <span className="font-medium uppercase text-white/80">Placa: </span>
                <span className="font-semibold">{placaStrip ?? '—'}</span>
              </p>
            )}
            <p className="min-w-0 max-w-full break-words text-[12px]" data-testid="tramite-organismo">
              <span className="font-medium uppercase text-white/80">Organismo de tránsito: </span>
              <span className="font-semibold">{organismoNombre ?? 'Sin definir'}</span>
            </p>
            <p className="min-w-0 max-w-full break-all text-[12px]" data-testid="tramite-vin">
              <span className="font-medium uppercase text-white/80">VIN: </span>
              <span className="font-semibold">{vinStrip ?? '—'}</span>
            </p>
            <p className="text-[12px]" data-testid="tramite-fecha">
              <span className="font-medium uppercase text-white/80">Fecha: </span>
              <span className="font-semibold">{fechaStrip}</span>
            </p>
            {estadoTramite && (
              <span className="rounded-full border border-white/70 px-3 py-0.5 text-[11px] font-bold">
                {estadoTramite === 'borrador' ? 'En borrador' : estadoLabel(estadoTramite)}
              </span>
            )}
            {/* HU #12575 (Feature #12565, AC1) — badge SECUNDARIO de sub-estado de revocatoria:
                ORTOGONAL al chip de arriba, que sigue diciendo "Aprobado" (ADR-0022). Mismo patrón
                visual de la franja (glass, border-white/30) que el chip principal, con un tinte ámbar
                para leerse como secundario/distinto — nunca un sistema de color nuevo. */}
            {activeRevocationRequest && (
              <span
                role="status"
                {...etiquetaKit('warning')}
                aria-label={`Sub-estado de revocatoria: ${
                  revocationRequestLabel(activeRevocationRequest.status) ?? 'en curso'
                }`}
              >
                <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
                {revocationRequestLabel(activeRevocationRequest.status) ?? 'Revocatoria en curso'}
              </span>
            )}
          </div>
        )}
      </div>

      {fullReadOnly && (
        <div>
          <ReadOnlyStateNotice
            estado={estadoTramite}
            action={
              puedeActivarSubsanacion ? (
                <>
                  <button
                    type="button"
                    onClick={() => void activarSubsanacion()}
                    disabled={activandoSubsanacion}
                    className="inline-flex items-center gap-1.5 rounded-xl px-5 py-2 text-xs font-semibold text-white transition hover:opacity-90 disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-flit-brand"
                    style={{ background: WIZARD_CTA_GRADIENT }}
                    title="Reabre el trámite para corregir lo que observó el organismo de tránsito y volver a radicarlo"
                  >
                    {activandoSubsanacion ? (
                      <>
                        <Icono nombre="girador" className="h-3.5 w-3.5 animate-spin" />
                        Activando subsanación…
                      </>
                    ) : (
                      <>
                        <Icono nombre="lapiz" className="h-3.5 w-3.5" />
                        Subsanar trámite
                      </>
                    )}
                  </button>
                  {subsanarError ? (
                    <p role="alert" className="mt-2 text-xs" style={{ color: 'var(--destructive)' }}>
                      {subsanarError}
                    </p>
                  ) : null}
                </>
              ) : undefined
              // HU #12573/#12574 (Feature #12565) — el botón "Solicitar revocatoria" que vivía aquí
              // se movió a `TramiteDetalleModal` (2026-09-16): `abreAsistente` en `TramitesTable`
              // nunca es `true` para `aprobado`, así que este punto del wizard era inalcanzable por
              // navegación normal (solo por URL directa con el GUID de la instancia). Ver
              // `TramiteDetalleModal.tsx` (aviso "Trámite aprobado — solo visualización").
            }
          />
        </div>
      )}

      {draftFinalized && (
        <div
          className="flex items-start gap-2 rounded-xl border p-3 text-xs"
          style={{ borderColor: 'var(--badge-warning-border)', background: 'var(--badge-warning-bg)', color: 'var(--color-flit-primary)' }}
          role="status"
          aria-live="polite"
        >
          <Icono nombre="escudo" className="mt-0.5 h-4 w-4 shrink-0" style={{ color: 'var(--badge-warning-fg)' }} />
          <span>
            <span className="font-semibold" style={{ color: 'var(--badge-warning-fg)' }}>
              Borrador finalizado — esperando validación del cliente.
            </span>{' '}
            Los datos quedaron en solo lectura. Puedes iniciar o compartir la validación de identidad;
            al aprobarse podrás radicar a tránsito. La firma de compraventa es informativa y no
            bloquea la radicación (HU #10661).
          </span>
        </div>
      )}

      {/* HU #10874 (AC1) — panel de subsanación: motivo + checklist de ítems a subsanar. El trámite
          sigue editable (campos/documentos) mientras se muestra. Las DOS salidas están fuera:
          "Re-radicar" (AC2) en el pie y "Cancelar subsanación" en el enlace de la cabecera. */}
      {inSubsanacion && (
        <div>
        <SubsanacionPanel
          statusHistory={statusHistory}
          loading={instanceDetailLoading}
          error={instanceDetailError}
          hasUnsavedChanges={hasUnsavedChanges}
          canReradicar={subsanacionSavedEdits && !hasUnsavedChanges}
          onChecklistResueltoChange={setChecklistResuelto}
        />
        </div>
      )}

      {forzarOuter && (
        <ForzarMatriculaModal
          block={forzarOuter.block}
          busy={forzarOuterBusy}
          error={forzarOuterError}
          onForzar={() => void handleForzarOuter()}
          onTraspaso={() => void handleIrATraspasoOuter()}
          onCancel={() => {
            setForzarOuter(null);
            setSubmitError(vehicleStateBlockMessage(forzarOuter.block.vehicleStatus));
          }}
        />
      )}

      {(wizardError || submitError || state.error) && (
        <InlineAlert tone="error">
          <p>{wizardError ?? submitError ?? state.error}</p>
          {/* Salida de emergencia del paso bloqueado: vive DENTRO del mismo aviso que explica el
              bloqueo (sin superficie visual nueva) y nombra el destino en el propio texto del
              botón, que es también su nombre accesible (WCAG 2.5.3). */}
          {!wizardError && descarteDisponible && (
            <button
              type="button"
              onClick={descartarCambiosYSalir}
              className="mt-2 h-9 rounded-xl border px-4 text-[12px] font-semibold transition hover:opacity-80 focus:outline-none focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-destructive"
              style={{ borderColor: 'var(--badge-danger-border)', color: 'var(--badge-danger-fg)' }}
              title="Sales del paso sin guardar: lo capturado en este formulario se pierde"
            >
              Descartar lo capturado e ir a «{descarteDisponible.label}»
            </button>
          )}
        </InlineAlert>
      )}

      {/* Cuerpo del paso: sin tarjeta blanca envolvente; el fondo es el app-bg del layout. */}
      <section id="tramite-wizard-scroll">
        <div className="py-1">
          {!activeStep ? (
            wizardLoading ? (
              // Cuerpo del asistente vacío mientras cargan los pasos: mismo velo que las consultas
              // al RUNT, porque es la espera más larga y más visible del módulo y una línea de 12px
              // era casi indistinguible de una pantalla en blanco. El velo va SOLO aquí y no también
              // en el stepper de arriba —los dos los gobierna `wizardLoading`— porque dos velos
              // superpuestos oscurecerían el fondo dos veces.
              <CarLoaderModal label="Cargando el asistente…" />
            ) : (
              <p className="text-xs opacity-60">Este flujo no tiene pasos.</p>
            )
          ) : (
            <div className="space-y-6">
              {/* El título del paso deja de VERSE: en la propuesta el nombre vive en el asistente
                  de arriba y cada tarjeta trae su propio encabezado, así que repetirlo dejaba dos
                  rótulos seguidos diciendo lo mismo. Se conserva como encabezado accesible para no
                  dejar el cuerpo del paso sin nombre en el árbol de encabezados. */}
              <h2 className="sr-only">
                {esPasoDeActoresUnificado(steps, activeIndex)
                  ? stepLabelCopy('actores', 'Actores')
                  : stepLabelCopy(activeStep.key, activeStep.label)}
              </h2>
              <StepBody
                step={activeStep}
                familia={familiaDelTipo(familia)}
                caps={caps}
                tipoNombre={displayTitle}
                tipoCodigo={tipoCodigo}
                instanceId={instanceId}
                instanceStatus={estadoTramite}
                improntaGeneracionHabilitada={improntaGeneracionHabilitada}
                preflight={preflight}
                preflightLoading={preflightLoading}
                onRunPreflight={runPreflight}
                onRefresh={() => void refresh()}
                stepFormRef={stepFormRef}
                prendaFormRef={prendaFormRef}
                onActorsConsultationGateChange={onActorsConsultationGate}
                onEscrituraRepresentanteGateChange={setEscrituraRlGateOk}
                onCamaraComercioGateChange={setCamaraComercioGateOk}
                onCamposRequeridosGateChange={setActoresCamposGateOk}
                rotulosActores={rotulosDeActores(steps)}
                onIrAActores={irAPasoActor}
                resolverEdicionResumen={resolverEdicionResumen}
                identityOperable={draftFinalized}
                identityApproved={identityApproved}
                firmaExenta={firmaExenta}
                vaultCoveredPartes={vaultCoveredPartes}
                rnmcEnabled={wizard?.rnmcEnabled ?? false}
                esMigrado={wizard?.esMigrado ?? false}
                prendaDocumentRequired={wizard?.prendaDocumentRequired ?? true}
                prendaOmitAllowed={wizard?.prendaOmitAllowed}
                runtReportaGravamen={wizard?.runtReportaGravamen}
                onPrendaDocumentGateChange={setPrendaDocGateOk}
                deferredFamily={deferredCreation ? entryFamily : undefined}
                onSimultaneosGateChange={setSimultaneosGateOk}
                seedVin={seedVin}
                seedPlaca={seedPlaca}
                onPreviewDone={handlePreviewDone}
                onPendingFieldValues={collectPendingFieldValues}
                prioritario={pendingPrioritario}
                onPrioritarioChange={setPendingPrioritario}
                onTipoServicioGateChange={setTipoServicioGateOk}
                onDigitoPlacaGateChange={setDigitoPlacaGateOk}
                onSecretariaListaGateChange={setSecretariaListaGateOk}
                paqueteDocsStatus={paqueteDocsStatus}
                onPaqueteStatusChange={setPaqueteDocsStatus}
                onMarkDirty={() => setHasUnsavedChanges(true)}
              />
            </div>
          )}

          {/*
            Motivo del "Continuar y guardar" apagado en el paso de actores. Va en el CUERPO, justo
            encima del pie y en el mismo sitio donde el asistente ya explica los bloqueos de envío:
            metido en la fila de botones quedaba apretado contra la acción, como un pie de foto.
            Es la alternativa a pintar el formulario de rojo antes de tiempo.
          */}
          {isActorStep && !actoresCamposGateOk && !fullReadOnly && (
            <InlineAlert tone="info" className="mt-6">
              <p>
                Completa los campos obligatorios (marcados con{' '}
                <span style={{ color: 'var(--color-flit-alert)' }} aria-hidden="true">
                  *
                </span>
                <span className="sr-only">asterisco</span>) para continuar.
              </p>
            </InlineAlert>
          )}

          {/*
            Consulta de identidad pendiente (RUNT/RUES) de alguna parte: pasa al reabrir un borrador en
            otra pestaña, porque la consulta vive en la sesión del navegador y solo el propietario se
            vuelve a consultar solo. Sin este aviso el botón quedaba apagado con todo lleno.
          */}
          {isActorStep &&
            actoresCamposGateOk &&
            !actorsConsultationReady &&
            consultaPendientes.length > 0 &&
            !fullReadOnly && (
              <InlineAlert tone="info" className="mt-6">
                <p>
                  Falta consultar o confirmar los datos de {consultaPendientes.join(' y ')} para continuar.
                </p>
              </InlineAlert>
            )}

          {/* HU #13146 — frase de solo lectura de quién firmará el contrato de mandato, o la alerta
              de falta de mandatario (error en block, aviso en warn). */}
          {isDecisionStep && (
            <MandatarioFirmaIndicator
              data={mandatarioPrevisto}
              loading={mandatarioCargando}
              className="mt-6"
            />
          )}

          {/* Bloqueos de envío traducidos (en el paso de decisión). */}
          {isDecisionStep && blockers.length > 0 && (
            <InlineAlert
              tone="error"
              title="Requisitos pendientes antes del envío"
              className="mt-6"
            >
              <ul className="space-y-0.5" aria-label="Bloqueos de envío">
                {blockers.map((b) => (
                  <li key={b}>• {blockerCopy(b)}</li>
                ))}
              </ul>
            </InlineAlert>
          )}

          {isDecisionStep && !fullReadOnly && !inSubsanacion && avisoFirmaExenta && (
            <InlineAlert tone="info" className="mt-6" id="aviso-firma-exenta">
              <p>{FIRMA_EXENTA_AVISO}</p>
            </InlineAlert>
          )}

          {/* Acción terminal del asistente (propuesta: MatriculaInicial.tsx:1100-1109) — vive en el
              CUERPO del paso de decisión, no en el pie. "Anterior" y "Anular trámite" quedan en el
              pie; la barra central de EstadoAcciones se retiró (estado en franja de identidad).
              Cubre las tres variantes que antes vivían en el pie con el rótulo "Radicar trámite"
              (entrega desde preparado, radicar desde borrador con identidad, y el disabled a la
              espera de identidad): las tres son la misma acción de cierre. */}
          {isDecisionStep &&
            !inSubsanacion &&
            ((fullReadOnly && canEntregar) || (!fullReadOnly && (canRadicar || draftFinalized))) && (
              <div className="mt-6 flex justify-end">
                <button
                  type="button"
                  onClick={() => setConfirmRadicar(true)}
                  disabled={
                    submitting ||
                    mandatarioBloquea ||
                    (!fullReadOnly && !canRadicar && draftFinalized)
                  }
                  aria-describedby={mandatarioBloquea ? MANDATARIO_ALERTA_ID : undefined}
                  // HU #14482 — la propuesta no tiene verde: las acciones terminales también son `.btn`.
                  className={buttonClass({ variant: 'primary', className: 'gap-1 disabled:[background:var(--di-surface-sunken)] disabled:text-[color:var(--di-text-tertiary)] disabled:shadow-none disabled:opacity-100' })}
                  title={
                    mandatarioBloquea
                      ? 'Sin mandatario válido no se puede radicar: pide que lo configuren'
                      : fullReadOnly
                      ? 'Entrega el trámite al organismo de tránsito'
                      : canRadicar
                        ? 'Prepara y radica el trámite en un solo paso'
                        : 'Disponible cuando el cliente valide su identidad'
                  }
                >
                  {submitting ? 'Radicando…' : 'Finalizar y enviar trámite'}
                </button>
              </div>
            )}
        </div>

          <div className="flex shrink-0 flex-col-reverse gap-3 border-t px-2 pb-3 pt-4 max-sm:[&_button]:min-h-[1.5rem] max-sm:[&>button]:w-full sm:grid sm:grid-cols-[auto_minmax(0,1fr)_auto] sm:items-center sm:px-5">
            <button
              onClick={() => goToStep(Math.max(0, activeIndex - 1))}
              disabled={activeIndex === 0}
              // Misma altura que las acciones de la derecha: en la propuesta el pie es una sola
              // línea de botones, y un "Anterior" más bajo la partía en dos.
              // HU #14482 (propuesta): `.btn.secondary`.
              className={buttonClass({ variant: 'secondary', className: 'gap-1 disabled:opacity-30' })}
            >
              <Icono nombre="izquierda" className="h-3 w-3" /> Anterior
            </button>

            {/* PDF / prototipo: sin barra central «Estado del trámite» + Anular duplicado.
                El estado vive en la franja de identidad; Anular queda solo junto a Continuar. */}
            <div className="hidden min-w-0 sm:block" aria-hidden="true" />

            {/* `gap-3` como el pie de la propuesta: sin él los botones quedaban pegados y se leían
                como una sola pieza, con "Anular trámite" y el avance sin aire entre medias. */}
            <div className="flex flex-col gap-3 max-sm:[&>button]:w-full sm:flex-row sm:flex-wrap sm:items-center sm:justify-end">
            {/* Acción derecha del footer:
                · Preparado o borrador con identidad OK / en borrador finalizado: la acción terminal
                  ("Finalizar y enviar trámite") ya NO vive aquí — se movió al cuerpo del paso de
                  decisión (justo debajo del InlineAlert de requisitos pendientes), igual que en la
                  propuesta. Aquí no queda nada para esos casos.
                · Solo visualización (otros estados no editables): sin acciones, solo se recorre.
                · Paso de decisión en borrador sin identidad: "Finalizar" (finalize-draft) — esta SÍ
                  se queda en el pie: no es la acción de cierre, solo sella el borrador a la espera
                  de la validación de identidad.
                · Pasos de datos: "Guardar y continuar". */}
            {fullReadOnly ? null : isDecisionStep ? (
              // HU #10874 — en subsanación NO Preparar/Finalizar. El par del pie es "Guardar y
              // continuar" (persiste el paso) + "Re-radicar" (cierre), en el mismo orden que
              // "Anular trámite" + el avance de los pasos de datos: primero el paso, luego el cierre.
              inSubsanacion ? (
                <>
                  <button
                    type="button"
                    onClick={() => {
                      void (async () => {
                        beginContinuing();
                        try {
                          if (stepFormRef.current?.save) {
                            const ok = await stepFormRef.current.save();
                            if (!ok) {
                              setSubmitError('No se pudo guardar. Por favor, reintenta.');
                              return;
                            }
                            await refresh();
                          }
                          setHasUnsavedChanges(false);
                          setSubsanacionSavedEdits(true);
                          show(
                            'Cambios guardados. Ya puedes re-radicar cuando termines.',
                            'success',
                          );
                        } finally {
                          endContinuing();
                        }
                      })();
                    }}
                    disabled={continuing || reradicando}
                    className={buttonClass({ variant: 'primary', className: 'gap-1 disabled:[background:var(--di-surface-sunken)] disabled:text-[color:var(--di-text-tertiary)] disabled:shadow-none disabled:opacity-100' })}
                    title="Guarda los cambios de este paso y habilita Re-radicar"
                  >
                    {continuing ? 'Guardando…' : 'Guardar y continuar'}
                  </button>
                  {/* Cierre de la subsanación (rechazado→entregado). Hasta HU #14482 iba con el
                      degradado cian→verde de las acciones terminales; la propuesta no tiene verde, así
                      que es el `.btn` principal como "Finalizar y enviar trámite" y el avance. */}
                  <button
                    type="button"
                    onClick={() => void reradicar()}
                    disabled={!reradicarHabilitado}
                    // HU #14482 — `.btn` principal, sin el degradado turquesa a verde.
                    className={buttonClass({ variant: 'primary', className: 'gap-1 disabled:[background:var(--di-surface-sunken)] disabled:text-[color:var(--di-text-tertiary)] disabled:shadow-none disabled:opacity-100' })}
                    title={
                      hasUnsavedChanges
                        ? 'Hay cambios sin guardar: usa Guardar y continuar antes de re-radicar'
                        : !subsanacionSavedEdits
                          ? 'Edita y guarda al menos un cambio con Guardar y continuar para habilitar Re-radicar'
                          : !checklistResuelto
                            ? 'Marca todos los ítems del checklist como corregidos para re-radicar'
                            : 'Re-radica el trámite al organismo de tránsito'
                    }
                  >
                    <Icono nombre="reintento" className="h-3 w-3" />
                    {reradicando ? 'Re-radicando…' : 'Re-radicar'}
                  </button>
                </>
              ) : canRadicar || draftFinalized ? null : (
                <button
                  onClick={() => void handleFinalizeDraft()}
                  disabled={!canSubmit || submitting}
                  className={buttonClass({ variant: 'primary', className: 'gap-1 disabled:[background:var(--di-surface-sunken)] disabled:text-[color:var(--di-text-tertiary)] disabled:shadow-none disabled:opacity-100' })}
                >
                  {submitting ? 'Finalizando…' : 'Finalizar'}
                </button>
              )
            ) : draftFinalized ? (
              <button
                onClick={() => goToStep(activeIndex + 1)}
                disabled={!canNavigateToStep(steps, activeIndex + 1, navViewOnly)}
                className={buttonClass({ variant: 'primary', className: 'gap-1 disabled:[background:var(--di-surface-sunken)] disabled:text-[color:var(--di-text-tertiary)] disabled:shadow-none disabled:opacity-100' })}
              >
                Continuar
                <Icono nombre="derecha" className="h-3 w-3" />
              </button>
            ) : (
              <>
                {/* Regreso directo al Resumen tras pulsar «Editar» en una de sus tarjetas: sin él, el
                    único avance del pie lleva al paso SIGUIENTE, no de vuelta a donde se estaba
                    revisando. Guarda lo pendiente igual que la barra de pasos. */}
                {puedeVolverAResumen && (
                  <button
                    type="button"
                    onClick={() => goToStep(resumenIndex)}
                    disabled={continuing}
                    className={`${WIZARD_BTN} flex items-center gap-1 border focus-visible:ring-flit-brand disabled:opacity-40`}
                    style={{ borderColor: 'var(--color-flit-brand)', color: 'var(--color-flit-brand)' }}
                  >
                    <Icono nombre="reintento" className="h-3 w-3" />
                    Volver al resumen
                  </button>
                )}
                {/* Anular trámite (propuesta): acción destructiva en naranja de alerta, junto al
                    avance y no escondida en la cabecera, con confirmación porque se pierde lo no
                    guardado. Solo mientras el trámite se está capturando: ya radicado no hay nada
                    que anular desde aquí. */}
                {!fullReadOnly && (
                  <button
                    type="button"
                    onClick={() => setConfirmCancel(true)}
                    style={{ background: 'var(--di-surface-elevated)' }}
                    // HU #14482 — patrón de peligro de la propuesta (como BOTON_PELIGRO_CLS de
                    // comparendos): secundario con aro de alerta y texto de error, sin naranja sólido.
                    className={buttonClass({
                      variant: 'secondary',
                      className:
                        'border-[color:var(--di-alerta-punto)] text-[color:var(--di-danger)] hover:bg-[color:var(--di-danger-soft)]',
                    })}
                  >
                    Anular trámite
                  </button>
                )}
                <button
                  onClick={() => void handleContinue()}
                  disabled={continueDisabled}
                  // Deshabilitado en gris pleno, no el degradado atenuado: media opacidad sobre un
                  // degradado deja un azul lavado que sigue leyéndose como acción disponible.
                  className={buttonClass({ variant: 'primary', className: 'gap-1 disabled:[background:var(--di-surface-sunken)] disabled:text-[color:var(--di-text-tertiary)] disabled:shadow-none disabled:opacity-100' })}
                >
                  {continuing ? 'Guardando…' : 'Continuar y guardar'}
                </button>
              </>
            )}
            </div>
          </div>
        </section>

      {confirmCancel && (
        <WizardModal
          title="Anular trámite"
          onClose={() => {
            setConfirmCancel(false);
            setErrorAnulacion(null);
          }}
        >
          {instanceId ? (
            <>
              <p className="text-xs leading-relaxed opacity-80">
                El trámite quedará <strong>anulado</strong>. Es un estado final: no se puede
                reabrir ni editar después.
              </p>
              <label
                htmlFor="wizard-motivo-anulacion"
                className="mt-4 block text-xs font-semibold"
              >
                Motivo de la anulación
              </label>
              <textarea
                id="wizard-motivo-anulacion"
                value={motivoAnulacion}
                onChange={(e) => {
                  setMotivoAnulacion(e.target.value);
                  if (errorAnulacion) setErrorAnulacion(null);
                }}
                rows={3}
                disabled={anulando}
                aria-describedby={errorAnulacion ? 'wizard-motivo-anulacion-err' : undefined}
                placeholder="Por qué se anula este trámite"
                className="mt-1.5 w-full rounded-xl border border-border bg-card px-3 py-2 text-xs outline-none transition focus:border-flit-brand focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
              />
              <p className="mt-1 text-[11px] opacity-60">
                Queda en la trazabilidad del trámite.
              </p>
            </>
          ) : (
            // Creación diferida (CF-02): en el paso 1 el trámite aún no existe en el servidor, así
            // que aquí no hay nada que anular — solo se descarta lo capturado en pantalla.
            <p className="text-xs leading-relaxed opacity-80">
              Todavía no se ha creado el trámite. Al salir se descarta lo capturado y no queda nada
              registrado.
            </p>
          )}

          {errorAnulacion && (
            <p
              id="wizard-motivo-anulacion-err"
              role="alert"
              className="mt-3 text-xs font-medium"
              style={{ color: 'var(--destructive)' }}
            >
              {errorAnulacion}
            </p>
          )}

          <div className="mt-6 flex justify-end gap-2">
            <button
              type="button"
              onClick={() => {
                setConfirmCancel(false);
                setErrorAnulacion(null);
              }}
              disabled={anulando}
              className="rounded-xl border px-4 py-2 text-xs font-medium focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
            >
              Continuar editando
            </button>
            <button
              type="button"
              onClick={() => void handleAnular()}
              disabled={anulando}
              className="rounded-xl px-5 py-2 text-xs font-semibold text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-alert focus-visible:ring-offset-2 disabled:opacity-50"
              style={{ background: 'var(--color-flit-alert)' }}
            >
              {anulando ? 'Anulando…' : instanceId ? 'Sí, anular' : 'Sí, salir'}
            </button>
          </div>
        </WizardModal>
      )}

      {/* Confirmación de la acción terminal (propuesta: MatriculaInicial.tsx:1111-1121). Pulsar
          "Finalizar y enviar trámite" ya NO radica al primer clic: abre este modal, con la
          modalidad y el organismo reales del trámite (nunca literales de maqueta), y solo
          "Sí, radicar trámite" dispara handleRadicarTramite. */}
      {confirmRadicar && (
        <WizardModal title="Confirmar radicación" onClose={() => setConfirmRadicar(false)}>
          <p className="text-xs leading-relaxed opacity-80">
            ¿Estás seguro de finalizar y radicar este trámite de {modalidadLabel} ante la{' '}
            {organismoNombre ?? 'entidad de tránsito seleccionada'}?
          </p>
          <div className="mt-6 flex justify-end gap-2">
            <button
              type="button"
              onClick={() => setConfirmRadicar(false)}
              className="rounded-xl border px-4 py-2 text-xs font-medium focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
            >
              Revisar datos
            </button>
            <button
              type="button"
              onClick={() => {
                setConfirmRadicar(false);
                void handleRadicarTramite();
              }}
              className={buttonClass({ variant: 'primary', size: 'sm' })}
            >
              Sí, radicar trámite
            </button>
          </div>
        </WizardModal>
      )}

      {/* El "Historial de estados" y los "Avisos de correo" NO van en el asistente: colgaban sueltos
          bajo el pie, en todos los pasos, y el asistente es para capturar el trámite, no para
          auditarlo. En el repo de diseño la trazabilidad vive en la vista de detalle del trámite
          (`DetalleTramiteModal`, "Historial de auditoría"), que es donde deben reaparecer.
          `EstadoTimelinePanel` y `AvisosCorreoPanel` siguen en el repo, listos para montarse ahí. */}

      {/* Acuse de radicación — patrón "trámite completado" del diseño: título de éxito, el
          identificador en grande con tracking amplio, mensaje de confirmación y CTA degradado.
          Sustituye al toast + salida inmediata: el gestor ve QUÉ quedó radicado antes de salir. */}
      <Modal
        open={!!radicado}
        onClose={() => {
          setRadicado(null);
          onExit();
        }}
        title={radicado?.estado === 'preparado' ? '¡Trámite enviado!' : '¡Trámite completado!'}
        titleClassName="text-lg font-bold text-flit-brand"
        size="sm"
      >
        <div className="text-center">
          <p className="text-xs uppercase tracking-wide opacity-55">
            {radicado?.placa ? 'Placa asociada' : 'Radicado'}
          </p>
          <p
            className="mt-1 text-3xl font-bold"
            style={{ color: 'var(--color-flit-primary)', letterSpacing: radicado?.placa ? '0.35em' : '0.12em' }}
          >
            {radicado?.placa ?? radicado?.referencia ?? '—'}
          </p>
          {/* En matrícula inicial la placa la asigna el organismo: se dice, en vez de dejar un
              hueco que parezca un dato perdido. */}
          {!radicado?.placa ? (
            <p className="mt-2 text-xs opacity-60">
              La placa la asigna el organismo de tránsito.
            </p>
          ) : null}
          {/* ADR-0059 — el acuse nombra el estado real: en Ruta Larga el trámite NO queda entregado
              sino en Preasignación, a la espera de que el organismo asigne la placa. */}
          <p className="mt-4 text-xs opacity-70">
            {radicado?.estado === 'preasignacion'
              ? 'El trámite quedó en Preasignación: el organismo de tránsito asignará la placa.'
              : radicado?.estado === 'preparado'
                ? MENSAJE_RADICACION_EN_COLA
                : 'El trámite fue validado y enviado correctamente al organismo de tránsito.'}
          </p>
          <button
            type="button"
            onClick={() => {
              setRadicado(null);
              onExit();
            }}
            className="mt-5 w-full rounded-xl py-2.5 text-xs font-semibold text-white transition focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
            style={{ background: 'var(--gradient-action)' }}
          >
            Ir al listado de trámites
          </button>
        </div>
      </Modal>
    </div>
   </WizardReadOnlyProvider>
  );
}

// HU #14642 — TI añadida: backend mapea TI→TI; Kyverum normaliza a T.
const DOC_TYPES: ActorDocumentType[] = ['CC', 'CE', 'TI', 'NIT', 'PAS', 'PPT'];

/**
 * Trámites principales del selector del paso 1, en el orden y con el copy de la propuesta.
 *
 * "Otros Trámites" viaja con `disponible: false`: la propuesta lo contempla como tercera familia
 * (modificaciones y novedades) pero el asistente todavía no la sabe recorrer —no hay modalidad ni
 * pasos para ella—. Se pinta apagada en vez de omitirla porque el gestor la busca; ofrecerla
 * seleccionable sería un camino sin salida.
 */

/**
 * Atributos de detalle del vehículo (los que NO van en el hero placa/marca/línea/
 * modelo). Origen RUNT, hidratados en field_values por la consulta del preflight.
 * Solo se pinta lo presente.
 *
 * Sin icono por atributo: la propuesta presenta estos datos como una retícula de pares
 * rótulo/valor. Trece iconos distintos en una rejilla de consulta no distinguen nada —el rótulo ya
 * nombra el dato— y sí compiten con el valor, que es lo único que el gestor viene a leer.
 */
const VEHICLE_DETAILS: { key: string; label: string }[] = [
  { key: 'vin', label: COPY.A02Vin },
  { key: 'vehicle_color', label: 'Color' },
  { key: 'vehicle_class', label: 'Clase' },
  { key: 'vehicle_service', label: 'Servicio' },
  { key: 'vehicle_fuel', label: 'Combustible' },
  { key: 'vehicle_engine_displacement', label: 'Cilindraje' },
  { key: 'vehicle_body_type', label: 'Carrocería' },
  { key: 'vehicle_engine_number', label: COPY.A09Motor },
  { key: 'vehicle_chassis', label: COPY.A09Chasis },
  { key: 'vehicle_series', label: COPY.A09Serie },
  { key: 'vehicle_passengers', label: COPY.A10 },
  { key: 'vehicle_axles', label: 'Ejes' },
  { key: 'vehicle_height', label: 'Alto' },
  { key: 'vehicle_width', label: 'Ancho' },
  { key: 'vehicle_length', label: 'Largo' },
  { key: 'vehicle_tires', label: 'Llantas' },
  { key: 'vehicle_registration_date', label: 'Fecha matrícula' },
  { key: 'transit_office_name', label: COPY.A05 },
];

/**
 * Grid fijo de 4 columnas para el layout PDF de consulta (todos los tipos de trámite).
 * Cada sub-array es una columna; el orden sigue el prototipo Lovable (MI y Traspaso).
 */
const VEHICLE_GRID_PDF: { key: string; label: string }[][] = [
  [
    { key: 'vin', label: COPY.A02Vin },
    { key: 'vehicle_service', label: 'Servicio' },
    { key: 'vehicle_chassis', label: COPY.A09Chasis },
  ],
  [
    { key: 'vehicle_color', label: 'Color' },
    { key: 'vehicle_fuel', label: 'Combustible' },
    { key: 'vehicle_series', label: COPY.A09Serie },
  ],
  [
    { key: 'vehicle_class', label: 'Clase' },
    { key: 'vehicle_engine_displacement', label: 'Cilindraje' },
    { key: 'vehicle_passengers', label: COPY.A10 },
    { key: 'vehicle_axles', label: 'Ejes' },
  ],
  [
    { key: 'vehicle_body_type', label: 'Carrocería' },
    { key: 'vehicle_engine_number', label: COPY.A09Motor },
    { key: 'transit_office_name', label: COPY.A05 },
    { key: 'vehicle_height', label: 'Alto' },
    { key: 'vehicle_length', label: 'Largo' },
    { key: 'vehicle_width', label: 'Ancho' },
    { key: 'vehicle_tires', label: 'Llantas' },
  ],
];

/** Aplica formateo específico por campo para la grilla de vehículo. */
function formatVehicleDetailValue(key: string, value: string): string {
  if (key === 'vehicle_engine_displacement' && /^\d+$/.test(value.trim())) {
    return `${value} cc`;
  }
  if (
    (key === 'vehicle_height' || key === 'vehicle_width' || key === 'vehicle_length') &&
    /^\d+$/.test(value.trim())
  ) {
    return `${value} mm`;
  }
  if (key === 'vehicle_registration_date') return formatDateOnly(value);
  return value;
}

/**
 * Tarjeta "Datos del vehículo · RUNT".
 *
 * Con `layout="pdf"` (PDF 20 ago — **todos** los tipos de trámite): franja INFO + grid 4 cols.
 * En traspaso, si hay SOAT/TM o estado, se muestran en la franja (prototipo Lovable Traspaso).
 * Sin caja de placa azul ni layout legacy.
 */
function VehicleDataCard({
  fieldValues,
  bare = false,
  validadoEnRunt = false,
  layout = 'default',
  onEditOrganismo,
}: {
  fieldValues: FieldValue[];
  bare?: boolean;
  validadoEnRunt?: boolean;
  /** Layout del PDF de anotaciones (consulta vehículo, todos los trámites). */
  layout?: 'default' | 'pdf';
  /** Link «Editar» en Organismo (matrícula: salta al selector de radicación). */
  onEditOrganismo?: () => void;
}) {
  const byKey = (key: string) =>
    fieldValues.find((f) => f.fieldKey === key)?.valueText?.trim() ?? '';

  const plate = byKey('plate');
  const vin = byKey('vin');
  const brand = byKey('vehicle_brand');
  const line = byKey('vehicle_line');
  const year = byKey('vehicle_year');
  const estado = byKey('vehicle_state');
  const soatVencimiento = byKey('soat_vencimiento');
  const soatAseguradora = byKey('soat_aseguradora');
  const rtmVencimiento = byKey('rtm_vencimiento');

  const hasAny = [plate, vin, brand, line, year].some((v) => v !== '');
  if (!hasAny) return null;

  const title = [brand, line].filter((v) => v !== '').join(' ') || 'Vehículo';
  const estadoActivo = /activo/i.test(estado);
  const hasSoatRtm = !!(soatVencimiento || soatAseguradora || rtmVencimiento);

  // ── Layout PDF (todos los tipos) ────────────────────────────────────────────
  if (layout === 'pdf') {
    return (
      <div className="space-y-4">
        <div
          className="flex flex-wrap items-center gap-3 rounded-xl border px-4 py-3"
          style={{ background: 'var(--badge-info-bg)', borderColor: 'var(--badge-info-border)' }}
        >
          <div className="flex min-w-0 flex-1 flex-wrap items-center gap-3">
            {plate && (
              <p
                className="shrink-0 font-mono text-sm font-extrabold tracking-[0.2em]"
                style={{ color: 'var(--color-flit-primary)' }}
              >
                {plate}
              </p>
            )}
            {title !== 'Vehículo' && (
              <p className="truncate text-sm font-bold">{title}</p>
            )}
            {year && <span className="text-xs opacity-70">Modelo {year}</span>}
            {validadoEnRunt && <StatusBadge label="Validado en RUNT" tone="success" />}
            {estado && (
              <StatusBadge label={estado} tone={estadoActivo ? 'success' : 'neutral'} />
            )}
          </div>
          {/* Traspaso / datos RUNT: SOAT y TM a la derecha de la franja (prototipo). */}
          {hasSoatRtm && (
            <div className="flex shrink-0 flex-wrap items-start gap-4">
              {(soatVencimiento || soatAseguradora) && (
                <div>
                  <p className="text-xs font-bold" style={{ color: 'var(--color-flit-primary)' }}>
                    SOAT
                  </p>
                  {soatVencimiento && (
                    <p className="whitespace-nowrap text-xs opacity-70">
                      Vence: {formatDateOnly(soatVencimiento)}
                    </p>
                  )}
                  {soatAseguradora && (
                    <p className="max-w-[160px] truncate text-xs opacity-70">{soatAseguradora}</p>
                  )}
                </div>
              )}
              {rtmVencimiento && (
                <div>
                  <p className="text-xs font-bold" style={{ color: 'var(--color-flit-primary)' }}>
                    Tecno-mecánica
                  </p>
                  <p className="whitespace-nowrap text-xs opacity-70">
                    Vence: {formatDateOnly(rtmVencimiento)}
                  </p>
                </div>
              )}
            </div>
          )}
        </div>

        <div className="grid grid-cols-2 gap-x-6 gap-y-4 lg:grid-cols-4">
          {VEHICLE_GRID_PDF.map((col, ci) => (
            <div key={ci} className="space-y-4">
              {col.map(({ key, label }) => {
                const raw = byKey(key);
                if (key === 'transit_office_name') {
                  return (
                    <div key={key}>
                      <WizardPair label={label} value={raw || 'Sin seleccionar'} />
                      {onEditOrganismo && (
                        <button
                          type="button"
                          onClick={onEditOrganismo}
                          className="mt-0.5 text-xs font-semibold focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
                          style={{ color: 'var(--color-flit-brand)' }}
                        >
                          Editar
                        </button>
                      )}
                    </div>
                  );
                }
                if (!raw) return null;
                return (
                  <WizardPair
                    key={key}
                    label={label}
                    value={formatVehicleDetailValue(key, raw)}
                  />
                );
              })}
            </div>
          ))}
        </div>
      </div>
    );
  }

  // ── Layout legacy (detalle / otros contextos) ───────────────────────────────
  const details = VEHICLE_DETAILS.map((d) => ({
    ...d,
    value: formatVehicleDetailValue(d.key, byKey(d.key)),
  })).filter((d) => d.value !== '');

  return (
    <div
      className={
        bare ? '' : 'overflow-hidden rounded-2xl border bg-card'
      }
    >
      {/* Header — embebido lo pinta el acordeón, que ya dice de dónde vienen los datos. */}
      {!bare && (
        <div className="flex items-center gap-3 border-b px-4 py-3">
          <span
            className="grid h-7 w-7 shrink-0 place-items-center rounded-lg"
            style={{ background: 'color-mix(in srgb, var(--color-flit-brand) 10%, transparent)' }}
          >
            <Icono nombre="carro" className="h-4 w-4" style={{ color: 'var(--color-flit-brand)' }} />
          </span>
          <div className="min-w-0 flex-1">
            <WizardCardHeader
              title="Datos del vehículo"
              action={<StatusBadge label="RUNT" tone="info" />}
              className=""
            />
          </div>
        </div>
      )}

      {/* Hero: placa + marca/línea/modelo + estado. En bare (traspaso) el bloque SOAT/TM
          se integra a la derecha del hero para que la franja superior quede completa sin
          desplazarse, como pide el PDF (Oleada 2). Sin hasSoatRtm no se pinta nada extra. */}
      <div
        className={`flex flex-wrap items-start gap-4 ${bare ? 'pb-4' : 'px-4 py-4'}`}
      >
        {plate && (
          <div
            className="rounded-xl border-2 px-4 py-2 text-center"
            style={{ borderColor: 'var(--color-flit-brand)', background: 'color-mix(in srgb, var(--color-flit-brand) 6%, transparent)' }}
          >
            <p className="text-xs font-semibold uppercase opacity-50">Placa</p>
            <p
              className="font-mono text-lg font-extrabold tracking-widest"
              style={{ color: 'var(--color-flit-brand)' }}
            >
              {plate}
            </p>
          </div>
        )}
        <div className="min-w-0 flex-1">
          <p className="truncate text-base font-bold">{title}</p>
          <div className="mt-1 flex flex-wrap items-center gap-2">
            {year && (
              <span className="inline-flex items-center gap-1 text-xs opacity-70">
                <Icono nombre="calendario" className="h-3 w-3" /> Modelo {year}
              </span>
            )}
            {estado && (
              <StatusBadge label={estado} tone={estadoActivo ? 'success' : 'neutral'} />
            )}
            {validadoEnRunt && <StatusBadge label="Validado en RUNT" tone="success" />}
          </div>
        </div>

        {/* SOAT / TM en el hero solo en bare (traspaso): quedan a la derecha de la placa,
            en la misma franja superior, como Lovable. En !bare se pinta la sección aparte. */}
        {bare && hasSoatRtm && (
          <div className="flex shrink-0 flex-wrap gap-2">
            {(soatVencimiento || soatAseguradora) && (
              <div className="flex min-w-0 items-start gap-1.5 rounded-xl border px-2.5 py-1.5">
                <Icono nombre="escudo" className="mt-0.5 h-3.5 w-3.5 shrink-0" style={{ color: 'var(--color-flit-brand)' }} />
                <div className="min-w-0">
                  <p className="text-xs font-bold uppercase" style={{ color: 'var(--color-flit-brand)' }}>SOAT</p>
                  {soatVencimiento && (
                    <p className="text-xs font-semibold">Vence: {formatDateOnly(soatVencimiento)}</p>
                  )}
                  {soatAseguradora && (
                    <p className="truncate max-w-[120px] text-xs opacity-60">{soatAseguradora}</p>
                  )}
                </div>
              </div>
            )}
            {rtmVencimiento && (
              <div className="flex min-w-0 items-start gap-1.5 rounded-xl border px-2.5 py-1.5">
                <Wrench className="mt-0.5 h-3.5 w-3.5 shrink-0" style={{ color: 'var(--flit-success-ink)' }} />
                <div className="min-w-0">
                  <p className="text-xs font-bold uppercase" style={{ color: 'var(--flit-success-ink)' }}>TM</p>
                  <p className="text-xs font-semibold">Vence: {formatDateOnly(rtmVencimiento)}</p>
                </div>
              </div>
            )}
          </div>
        )}
      </div>

      {/* Retícula de pares rótulo/valor de la propuesta: 2 columnas en móvil, 3 en tablet, 4 en
          escritorio. Sin hairlines entre celdas — el aire separa mejor que la línea cuando lo que
          se compara son datos cortos. */}
      {details.length > 0 && (
        <div
          className={`grid grid-cols-2 gap-x-4 gap-y-3 sm:grid-cols-3 lg:grid-cols-4 ${
            bare ? 'border-t pt-4' : 'border-t px-4 py-4'
          }`}
        >
          {details.map((d) => (
            <WizardPair key={d.key} label={d.label} value={d.value} />
          ))}
        </div>
      )}

      {/* Sección SOAT / RTM — solo en !bare; en bare se pinta en el hero (oleada 2). */}
      {hasSoatRtm && !bare && (
        <div className="border-t px-4 py-3">
          <p className="mb-2 text-xs font-semibold uppercase opacity-50">
            Documentos del vehículo
          </p>
          <div className="flex flex-wrap gap-3">
            {(soatVencimiento || soatAseguradora) && (
              <div className="flex min-w-0 items-start gap-2 rounded-xl border px-3 py-2">
                <Icono nombre="escudo" className="mt-0.5 h-3.5 w-3.5 shrink-0" style={{ color: 'var(--color-flit-brand)' }} />
                <div className="min-w-0">
                  <p className="text-xs font-bold uppercase" style={{ color: 'var(--color-flit-brand)' }}>SOAT</p>
                  {soatVencimiento && (
                    <p className="text-xs font-semibold">Vence: {formatDateOnly(soatVencimiento)}</p>
                  )}
                  {soatAseguradora && (
                    <p className="truncate text-xs opacity-60">{soatAseguradora}</p>
                  )}
                </div>
              </div>
            )}
            {rtmVencimiento && (
              <div className="flex min-w-0 items-start gap-2 rounded-xl border px-3 py-2">
                <Wrench className="mt-0.5 h-3.5 w-3.5 shrink-0" style={{ color: 'var(--flit-success-ink)' }} />
                <div className="min-w-0">
                  <p className="text-xs font-bold uppercase" style={{ color: 'var(--flit-success-ink)' }}>
                    Tecno-mecánica
                  </p>
                  <p className="text-xs font-semibold">Vence: {formatDateOnly(rtmVencimiento)}</p>
                </div>
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  );
}

// AC1/AC2 (HU #10884) — copy UX por `vehicleStatus` del bloqueo 422 VEHICLE_STATE_INVALID_FOR_TYPE
// (CF-03, HU #10877): distingue "ya matriculado" (ACTIVO en RUNT | APROBADO_FLIT en FLIT, AC1) de
// "RUNT sin dato" (DESCONOCIDO, AC2). Fallback genérico ante un vehicleStatus futuro no mapeado.
const VEHICLE_STATE_BLOCK_COPY: Record<string, string> = {
  ACTIVO:
    'El vehículo ya se encuentra matriculado según el RUNT. No es posible continuar con este trámite.',
  APROBADO_FLIT:
    'Este vehículo ya cuenta con una matrícula aprobada. No es posible continuar con este trámite.',
  DESCONOCIDO:
    'No fue posible confirmar el estado del vehículo en el RUNT. No es posible continuar hasta poder verificarlo; vuelve a intentarlo en unos minutos.',
};

function vehicleStateBlockMessage(vehicleStatus: string): string {
  return (
    VEHICLE_STATE_BLOCK_COPY[vehicleStatus] ??
    'No fue posible validar el estado del vehículo. No es posible continuar con este trámite.'
  );
}

/**
 * Campo de observaciones del trámite en el paso de documentos (P6).
 * Lee/escribe `fur_observations` vía field_values — el mismo campo que usa FirmaFurStep.
 * Se guarda en el blur del textarea (best-effort, igual que FirmaFurStep.guardarCampos).
 */
function TramiteObservacionesField({
  instanceId,
  hideCardWrapper = false,
}: {
  instanceId: string | null;
  /**
   * Oleada 2 — cuando el campo vive dentro de un WizardAccordion que ya actúa como contenedor,
   * no repetir la tarjeta (borde + fondo + padding). El contenido se renderiza sin envoltorio.
   */
  hideCardWrapper?: boolean;
}) {
  const readOnly = useWizardReadOnly();
  const [observaciones, setObservaciones] = useState('');
  const [saving, setSaving] = useState(false);
  // Los field_values con los que se compone el texto automático (transformaciones declaradas, tipo
  // de servicio + vinculadora). Se guardan crudos, no ya compuestos, porque la vista previa se
  // recalcula en cada tecla junto con lo que el gestor escribe.
  const [fieldValues, setFieldValues] = useState<FieldValue[]>([]);
  // La vista previa se deriva del estado en cada render: así lo que se escribe aparece abajo al
  // instante, sin esperar al blur que persiste el campo.
  const preview = furObservationsPreview(observaciones, fieldValues);

  useEffect(() => {
    if (!instanceId) return;
    let active = true;
    void tramitesClient
      .getInstance(instanceId)
      .then((detail) => {
        if (active) {
          const val =
            detail?.fieldValues?.find((f) => f.fieldKey === 'fur_observations')?.valueText ?? '';
          setObservaciones(val);
          setFieldValues(detail?.fieldValues ?? []);
        }
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [instanceId]);

  const handleBlur = async () => {
    if (!instanceId || readOnly) return;
    setSaving(true);
    try {
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'fur_observations', valueText: observaciones.trim() || null },
      ]);
    } catch {
      // Best-effort: igual que FirmaFurStep.
    } finally {
      setSaving(false);
    }
  };

  const content = (
    <div className="space-y-2">
      {!hideCardWrapper && (
        <WizardCardHeader
          title="Observaciones del trámite"
          subtitle="Se incluirán en el recuadro de observaciones del FUR. Puedes editarlas también en el paso final antes de preparar el expediente."
        />
      )}
      <textarea
        id="tramite-observaciones"
        aria-label="Observaciones del trámite"
        value={observaciones}
        onChange={(e) => setObservaciones(e.target.value)}
        onBlur={() => void handleBlur()}
        disabled={readOnly || saving}
        rows={3}
        placeholder="Ingresa observaciones relevantes para el FUR…"
        className={`${WIZARD_INPUT} resize-none`}
      />
      {/* HU #11643 — el recuadro del FUR tiene sitio contado y lo automático entra primero, así que
          lo que le queda al texto libre depende de cuánto ocupe aquello. Se avisa aquí, mientras se
          escribe, en vez de dejar que el gestor lo descubra con el PDF delante: el backend recorta
          el sobrante y lo que se pierde es lo que él escribió. */}
      {(() => {
        const disponibles = furObservacionesDisponibles(preview.auto);
        const excedido = observaciones.trim().length > disponibles;
        if (!observaciones.trim() && !excedido) return null;
        return (
          <p
            className={`text-xs ${excedido ? 'font-bold text-destructive' : 'opacity-55'}`}
            role={excedido ? 'alert' : 'status'}
            aria-live="polite"
          >
            {excedido
              ? `Te has pasado por ${observaciones.trim().length - disponibles} caracteres: el FUR solo imprimirá los primeros ${disponibles} de tus observaciones.`
              : `${observaciones.trim().length} de ${disponibles} caracteres disponibles.`}
          </p>
        );
      })()}
      {saving && (
        <p className="text-xs opacity-50" role="status" aria-live="polite">
          Guardando…
        </p>
      )}
      {(preview.manual || preview.auto.length > 0) && (
        <div className="min-w-0 rounded-xl bg-secondary px-3 py-2">
          <p className="text-xs font-bold uppercase opacity-55">Así quedarán en el FUR</p>
          <div className="mt-1 space-y-0.5 text-xs leading-relaxed">
            {preview.manual && (
              <p className="whitespace-pre-line break-words">{preview.manual}</p>
            )}
            {/* Atenuadas: son las que el gestor no escribió y no puede editar aquí. */}
            {preview.auto.map((segment) => (
              <p key={segment} className="break-words whitespace-pre-line opacity-70">
                {segment}
              </p>
            ))}
          </div>
        </div>
      )}
    </div>
  );

  if (hideCardWrapper) return content;
  return (
    <div className="rounded-2xl border bg-card p-4">{content}</div>
  );
}

/**
 * Trámites Simultáneos autónomo (Oleada 2 · PDF 20/08).
 * Wrapper de VehicleTransformationsCard con su propio ciclo de carga y persistencia,
 * para poder situarlo en el paso de documentos DESPUÉS del checklist y ANTES de las
 * observaciones, sin depender del estado de DeclaracionesTramite.
 */
function TramiteSimultaneosField({
  instanceId,
  hideHeader = false,
  onCompletenessChange,
  soloSubtramite = null,
  modalidad,
}: {
  instanceId: string | null;
  hideHeader?: boolean;
  onCompletenessChange?: (complete: boolean) => void;
  /**
   * ADR-0050 — familia OTROS: la tarjeta captura el ÚNICO atributo que el tipo cambia, en vez de
   * ofrecer el acumulador de simultáneos. No es «quitar los simultáneos»: la captura del valor
   * nuevo y su soporte se conservan intactas, que es lo que el FUR necesita imprimir.
   */
  soloSubtramite?: 'color' | 'combustible' | 'carroceria' | null;
  /** Decide la nota informativa del soporte de color (concesionario vs. propietario). */
  modalidad?: WizardModalidad;
}) {
  const readOnly = useWizardReadOnly();
  const [fieldValues, setFieldValues] = useState<FieldValue[]>([]);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (!instanceId) {
      onCompletenessChange?.(true);
      return;
    }
    let active = true;
    void tramitesClient
      .getInstance(instanceId)
      .then((d) => {
        if (active) setFieldValues(d?.fieldValues ?? []);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [instanceId, onCompletenessChange]);

  const handlePatch = async (items: { fieldKey: string; valueText: string }[]) => {
    if (!instanceId || items.length === 0) return;
    setSaving(true);
    try {
      await tramitesClient.patchFieldValues(
        instanceId,
        items.map((i) => ({
          formFieldId: null,
          fieldKey: i.fieldKey,
          valueText: i.valueText,
          valueJson: null,
        })),
      );
      const updated = await tramitesClient.getInstance(instanceId).catch(() => null);
      if (updated?.fieldValues) setFieldValues(updated.fieldValues);
    } finally {
      setSaving(false);
    }
  };

  return (
    <VehicleTransformationsCard
      fieldValues={fieldValues}
      readOnly={readOnly}
      saving={saving}
      onPatch={handlePatch}
      hideHeader={hideHeader}
      instanceId={instanceId}
      onCompletenessChange={onCompletenessChange}
      soloSubtramite={soloSubtramite}
      modalidad={modalidad}
    />
  );
}

/**
 * Declaración de blindaje del tipo BLINDAJE (familia OTROS).
 *
 * El blindaje no tiene «valor nuevo» que escoger frente al RUNT, así que no cabe en la tarjeta de
 * transformaciones —que gira alrededor de ese diff— y tiene la suya: qué se declara (nivel 1, 2, 3 o
 * desmonte) y el certificado que lo acredita. Sigue sin tener casilla propia en el numeral 3; lo que
 * el FUR marca es «vehículo blindado SI/NO» y el detalle viaja en las observaciones.
 */
function BlindajeDeclaracionField({
  instanceId,
  onCompletenessChange,
}: {
  instanceId: string | null;
  onCompletenessChange?: (complete: boolean) => void;
}) {
  const readOnly = useWizardReadOnly();
  return (
    <BlindajeDeclaracionCard
      instanceId={instanceId}
      readOnly={readOnly}
      onCompletenessChange={onCompletenessChange}
    />
  );
}

/**
 * Causal del tipo CANCELACION_MATRICULA (familia OTROS).
 *
 * La cancelación no cambia ningún atributo del vehículo, así que no cabe en la tarjeta de
 * transformaciones ni en la de blindaje: lo que declara es POR QUÉ se cancela, y de esa causal
 * cuelgan los documentos obligatorios del checklist y el texto que el FUR imprime junto a la
 * casilla 13 —que por sí sola no distingue una cancelación judicial de una voluntaria—.
 */
function CancelacionCausalField({
  instanceId,
  onCompletenessChange,
  onCausalChange,
}: {
  instanceId: string | null;
  onCompletenessChange?: (complete: boolean) => void;
  onCausalChange?: (causal: CancelacionCausal | null) => void;
}) {
  const readOnly = useWizardReadOnly();
  return (
    <CancelacionCausalCard
      instanceId={instanceId}
      readOnly={readOnly}
      onCompletenessChange={onCompletenessChange}
      onCausalChange={onCausalChange}
    />
  );
}

/**
 * Paso de consulta inicial. Captura el identificador del vehículo
 * (VIN en matrícula; placa + propietario en traspaso) y, al consultar,
 * PERSISTE los field_values vía PATCH ANTES de correr el preflight, para que
 * el backend tenga el identificador al consultar RUNT (DS-4B-1). Rehidrata
 * los inputs desde la instancia si ya tiene valores guardados.
 */
function ConsultaStep({
  step,
  caps,
  tipoNombre,
  tipoCodigo,
  instanceId,
  preflight,
  preflightLoading,
  onRunPreflight,
  onRefresh,
  deferredFamily,
  seedVin,
  seedPlaca,
  onPreviewDone,
  onPendingFieldValues,
  prioritario = false,
  onPrioritarioChange,
  esMigrado = false,
  onDigitoPlacaGateChange,
  onSecretariaListaGateChange,
}: {
  step: WizardStep;
  /** ADR-0050 — capacidades del tipo: deciden si el vehículo entra por VIN o por placa. */
  caps: CapacidadesEfectivas;
  /** Nombre del tipo en el catálogo, para que la tarjeta diga qué trámite se está haciendo. */
  tipoNombre: string;
  /** `code` del tipo: gobierna qué documentos lista el carril de consulta. */
  tipoCodigo: string;
  instanceId: string | null;
  preflight: PreflightSnapshot | null;
  preflightLoading: boolean;
  onRunPreflight: () => Promise<void>;
  onRefresh: () => void;
  /** CF-02 — modalidad en curso cuando el trámite aún no existe: la consulta va contra el preview. */
  deferredFamily?: ProcedureFamily | WizardModalidad;
  seedVin?: string;
  seedPlaca?: string;
  onPreviewDone?: (consulta: PendingConsulta | null) => void;
  /** CF-02 — condiciones marcadas antes de existir el trámite; el shell las guarda al crearlo. */
  onPendingFieldValues?: (items: { fieldKey: string; valueText: string }[]) => void;
  /** HU #10536 — marca de prioridad elegida aquí; el shell la aplica al crear el trámite. */
  prioritario?: boolean;
  onPrioritarioChange?: (value: boolean) => void;
  /** Migración V1→V2 — explica en el panel por qué el pre-vuelo llega vacío. */
  esMigrado?: boolean;
  /** HU #11628 — Gate Continuar: dígito de preferencia de placa declarado (dígito o "sin preferencia"). */
  onDigitoPlacaGateChange?: (ok: boolean) => void;
  /** HU #12351 AC4 — Gate Continuar: hay al menos un OT en la lista efectiva cuando aplica elegir secretaría. */
  onSecretariaListaGateChange?: (ok: boolean) => void;
}) {
  // ADR-0050 — por qué identificador entra el vehículo lo declara el tipo (`entryMode`), no el
  // nombre del paso. La clave sigue valiendo como respaldo para los borradores cuyo estado aún no
  // trae capacidades.
  const isVin = caps.entraPorVin || step.key === 'consulta_vin';
  // CF-02 (HU #10883, AC3) — sin trámite creado: la consulta no persiste nada y sus resultados viven
  // en este componente hasta que "Continuar" cree el registro. El paso ofrece EXACTAMENTE los mismos
  // controles que antes; lo único que cambia es que su guardado se difiere a la creación.
  const deferred = !!deferredFamily && !instanceId;
  const readOnly = useWizardReadOnly();
  const router = useRouter();
  // Confirmación de paz y salvo de impuesto (traspaso, paso 1): se ofrece cuando el
  // preflight no pudo verificar el impuesto vehicular (check 'impuesto' en unknown/warn).
  const [pazSalvoSaving, setPazSalvoSaving] = useState(false);
  const [riesgoSaving, setRiesgoSaving] = useState(false);
  // R3 (HU #10539) — el CTA "Iniciar traspaso" siembra el vehículo por query param. Con la creación
  // diferida ya no hay instancia donde persistirlo: simplemente prellena el input del paso 1.
  const [vin, setVin] = useState(seedVin ?? '');
  const [plate, setPlate] = useState(seedPlaca ?? '');
  const [ownerDocType, setOwnerDocType] = useState<ActorDocumentType>('CC');
  const [ownerDocNumber, setOwnerDocNumber] = useState('');
  const [persisting, setPersisting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Distingue un dato mal escrito/incompleto (warning, ámbar — el gestor lo corrige y sigue) de un
  // bloqueo real de negocio (error, rojo — compañía bloqueada, vehículo no propio): ambos comparten
  // el mismo cartel de `error`, pero no son igual de graves.
  const [errorTone, setErrorTone] = useState<'error' | 'warning'>('warning');
  // AC1 (HU #10882) — id del trámite existente cuando el preflight bloquea por duplicidad (409
  // DUPLICATE_ACTIVE_PROCEDURE, HU #10876). Presente ⇒ se ofrece "Retomar" (AC2) en vez del error genérico.
  const [duplicateInstanceId, setDuplicateInstanceId] = useState<string | null>(null);
  // El aviso se pinta bajo las tarjetas del vehículo, que con datos previos lo dejan fuera de la vista.
  const avisoDuplicadoRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (duplicateInstanceId) avisoDuplicadoRef.current?.scrollIntoView?.({ block: 'center' });
  }, [duplicateInstanceId]);
  // AC1/AC2 (HU #10884) — detalle del bloqueo DURO "vehículo ya matriculado" (422
  // VEHICLE_STATE_INVALID_FOR_TYPE, CF-03 de HU #10877). Presente ⇒ banner de bloqueo no
  // subsanable (sin acción de continuar): el preflight no se persiste, así que el paso nunca
  // queda 'complete' y el avance del wizard permanece bloqueado (mismo mecanismo que AC1/#10882).
  const [vehicleStateBlock, setVehicleStateBlock] = useState<VehicleStateBlockInfo | null>(null);
  // Paridad FLIT 1 — con `canForce` (solo Admin FLIT) el bloqueo se presenta como modal con salidas;
  // al cancelar se cierra y queda el banner de bloqueo de siempre.
  const [forzarModalOpen, setForzarModalOpen] = useState(false);
  const [forzarBusy, setForzarBusy] = useState(false);
  const [forzarError, setForzarError] = useState<string | null>(null);
  // field_values frescos de la instancia: rehidratan inputs y alimentan la
  // tarjeta "Datos del vehículo · RUNT" tras la consulta.
  const [fieldValues, setFieldValues] = useState<FieldValue[]>([]);
  // CF-02 — snapshot de la consulta desacoplada (sin instancia que lo persista todavía).
  const [previewSnapshot, setPreviewSnapshot] = useState<PreflightSnapshot | null>(null);
  // HU #10478 — proveedor de consulta por placa resuelto para el tenant.
  // null = aún sin resolver. El selector de tipo SIEMPRE se muestra (hotfix UI); lo que cambia es
  // el payload de consulta con Kyverum (ver `resolveOwnerDocTypesForConsulta`).
  const [platePrimaryProvider, setPlatePrimaryProvider] = useState<string | null>(null);
  // HU #10478 (novedad maquinaria/remolques) — maquinaria/remolques NO están en el RUNT de Kyverum:
  // el backend cae a Verifik, que SÍ exige el tipo real del dueño. Si la consulta falla con
  // "vehículo no encontrado", este flag sale del modo legacy (consulta con CC) y usa el tipo de UI.
  const [ownerDocTypeSuggested, setOwnerDocTypeSuggested] = useState(false);

  // HU #11199 — la secretaría se elige aquí SOLO en los trámites que matriculan el vehículo y SOLO
  // mientras el trámite no existe (AC5 + convivencia D8): los borradores abiertos antes del cambio
  // siguen eligiendo el organismo en el paso del FUR, donde ya lo tenían.
  //
  // ADR-0050 — el criterio es entrar por VIN, que es lo que significa «el vehículo aún no tiene
  // placa y por tanto tampoco organismo de matrícula». En los demás lo impone el RUNT.
  //
  // ADR-0050 — quién elige el organismo lo declara el TIPO, no el identificador. Con `isVin` un
  // radicado de cuenta —que entra por placa y cuyo trámite consiste en llevar la cuenta a OTRO
  // organismo— nunca habría podido escogerlo.
  const eligeSecretaria = deferred && caps.eligeOrganismo;
  /**
   * El organismo es REQUISITO PREVIO a consultar, no un dato posterior. Solo donde no depende del
   * vehículo: en matrícula se pregunta después de identificarlo (así se diseñó, para no elegir a
   * ciegas), pero el destino de un radicado no depende de qué vehículo sea, y consultar el RUNT sin
   * saber a dónde va la cuenta es gastar una consulta de pago en un trámite que puede no seguir.
   */
  const secretariaAntesDeConsultar = eligeSecretaria && !isVin;
  /**
   * Si la TARJETA de radicación se pinta. Distinto de `eligeSecretaria`, que decide si el organismo
   * viaja en la creación y si el gate de "Continuar" lo exige.
   *
   * Se separaron porque compartían condición y eso escondía un defecto: la tarjeta desaparecía en
   * cuanto el trámite existía. El gestor elegía secretaría, dígito y prioridad, continuaba, volvía
   * al paso 1 — y los tres datos ya no estaban en pantalla. Estaban guardados; simplemente no había
   * dónde verlos ni cómo corregirlos sin llegar al paso del FUR.
   */
  const muestraRadicacion = isVin || caps.eligeOrganismo;
  /**
   * Si la tarjeta de radicación ofrece, además de la secretaría, el dígito de preasignación y el
   * interruptor de prioridad. Son las otras dos columnas del grid de matrícula.
   *
   * Se separó de {@link muestraRadicacion} porque las dos preguntas dejaron de coincidir: desde que
   * el radicado de cuenta elige organismo, la tarjeta se pinta también ahí — y arrastraba consigo
   * una preferencia de dígito para una placa que el vehículo YA tiene, y un interruptor de prioridad
   * duplicado del que vive en la tarjeta del organismo actual. Solo lo pide quien pide placa nueva.
   */
  const muestraDigitoPlaca = muestraRadicacion && caps.pidePlaca;
  /**
   * Nombre del organismo donde el vehículo está matriculado HOY, en solo lectura.
   *
   * Cuando el organismo lo elige el gestor, el del RUNT deja de ser el del trámite y vive en
   * `transit_office_actual_name`; en el resto sigue siendo el canónico. La caída deja intacto el
   * traspaso, que no escribe la clave descriptiva.
   */
  const transitOfficeNombreTraspaso = !isVin
    ? fieldValues.find((f) => f.fieldKey === 'transit_office_actual_name')?.valueText?.trim() ??
      // Sin caída donde el gestor elige el organismo: ahí `transit_office_name` es el DESTINO, y
      // mostrarlo bajo el rótulo del organismo actual diría que el vehículo ya está donde se le
      // quiere llevar.
      (caps.eligeOrganismo
        ? null
        : fieldValues.find((f) => f.fieldKey === 'transit_office_name')?.valueText?.trim() ?? null)
    : null;
  const [secretarias, setSecretarias] = useState<TransitOfficeOption[]>([]);
  const [secretariasLoading, setSecretariasLoading] = useState(false);
  const [secretariasLoaded, setSecretariasLoaded] = useState(false);
  const [secretariasError, setSecretariasError] = useState<string | null>(null);
  const [transitOfficeId, setTransitOfficeId] = useState('');
  /**
   * Traslado de cuenta: organismo al que va la cuenta. NO es el del trámite —ese lo impone el RUNT,
   * porque el traslado lo expide el organismo de origen— sino un dato que el FUR declara.
   */
  const [destinoId, setDestinoId] = useState('');
  /** Prioridad del trámite YA creado (en creación diferida manda la del shell, que viaja con el id). */
  const [prioritarioInstancia, setPrioritarioInstancia] = useState(false);
  /**
   * Consulta desacoplada ya resuelta, a la espera de que estén los datos que viajan con ella a la
   * creación. Se guarda en vez de emitirse en el acto porque el organismo de tránsito se elige
   * DESPUÉS de consultar (orden del diseño) y sin él no se puede crear el trámite.
   */
  const [pendingPreview, setPendingPreview] = useState<Omit<
    PendingConsulta,
    'transitOfficeId'
  > | null>(null);

  useEffect(() => {
    if (!muestraRadicacion && !caps.declaraOrganismoDestino) return;
    let active = true;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setSecretariasLoading(true);
    setSecretariasLoaded(false);
    setSecretariasError(null);
    void tramitesClient
      .listTransitOffices()
      .then((list) => {
        if (!active) return;
        setSecretarias(list);
        setSecretariasLoaded(true);
      })
      .catch(() => {
        if (active) setSecretariasError('No se pudieron cargar los organismos de tránsito.');
      })
      .finally(() => {
        if (active) setSecretariasLoading(false);
      });
    return () => {
      active = false;
    };
  }, [muestraRadicacion, caps.declaraOrganismoDestino]);


  /**
   * Dígito de preferencia de placa (HU #10805) declarado aquí, donde lo ubica el diseño. Es el MISMO
   * dato que el paso del FUR sigue ofreciendo al radicar sin placa (`plate_preferred_last_digit`):
   * una guía para que el OT elija una placa terminada en ese número al asignarla desde su rango
   * —en la consola del organismo esas placas salen marcadas y ordenadas primero—. No enruta nada:
   * el trámite cae por preasignación por NO llevar placa, no por este dígito.
   *
   * Epic #12550 — el dígito ya NO depende de que el organismo tenga inventario de placas
   * (decisión B de #12549): el trámite entra en Preasignación igual y el OT lo asigna fuera de rango
   * si hace falta. Por eso desapareció la consulta a `getPlatePreassignStatus` y el campo
   * `plate_route_active` que la acompañaba.
   */
  const [digitoPlaca, setDigitoPlaca] = useState('');
  /** HU9 — `grupoPlaca` de la última consulta del paso 1 (null sin consulta o si no vino). */
  const [grupoPlacaPreview, setGrupoPlacaPreview] = useState<string | null>(null);

  /**
   * Epic #12550 — ruta de la matrícula que decidió el RUNT en la consulta del paso 1, con el
   * organismo resuelto en Ruta Corta. Solo vive mientras el trámite no existe; con trámite creado la
   * ruta se lee de la placa (`vehiculoConPlacaRunt`) y el organismo del expediente.
   */
  const [rutaRunt, setRutaRunt] = useState<{
    route: MatriculaRuta;
    transitOffice: PreflightPreviewTransitOffice | null;
  } | null>(null);

  /**
   * AC2 (HU #10799) — el vehículo YA tiene placa según el RUNT: la preasignación no aplica en
   * absoluto. Misma regla y misma señal que `PlacaPreasignadaSection` en el paso del FUR
   * (`vinTienePlacaRunt`): placa presente y `source === 'consultation'`, es decir traída por la
   * consulta, no elegida por el gestor. Un VIN ya matriculado no necesita que el OT le asigne nada,
   * así que no se ofrece el dígito, no se consulta el estado de la ruta y no se marca `plate_route_active`.
   */
  const placaRunt = fieldValues.find(
    (f) => f.fieldKey === 'plate' && f.source === 'consultation',
  )?.valueText?.trim() ?? '';
  const vehiculoConPlacaRunt = placaRunt !== '';

  /**
   * Placa ENTREGADA por la integración (ICT, `source === 'ict'`): el vehículo ya llega con placa, así
   * que tampoco se ofrece el dígito ni aplica el gate HU #11628. Es una señal APARTE de la del RUNT:
   * NO activa la Ruta Corta ni fija el organismo (`organismoFijadoPorRunt`), porque en ICT el
   * organismo viene de la transacción y no del RUNT.
   */
  const placaIct = fieldValues.find(
    (f) => f.fieldKey === 'plate' && f.source === PLATE_SOURCE_ICT,
  )?.valueText?.trim() ?? '';
  const vehiculoConPlacaIct = placaIct !== '' && !vehiculoConPlacaRunt;
  /** Tipo 4: la placa está reservada en el rango de este organismo; la secretaría no se cambia. */
  const placaFijaSecretaria = vehiculoConPlacaIct ? placaQueFijaSecretaria(fieldValues) : null;

  /**
   * HU5 (registro diferido 2026-11-09) — grupo de placa de la clase consultada, por listas exactas
   * (MOTO, REMOLQUE). Remolque no lleva dígito (decisión D2): sin selector y sin el gate de la HU
   * #11628. Maquinaria la define el catálogo del backend y aquí todavía no hay trámite creado para
   * pedirla (`/fur/template-format` lee el expediente), así que en el paso 1 se comporta como hoy y
   * el paso del FUR la corrige. Antes de consultar no hay clase → comportamiento actual.
   */
  // HU9 — el preview trae `grupoPlaca` (catálogo del backend, cubre maquinaria); si viene y es
  // válido manda, si no (versión anterior, borrador rehidratado) quedan las listas exactas de HU5.
  const grupoPlacaPaso1 = resolverGrupoPlaca(
    grupoPlacaPreview,
    fieldValues.find((f) => f.fieldKey === 'vehicle_class')?.valueText,
  );
  const muestraSelectorDigito =
    muestraDigitoPlaca && !vehiculoConPlacaIct && grupoPlacaPideDigito(grupoPlacaPaso1);
  // HU10 — moto y motocarro: el dígito es el primer número de la placa.
  const digitoPrimerNumeroPaso1 = grupoPlacaPaso1 === 'MOTO' || grupoPlacaPaso1 === 'MOTOCARRO';

  /**
   * Epic #12550 (ADR-0059 §Ruta Corta) — Ruta Corta: el vehículo ya tiene placa según el RUNT y el
   * trámite llega al organismo en Entregado. Con la consulta recién hecha lo dice el preview; con un
   * borrador ya creado lo dice la placa del RUNT, que es exactamente la misma señal. Solo aplica a
   * los tipos que piden placa (`muestraDigitoPlaca`): en un radicado de cuenta la placa siempre existe
   * y no es una «ruta».
   */
  const rutaCorta = muestraDigitoPlaca && (rutaRunt?.route === 'corta' || vehiculoConPlacaRunt);
  /** Organismo de la Ruta Corta: el resuelto por el preview o, con trámite creado, el del expediente. */
  const organismoRutaCorta =
    rutaRunt?.transitOffice?.name ||
    fieldValues.find((f) => f.fieldKey === 'transit_office_name')?.valueText?.trim() ||
    null;
  /**
   * Ruta Corta CON organismo del RUNT: el único caso en que el gestor no elige la secretaría. Si el
   * RUNT trae placa pero no organismo, el backend radica en la secretaría elegida
   * (`CreateFromConsultaCommand`), así que aquí se ofrece el selector como en la Ruta Larga.
   */
  const organismoFijadoPorRunt = rutaCorta && organismoRutaCorta !== null;

  // Epic #12550 — con el organismo fijado por el RUNT la lista no gatea nada.
  const secretariaListaGateOk =
    !eligeSecretaria || organismoFijadoPorRunt || (secretariasLoaded && secretarias.length > 0);

  useEffect(() => {
    onSecretariaListaGateChange?.(secretariaListaGateOk);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [secretariaListaGateOk]);

  /**
   * HU #11628 — el dígito de preferencia exige una elección consciente cuando el selector está
   * realmente en juego: paso de matrícula (`muestraRadicacion`), sin placa del RUNT, organismo ya
   * elegido y preasignación activa para ese organismo/compañía. `digitoPlaca === ''` es EXCLUSIVAMENTE
   * "no decidido" (ver el esquema de valores en el `<select>`): con la preasignación apagada, sin
   * organismo o mientras se consulta, el selector está deshabilitado y no hay nada que exigir —
   * bloquearlo ahí dejaría trámites imposibles de continuar (AC4).
   */
  const digitoPlacaSinDecidir = isPlateDigitUndecided({
    muestraDigitoPlaca: muestraSelectorDigito,
    vehiculoConPlacaRunt,
    transitOfficeId,
    // Epic #12550 — la preasignación está siempre disponible en la Ruta Larga (decisión B).
    preasignacionActiva: true,
    digitoPlacaUiValue: digitoPlaca,
  });
  const digitoPlacaGateOk = !digitoPlacaSinDecidir;

  useEffect(() => {
    onDigitoPlacaGateChange?.(digitoPlacaGateOk);
    // `onDigitoPlacaGateChange` es un setState del shell recreado en cada render: incluirlo
    // re-emitiría en bucle. Lo que gobierna la emisión es el propio resultado del gate.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [digitoPlacaGateOk]);

  // FEATURE 02 — política "solo vehículos propios" por familia (MATRICULAS | TRASPASO) y NIT del tenant.
  // En traspaso (placa) se autorrellena el documento del propietario con el NIT y, si se edita a otro,
  // se bloquea la consulta al RUNT. En matrícula (VIN) el flag aplica si el flujo de placa entra en juego.
  const [onlyOwnVehicles, setOnlyOwnVehicles] = useState(false);
  const [familyBlocked, setFamilyBlocked] = useState(false);
  const tenantNitDigits = normalizeNitDigits(
    (decodeJwtPayload(getToken())?.company_nit as string | undefined) ?? '',
  );
  const ownershipAutofilled = useRef(false);
  // Con la política activa el propietario NO es un dato que el gestor decida: es la compañía. El
  // campo queda de solo lectura durante todo el trámite (antes se dejaba editar y solo se rechazaba
  // al consultar, lo que invitaba a escribir un NIT ajeno para descubrir después que no se podía).
  // La regla la sigue imponiendo el backend (VehicleOwnershipGuard); esto evita el intento.
  const ownerDocLocked = !isVin && onlyOwnVehicles && !!tenantNitDigits;

  // Carga (o recarga) la instancia y rehidrata inputs + field_values.
  const loadInstance = async () => {
    if (!instanceId) return;
    const detail = await tramitesClient.getInstance(instanceId);
    if (!detail?.fieldValues) return;
    setFieldValues(detail.fieldValues);
    const byKey = (key: string) =>
      detail.fieldValues.find((f) => f.fieldKey === key)?.valueText ?? '';
    setVin((v) => v || byKey('vin'));
    setPlate((v) => v || byKey('plate'));
    setOwnerDocNumber((v) => v || byKey('owner_document_number'));
    const docType = byKey('owner_document_type');
    if (docType && DOC_TYPES.includes(docType as ActorDocumentType)) {
      setOwnerDocType(docType as ActorDocumentType);
    }
    // Decisiones de radicación. Sin esto, al volver al paso 1 sobre un trámite YA creado la tarjeta
    // aparecía vacía: los tres datos existen en el expediente pero el paso no los releía, así que
    // el organismo elegido hace un minuto se mostraba como "Aún no has seleccionado la secretaría".
    setTransitOfficeId((v) => v || byKey('transit_office_id'));
    setDestinoId((v) => v || byKey('transit_office_destino_id'));
    // HU #11628 — el valor de UI distingue "no decidido" ('') de "declaró sin preferencia" ('none'):
    // el contrato persistido (`plate_preferred_last_digit`) sigue siendo dígito o cadena vacía, así
    // que la vacía por sí sola es ambigua. `plate_preferred_last_digit_declared` (marca aparte, NO
    // consumida por el backend) es lo que resuelve la ambigüedad al rehidratar.
    setDigitoPlaca((v) =>
      v ||
      toPlateDigitUiValue({
        rawDigit: byKey('plate_preferred_last_digit'),
        declared: byKey('plate_preferred_last_digit_declared') === 'true',
      }),
    );
    // La prioridad NO está en field_values (es una columna del expediente), por eso viaja aparte en
    // el detalle. Es la única de las tres que necesitó exponerse en el contrato.
    setPrioritarioInstancia(detail.prioritario ?? false);
  };

  // Rehidrata los inputs desde los field_values guardados de la instancia.
  useEffect(() => {
    if (!instanceId) return;
    // Rehidratación al montar: los setState ocurren tras el await (no síncronos).
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void loadInstance().catch(() => {});
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [instanceId]);

  // HU #10478 + config de compañía (bloqueo / solo propios por familia).
  useEffect(() => {
    let active = true;
    void tramitesClient
      .getConsultationConfig()
      .then((cfg) => {
        if (!active) return;
        setPlatePrimaryProvider(cfg.vehiclePlate);
        const byFamily = cfg.onlyOwnVehiclesByFamily;
        const block = cfg.blockProcedureFamily;
        if (isVin) {
          setOnlyOwnVehicles(byFamily?.matriculas ?? false);
          setFamilyBlocked(block?.matriculas ?? false);
        } else {
          setOnlyOwnVehicles(byFamily?.traspaso ?? cfg.onlyOwnVehicles);
          setFamilyBlocked(block?.traspaso ?? false);
        }
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [isVin]);

  // FEATURE 02 — autorrelleno del documento del tenant (NIT) cuando la política está activa. Una sola
  // vez y solo si el campo está vacío: no pisa lo hidratado de la instancia ni lo que el gestor escriba.
  useEffect(() => {
    if (isVin || !onlyOwnVehicles || !tenantNitDigits || ownershipAutofilled.current) return;
    ownershipAutofilled.current = true;
    if (ownerDocNumber.trim()) return;
    // Autorrelleno del NIT del tenant: set state en efecto, misma excepción aceptada en el wizard
    // que la rehidratación de la instancia (el valor viene de una consulta async, no del render).
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setOwnerDocType('NIT');
    setOwnerDocNumber(tenantNitDigits);
  }, [isVin, onlyOwnVehicles, tenantNitDigits, ownerDocNumber]);

  // HU #10478 (novedad maquinaria/remolques) — sale del payload legacy (CC) cuando una consulta por
  // placa (Kyverum primario) devuelve "vehículo no encontrado". Verifik necesita el tipo real (p. ej. NIT).
  // Sticky: una vez activado, permanece.
  useEffect(() => {
    if (isVin || platePrimaryProvider !== 'kyverum_runt' || ownerDocTypeSuggested) return;
    const pf = deferred ? previewSnapshot : preflight;
    const noEncontrado = (pf?.checks ?? []).some(
      (c) => c.key === 'vehiculo' && c.status === 'fail',
    );
    // Set state en efecto: misma excepción aceptada arriba (el valor deriva de una consulta
    // async — checks del preflight/preview —, no del render). Sticky por el guard de arriba.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    if (noEncontrado) setOwnerDocTypeSuggested(true);
  }, [isVin, platePrimaryProvider, ownerDocTypeSuggested, deferred, previewSnapshot, preflight]);

  /**
   * Hotfix tipo-documento-visible: el selector siempre muestra `tipoUi` (default CC).
   * Con Kyverum placa (sin sugerencia de maquinaria) el campo estaba oculto y el consult
   * mandaba CC (default). Ese payload se conserva cuando el gestor elige otro tipo en UI —
   * el tipo de UI viaja a creación/Actores/RUES vía pendingPreview o patch post-consulta.
   * Excepción: política "solo vehículos propios" ya fijaba NIT en estado aunque el campo
   * estuviera oculto; ahí `tipoConsulta` sigue siendo NIT (fallback Verifik).
   */
  const resolveOwnerDocTypesForConsulta = (): {
    tipoUi: ActorDocumentType;
    tipoConsulta: ActorDocumentType;
  } => {
    const tipoUi = ownerDocType;
    const kyverumPlateLegacy =
      !isVin &&
      platePrimaryProvider === 'kyverum_runt' &&
      !ownerDocTypeSuggested &&
      !ownerDocLocked;
    return {
      tipoUi,
      tipoConsulta: kyverumPlateLegacy ? 'CC' : tipoUi,
    };
  };

  const buildItems = (tipoConsulta: ActorDocumentType = ownerDocType): FieldValueInput[] | null => {
    if (isVin) {
      const value = vin.trim();
      if (!value) return null;
      return [{ formFieldId: null, fieldKey: 'vin', valueText: value, valueJson: null }];
    }
    const plateValue = plate.trim();
    const docNumber = ownerDocNumber.trim();
    if (!plateValue || !docNumber) return null;
    // owner_document_type SIEMPRE viaja en el payload de consulta (HU #10478 / fallback Verifik).
    // Con Kyverum placa legacy `tipoConsulta` es CC; el tipo real de UI se persiste aparte tras la consulta.
    return [
      { formFieldId: null, fieldKey: 'plate', valueText: plateValue, valueJson: null },
      {
        formFieldId: null,
        fieldKey: 'owner_document_type',
        valueText: tipoConsulta,
        valueJson: null,
      },
      {
        formFieldId: null,
        fieldKey: 'owner_document_number',
        valueText: docNumber,
        valueJson: null,
      },
    ];
  };

  const handleRun = () => runConsulta(false);

  const runConsulta = async (forzar: boolean, tokenBloqueo?: string | null) => {
    if (!instanceId && !deferred) return;
    const { tipoUi, tipoConsulta } = resolveOwnerDocTypesForConsulta();
    const items = buildItems(tipoConsulta);
    if (!items) {
      setErrorTone('warning');
      setError(
        isVin
          ? 'Ingresa el VIN antes de consultar.'
          : 'Ingresa la placa y el documento del propietario antes de consultar.',
      );
      return;
    }
    // Familia bloqueada en config de compañía: no consultar ni crear.
    if (familyBlocked) {
      setErrorTone('error');
      setError(
        isVin
          ? 'La compañía tiene bloqueada la creación de trámites de matrículas. Contacta al administrador.'
          : `La compañía tiene bloqueada la creación de trámites de ${(tipoNombre ?? 'este tipo').toLowerCase()}. Contacta al administrador.`,
      );
      return;
    }
    // FEATURE 02 — "solo vehículos propios": en traspaso, si el documento del propietario no es el NIT
    // del tenant, se bloquea ANTES de consultar el RUNT con un mensaje claro (no se gasta la consulta).
    if (!isVin && onlyOwnVehicles &&
        !isTenantOwnDocument(tipoUi, ownerDocNumber.trim(), tenantNitDigits)) {
      setErrorTone('error');
      setError(OWNER_NOT_TENANT_MESSAGE);
      return;
    }
    // Validación de formato antes de gastar una consulta al RUNT: dato del tipo equivocado, no un
    // bloqueo de negocio — se avisa en warning (ámbar), el gestor lo corrige y reintenta.
    const formatError = isVin
      ? validateVinOSerie(vin.trim())
      : (validatePlate(plate.trim()) ?? validateDocNumber(ownerDocNumber.trim(), tipoUi));
    if (formatError) {
      setErrorTone('warning');
      setError(formatError);
      return;
    }
    setError(null);
    setDuplicateInstanceId(null);
    setVehicleStateBlock(null);
    setForzarModalOpen(false);
    setPersisting(true);
    try {
      // CF-02 (HU #10879, AC3) — sin trámite creado la consulta va al preview desacoplado: mismos
      // checks y mismos bloqueos, pero no se persiste NADA. El token queda a la espera de "Continuar",
      // que es lo que crea el registro reusando esta misma consulta.
      if (deferred) {
        const result = await tramitesClient.runPreflightPreview({
          // El `code` decide qué identificador exige la consulta; la familia queda para el bloqueo.
          modalidad: deferredFamily!,
          procedureTypeCode: tipoCodigo || null,
          vin: isVin ? vin.trim() : null,
          plate: isVin ? null : plate.trim(),
          // Consulta: payload legacy con Kyverum (CC). Persistencia/Actores: tipoUi en pending.
          ownerDocumentType: isVin ? null : tipoConsulta,
          ownerDocumentNumber: isVin ? null : ownerDocNumber.trim(),
          // `|| null`, no a secas: el organismo se elige DESPUÉS de consultar, así que aquí el
          // estado suele ser cadena vacía. Mandarla tal cual rompía la consulta antes de llegar al
          // handler — el binder no sabe leer "" como `Guid?` y devuelve un 400 con cuerpo vacío,
          // que en pantalla se veía como "Revisa los datos e inténtalo de nuevo".
          transitOfficeId: eligeSecretaria ? transitOfficeId || null : null,
          ...(forzar ? { forzarMatricula: true } : {}),
          // Reusa la consulta guardada del 422: sin esto el backend repite la consulta paga al RUNT.
          ...(forzar && tokenBloqueo ? { previewToken: tokenBloqueo } : {}),
        });
        setPreviewSnapshot(result.preflight);
        setFieldValues(result.vehicleFields);
        // Epic #12550 — la ruta la decide el RUNT: se guarda tal cual la devolvió el preview (con el
        // organismo resuelto en Ruta Corta) y la tarjeta de radicación toma su forma a partir de ella.
        setRutaRunt(result.route ? { route: result.route, transitOffice: result.transitOffice } : null);
        // AC2 (HU #10799) — el vehículo consultado ya trae placa del RUNT: lo que se hubiera
        // declarado sobre otro VIN deja de aplicar. Se borra la preferencia (también la anotada
        // para la creación): en Ruta Corta no hay dígito que guiar.
        if (result.route === 'corta' && digitoPlaca) handleDigitoPlaca('');
        // HU5/HU9 — remolque y maquinaria no llevan dígito: si se había elegido para otro vehículo, se borra.
        setGrupoPlacaPreview(result.grupoPlaca ?? null);
        const claseConsultada = result.vehicleFields.find((f) => f.fieldKey === 'vehicle_class')?.valueText;
        if (digitoPlaca && !grupoPlacaPideDigito(resolverGrupoPlaca(result.grupoPlaca, claseConsultada)))
          handleDigitoPlaca('');
        // Un 200 con el semáforo en rojo NO es una excepción: sin esto el shell solo sabría que
        // "hay consulta" y habilitaría Continuar aunque el vehículo no exista en el RUNT.
        const previewChecks = result.preflight?.checks ?? [];
        // Se guarda la consulta y se emite en un efecto: el organismo se elige DESPUÉS de consultar,
        // y "Continuar y guardar" —que es lo que crea el trámite— no puede habilitarse sin él.
        // tipoUi (no tipoConsulta): CreateFromConsulta sincroniza vendedor/RUES con el tipo elegido.
        setPendingPreview({
          previewToken: result.previewToken,
          vin: isVin ? vin.trim() : undefined,
          plate: isVin ? undefined : plate.trim(),
          ownerDocumentType: isVin ? undefined : tipoUi,
          ownerDocumentNumber: isVin ? undefined : ownerDocNumber.trim(),
          hardBlocked:
            previewChecks.some((c) => c.status === 'error') ||
            previewChecks.some((c) => c.key === 'vehiculo' && c.status === 'fail'),
          red: result.preflight?.overall === 'red',
          ...(forzar ? { forzarMatricula: true } : {}),
        });
        return;
      }

      if (!instanceId) return;
      // Paridad FLIT 1 — con trámite ya creado el Admin FLIT fuerza por el endpoint dedicado y se
      // reintenta el preflight (la marca queda en el trámite).
      if (forzar) await tramitesClient.forzarMatricula(instanceId);
      // UNA sola consulta a Verifik: 1) persistir identificador → 2) preflight,
      // que con la MISMA respuesta del RUNT compone el semáforo Y hidrata los
      // atributos del vehículo en field_values → 3) recargar la instancia para
      // pintar la tarjeta "Datos del vehículo". (Antes se hacían dos consultas:
      // una dedicada de datos + el preflight; el preflight ya trae ambos.)
      await tramitesClient.patchFieldValues(instanceId, items);
      await onRunPreflight();
      await loadInstance();
      // Tras consultar con payload legacy (CC), persiste el tipo de UI para Actores/RUES.
      if (!isVin && tipoUi !== tipoConsulta) {
        await tramitesClient.patchFieldValues(instanceId, [
          {
            formFieldId: null,
            fieldKey: 'owner_document_type',
            valueText: tipoUi,
            valueJson: null,
          },
        ]);
        await loadInstance();
      }
    } catch (err) {
      // CF-02 — una consulta fallida (o bloqueada) invalida la anterior: sin consulta válida no se
      // puede crear el trámite, así que "Continuar" vuelve a deshabilitarse.
      onPreviewDone?.(null);
      setPreviewSnapshot(null);
      setRutaRunt(null);
      // AC1 (HU #10882) — el preflight puede bloquear por duplicidad (409 DUPLICATE_ACTIVE_PROCEDURE,
      // HU #10876): en vez del error genérico, se ofrece el aviso con "Retomar" (AC2).
      const duplicateId = getDuplicateActiveProcedureId(err);
      const organismoRunt = getOrganismoRuntNoHabilitado(err);
      if (duplicateId) {
        setDuplicateInstanceId(duplicateId);
      } else if (organismoRunt) {
        // Epic #12550 — Ruta Corta ante un organismo que la compañía no tiene habilitado. No es
        // subsanable desde el trámite: la matrícula se radica ante ese organismo o no se crea.
        setError(organismoRuntNoHabilitadoMensaje(organismoRunt));
      } else if (isVehicleBodyTypeMissing(err)) {
        // El vehículo no tiene carrocería que cambiar. Se avisa aquí, con el trámite todavía sin
        // crear, para que el gestor pueda escoger otro tipo sin arrastrar un expediente abierto.
        setError(CARROCERIA_NO_REGISTRADA);
      } else if (isTransitOfficeUnavailable(err)) {
        // HU #11199 (AC3) / HU #11200 (AC2/AC3) — el organismo no es utilizable. No es subsanable
        // desde el trámite: hasta que el administrador lo active y lo habilite no hay nada que hacer
        // aquí, así que se muestra el aviso en vez del error genérico y no se ofrece continuar.
        setError(ORGANISMO_NO_DISPONIBLE);
      } else {
        // AC1/AC2 (HU #10884) — bloqueo DURO "vehículo ya matriculado" (422
        // VEHICLE_STATE_INVALID_FOR_TYPE, CF-03 de HU #10877): banner específico según vehicleStatus,
        // en vez del error genérico.
        const stateBlock = getVehicleStateBlock(err);
        if (stateBlock) {
          setVehicleStateBlock(stateBlock);
          setForzarModalOpen(esVehiculoYaMatriculado(stateBlock));
          setForzarError(null);
        } else {
          setError(
            forzar
              ? mensajeErrorForzar(err)
              : err instanceof Error
                ? err.message
                : 'No se pudo consultar.',
          );
        }
      }
    } finally {
      setPersisting(false);
    }
  };

  // Paridad FLIT 1 — acciones del modal «Vehículo ya matriculado» (solo Admin FLIT).
  const handleForzarMatricula = async () => {
    setForzarBusy(true);
    setForzarError(null);
    try {
      await runConsulta(true, vehicleStateBlock?.previewToken ?? null);
    } catch (err) {
      setForzarError(mensajeErrorForzar(err));
    } finally {
      setForzarBusy(false);
    }
  };
  const handleIrATraspaso = async () => {
    setForzarBusy(true);
    try {
      router.push(await rutaTraspasoNuevo());
    } finally {
      setForzarBusy(false);
    }
  };

  // AC2 (HU #10882) — "Retomar": abre el trámite existente que reportó el bloqueo de duplicidad,
  // en su propia ruta de wizard (misma ruta que usa el listado de trámites para abrir un trámite).
  const handleRetomarDuplicado = () => {
    if (!duplicateInstanceId) return;
    router.push(`/tramites/${duplicateInstanceId}`);
  };

  // B4 (guardián de diseño) — misma clase duplicada a mano en dos sitios, ambas sin `focus:ring`.
  // Se usa `WIZARD_INPUT`, la única fuente para el anillo de foco de 2px.
  const inputClass = WIZARD_INPUT;

  const loading = preflightLoading || persisting;
  // Con creación diferida el semáforo vive en memoria (no hay snapshot persistido que releer).
  const effectivePreflight = deferred ? previewSnapshot : preflight;
  const hasResult = !!effectivePreflight?.overall;

  // CF-02 — editar el identificador invalida la consulta previa: el trámite solo puede crearse con
  // una consulta vigente para los datos que están en pantalla. `setFieldValues([])` también aquí:
  // sin esto, la tarjeta de datos del vehículo (VIN/marca/color…) seguía pintando el vehículo
  // ANTERIOR mientras el gestor editaba placa/VIN/documento para consultar uno distinto —
  // `previewSnapshot` se limpiaba, pero `fieldValues` (lo que pinta esa tarjeta) no.
  const invalidatePreview = () => {
    if (!deferred) return;
    setPreviewSnapshot(null);
    setPendingPreview(null);
    setFieldValues([]);
    setGrupoPlacaPreview(null);
    onPreviewDone?.(null);
  };

  // La consulta solo habilita "Continuar y guardar" cuando además está el organismo de tránsito
  // (matrícula), que se elige después de consultar. Elegirlo NO invalida la consulta: sería borrar
  // lo que el gestor acaba de hacer, y el organismo viaja igualmente a la creación desde aquí.
  useEffect(() => {
    if (!deferred) return;
    if (!pendingPreview) return;
    // Epic #12550 — con el organismo fijado por el RUNT no se exige ni se envía el elegido.
    const eligeAqui = eligeSecretaria && !organismoFijadoPorRunt;
    if (eligeAqui && !transitOfficeId) {
      onPreviewDone?.(null);
      return;
    }
    onPreviewDone?.({
      ...pendingPreview,
      transitOfficeId: eligeAqui ? transitOfficeId : undefined,
    });
    // `onPreviewDone` es un callback del shell recreado en cada render: incluirlo re-emitiría en
    // bucle. Lo que gobierna la emisión es la consulta, la ruta y el organismo.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deferred, pendingPreview, eligeSecretaria, organismoFijadoPorRunt, transitOfficeId]);

  // Seguimiento post-HU #12131/#12129 — «sin prenda que levantar» ya no bloquea (backend: check
  // `prenda_ausente` en warn), pero enterarse solo por la lista de "Advertencias de la verificación"
  // pasaba desapercibido: se avisa con un modal apenas se resuelve la consulta del paso 1, igual que
  // ya hace PrendaForm más adelante en el wizard para el mismo caso. Se abre en la TRANSICIÓN de
  // "sin check" a "check presente" — no en cada re-render — para que reconsultar (otra placa) pueda
  // volver a abrirlo si el nuevo vehículo también sale sin gravamen.
  const prendaAusenteCheck = effectivePreflight?.checks?.find((c) => c.key === 'prenda_ausente');
  const [avisoPrendaAusenteOpen, setAvisoPrendaAusenteOpen] = useState(false);
  const hadPrendaAusenteCheckRef = useRef(false);
  useEffect(() => {
    const presente = Boolean(prendaAusenteCheck);
    if (presente && !hadPrendaAusenteCheckRef.current) {
      setAvisoPrendaAusenteOpen(true);
    }
    hadPrendaAusenteCheckRef.current = presente;
  }, [prendaAusenteCheck]);

  /**
   * CF-02 — el paso 1 ofrece EXACTAMENTE los mismos controles que antes (condiciones del trámite,
   * transformaciones, paz y salvo, aceptación de riesgo). Lo único que cambia es CUÁNDO se guardan:
   * sin trámite creado se anotan en memoria y se persisten junto con la creación, al continuar al
   * paso 2. Con trámite ya creado, cada control sigue haciendo su PATCH inmediato como siempre.
   */
  const upsertLocal = (items: { fieldKey: string; valueText: string }[]) => {
    setFieldValues((prev) => {
      const next = [...prev];
      for (const item of items) {
        const i = next.findIndex((f) => f.fieldKey === item.fieldKey);
        const value: FieldValue = {
          formFieldId: '',
          fieldKey: item.fieldKey,
          valueText: item.valueText,
          valueJson: null,
          source: 'user',
        };
        if (i >= 0) next[i] = value;
        else next.push(value);
      }
      return next;
    });
    onPendingFieldValues?.(items);
  };

  /**
   * HU #10805 — dígito de preferencia. Sin trámite todavía se anota en memoria y viaja con la
   * creación (mismo mecanismo que paz y salvo o la aceptación de riesgo); sobre un borrador ya
   * creado hace su PATCH inmediato. La clave es la MISMA que lee el paso del FUR y que la consola
   * del OT usa para marcar las placas candidatas, así que declararlo aquí o allá es equivalente.
   */
  /**
   * Organismo elegido sobre un trámite YA creado. En creación diferida no hace nada: allí el id
   * viaja en el cuerpo de la creación y persistirlo antes sería escribir sobre un trámite que no
   * existe. Guarda también el nombre porque es lo que leen el FUR y el listado, que no resuelven
   * el id contra el catálogo.
   */
  const handleOrganismo = (id: string) => {
    if (deferred || !instanceId || !id) return;
    const nombre = secretarias.find((s) => s.id === id)?.name ?? '';
    void tramitesClient
      .patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'transit_office_id', valueText: id, valueJson: null },
        ...(nombre
          ? [{ formFieldId: null, fieldKey: 'transit_office_name', valueText: nombre, valueJson: null }]
          : []),
      ])
      .then(() => onRefresh())
      .catch((err: unknown) => {
        // Un 4xx del backend (p. ej. organismo fijado por placa de rango) trae su propio mensaje.
        const status = (err as { status?: unknown } | null)?.status;
        const claro =
          err instanceof Error && typeof status === 'number' && status >= 400 && status < 500;
        setError(
          claro && err.message
            ? err.message
            : 'No se pudo guardar el organismo de tránsito. Reintenta.',
        );
      });
  };

  /**
   * Prioridad. Dos vías según el momento: antes de crear la marca viaja al shell, que la aplica con
   * `setPriority` en cuanto tiene el id; después se aplica en el acto. Optimista con reversión —es
   * una preferencia de orden en la bandeja del OT, no un requisito, y no merece bloquear la pantalla.
   */
  const prioritarioVigente = deferred ? prioritario : prioritarioInstancia;
  const handlePrioritario = (value: boolean) => {
    if (deferred) {
      onPrioritarioChange?.(value);
      return;
    }
    if (!instanceId) return;
    setPrioritarioInstancia(value);
    void tramitesClient
      .setPriority(instanceId, value)
      .then(() => onRefresh())
      .catch(() => setPrioritarioInstancia(!value));
  };
  // El interruptor del paso 1 está oculto; la prioridad sigue en listado OT y resumen FUR.
  void handlePrioritario;
  void prioritarioVigente;

  /**
   * HU #11628 — `uiValue` distingue tres estados en el selector: `''` (no decidido, placeholder no
   * seleccionable tras la primera elección), `'none'` (declaró explícitamente que no tiene
   * preferencia) y `'0'..'9'` (dígito elegido). El CONTRATO persistido de `plate_preferred_last_digit`
   * no cambia (dígito o cadena vacía — lo que lee el backend y su proyección al OT); `'none'` se
   * traduce a cadena vacía ahí. La distinción vive en `plate_preferred_last_digit_declared`, un
   * field_value aparte que el backend no consume: solo permite reconstruir, al rehidratar, si la
   * cadena vacía es "no decidido" o "declaró sin preferencia".
   */
  const handleDigitoPlaca = (uiValue: string) => {
    setDigitoPlaca(uiValue);
    const items = toPlateDigitFieldValues(uiValue);
    if (deferred) {
      upsertLocal(items);
      return;
    }
    if (!instanceId) return;
    void tramitesClient
      .patchFieldValues(
        instanceId,
        items.map((i) => ({ formFieldId: null, fieldKey: i.fieldKey, valueText: i.valueText, valueJson: null })),
      )
      .then(() => onRefresh())
      .catch(() => {});
  };

  // Paz y salvo de impuesto: solo traspaso (placa-first) y solo si el preflight dejó el
  // check de impuesto sin verificar (unknown/warn). Estado leído de field_values.
  const impuestoCheck = effectivePreflight?.checks?.find((c) =>
    c.key.toLowerCase().includes('impuesto'),
  );
  const mostrarPazSalvo =
    !isVin && !!impuestoCheck &&
    (impuestoCheck.status === 'unknown' || impuestoCheck.status === 'warn');
  const pazSalvoConfirmado =
    fieldValues.find((f) => f.fieldKey === 'paz_salvo_impuesto')?.valueText === 'true';

  const handlePazSalvo = async (checked: boolean) => {
    if (deferred) {
      upsertLocal([{ fieldKey: 'paz_salvo_impuesto', valueText: checked ? 'true' : 'false' }]);
      return;
    }
    if (!instanceId) return;
    setPazSalvoSaving(true);
    try {
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'paz_salvo_impuesto', valueText: checked ? 'true' : 'false', valueJson: null },
      ]);
      await loadInstance();
      onRefresh();
    } finally {
      setPazSalvoSaving(false);
    }
  };

  // "Asumo el riesgo" ante un preflight rojo subsanable (p.ej. estado del vehículo
  // distinto de ACTIVO): persiste riesgo_aceptado en field_values y refresca el
  // wizard para que el backend desbloquee el paso 2 (documentos) sin tocar identidad.
  const riesgoAceptado =
    fieldValues.find((f) => f.fieldKey === 'riesgo_aceptado')?.valueText === 'true';

  const handleRiesgo = async (checked: boolean) => {
    if (deferred) {
      upsertLocal([{ fieldKey: 'riesgo_aceptado', valueText: checked ? 'true' : 'false' }]);
      return;
    }
    if (!instanceId) return;
    setRiesgoSaving(true);
    try {
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'riesgo_aceptado', valueText: checked ? 'true' : 'false', valueJson: null },
      ]);
      await loadInstance();
      onRefresh();
    } finally {
      setRiesgoSaving(false);
    }
  };

  // Hay datos del vehículo cuando el RUNT ya respondió: permite mostrar condiciones y pre-vuelo.
  const hasVehicleData = fieldValues.some(
    (f) =>
      ['plate', 'vin', 'vehicle_brand', 'vehicle_line', 'vehicle_year'].includes(f.fieldKey) &&
      (f.valueText ?? '').trim() !== '',
  );

  // R3 (HU #10539) — CTA "Iniciar traspaso": navega a la ruta de traspaso sembrando el vehículo
  // (placa/VIN) por query param; la ruta del tipo crea la instancia y persiste el seed.
  // Solo aplica a matrícula (isVin): el check `vin_matricula` únicamente lo agrega esa rama del preflight.
  const handleIniciarTraspaso = () => {
    const byKeyFv = (key: string) =>
      fieldValues.find((f) => f.fieldKey === key)?.valueText ?? '';
    const seedVin = (vin || byKeyFv('vin')).trim();
    const seedPlaca = (plate || byKeyFv('plate')).trim();
    const params = new URLSearchParams();
    if (seedVin) params.set('seedVin', seedVin);
    if (seedPlaca) params.set('seedPlaca', seedPlaca);
    const qs = params.toString();
    router.push(`/tramites/nuevo/TRASPASO_STANDARD${qs ? `?${qs}` : ''}`);
  };

  // Cambiar de tipo se confirma antes de navegar, como en la propuesta: al hacerlo cambian las
  // validaciones y los documentos exigidos, y lo poco que ya se hubiera capturado en este paso
  // (placa, documento del propietario, secretaría) se pierde al montar el otro asistente.
  const [pendingTipo, setPendingTipo] = useState<string | null>(null);

  // El identificador del vehículo está completo: el VIN en matrícula; la placa Y el documento del
  // propietario en traspaso, porque el RUNT los cruza y con uno solo la consulta no resuelve.
  const identificadorCompleto = isVin
    ? vin.trim().length > 0
    : plate.trim().length > 0 && ownerDocNumber.trim().length > 0;

  // Botón "Consultar RUNT" — azul pleno de marca SIN degradado (PDF anotaciones / Lovable).
  const consultButton = (
    <button
      type="button"
      onClick={() => void handleRun()}
      // Sin los datos que se van a consultar el botón no se habilita: pulsarlo solo devolvía un
      // error que el gestor ya podía ver por sí mismo mirando el campo vacío.
      // La secretaría ya NO gatea la consulta EN MATRÍCULA (antes sí, HU #11199 AC2): se elige
      // después, sobre un vehículo ya identificado. El requisito sigue vivo donde importa —la
      // creación—, tanto en el backend como en el gate de "Continuar y guardar".
      //
      // Sí la gatea donde el organismo es el DESTINO del trámite (radicado de cuenta): ahí no
      // depende del vehículo, y consultar el RUNT sin saber a dónde va la cuenta gasta una consulta
      // de pago en un trámite que puede no seguir. El backend rechaza igual con
      // TRANSIT_OFFICE_REQUIRED; esto evita que el gestor llegue a intentarlo.
      disabled={
        loading ||
        familyBlocked ||
        !identificadorCompleto ||
        (secretariaAntesDeConsultar && !transitOfficeId)
      }
      className={`${WIZARD_BTN} flex shrink-0 items-center justify-center gap-2 bg-flit-brand text-white focus-visible:ring-flit-brand disabled:cursor-not-allowed disabled:opacity-50`}
      style={{ backgroundColor: 'var(--color-flit-brand)', backgroundImage: 'none' }}
      aria-label={familyBlocked ? 'Consulta no permitida para esta compañía' : 'Consultar RUNT'}
    >
      {loading ? 'Consultando…' : hasResult ? 'Actualizar' : 'Consultar RUNT'}
    </button>
  );

  /**
   * Tarjeta de organismo y radicación. Se extrae a variable porque su POSICIÓN depende del tipo:
   * donde el organismo es el destino del trámite va ANTES de la consulta (es requisito para
   * gastarla), y en matrícula va DESPUÉS, sobre un vehículo ya identificado.
   */
  /**
   * Traslado de cuenta: a qué organismo va la cuenta. Va DESPUÉS de la consulta, al revés que el
   * radicado — aquí el trámite se expide donde el vehículo está, así que saber de dónde sale informa
   * la elección del destino. Se persiste como dato del expediente, no como organismo del trámite.
   */
  const destinoCard = caps.declaraOrganismoDestino && hasVehicleData ? (
    <WizardAccordion title="Secretaría de destino" defaultOpen>
      <p className="text-xs opacity-70 mb-3">
        Organismo al que se trasladará la cuenta. El trámite lo expide la secretaría actual; esta es
        la que recibirá el vehículo cuando radiques la cuenta allí.
      </p>
      <div className="max-w-md">
        <span className={`mb-1 block ${WIZARD_LABEL}`}>Secretaría de destino <span aria-hidden="true" className="text-destructive"><Icono nombre="asterisco" className="inline-block h-[0.6em] w-[0.6em] align-[0.3em]" /></span></span>
        <TransitOfficeSearchPicker
          offices={secretarias}
          valueId={destinoId}
          onChange={(id) => {
            setDestinoId(id);
            const elegida = secretarias.find((o) => o.id === id);
            if (!instanceId || !elegida) return;
            void tramitesClient
              .patchFieldValues(instanceId, [
                { formFieldId: null, fieldKey: 'transit_office_destino_id', valueText: elegida.id, valueJson: null },
                { formFieldId: null, fieldKey: 'transit_office_destino_code', valueText: elegida.code ?? '', valueJson: null },
                { formFieldId: null, fieldKey: 'transit_office_destino_name', valueText: elegida.name ?? '', valueJson: null },
              ])
              .then(() => onRefresh?.())
              .catch(() => {});
          }}
          disabled={readOnly}
        />
        {secretariasError && (
          <p className="mt-1 text-xs" style={{ color: 'var(--badge-danger-fg)' }}>
            {secretariasError}
          </p>
        )}
        {!destinoId && (
          <p className="mt-1 text-xs" style={{ color: 'var(--badge-danger-fg)' }}>
            Sin destino, el FUR no puede decir a dónde se traslada la cuenta.
          </p>
        )}
      </div>
    </WizardAccordion>
  ) : null;

  /**
   * Epic #12550 — explicación de a dónde llega el trámite según lo que trajo el RUNT. Solo en los
   * tipos que piden placa y con el vehículo ya identificado: antes de consultar no hay nada que decir.
   * «Ruta Corta» / «Ruta Larga» son nombres internos de operación y NO se muestran al gestor
   * (Samuel, 2026-09-17): el `data-ruta` queda para las pruebas.
   */
  const rutaChip = muestraDigitoPlaca && hasVehicleData ? (
    <p
      className="mb-3 text-xs opacity-70"
      data-testid="ruta-matricula"
      data-ruta={rutaCorta ? 'corta' : 'larga'}
    >
      {vehiculoConPlacaIct
        ? `El vehículo llega con la placa ${placaIct} enviada por la integración. Llegará al organismo listo para su decisión.`
        : rutaCorta
        ? 'El vehículo ya tiene placa asignada según el RUNT. Llegará al organismo listo para su decisión.'
        : 'El vehículo no tiene placa. El organismo de tránsito la asignará en Preasignación.'}
    </p>
  ) : null;

  const radicacionCard = muestraRadicacion && (hasVehicleData || secretariaAntesDeConsultar) ? (
    <>
        <div id="wizard-ot-radicacion">
        <WizardAccordion title="Organismo de Tránsito y Radicación" defaultOpen>
          {rutaChip}
          {organismoFijadoPorRunt ? (
            /* Epic #12550 — Ruta Corta: placa y organismo vienen del RUNT y no se editan. Sin
               selector de secretaría ni dígito: no hay nada que el gestor deba decidir aquí. */
            <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
              <div className="min-w-0">
                <span className={`mb-1 block ${WIZARD_LABEL}`}>Placa</span>
                <p
                  className="rounded-xl border border-dashed px-3 py-2 font-mono text-sm font-semibold tracking-widest opacity-90"
                  data-testid="ruta-corta-placa"
                >
                  {placaRunt || '—'}
                </p>
              </div>
              <div className="min-w-0">
                <span className={`mb-1 block ${WIZARD_LABEL}`}>Organismo de tránsito</span>
                <p
                  className="rounded-xl border border-dashed px-3 py-2 text-sm opacity-90"
                  data-testid="ruta-corta-organismo"
                >
                  {organismoRutaCorta}
                </p>
                <p className="mt-1 text-xs leading-tight opacity-70">
                  Los dos vienen del RUNT y no se pueden modificar.
                </p>
              </div>
            </div>
          ) : (
          <>
          <p className="text-xs opacity-70 mb-3">
            {secretariaAntesDeConsultar
              ? 'Selecciona la secretaría de DESTINO: es donde quedará radicada la cuenta y quien aprueba el trámite. Escógela antes de consultar el vehículo.'
              : rutaCorta
                ? 'El RUNT no reporta el organismo de tránsito del vehículo. Selecciona la secretaría donde se radicará el expediente.'
                : 'Selecciona la secretaría donde se radicará el expediente.'}
          </p>
          {/* Tres columnas en matrícula (secretaría · dígito · prioridad); una sola donde el trámite
              solo escoge organismo, para no dejar dos huecos con el campo estirado a un tercio. */}
          <div
            className={`mt-4 grid grid-cols-1 gap-4 ${muestraSelectorDigito ? 'lg:grid-cols-2' : ''}`}
          >
          <div className="min-w-0">
            <span className={`mb-1 block ${WIZARD_LABEL}`}>Secretaría de tránsito <span aria-hidden="true" className="text-destructive"><Icono nombre="asterisco" className="inline-block h-[0.6em] w-[0.6em] align-[0.3em]" /></span></span>
            <TransitOfficeSearchPicker
              offices={secretarias}
              valueId={transitOfficeId}
              onChange={(id) => {
                // NO invalida la consulta: se elige después de consultar y la consulta no se corrió
                // contra ningún organismo. Borrarla sería deshacer lo que el gestor acaba de hacer;
                // el id viaja a la creación desde aquí y allí se valida.
                setTransitOfficeId(id);
                setError(null);
                // Al cambiar de organismo la preferencia de dígito se reinicia (también la ya
                // anotada para la creación), o viajaría una preferencia que el organismo nuevo
                // quizá ni atiende.
                if (digitoPlaca) handleDigitoPlaca('');
                handleOrganismo(id);
              }}
              disabled={
                readOnly ||
                secretariasLoading ||
                secretarias.length === 0 ||
                placaFijaSecretaria !== null
              }
              loading={secretariasLoading}
              describedBy="consulta-secretaria-aviso"
            />
            {placaFijaSecretaria !== null && (
              <p
                className="mt-1.5 text-xs font-medium leading-tight"
                data-testid="secretaria-fijada-por-placa"
              >
                {`La placa ${placaFijaSecretaria} es del rango de este organismo; no se puede cambiar la secretaría.`}
              </p>
            )}
            {/* Aviso ámbar mientras falta: sin secretaría la consulta no se habilita, y el botón
                deshabilitado por sí solo no dice por qué. */}
            {!transitOfficeId && secretarias.length > 0 && (
              <p className="mt-1.5 text-xs font-medium leading-tight" style={{ color: 'var(--badge-warning-fg)' }}>
                Aún no has seleccionado la secretaría de tránsito.
              </p>
            )}
            {secretariasLoaded && secretarias.length === 0 && !secretariasError && (
              <p
                className="mt-1.5 text-xs font-medium leading-tight"
                style={{ color: 'var(--badge-warning-fg)' }}
                role="alert"
              >
                {SECRETARIA_LISTA_VACIA}
              </p>
            )}
            <p id="consulta-secretaria-aviso" className="mt-1 text-xs leading-tight opacity-70">
              {secretarias.length === 0 && secretariasLoaded
                ? SECRETARIA_LISTA_VACIA
                : SECRETARIA_LISTA_AVISO}
            </p>
            {secretariasError && (
              <p className="mt-1 text-xs leading-tight" style={{ color: 'var(--destructive)' }}>
                {secretariasError}
              </p>
            )}
          </div>

          {/* Dígito de preasignación (HU #10805) — la misma preferencia que el paso del FUR ofrece
              al radicar sin placa (`plate_preferred_last_digit`, ver PlacaPreasignadaSection), aquí
              declarada de entrada porque es donde la pone el diseño. Solo se ofrece si el organismo
              elegido tiene la ruta de preasignación activa para la compañía (HU #10806): con ella
              apagada el OT no asigna placa desde un rango y el dígito no tendría a quién guiar.
              Y solo en los tipos que PIDEN placa: en un radicado de cuenta el vehículo ya la tiene. */}
          {muestraSelectorDigito && (
          <div className="min-w-0">
            <label htmlFor="consulta-digito-placa" className={`mb-1 block ${WIZARD_LABEL}`}>
              {digitoPrimerNumeroPaso1 ? 'Dígito numérico de preferencia' : 'Dígito de preferencia'}
            </label>
            {/* AC2 (HU #10799) — con placa del RUNT no hay nada que preasignar: se dice, con la
                placa delante, en vez de dejar un selector apagado que parece un fallo. Es la misma
                salida temprana que hace el paso del FUR. */}
            {vehiculoConPlacaRunt ? (
              <p
                id="consulta-digito-placa-nota"
                className="mt-1 rounded-xl border border-dashed px-3 py-2 text-xs leading-tight opacity-80"
              >
                El vehículo ya tiene placa según el RUNT (
                <span className="font-mono font-semibold">{placaRunt}</span>
                ). No aplica la preasignación de placa.
              </p>
            ) : (
              <>
                {/* HU #11628 — el vacío deja de significar dos cosas a la vez: `''` es el placeholder
                    "todavía no decidido" (no seleccionable de vuelta una vez elegida otra opción) y
                    `'none'` es la elección explícita "sin preferencia". Solo estas dos difieren de un
                    dígito; el contrato persistido (`plate_preferred_last_digit`) sigue siendo dígito o
                    cadena vacía — la traducción ocurre en `handleDigitoPlaca`. */}
                <select
                  id="consulta-digito-placa"
                  value={digitoPlaca}
                  onChange={(e) => handleDigitoPlaca(e.target.value)}
                  disabled={readOnly || !transitOfficeId}
                  required={isPlateDigitDecisionRequired({
                    muestraDigitoPlaca: muestraSelectorDigito,
                    vehiculoConPlacaRunt,
                    transitOfficeId,
                    preasignacionActiva: true,
                  })}
                  aria-describedby="consulta-digito-placa-nota"
                  aria-invalid={digitoPlacaSinDecidir}
                  className={`${WIZARD_SELECT} disabled:opacity-60`}
                >
                  <option value="" disabled hidden>
                    Selecciona una opción
                  </option>
                  <option value="none">Sin preferencia</option>
                  {Array.from({ length: 10 }, (_, i) => (
                    <option key={i} value={String(i)}>
                      {/* D4 — en motos el dígito es el primer número de la placa. */}
                      {digitoPrimerNumeroPaso1 ? `Inicia en ${i}` : `Termina en ${i}`}
                    </option>
                  ))}
                </select>
                {/* Tres estados, porque un selector apagado (o sin decidir) sin explicación se lee
                    como un fallo: falta el organismo · sin decidir (bloquea Continuar) · disponible.
                    Epic #12550 — ya no hay «consultando» ni «sin inventario»: la Ruta Larga entra en
                    Preasignación con o sin rango del organismo. */}
                <p
                  id="consulta-digito-placa-nota"
                  role={digitoPlacaSinDecidir ? 'alert' : undefined}
                  className="mt-1 text-xs font-medium leading-tight"
                  style={{ color: digitoPlacaSinDecidir ? 'var(--badge-warning-fg)' : undefined, opacity: digitoPlacaSinDecidir ? 1 : 0.7 }}
                >
                  {!transitOfficeId
                    ? 'Elige primero la secretaría: es el organismo que asignará la placa.'
                    : digitoPlacaSinDecidir
                      ? 'Elige un dígito o indica que no tienes preferencia: es obligatorio para continuar.'
                      : grupoPlacaPaso1 === 'MOTOCARRO'
                        ? 'Indica el número con el que prefieres que empiece la placa del motocarro (ej. X23ABC). El OT lo tomará como guía al preasignar.'
                        : grupoPlacaPaso1 === 'MOTO'
                        ? 'Indica el número con el que prefieres que empiece la serie numérica de la moto (ej. ABCX2D o ABCX2). El OT lo tomará como guía al preasignar.'
                        : 'Indica el número en el que prefieres que termine la placa. El OT lo toma como guía: puede asignar una placa que termine en ese dígito u otra.'}
                </p>
              </>
            )}
          </div>
          )}

          </div>
          </>
          )}
        </WizardAccordion>
        </div>
    </>
  ) : null;

  return (
    // `pr-16` reserva el ancho del carril de consulta anclado a la derecha (propuesta).
    <div className="space-y-3 pr-16">
      {/* La consulta al RUNT tarda segundos. Hasta ahora la única señal era el rótulo del botón, que
          se pierde en cuanto la atención se va a otra parte de la pantalla; la propuesta cubre la
          espera con la escena del vehículo y dice ante quién se está esperando.

          Cuelga de `persisting` y NO de `loading`: `loading` incluye `preflightLoading`, que también
          se enciende cuando el pre-vuelo se recarga solo al abrir el paso. Con eso el velo salía en
          cada entrada al asistente sin que nadie hubiera pulsado nada. `persisting` solo lo levanta
          el gestor al consultar. El rótulo del botón sigue usando `loading`: ahí sí interesa que se
          vea ocupado por cualquier motivo. */}
      {persisting && <CarLoaderModal mode="runt" />}
      <WizardHelpRail
        procedureTypeCode={tipoCodigo}
        transitOfficeId={transitOfficeId || undefined}
      />

      {/* 1ª tarjeta: Configuración del Trámite.

          ADR-0050 — antes eran tres tarjetas fijas (Matrícula / Traspaso / «Otros Trámites · aún no
          disponible») y confirmar el cambio navegaba a `/tramites/nuevo/matricula_inicial`, que no
          es un `code` del catálogo: la ruta respondía «trámite no disponible». Ahora el tipo se elige
          en `/tramites/nuevo` contra el catálogo, así que aquí se muestra el que se eligió y el
          cambio devuelve al selector, donde están los veintiún tipos y no tres literales. */}
      <WizardAccordion title="Configuración del Trámite" defaultOpen>
        <p className="mb-3 text-xs opacity-70">
          Trámite principal que se radicará con este expediente.
        </p>
        <div className="mt-4 flex flex-wrap items-center justify-between gap-3">
          <div
            className="min-w-0 flex-1 rounded-xl border p-3.5"
            style={{
              borderColor: 'var(--color-flit-brand)',
              background: 'var(--badge-info-bg)',
              boxShadow: '0 0 0 3px color-mix(in srgb, var(--color-flit-brand) 15%, transparent)',
            }}
            aria-current="step"
          >
            <p className="text-xs font-semibold" style={{ color: 'var(--color-flit-brand)' }}>
              {tipoNombre}
            </p>
            <p className="mt-0.5 text-xs opacity-70">
              {isVin
                ? 'Se identifica por VIN: el vehículo aún no tiene placa.'
                : 'Se identifica por placa y documento del propietario.'}
            </p>
          </div>
          {/* Cambiar de tipo solo tiene sentido mientras el trámite no existe: después no hay nada
              que migrar, y las validaciones y documentos ya cuelgan del tipo elegido. */}
          {deferred && !readOnly && (
            <button
              type="button"
              onClick={() => setPendingTipo('__selector__')}
              className="shrink-0 rounded-xl border px-4 py-2 text-xs font-semibold focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 hover:border-flit-brand"
            >
              Cambiar tipo
            </button>
          )}
        </div>
      </WizardAccordion>
      {/* Donde el organismo es el DESTINO del trámite, la elección va ANTES de la consulta: no
          depende del vehículo y es requisito para gastarla. En matrícula la tarjeta sigue abajo,
          después de identificar el vehículo, que es el orden del diseño. */}
      {secretariaAntesDeConsultar && radicacionCard}

      {/* Aviso NO bloqueante (ver efecto arriba): el gestor lo cierra y sigue con la radicación —
          "Vehículo sin prenda registrada" ya no impide continuar, solo informa. */}
      {avisoPrendaAusenteOpen && prendaAusenteCheck && (
        <WizardModal
          title={prendaAusenteCheck.label}
          onClose={() => setAvisoPrendaAusenteOpen(false)}
        >
          <InlineAlert tone="warning">{prendaAusenteCheck.message}</InlineAlert>
          <div className="mt-4 flex justify-end">
            <button
              type="button"
              onClick={() => setAvisoPrendaAusenteOpen(false)}
              className="px-4 py-2 rounded-xl text-xs font-semibold text-white"
              style={{ background: WIZARD_CTA_GRADIENT }}
            >
              Entendido
            </button>
          </div>
        </WizardModal>
      )}

      {/* 2ª tarjeta: Consulta del Vehículo. En la propuesta la consulta tiene su propia tarjeta,
          con el identificador y el CTA en una línea. Los campos son los que pide cada modalidad:
          el VIN en matrícula; placa, tipo y número de documento del propietario en traspaso. */}
      <WizardAccordion title="Consulta del Vehículo" defaultOpen>
        {/* ADR-0050 — el texto lo nombra el TIPO, no la rama de entrada. Con `isVin` como única
            bifurcación, todo lo que no entra por VIN heredaba el copy de traspaso: un cambio de
            carrocería anunciaba «antes de iniciar el traspaso». */}
        <p className="text-xs opacity-70 mb-3">
          {isVin
            ? 'Validamos el VIN o la placa del vehículo en el RUNT antes de configurar el trámite.'
            : `Validamos la placa y el propietario en el RUNT antes de iniciar ${nombreDelTramite(tipoNombre)}.`}
        </p>

        {isVin ? (
        <div className="mt-4">
          <label htmlFor="consulta-vin" className={WIZARD_LABEL}>
            Número VIN
          </label>
          {/* Campo y botón en su propia fila (items-center): el aviso de serie va DEBAJO de la
              fila, así no empuja el botón «Consultar RUNT» fuera de la línea del campo. */}
          <div className="mt-1 flex flex-wrap items-center gap-4">
            <div className="min-w-0 max-w-md flex-1">
              <input
                id="consulta-vin"
                type="text"
                value={vin}
                onChange={(e) => {
                  setVin(sanitizeVinOSerie(e.target.value));
                  invalidatePreview();
                }}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') void handleRun();
                }}
                disabled={readOnly}
                aria-describedby={clasificarVinOSerie(vin.trim()) === 'serie' ? 'consulta-vin-serie-aviso' : undefined}
                className={`${inputClass} disabled:opacity-60`}
                placeholder="Ej. LZWCDAGA4SC802801"
              />
            </div>
            {!readOnly && consultButton}
          </div>
          {clasificarVinOSerie(vin.trim()) === 'serie' && (
            <p
              id="consulta-vin-serie-aviso"
              data-testid="consulta-vin-serie-aviso"
              className="mt-1 text-xs leading-tight opacity-70"
            >
              Se consultará como número de serie.
            </p>
          )}
        </div>
        ) : (
          /* Traspaso — Placa | Tipo doc | Nº documento | Consultar RUNT.
             Hotfix: el tipo de documento del propietario SIEMPRE es visible (también con Kyverum).
             Rejilla de 12: 3 + 2 + 4 + 3 = 12. */
          <div className="mt-4 grid grid-cols-1 items-end gap-4 lg:grid-cols-12">
            <div className="min-w-0 lg:col-span-3">
              <label htmlFor="consulta-plate" className={WIZARD_LABEL}>
                Placa del vehículo
              </label>
              <input
                id="consulta-plate"
                type="text"
                value={plate}
                onChange={(e) => {
                  setPlate(sanitizePlate(e.target.value));
                  invalidatePreview();
                }}
                disabled={readOnly}
                className={`mt-1 ${inputClass} font-semibold uppercase tracking-[0.14em] placeholder:font-normal placeholder:normal-case placeholder:tracking-normal disabled:opacity-60`}
                placeholder="Ej. XYR010"
              />
            </div>
            <div className="min-w-0 lg:col-span-2">
              <label htmlFor="consulta-owner-doc-type" className={WIZARD_LABEL}>
                Tipo documento propietario
              </label>
              <select
                id="consulta-owner-doc-type"
                value={ownerDocType}
                onChange={(e) => {
                  const next = e.target.value as ActorDocumentType;
                  setOwnerDocType(next);
                  setOwnerDocNumber((n) => sanitizeDocNumber(n, next));
                  invalidatePreview();
                }}
                disabled={readOnly || ownerDocLocked}
                className={`mt-1 ${WIZARD_SELECT} disabled:opacity-60`}
              >
                {DOC_TYPES.map((t) => (
                  <option key={t} value={t}>
                    {t}
                  </option>
                ))}
              </select>
            </div>
            <div className="min-w-0 lg:col-span-4">
              <label htmlFor="consulta-owner-doc-number" className={WIZARD_LABEL}>
                Número documento del propietario
              </label>
              <input
                id="consulta-owner-doc-number"
                type="text"
                value={ownerDocNumber}
                onChange={(e) => {
                  setOwnerDocNumber(sanitizeDocNumber(e.target.value, ownerDocType));
                  invalidatePreview();
                }}
                disabled={readOnly}
                readOnly={ownerDocLocked}
                aria-describedby={ownerDocLocked ? 'consulta-owner-doc-locked' : undefined}
                className={`mt-1 ${inputClass} disabled:opacity-60 ${
                  ownerDocLocked ? 'cursor-not-allowed bg-secondary' : ''
                }`}
                placeholder="Ingresa el número de documento propietario"
              />
            </div>
            {!readOnly && (
              <div className="min-w-0 lg:col-span-3 [&_button]:w-full">{consultButton}</div>
            )}
          </div>
        )}

        {/* Notas de los campos de arriba: a lo ancho de la tarjeta, no dentro de una columna. */}
        {(ownerDocLocked || ownerDocTypeSuggested) && (
          <div className="mt-3 space-y-1.5">
            {ownerDocLocked && (
              <p id="consulta-owner-doc-locked" className="text-xs leading-tight opacity-70">
                Tu compañía solo tramita vehículos propios, así que el propietario queda fijo en su
                NIT y no se puede editar durante el trámite.
              </p>
            )}
            {ownerDocTypeSuggested && (
              <p className="text-xs leading-tight opacity-70">
                No se encontró el vehículo en RUNT. Si es maquinaria o remolque, verifica el tipo de
                documento del propietario (p. ej. NIT) y vuelve a consultar.
              </p>
            )}
          </div>
        )}

        {hasVehicleData && (
          <div className="mt-4">
            <VehicleDataCard
              fieldValues={fieldValues}
              bare
              validadoEnRunt
              layout="pdf"
              // Epic #12550 — con placa del RUNT el organismo también viene del RUNT y no se edita.
              onEditOrganismo={
                isVin && !vehiculoConPlacaRunt
                  ? () => {
                      const el = document.getElementById('wizard-ot-radicacion');
                      el?.scrollIntoView({ behavior: 'smooth', block: 'start' });
                      const input = el?.querySelector('input');
                      if (input instanceof HTMLElement) input.focus();
                    }
                  : undefined
              }
            />
          </div>
        )}
      </WizardAccordion>

      {/* 3ª tarjeta: Organismo de Tránsito y Radicación (HU #11199 — solo matrícula y solo mientras
          el trámite no existe). La propuesta le da tarjeta propia después de la consulta: es una
          decisión de radicación, no un parámetro más del vehículo. */}
      {/* Tras la consulta: dónde se radica es una decisión sobre un vehículo YA identificado, y ese
          es el orden del diseño. `/preflight-preview` acepta consultar sin organismo; el requisito
          vive en la creación (`CreateFromConsultaCommand`) y, en pantalla, en el gate de
          "Continuar y guardar". */}
      {/* Donde el organismo es el DESTINO del trámite la tarjeta se pinta ANTES de consultar: no
          depende del vehículo, y es requisito para gastar la consulta. */}
      {!secretariaAntesDeConsultar && radicacionCard}

      {/* Traslado de cuenta: el destino se elige sobre un vehículo ya identificado. */}
      {destinoCard}

      {/* Traspaso: Organismo de Tránsito del RUNT (read-only). En matrícula el organismo se elige
          en la tarjeta de radicación de arriba; en traspaso viene del RUNT y es de solo lectura. */}
      {!isVin && hasVehicleData && transitOfficeNombreTraspaso && (
        <div id="wizard-ot-traspaso">
        <WizardAccordion title="Organismo de Tránsito" defaultOpen>
          <p className="text-[13px] leading-snug opacity-70">
            Se toma automáticamente de la matrícula registrada en RUNT.
          </p>
          <div className="mt-4 min-w-0">
            <span className={`mb-1.5 block ${WIZARD_LABEL}`}>Secretaría de tránsito (RUNT)</span>
            <div
              className="flex h-[42px] items-center rounded-xl border px-3"
              style={{ borderColor: 'var(--border)', background: 'var(--surface-sunken)' }}
              role="status"
              aria-label={`Secretaría de tránsito: ${transitOfficeNombreTraspaso}`}
            >
              <span className="truncate text-xs font-semibold" style={{ color: 'var(--color-flit-primary)' }}>
                {transitOfficeNombreTraspaso}
              </span>
            </div>
            <p className="mt-1 text-xs leading-tight opacity-70">
              Campo no editable · Convenio activo con FLIT
            </p>
          </div>
        </WizardAccordion>
        </div>
      )}

      {/* El aviso del paso 1 era un párrafo naranja suelto: sin superficie, sin icono y con #FF4E00
          como color de texto (≈3.5:1, por debajo del 4.5:1 que exige AA). `InlineAlert` es el patrón
          vigente y ya trae tono, icono y los tokens de badge que sí cumplen contraste. */}
      {error && <InlineAlert tone={errorTone}>{error}</InlineAlert>}

      {/* AC1/AC2 (HU #10882) — bloqueo de duplicidad: ya hay un trámite en curso para este
          VIN/placa (409 DUPLICATE_ACTIVE_PROCEDURE del preflight, HU #10876). "Retomar" abre
          ese trámite existente en vez de continuar este borrador duplicado. */}
      {duplicateInstanceId && (
        <div ref={avisoDuplicadoRef}>
          <InlineAlert
            tone="warning"
            title="Ya existe un trámite en curso para este vehículo"
            action={
              <button
                type="button"
                onClick={handleRetomarDuplicado}
                className="shrink-0 rounded-xl px-4 py-2 text-xs font-semibold text-white focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
                style={{ background: 'var(--gradient-action)' }}
                aria-label="Retomar el trámite existente"
              >
                Retomar
              </button>
            }
          >
            Puedes retomarlo en vez de abrir uno nuevo para la misma placa o VIN.
          </InlineAlert>
        </div>
      )}

      {/* AC1/AC2 (HU #10884) — bloqueo DURO "vehículo ya matriculado": el RUNT reporta el vehículo
          ACTIVO (AC1), ya hay una matrícula APROBADA en FLIT para el mismo VIN (AC1), o el RUNT no
          respondió el estado (AC2, "RUNT sin dato"). 422 VEHICLE_STATE_INVALID_FOR_TYPE del preflight
          (CF-03, HU #10877). Sin acción de continuar: no es subsanable. */}
      {vehicleStateBlock && !forzarModalOpen && (
        <InlineAlert tone="error">
          {vehicleStateBlockMessage(vehicleStateBlock.vehicleStatus)}
        </InlineAlert>
      )}
      {vehicleStateBlock && forzarModalOpen && (
        <ForzarMatriculaModal
          block={vehicleStateBlock}
          busy={forzarBusy}
          error={forzarError}
          onForzar={() => void handleForzarMatricula()}
          onTraspaso={() => void handleIrATraspaso()}
          onCancel={() => setForzarModalOpen(false)}
        />
      )}

      {/* Datos consolidados del vehículo. Solo traspaso: es el asistente de la propuesta que los
          saca a un acordeón propio (en matrícula van dentro de la tarjeta de consulta). Abierto de
          entrada —es el resultado de la consulta, lo que el gestor viene a ver—.

          Aparece SOLO cuando hay datos. Antes se pintaba siempre, con una píldora "Pendiente" y una
          frase pidiendo consultar: una sección vacía que ocupaba sitio para repetir lo que la
          tarjeta de arriba ya dice, con su botón al lado. Es andamio, no información — y en
          matrícula, donde estos mismos datos viven dentro de la tarjeta de consulta, no aparece
          nada hasta consultar. Las dos modalidades se comportan ya igual. */}

      {mostrarPazSalvo && (
        <label
          className="flex items-start gap-2.5 rounded-2xl border p-4 bg-card"
          style={{ borderColor: 'var(--badge-warning-border)', background: 'var(--badge-warning-bg)' }}
        >
          <input
            type="checkbox"
            checked={pazSalvoConfirmado}
            onChange={(e) => void handlePazSalvo(e.target.checked)}
            disabled={readOnly || pazSalvoSaving}
            className="mt-0.5 h-4 w-4 max-lg:h-6 max-lg:w-6 shrink-0 accent-flit-brand disabled:opacity-60"
          />
          <span className="text-xs">
            <span className="font-semibold">Confirmo paz y salvo de impuesto vehicular</span>
            <span className="mt-0.5 block opacity-60">
              No pudimos verificar el impuesto vehicular en línea. Confirma que el vehículo
              está al día para poder continuar.
            </span>
          </span>
        </label>
      )}

      {/* Semáforo de requisitos. Abierto de entrada y con el resultado global en la cabecera: es lo
          que decide si el trámite puede seguir, así que plegado tiene que seguir diciéndolo. */}
      {(hasVehicleData || !!effectivePreflight) && (
        <WizardAccordion
          title="Diagnóstico de Requisitos Previos"
          defaultOpen
          badge={
            preflightOverall(effectivePreflight?.overall) ? (
              <StatusBadge
                label={preflightOverall(effectivePreflight?.overall)!.label}
                tone={preflightOverall(effectivePreflight?.overall)!.tone}
              />
            ) : null
          }
        >
          <PreflightPanel
            snapshot={effectivePreflight}
            loading={loading}
            onRun={() => void handleRun()}
            riesgoAceptado={riesgoAceptado}
            onToggleRiesgo={(v) => void handleRiesgo(v)}
            saving={riesgoSaving}
            showRunButton={false}
            bare
            onIniciarTraspaso={isVin ? handleIniciarTraspaso : undefined}
            esMigrado={esMigrado}
          />
        </WizardAccordion>
      )}

      {/* Cambio de tipo de trámite: el MISMO modal selector que abre "Nuevo trámite" en /tramites
          (`Modal` atom + `NuevoTramiteSelector`, con los veintiún tipos del catálogo), no una
          confirmación de texto que navega a una vista aparte. Antes "Sí, elegir otro" hacía
          `router.push('/tramites/nuevo')` — eso SÍ deja el wizard y aterriza en una pantalla propia
          (título, contenedor, todo distinto), que es justo lo que se veía como "otra vista" en vez
          de un modal. Elegir un tipo aquí sigue navegando —no hay trámite persistido del que
          migrar (`deferred`), así que el destino es un borrador nuevo del tipo elegido— pero el
          selector se ve exactamente igual que en el resto del producto. */}
      <Modal
        open={!!pendingTipo}
        onClose={() => setPendingTipo(null)}
        title="Nuevo trámite"
        titleClassName="text-[22px] font-bold text-flit-brand dark:text-flit-brand"
        description="Se actualizarán las validaciones y los documentos requeridos, y se perderá lo capturado en este paso."
        size="xl"
      >
        <NuevoTramiteSelector
          tituloEnContenedor
          onElegir={(code) => {
            setPendingTipo(null);
            router.push(`/tramites/nuevo/${encodeURIComponent(code)}`);
          }}
          onCancelar={() => setPendingTipo(null)}
        />
      </Modal>
    </div>
  );
}

/**
 * Renderiza el cuerpo del paso según modalidad+key. El sidebar ya manda el
 * status; aquí solo se elige el componente de captura/consulta del paso.
 */
function StepBody({
  step,
  familia,
  caps,
  tipoNombre,
  tipoCodigo,
  instanceId,
  instanceStatus,
  improntaGeneracionHabilitada = true,
  preflight,
  preflightLoading,
  onRunPreflight,
  onRefresh,
  stepFormRef,
  prendaFormRef,
  onActorsConsultationGateChange,
  onEscrituraRepresentanteGateChange,
  onCamaraComercioGateChange,
  onCamposRequeridosGateChange,
  rotulosActores,
  onIrAActores,
  resolverEdicionResumen,
  identityOperable = false,
  identityApproved = false,
  firmaExenta = false,
  vaultCoveredPartes = [],
  rnmcEnabled = false,
  esMigrado = false,
  prendaDocumentRequired = true,
  prendaOmitAllowed,
  runtReportaGravamen,
  onPrendaDocumentGateChange,
  deferredFamily,
  onSimultaneosGateChange,
  seedVin,
  seedPlaca,
  onPreviewDone,
  onPendingFieldValues,
  prioritario = false,
  onPrioritarioChange,
  onTipoServicioGateChange,
  onDigitoPlacaGateChange,
  onSecretariaListaGateChange,
  paqueteDocsStatus = 'idle',
  onPaqueteStatusChange,
  onMarkDirty,
}: {
  step: WizardStep;
  /** HU #15307 — familia del tipo, para el permiso de cotizar en el Resumen. */
  familia: ProcedureFamily;
  /** ADR-0050 — capacidades del tipo; deciden lo que antes decidía la modalidad. */
  caps: CapacidadesEfectivas;
  /** Nombre del tipo en el catálogo. */
  tipoNombre: string;
  /** `code` del tipo en el catálogo. */
  tipoCodigo: string;
  instanceId: string | null;
  /** Para remount del paso FUR tras Preparar y mostrar adjuntos generados. */
  instanceStatus?: InstanceStatus | null;
  /** HU #13403 — false ⇒ la impronta no se genera automáticamente; se carga a mano. */
  improntaGeneracionHabilitada?: boolean;
  /** CF-02 — modalidad en curso cuando el trámite AÚN no existe (paso 1 desacoplado). */
  deferredFamily?: ProcedureFamily | WizardModalidad;
  seedVin?: string;
  seedPlaca?: string;
  /** CF-02 — resultado de la consulta desacoplada: habilita "Continuar" (que crea el trámite). */
  onPreviewDone?: (consulta: PendingConsulta | null) => void;
  /** CF-02 — condiciones marcadas en el paso 1 antes de existir el trámite; se guardan al crearlo. */
  onPendingFieldValues?: (items: { fieldKey: string; valueText: string }[]) => void;
  /** HU #10536 — marca de prioridad del paso 1; se aplica al crear el trámite. */
  prioritario?: boolean;
  onPrioritarioChange?: (value: boolean) => void;
  /** Gate Continuar: tipo de servicio elegido en requisitos (empresa vinculadora opcional, Bug #13194). */
  onTipoServicioGateChange?: (ok: boolean) => void;
  /** HU #11628 — Gate Continuar: dígito de preferencia de placa declarado (dígito o "sin preferencia"). */
  onDigitoPlacaGateChange?: (ok: boolean) => void;
  /** HU #12351 AC4 — Gate Continuar: lista efectiva de OT no vacía cuando el trámite elige secretaría. */
  onSecretariaListaGateChange?: (ok: boolean) => void;
  preflight: PreflightSnapshot | null;
  preflightLoading: boolean;
  onRunPreflight: () => Promise<void>;
  onRefresh: () => void;
  stepFormRef: RefObject<WizardStepFormHandle | null>;
  prendaFormRef: RefObject<WizardStepFormHandle | null>;
  /** Gate Continuar en pasos de actores (consulta RUNT/RUES exitosa). */
  onActorsConsultationGateChange?: (ready: boolean, partesPendientes: string[]) => void;
  /** Gate Continuar: escritura del representante legal fuera del directorio ya adjunta (o no aplica). */
  onEscrituraRepresentanteGateChange?: (ready: boolean) => void;
  onCamaraComercioGateChange?: (ready: boolean) => void;
  /** Gate Continuar: campos obligatorios de las partes del paso de actores ya completos. */
  onCamposRequeridosGateChange?: (ready: boolean) => void;
  /**
   * Cómo llama el catálogo a cada parte (`rotulosDeActores`). Lo calcula la shell, que es quien tiene
   * TODOS los pasos: el resumen necesita los rótulos de partes que su propio paso no captura.
   */
  rotulosActores?: Partial<Record<ActorRol, string>>;
  /** HU #11666 — navega al paso de actores de una parte (acción correctiva de los motivos de no envío). */
  onIrAActores?: (parte: BiometricParte) => void;
  /** Botón «Editar» de las tarjetas del Resumen (solo en borrador editable). */
  resolverEdicionResumen?: ResolverEdicion;
  /** FEATURE 05 — el RNMC aplica al trámite: los actores muestran la fecha de expedición. */
  rnmcEnabled?: boolean;
  /** Migración V1→V2 — el trámite viene de V1; el paso de consulta lo explica en el pre-vuelo. */
  esMigrado?: boolean;
  /** Compañía+OT: certificado de prenda obligatorio (default) u opcional. */
  prendaDocumentRequired?: boolean;
  /**
   * Feature #13110 / HU #13778 — el servidor resuelve si se ofrece «Omitir prenda»
   * (`prendaOmitAllowed`). Sin `true` no se ofrece, en ningún tipo ni política del OT.
   */
  prendaOmitAllowed?: boolean;
  /** HU #13778 — señal única de gravamen del servidor (GET /wizard `runtReportaGravamen`). */
  runtReportaGravamen?: boolean;
  /** Gate Continuar: certificado de prenda listo (o no exigible). */
  onPrendaDocumentGateChange?: (ready: boolean) => void;
  /** Gate Continuar: trámites simultáneos con valor + adjunto (o ninguno activo). */
  onSimultaneosGateChange?: (ready: boolean) => void;
  /**
   * HU #10350 — borrador finalizado: aunque el wizard esté en solo lectura para los datos, el paso
   * de Identidad debe seguir operable (iniciar/compartir/refrescar Kyverum) porque la validación del
   * cliente es justamente lo que se está esperando. Reabre la captura SOLO para la biométrica.
   */
  identityOperable?: boolean;
  /** Identidad aprobada (deriva del estado server-driven). Con identidad pendiente, el paso FUR
   * informa que el FUR/firma se generarán automáticamente, en vez de empujar la generación manual. */
  identityApproved?: boolean;
  /** Matrícula por preasignación sin placa: el trámite se envía sin firma (lo decide el backend). */
  firmaExenta?: boolean;
  /** HU #10646 — partes (NIT) cubiertas por la firma electrónica del baúl (señal capturada del outcome
   * `firma_baul` de ensureIdentity). BiometricStep pinta el estado "cubierto por el baúl" para ellas. */
  vaultCoveredPartes?: BiometricParte[];
  /** Feature #11066 — estado de pre-generación del paquete al entrar al paso FUR. */
  paqueteDocsStatus?: 'idle' | 'loading' | 'ready' | 'error';
  onPaqueteStatusChange?: (status: 'idle' | 'loading' | 'ready' | 'error') => void;
  /** Feature #11066 — marca dirty en el shell (p.ej. checklist de docs editado). */
  onMarkDirty?: () => void;
}) {
  // ADR-0050 / CFD-09 — el cuerpo del paso lo decide el SectionRendererRegistry a partir del
  // `section_type` que el tipo declara, no de la clave del paso. Antes este switch solo conocía las
  // siete claves de matrícula y traspaso, así que un paso de otra familia —`propietario`, `prenda`—
  // caía en el default y no pintaba nada. Las claves heredadas siguen resolviéndose para los
  // expedientes cuyo estado aún no trae `sectionType`.
  //
  // Los datos comerciales dejaron de tener paso propio: viven en Requisitos. La clave `comercial`
  // solo puede llegar desde un borrador antiguo que quedó apuntando ahí — el registry la normaliza
  // a `documentos`.
  // Modo de carga de docs: vive aquí para pintar el toggle en la cabecera del acordeón
  // (prototipo Lovable: título | OCR badge + Carga Individual/Masiva | chevron).
  const [docUploadMode, setDocUploadMode] = useState<DocumentUploadMode>('individual');
  // Causal de la cancelación de matrícula. Vive aquí, y no en la tarjeta, porque quien la necesita
  // es el checklist de al lado: cambiarla cambia los documentos obligatorios.
  const [causalCancelacion, setCausalCancelacion] = useState<CancelacionCausal | null>(null);
  const modalidadUi = modalidadPorEntrada(caps);

  switch (resolveStepBody(step)) {
    // Consulta inicial: VIN (matrícula) o placa+propietario (traspaso).
    // Persiste el identificador en field_values ANTES de correr el preflight,
    // de lo contrario el backend consulta RUNT sin datos (DS-4B-1).
    case 'consulta':
      return (
        <ConsultaStep
          step={step}
          caps={caps}
          tipoNombre={tipoNombre}
          tipoCodigo={tipoCodigo}
          instanceId={instanceId}
          preflight={preflight}
          preflightLoading={preflightLoading}
          onRunPreflight={onRunPreflight}
          onRefresh={onRefresh}
          deferredFamily={deferredFamily}
          seedVin={seedVin}
          seedPlaca={seedPlaca}
          onPreviewDone={onPreviewDone}
          onPendingFieldValues={onPendingFieldValues}
          prioritario={prioritario}
          onPrioritarioChange={onPrioritarioChange}
          esMigrado={esMigrado}
          onDigitoPlacaGateChange={onDigitoPlacaGateChange}
          onSecretariaListaGateChange={onSecretariaListaGateChange}
        />
      );

    // Paso 2 de ambas modalidades = Datos y Documentos del Trámite.
    // Traspaso: Comercial primero; Prenda a ancho completo.
    // MI: Tipo de servicio solo, luego Prenda, luego Gestión de documentos.
    //
    // `prenda` cae aquí a propósito: la decisión de gravamen de los tipos prendarios dejó de tener
    // paso propio y se captura dentro de Requisitos, como en traspaso y en matrícula. La clave solo
    // puede llegar desde un borrador abierto antes del cambio, y encuentra sus datos donde ahora
    // viven en vez de toparse con un paso que ya no existe.
    case 'prenda':
    case 'documentos': {
      // HU #12727 (D.1) — Observaciones comparte fila con Prenda cuando esta sección existe.
      const muestraSeccionPrenda =
        caps.pideValorComercial ||
        ((caps.permitePrendaComplementaria || esTipoDePrenda(tipoCodigo)) &&
          !esCancelacionDeMatricula(tipoCodigo));
      const observacionesAccordion = (
        <WizardAccordion
          title="Observaciones del trámite"
          defaultOpen
          level="h3"
          className="h-full min-w-0"
        >
          <TramiteObservacionesField instanceId={instanceId} hideCardWrapper />
        </WizardAccordion>
      );

      return (
        <div className="space-y-3">
          {caps.pideValorComercial ? (
            <>
              <WizardAccordion
                title="Datos Comerciales"
                subtitle="Avalúo de referencia y condiciones económicas del traspaso."
                defaultOpen
                level="h3"
                keepMounted
              >
                <CommercialForm
                  key="comercial-en-requisitos"
                  ref={stepFormRef}
                  instanceId={instanceId}
                  onSaved={onRefresh}
                  hideHeader
                  embeddedInWizard
                />
              </WizardAccordion>

              {(() => {
                const gravamen = preflight?.checks?.find((c) => c.key === 'gravamenes');
                const runtHasPrendaInfo = gravamen?.status === 'warn';
                const esPuerta = caps.prendaEsPuerta;
                return (
                  <WizardAccordionRow defaultOpen>
                    <div className="grid grid-cols-1 items-stretch gap-3 lg:grid-cols-2">
                      <WizardAccordion
                        title="Asignación de Prenda / Limitación a la Propiedad"
                        level="h3"
                        className="h-full min-w-0"
                        keepMounted
                      >
                        <PrendaForm
                          ref={prendaFormRef}
                          instanceId={instanceId}
                          onSaved={onRefresh}
                          embeddedInWizard
                          modalidad={esPuerta ? 'traspaso' : 'matricula_inicial'}
                          decisions={
                            esPuerta ? traspasoDecisions(prendaOmitAllowed) : undefined
                          }
                          documentRequired={prendaDocumentRequired}
                          omitAllowed={prendaOmitAllowed}
                          onDocumentGateChange={onPrendaDocumentGateChange}
                          runtHasGravamen={runtHasPrendaInfo}
                          runtReportaGravamen={runtReportaGravamen}
                          runtGravamenMessage={gravamen?.message}
                          hideHeader
                        />
                      </WizardAccordion>
                      {observacionesAccordion}
                    </div>
                  </WizardAccordionRow>
                );
              })()}
            </>
          ) : (
            <>
              {/* Solo donde el vehículo se matricula por primera vez (tipo de servicio, casilla 18).
                  `modalidadUi` vale 'traspaso' para TODO lo que entra por placa — incluida la familia
                  OTROS — así que sin este gate el selector no aplica y no debe montarse. */}
              {caps.entraPorVin && (
                <WizardAccordion title="Tipo de servicio del vehículo" defaultOpen level="h3">
                  <DeclaracionesTramite
                    instanceId={instanceId}
                    modalidad={modalidadUi}
                    onChanged={() => {
                      onMarkDirty?.();
                      onRefresh?.();
                    }}
                    onTipoServicioGateChange={onTipoServicioGateChange}
                    hideTransformaciones
                    noCardWrapper
                  />
                </WizardAccordion>
              )}

              {/* ADR-0050 — la prenda COMPLEMENTARIA solo existe donde el expediente acumula
                  trámites (art. 5.1.8). En la familia OTROS o el tipo ES de prenda —y entonces la
                  prenda es el trámite— o no hay gravamen que declarar. Ofrecerlo aquí dejaba salir
                  un duplicado de tarjeta con una prenda encima.

                  El tipo prendario entra por la MISMA tarjeta: la prenda vive dentro de Requisitos,
                  igual que en traspaso y en matrícula. Antes tenía un paso propio («Decisión de
                  prenda»), y eso hacía que el único trámite cuyo objeto ES el gravamen fuera
                  también el único que lo capturaba fuera de Requisitos. */}
              {/* La cancelación de matrícula NO lleva ni prenda ni transformaciones, aunque su
                  familia (MATRICULAS) acumule: saca el vehículo del registro, y una limitación a la
                  propiedad —o un cambio de color— sobre una matrícula que se cancela es una
                  contradicción. La regla la declara el tipo en su `gate_profile` (DDL 93) y de ahí
                  la leen el servidor y las capacidades; aquí se repite a propósito, porque un
                  borrador abierto ANTES de esa declaración conserva el perfil congelado en su
                  snapshot y seguiría viendo las dos secciones hasta cerrarse. */}
              {(caps.permitePrendaComplementaria || esTipoDePrenda(tipoCodigo)) &&
                !esCancelacionDeMatricula(tipoCodigo) &&
                (() => {
                  const gravamen = preflight?.checks?.find((c) => c.key === 'gravamenes');
                  const esPuerta = caps.prendaEsPuerta;
                  // El tipo prendario NO ofrece elegir: la acción la eligió quien eligió el trámite.
                  // Con una sola decisión, `PrendaForm` sustituye el selector por la afirmación de lo
                  // que va a pasar y pide solo lo que hay que capturar (acreedor y certificado).
                  const decisionesDelTipo = decisionesDelTipoDePrenda(tipoCodigo);
                  // El certificado del acto que se radica no depende del opt-out del OT: el gate del
                  // servidor lo exige siempre en estos tipos, así que rotularlo «Opcional» aquí sería
                  // prometer algo que la radicación no cumple.
                  const documentoObligatorio =
                    prendaDocumentRequired || esPrendaDeAccionUnica(tipoCodigo);
                  return (
                    <WizardAccordionRow defaultOpen>
                      <div className="grid grid-cols-1 items-stretch gap-3 lg:grid-cols-2">
                        <WizardAccordion
                          title="Asignación de Prenda / Limitación a la Propiedad"
                          defaultOpen
                          level="h3"
                          className="h-full min-w-0"
                          keepMounted
                        >
                          <PrendaForm
                            ref={prendaFormRef}
                            instanceId={instanceId}
                            onSaved={onRefresh}
                            embeddedInWizard
                            modalidad={esPuerta ? 'traspaso' : 'matricula_inicial'}
                            decisions={
                              decisionesDelTipo ??
                              (esPuerta
                                ? traspasoDecisions(prendaOmitAllowed)
                                : undefined)
                            }
                            documentRequired={documentoObligatorio}
                            omitAllowed={prendaOmitAllowed}
                            exigeEntidadLevantamiento={esPrendaDeAccionUnica(tipoCodigo)}
                            // ADR-0055/HU #12130 (AC1/AC2) — solo PRENDA_INSCRIPCION/LEVANTAMIENTO_PRENDA
                            // admiten declarar la acción complementaria en la misma radicación.
                            permiteAccionComplementaria={permiteAccionComplementaria(tipoCodigo)}
                            onDocumentGateChange={onPrendaDocumentGateChange}
                            runtHasGravamen={gravamen?.status === 'warn'}
                            runtReportaGravamen={runtReportaGravamen}
                            runtGravamenMessage={gravamen?.message}
                            // HU #12131 (AC1/AC2) — el check ya corrió (existe en la respuesta) y no
                            // encontró gravamen: `runtAvisoGravamenVariant` solo devuelve variante para
                            // los tipos de UNA sola decisión de prenda (Inscribir/Levantar), que es
                            // justo el alcance de esta HU.
                            runtGravamenChecked={gravamen !== undefined}
                            runtAvisoVariant={runtAvisoGravamenVariant(tipoCodigo)}
                            hideHeader
                          />
                        </WizardAccordion>
                        {observacionesAccordion}
                      </div>
                    </WizardAccordionRow>
                  );
                })()}
            </>
          )}

          {/* La causal va ANTES del checklist porque es la que decide qué documentos aparecen en
              él: preguntarla después dejaría al gestor mirando una lista que cambia sola. */}
          {esCancelacionDeMatricula(tipoCodigo) && (
            <WizardAccordion title="Causal de cancelación" defaultOpen level="h3">
              {/* Mismo gate que las declaraciones de los otros tipos de OTROS: sin causal el paso no
                  está completo, porque de ella cuelgan los documentos y el texto del FUR. */}
              <CancelacionCausalField
                instanceId={instanceId}
                onCompletenessChange={onSimultaneosGateChange}
                onCausalChange={setCausalCancelacion}
              />
            </WizardAccordion>
          )}

          <WizardAccordion
            title="Gestión de documentos"
            defaultOpen
            level="h3"
            badge={
              <div className="flex flex-wrap items-center justify-end gap-2">
                {docUploadMode === 'batch' && (
                  <StatusBadge label="Clasificación automática" tone="info" />
                )}
                <DocumentUploadModeToggle
                  value={docUploadMode}
                  onChange={setDocUploadMode}
                />
              </div>
            }
          >
            <DocumentChecklist
              // El checklist lo computa el servidor a partir de la causal, así que cambiarla obliga
              // a volver a pedirlo: la `key` lo remonta. Solo cambia cuando el gestor elige otra
              // causal — al entrar al paso, lo que llega del servidor ya viene resuelto.
              key={`docs-${causalCancelacion ?? 'inicial'}`}
              instanceId={instanceId}
              onChanged={() => {
                onMarkDirty?.();
                onRefresh?.();
              }}
              hideHeader
              hideModeToggle
              uploadMode={docUploadMode}
              onUploadModeChange={setDocUploadMode}
              modalidad={modalidadUi}
              permiteGenerarImprontaAutomatica={
                caps.permiteGenerarImprontaAutomatica && improntaGeneracionHabilitada
              }
              improntaGeneracionHabilitada={improntaGeneracionHabilitada}
            />
          </WizardAccordion>

          {/* ADR-0050 — «Trámites Simultáneos» ES el acumulador del art. 5.1.8 y solo existe donde
              la familia acumula. En OTROS se sustituye por la captura del ÚNICO atributo que el
              tipo cambia (o por nada, si el tipo no cambia ninguno): el valor nuevo y su soporte
              siguen capturándose igual —el FUR los necesita—, lo que desaparece es poder añadir
              otro cambio encima. */}
          {caps.permiteTransformacionesComplementarias && !esCancelacionDeMatricula(tipoCodigo) ? (
            <WizardAccordion
              title="Trámites Simultáneos — Transformaciones del Vehículo"
              level="h3"
              defaultOpen
            >
              <TramiteSimultaneosField
                instanceId={instanceId}
                hideHeader
                onCompletenessChange={onSimultaneosGateChange}
                modalidad={modalidadUi}
              />
            </WizardAccordion>
          ) : (
            (() => {
              const cambioBase = transformacionDelTipo(tipoCodigo);
              if (!cambioBase) return null;
              if (cambioBase === 'blindaje') {
                return (
                  <WizardAccordion title="Blindaje del vehículo" defaultOpen level="h3">
                    {/* Mismo gate que los otros cambios base: sin opción declarada y sin certificado
                        el paso no está completo, porque es justo lo que el FUR necesita imprimir. */}
                    <BlindajeDeclaracionField
                      instanceId={instanceId}
                      onCompletenessChange={onSimultaneosGateChange}
                    />
                  </WizardAccordion>
                );
              }
              return (
                <WizardAccordion title={TITULO_CAMBIO_BASE[cambioBase]} defaultOpen level="h3">
                  <TramiteSimultaneosField
                    instanceId={instanceId}
                    hideHeader
                    onCompletenessChange={onSimultaneosGateChange}
                    soloSubtramite={cambioBase}
                    modalidad={modalidadUi}
                  />
                </WizardAccordion>
              );
            })()
          )}

          {!muestraSeccionPrenda && observacionesAccordion}
        </div>
      );
    }

    // ADR-0050 — las partes las declara el TIPO. Con dos partes se unifican en un solo formulario
    // (2 tarjetas) y la key estable `actores` evita remontar al pasar del índice server
    // vendedor↔comprador; con una sola parte va en layout split.
    //
    // Esta era la puerta por la que un trámite de la familia OTROS entraba mal: caía en la rama de
    // matrícula y capturaba un «comprador» de un vehículo que nadie está comprando. El titular sigue
    // persistiéndose con el rol `comprador` —es el modelo de datos— pero es el paso el que se titula
    // «Propietario», como lo nombra el catálogo.
    case 'actores': {
      // Todas las partes que el tipo declara se capturan JUNTAS: el catálogo las modela en un paso
      // cada una —así el motor las exige por separado— pero el gestor las compara en una pantalla.
      // Vale igual para vendedor+comprador del traspaso que para propietario+locatario del leasing.
      //
      // `rolesBase` es lo que el TIPO captura por formulario (ADR-0050/ADR-0051). Puede diferir de
      // los roles que de verdad se pintan: `revealSellerForm` (ADR-0051 Decisión 6) es una excepción
      // POR INSTANCIA —no una capacidad del tipo— que añade 'vendedor' aunque el tipo declare
      // `vendedorCapturaPorFormulario:false` (TRASPASO_UNILATERAL), porque al vendedor sincronizado
      // le falta un dato (representante legal o correo) para poder enviarle la validación de
      // identidad. El backend ya calculó la excepción en `sectionConfig.actor_form`; el frontend NO
      // la recalcula, solo la lee.
      const revealSellerForm = step.sectionConfig?.revealSellerForm === true;
      const roles: ActorRol[] = rolesDeActoresEnPantalla(caps, revealSellerForm);
      const unificado = roles.length > 1;
      // El documento se siembra desde el propietario que devolvió el RUNT cuando el vehículo YA
      // tiene uno, que es justo lo que significa entrar por placa. En una matrícula inicial no hay
      // de dónde sembrarlo; en la familia OTROS el titular ES ese propietario, así que sembrarlo le
      // ahorra al gestor teclear un dato que la consulta ya trajo.
      // La siembra apunta a UN rol (`rolDelPropietario`), así que en una pantalla con dos partes
      // solo cae en la que de verdad es el propietario inscrito. Al locatario no se le precarga el
      // documento de otra persona — y la guarda del servidor (locatario ≠ propietario) lo confirma.
      const hayPropietarioPrevio = !caps.entraPorVin;
      // Qué rol RECIBE el documento del propietario del paso 1 (y dispara la consulta automática al
      // RUNT dentro de `ActorsForm`). Se deriva de los roles que de verdad están EN PANTALLA:
      //   - Hay 'vendedor' pintado (traspaso estándar, TRASPASO_TRANSFERENCIA_DE_DOMINIO, o el
      //     unilateral con el formulario revelado): lo recibe 'vendedor', que es el propietario que
      //     sale. Es el propietario inscrito en el RUNT en los tres casos.
      //   - No hay 'vendedor' pintado y el tipo tampoco pide parte vendedora (`!caps.pideVendedor`,
      //     familia OTROS): el titular ES el propietario inscrito y se persiste como 'comprador' → lo
      //     recibe 'comprador'.
      //   - No hay 'vendedor' pintado pero el tipo SÍ pide parte vendedora (`caps.pideVendedor`,
      //     TRASPASO_UNILATERAL sin revelado): hay propietario, pero no está en ESTE paso —el backend
      //     lo sincronizó aparte desde el RUNT—, así que NINGÚN rol en pantalla debe recibirlo.
      //     `rolDelPropietario` queda `null`. Sin esta distinción, 'comprador' (aquí el LOCATARIO,
      //     una persona distinta del propietario) heredaba el documento del propietario del RUNT en
      //     solo lectura — el traspaso encubierto que este comentario ya advertía, pero al revés: en
      //     vez de dejar teclear a otra persona, precargaba a la persona equivocada.
      //
      // Antes se derivaba de `rolesBase` (lo que el TIPO captura por formulario) para dejar FUERA el
      // revelado por excepción: se razonaba que al vendedor sincronizado no hay nada que sembrarle
      // porque el backend ya lo resolvió. El resultado en pantalla era el contrario del buscado: al
      // no ser `rolDelPropietario`, esa tarjeta perdía el trato de propietario inscrito —consulta
      // automática, identidad en solo lectura, insignia de verificado— y caía en una rama de
      // excepción que pintaba dos campos grises sueltos y cuatro campos de contacto VACÍOS, en rojo
      // desde el instante de abrir el paso. Y precisamente esos datos de contacto son lo que la
      // consulta al RUNT trae resueltos.
      //
      // Cuando la tarjeta del propietario está en pantalla, es el propietario inscrito: se trata como
      // tal, sea cual sea la vía por la que llegó. La rama de excepción de `ActorsForm`
      // (`vendedorSincronizado`) se apaga sola por construcción, porque su condición es justamente
      // «hay tarjeta de vendedor y NO es `rolDelPropietario`».
      const rolDelPropietario: ActorRol | null = roles.includes('vendedor')
        ? 'vendedor'
        : caps.pideVendedor
          ? null
          : 'comprador';
      const siembraActiva = hayPropietarioPrevio && rolDelPropietario !== null;
      return (
        <ActorsForm
          key={unificado ? 'actores-unificados' : step.key}
          ref={stepFormRef}
          instanceId={instanceId}
          modalidad={unificado ? 'traspaso' : 'matricula_inicial'}
          roles={roles}
          onSaved={onRefresh}
          embeddedInWizard
          seedDocumentoFromOwner={siembraActiva}
          rolDelPropietario={rolDelPropietario}
          autoConsultRunt={siembraActiva}
          {...(unificado ? {} : { layout: 'split' as const })}
          rnmcEnabled={rnmcEnabled}
          onConsultationGateChange={onActorsConsultationGateChange}
          onEscrituraRepresentanteGateChange={onEscrituraRepresentanteGateChange}
          onCamaraComercioGateChange={onCamaraComercioGateChange}
          onCamposRequeridosGateChange={onCamposRequeridosGateChange}
          // Quien sabe cómo se llama la parte es el CATÁLOGO: en `TRASPASO_UNILATERAL` el rol
          // persistido es `comprador` pero el paso se llama «Locatario», que es la parte real del
          // leasing. El nombre del paso describe al rol que ese paso captura (`resolveActorRole`),
          // así que se pasa apuntado a ese rol: en una pantalla de dos tarjetas nombra solo la suya
          // y el propietario conserva la propia.
          rotuloPorRol={{ [resolveActorRole(step)]: step.label }}
        />
      );
    }

    // Los datos comerciales dejaron de tener paso propio: viven en Requisitos. Esta clave solo
    // puede llegar desde un borrador antiguo que quedó apuntando aquí, así que cae en Requisitos,
    // que es donde ahora están sus datos — el gestor encuentra lo que dejó a medias.
    // Matrícula paso 4 = Identidad (biométrica del comprador, parte única).
    // Título + subtítulo van dentro del panel blanco de BiometricStep.
    case 'identidad': {
      const biometric = (
        <BiometricStep
          instanceId={instanceId}
          modalidad={modalidadPorPartes(caps)}
          // ADR-0051 — quién valida identidad lo DECLARA el tipo (`biometricActors`), no lo deduce el
          // número de partes. En `TRASPASO_UNILATERAL` intervienen dos —propietario y locatario— pero
          // solo firma el propietario (art. 5.3.2.2); sin esto el paso pedía al locatario una
          // validación que su trámite no exige, y el gestor la daba por obligatoria.
          onlyPartes={caps.partesBiometricas}
          onRefresh={onRefresh}
          hideIntro
          heading="Identidad"
          headingSubtitle={STEP_SUBTITLE.identidad}
          vaultCoveredPartes={vaultCoveredPartes}
          onIrAActores={onIrAActores}
        />
      );
      // Borrador finalizado: reabre la captura SOLO para la biométrica (provider readOnly=false).
      // En el resto de modos hereda el contexto externo (editable o solo lectura).
      return identityOperable ? (
        <WizardReadOnlyProvider readOnly={false}>{biometric}</WizardReadOnlyProvider>
      ) : (
        biometric
      );
    }

    // Resumen del trámite (matrícula 5 / traspaso 6; key `fur`). Feature #11211: la biométrica
    // pendiente se embebe en Comprador/Vendedor del MatriculaResumen (sin bloque suelto arriba).
    case 'fur': {
      return (
        <div className="space-y-6">
          {/* Feature #11066 — banner de pre-gen primero, antes de identidad y el resto del paso. */}
          {(paqueteDocsStatus === 'loading' || paqueteDocsStatus === 'error') && (
            <div
              className="rounded-xl border p-3 text-xs"
              style={
                paqueteDocsStatus === 'error'
                  ? { borderColor: 'var(--badge-warning-border)', background: 'var(--badge-warning-bg)', color: 'var(--badge-warning-fg)' }
                  : { borderColor: 'var(--border)', background: 'color-mix(in srgb, var(--color-flit-brand) 6%, transparent)' }
              }
              role="status"
              aria-live="polite"
              aria-label="Estado de generación del expediente"
            >
              {paqueteDocsStatus === 'loading' ? (
                <span className="inline-flex items-center gap-2">
                  <Icono nombre="reintento" className="h-3.5 w-3.5 animate-spin" />
                  Generando documentos del expediente (FUR, certificados
                  {caps.pideValorComercial ? ', compraventa' : ''} e impronta)… No bloquea Preparar.
                </span>
              ) : (
                <span>
                  No se pudieron generar los documentos del expediente. Puedes radicar igual: se
                  regeneran al entregar.
                </span>
              )}
            </div>
          )}
          {/* HU #10350 — con la identidad pendiente, el FUR/firma se generan AUTOMÁTICAMENTE al
              aprobarse la validación del cliente (consumidor de outbox #10349). Se avisa aquí para que
              el gestor no intente generarlos a mano y entienda que solo debe "Finalizar". */}
          {/* Borrador editable: UN solo aviso que reúne cómo corregir datos y, si la identidad está
              pendiente, lo del FUR automático. Dos recuadros azules seguidos se leían repetidos. */}
          {resolverEdicionResumen ? (
            <InlineAlert tone="info" title="¿Algún dato no está bien?">
              <p>
                Pulsa <span className="font-semibold">Editar</span> en la sección que quieras
                corregir, o entra al paso que necesites desde la{' '}
                <span className="font-semibold">barra de pasos de arriba</span> (Consulta, Actores,
                Requisitos…). Cuando termines, pulsa{' '}
                <span className="font-semibold">Volver al resumen</span>: tus cambios quedan
                guardados.
              </p>
              <p className="mt-2 flex items-start gap-1.5">
                <Icono nombre="alerta" className="mt-0.5 h-3.5 w-3.5 shrink-0" />
                <span>
                  <span className="font-semibold">Revisa bien antes de enviar:</span> después ya
                  no podrás modificar los datos.
                </span>
              </p>
              {!identityApproved && (
                <p className="mt-2">
                  No necesitas generar el FUR ni la firma: se crean solos cuando el cliente valide
                  su identidad.
                </p>
              )}
            </InlineAlert>
          ) : !identityApproved && (
            <div
              className="rounded-xl p-3 text-xs border flex items-start gap-2"
              style={{ borderColor: 'var(--color-flit-brand)', background: 'color-mix(in srgb, var(--color-flit-brand) 6%, transparent)', color: 'var(--color-flit-primary)' }}
              role="status"
              aria-live="polite"
            >
              <Icono nombre="escudo" className="h-4 w-4 shrink-0 mt-0.5" style={{ color: 'var(--color-flit-brand)' }} />
              <span>
                <span className="font-semibold" style={{ color: 'var(--color-flit-brand)' }}>
                  El FUR y la firma se generarán automáticamente
                </span>{' '}
                cuando el cliente valide su identidad. No necesitas generarlos a mano
                {firmaExenta ? (
                  <>
                    : envía el trámite con{' '}
                    <span className="font-semibold">Finalizar y enviar trámite</span>.
                  </>
                ) : (
                  <>
                    : completa los datos y pulsa <span className="font-semibold">Finalizar</span> para
                    dejar el trámite a la espera de la validación.
                  </>
                )}
              </span>
            </div>
          )}
          {/* Mandatario (Persona/RL): disclosure dentro de MatriculaResumen (FirmaFurStep). */}
          <FirmaFurStep
            key={`${instanceId ?? 'new'}-${instanceStatus ?? 'borrador'}`}
            instanceId={instanceId}
            modalidad={modalidadPorEntrada(caps)}
            familia={familia}
            estadoInicial={instanceStatus}
            // Mismo origen que el paso de Identidad: lo que el tipo declara en `biometricActors`. El
            // resumen y el paso no pueden discrepar sobre quién firma.
            partesBiometricas={caps.partesBiometricas}
            // Y los mismos rótulos que el paso de Actores: los nombra el catálogo. Sin esto el
            // resumen de un traspaso unilateral titulaba «Comprador» la tarjeta del locatario,
            // mientras el paso anterior ya la llamaba «Locatario».
            rotulosPorRol={rotulosActores}
            onRefresh={onRefresh}
            rnmcEnabled={rnmcEnabled}
            onPaqueteStatusChange={onPaqueteStatusChange}
            vaultCoveredPartes={vaultCoveredPartes}
            biometricForceEditable={identityOperable}
            resolverEdicion={resolverEdicionResumen}
          />
        </div>
      );
    }

    default:
      return (
        <p className="text-xs opacity-60">
          Paso «{step.key}» sin renderizador en esta fase.
        </p>
      );
  }
}

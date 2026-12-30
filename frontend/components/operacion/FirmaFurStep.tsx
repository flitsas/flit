'use client';

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Icono } from "@flit/ui/Icono";
import { tramitesClient } from '@/lib/api/tramites-client';
import { improntaObligatoriaEnChecklist } from './DocumentChecklist';
import MatriculaResumen, { ResumenCard, type ResolverEdicion } from './MatriculaResumen';
import { ExpedienteCronologicoAccordion } from './ExpedienteTimeline';
import ExpedienteVisor from './ExpedienteVisor';
import { CotizacionTramitePanel } from './CotizacionTramitePanel';
import { sourceLabel, checkRoleSuffix } from './PreflightPanel';
import { useWizardReadOnly } from './WizardReadOnlyContext';
import { PRENDA_DECISION_LABELS } from './PrendaForm';
import { prendaDocLabelFor, prendaDocTipoFor } from './prenda-document-tipos';
import { summarizeDeclaredTransformations } from './VehicleTransformationsCard';
import { StatusBadge } from '@/components/atom/StatusBadge';
import { WizardCardHeader } from './wizard-atoms';
import { useWizardFocusTrap } from './use-wizard-focus-trap';
import { DIALOGO_FRANJA, DIALOGO_FRANJA_CERRAR, DIALOGO_FRANJA_CIRCULO, DIALOGO_FRANJA_TITULO, DIALOGO_PANEL } from './dialogo-propio';
import { MODAL_VELO_CLS } from '@flit/ui/Modal';
import type {
  Actor,
  BiometricParte,
  BiometricValidation,
  ChecklistItemView,
  ConsolidadoVigencia,
  FieldValue,
  FirmaBaulActorCoberturaDto,
  InstanceStatus,
  Participant,
  ParticipantRol,
  PreflightCheck,
  ProcedureActor,
  ProcedureAttachment,
  PrendaData,
  StatusHistory,
  TransitOfficeOption,
  WizardModalidad,
} from '@/lib/api/types/procedure-runtime';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { WIZARD_INPUT, WIZARD_CARD, WIZARD_CTA_GRADIENT } from './wizard-field-styles';
import { actorsOrderedByOrdinal, identityStatusForActor } from '@/lib/tramites/ownership-share';
import { esPlacaAsignadaPorOt, PLATE_SOURCE_ICT } from '@/lib/tramites/plate-digit-preference';
import { grupoPlacaDesdeFormatoFur, grupoPlacaPideDigito, type GrupoPlaca } from '@/lib/tramites/plate-format';
import { AvisoDigitoPlacaOt } from './AvisoDigitoPlacaOt';
import { useBloqueoScroll } from '@flit/ui/useBloqueoScroll';

/** Estado de la pre-generación del paquete al entrar al paso FUR (Feature #11066). */
export type PaqueteDocsStatus = 'idle' | 'loading' | 'ready' | 'error';

interface Props {
  instanceId: string | null;
  modalidad: WizardModalidad;
  /** HU #15307 — familia del tipo: decide el permiso para cotizar. Sin ella no se ofrece cotizar. */
  familia?: ProcedureFamily;
  /** Estado que ya conoce el asistente: vale mientras carga el detalle, o si no carga. */
  estadoInicial?: InstanceStatus | null;
  /** Re-consulta el estado del wizard tras una acción (server-driven). */
  onRefresh?: () => void;
  /** FEATURE 05 — el RNMC aplica al trámite: se consulta por actor y se muestra en el resumen. */
  rnmcEnabled?: boolean;
  /**
   * Feature #11066 — avisa al wizard si el paquete (FUR + impronta) ya se pre-generó al entrar
   * al paso. La generación NO bloquea Preparar ni Guardar; Radicar sí exige consolidado completo.
   */
  onPaqueteStatusChange?: (status: PaqueteDocsStatus) => void;
  /** HU #10646 — partes con firma del baúl (biométrica embebida en resumen). */
  vaultCoveredPartes?: BiometricParte[];
  /**
   * ADR-0051 — partes que el TIPO somete a validación de identidad (`biometricActors`). El resumen
   * solo pinta el bloque de firma de estas. Ausente ⇒ las dos, que es el criterio previo.
   */
  partesBiometricas?: BiometricParte[];
  /** Cómo llama el catálogo a cada parte en este tipo (ver `MatriculaResumen.rotulosPorRol`). */
  rotulosPorRol?: Partial<Record<'comprador' | 'vendedor' | 'locatario', string>>;
  /** Borrador finalizado: biométrica editable aunque el wizard esté read-only. */
  biometricForceEditable?: boolean;
  /** Botón «Editar» de cada tarjeta del resumen (solo en borrador editable). */
  resolverEdicion?: ResolverEdicion;
}

// FEATURE 05 — colores por estado del check RNMC (mismo semáforo del pre-vuelo: ok verde, warn ámbar).
const RNMC_STATUS_STYLE: Record<string, { dot: string; text: string }> = {
  ok: { dot: 'var(--flit-success-ink)', text: 'var(--flit-success-ink)' },
  warn: { dot: 'var(--badge-warning-fg)', text: 'var(--badge-warning-fg)' },
  fail: { dot: 'var(--destructive)', text: 'var(--destructive)' },
  unknown: { dot: 'var(--muted-foreground)', text: 'var(--muted-foreground)' },
  error: { dot: 'var(--destructive)', text: 'var(--destructive)' },
};

/**
 * FEATURE 05 — resultado de la consulta RNMC (medidas correctivas de la Policía) por actor. Se
 * consulta al entrar al paso final (ya con la fecha de expedición de cada actor), no en el pre-vuelo.
 * Reutiliza `sourceLabel` (verifik_rnmc→RNMC) y `checkRoleSuffix` (comprador/vendedor) del pre-vuelo.
 */
function RnmcSection({ checks, loading }: { checks: PreflightCheck[]; loading: boolean }) {
  return (
    <div className={WIZARD_CARD}>
      <WizardCardHeader
        title="Consulta RNMC — Medidas correctivas"
        action={
          loading ? (
            <Icono nombre="reintento" className="h-3.5 w-3.5 animate-spin opacity-70" />
          ) : (
            <Icono nombre="buscar" className="h-4 w-4 opacity-70" />
          )
        }
      />
      {loading && checks.length === 0 ? (
        <p className="text-xs opacity-70">Consultando el RNMC de los actores…</p>
      ) : checks.length === 0 ? (
        <p className="text-xs opacity-70">Sin resultados del RNMC para los actores del trámite.</p>
      ) : (
        <ul className="space-y-1.5" aria-label="Resultados RNMC por actor">
          {checks.map((c) => {
            const s = RNMC_STATUS_STYLE[c.status] ?? RNMC_STATUS_STYLE.unknown;
            return (
              <li key={c.key} className="flex items-start gap-2.5 rounded-xl border p-2.5">
                <span
                  className="mt-1 h-2.5 w-2.5 shrink-0 rounded-full"
                  style={{ background: s.dot }}
                  aria-hidden="true"
                />
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-center gap-1.5">
                    <span className="text-xs font-semibold">
                      {c.label}
                      {checkRoleSuffix(c.key)}
                    </span>
                    <span className="text-xs uppercase font-bold" style={{ color: s.text }}>
                      {c.status}
                    </span>
                    <StatusBadge label={sourceLabel(c.source)} tone="info" />
                  </div>
                  {c.message && <p className="mt-0.5 text-xs opacity-70">{c.message}</p>}
                </div>
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}

/**
 * Ficha informativa del organismo de tránsito ya resuelto (paso 1, HU #11199, o RUNT en traspaso).
 * Solo lectura: no repite el buscador ni el modal de selección —eso ya se resolvió antes de llegar
 * aquí— por eso NO es una región nombrada «Organismo de tránsito»: ese landmark identificaba al
 * selector editable que se retiró (B11/HU #10659, AC4/HU #11199) y varios tests fijan a propósito
 * que ya no vuelva a aparecer. Esta es solo la nota de contexto junto a la preasignación de placa,
 * como en la propuesta («Organismo de tránsito y preasignación de placa», Step5).
 */
// `ResumenCard` en vez de una tarjeta propia: era la única del resumen sin la franja azul junto al
// título, así que se leía como una pieza ajena entre prenda y placa preasignada.
function OrganismoInfoCard({ name }: { name: string }) {
  return (
    <ResumenCard title="Organismo de tránsito">
      <p className="text-sm font-semibold" style={{ color: 'var(--color-flit-primary)' }}>
        {name || 'Sin seleccionar'}
      </p>
      {/* El gestor solo llega a este paso con un OT que ya pasó la re-confirmación contra grants y
          catálogo (HU #11199): el convenio activo y la radicación electrónica son una garantía del
          sistema en este punto, no un dato que haya que consultar aparte. */}
      <p className="mt-1 text-xs opacity-70">Convenio activo · Radicación electrónica habilitada</p>
    </ResumenCard>
  );
}

/**
 * Múltiple Propietario (ADR-0053) — estado de identidad de CADA copropietario de un lado, ordenado
 * por `ordinal`. Existe porque el resumen embebido (`MatriculaResumen`, más abajo) sigue mostrando
 * solo al ordinal=1 de cada lado (captura + biométrica embebida no se rediseñaron para N actores en
 * este PR — brecha conocida, ver handoff), y "el trámite no avanza hasta que TODOS validen y
 * firmen" exige que el gestor pueda ver A QUIÉN LE FALTA, no solo un agregado por lado que puede
 * decir "falta 1" con 3 pendientes. Solo se pinta cuando el lado tiene 2+ actores — con uno solo,
 * el resumen embebido de abajo ya lo cubre por completo y esta lista no aporta nada nuevo (cero
 * regresión: no se pinta en el caso mayoritario).
 */
export function CopropietariosEstadoSection({
  titulo,
  actores,
  biometric,
  firmaBaulActores,
}: {
  titulo: string;
  actores: ProcedureActor[];
  biometric: BiometricValidation[];
  /** ADR-0053 — cobertura del baúl POR ACTOR (documento del RL + ordinal), no aproximada por lado. */
  firmaBaulActores: FirmaBaulActorCoberturaDto[];
}) {
  const ordenados = actorsOrderedByOrdinal(actores);
  if (ordenados.length < 2) return null;
  return (
    <div className={WIZARD_CARD}>
      <WizardCardHeader title={`Copropietarios — ${titulo}`} />
      <ul className="space-y-1.5" aria-label={`Estado de identidad por copropietario — ${titulo}`}>
        {ordenados.map(({ item: actor, ordinal }) => {
          const estado = identityStatusForActor(actor, ordinal, biometric, firmaBaulActores);
          return (
            <li
              key={`${actor.rol}-${ordinal}`}
              className="flex flex-wrap items-center justify-between gap-2 rounded-xl border p-2.5"
            >
              <div className="min-w-0">
                <p className="text-xs font-semibold">
                  {titulo} {ordinal} · {actor.nombreCompleto || 'Sin nombre'}
                </p>
                <p className="text-xs opacity-70">
                  {actor.tipoDocumento} {actor.numeroDocumento}
                  {actor.porcentaje != null ? ` · ${actor.porcentaje}%` : ''}
                </p>
              </div>
              <StatusBadge label={estado.label} tone={estado.tone} />
            </li>
          );
        })}
      </ul>
    </div>
  );
}

const ROL_OPTIONS: { value: ParticipantRol; label: string }[] = [
  { value: 'comprador', label: 'Comprador' },
  { value: 'vendedor', label: 'Vendedor' },
  { value: 'mandatario', label: 'Mandatario' },
];

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

const INPUT_BASE = WIZARD_INPUT;

/** Construye el magic-link absoluto a partir del path relativo del backend. */
function absoluteLink(path: string): string {
  if (typeof window === 'undefined') return path;
  return `${window.location.origin}${path}`;
}

/**
 * Botón reutilizable de copiar un enlace al portapapeles. `mono` lo usa el enlace de captura
 * biométrica del resumen (tracking por actor): un enlace se lee como dato técnico, no como texto.
 */
export function CopyLink({
  link,
  label,
  mono = false,
}: {
  link: string;
  label: string;
  /** Tipografía monoespaciada del campo — el enlace de captura biométrica, no el de participantes. */
  mono?: boolean;
}) {
  const [copied, setCopied] = useState(false);
  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(link);
      setCopied(true);
      setTimeout(() => setCopied(false), 2000);
    } catch {
      // Sin portapapeles: el enlace ya está visible para copiar a mano.
    }
  };
  return (
    <div className="flex items-center gap-2">
      <input
        type="text"
        readOnly
        value={link}
        aria-label={label}
        className={mono ? `${INPUT_BASE} font-mono` : INPUT_BASE}
      />
      <button
        type="button"
        onClick={() => void handleCopy()}
        className="flex items-center gap-1.5 px-3 py-2 rounded-xl text-xs font-semibold text-white shrink-0"
        style={{ background: WIZARD_CTA_GRADIENT }}
        aria-label="Copiar enlace"
      >
        {copied ? <Icono nombre="check" className="h-3 w-3" /> : <Icono nombre="copiar" className="h-3 w-3" />}
        {copied ? 'Copiado' : 'Copiar'}
      </button>
    </div>
  );
}

/**
 * Paso de organismo + expediente + firma + FUR + envío a tránsito (matrícula
 * paso 5 / traspaso paso 6, mock). La biométrica pendiente vive dentro del
 * resumen (Comprador/Vendedor). Todo el gating es server-driven: este paso
 * refleja el estado, refresca el wizard tras cada acción y delega la
 * verificación autoritativa al backend (submit hard-gate). La firma de
 * compraventa solo aplica a traspaso.
 */
export function FirmaFurStep({
  instanceId,
  modalidad,
  familia,
  estadoInicial,
  onRefresh,
  rnmcEnabled = false,
  onPaqueteStatusChange,
  vaultCoveredPartes = [],
  partesBiometricas,
  rotulosPorRol,
  biometricForceEditable = false,
  resolverEdicion,
}: Props) {
  // Solo lectura (Track C): sin acciones (organismo, firma, participantes, FUR);
  // se conserva la visualización (resumen, expediente, timeline, descargas).
  const readOnly = useWizardReadOnly();
  // Detalle de la instancia (field_values + actors + estado) para organismo,
  // resumen, expediente y línea de tiempo.
  const [detail, setDetail] = useState<{
    fieldValues: FieldValue[];
    actors: Actor[];
    status: InstanceStatus;
    procedureTypeId: string;
    /** ADR-0059 — origen del último rechazo para el chip del resumen. */
    rejectedFrom: string | null;
    statusHistory: StatusHistory[];
    /** HU #13403 — false ⇒ la impronta no se genera automáticamente (carga manual). */
    improntaGeneracionHabilitada: boolean;
  } | null>(null);
  /** Contacto completo (teléfono/dirección/ciudad) desde GET actors — el detalle de instancia no lo trae. */
  const [actorsContact, setActorsContact] = useState<ProcedureActor[]>([]);
  // Adjuntos + biométrica del expediente (alimentan MatriculaResumen y ExpedienteVisor).
  const [attachments, setAttachments] = useState<ProcedureAttachment[]>([]);
  const [biometric, setBiometric] = useState<BiometricValidation[]>([]);
  // Checklist de documentos requeridos por la tipología (rediseño «Documentos cargados», Step5):
  // fuente de la rejilla de `ExpedienteVisor` — no los adjuntos ya generados (`attachments`).
  const [checklist, setChecklist] = useState<ChecklistItemView[]>([]);
  // HU #11014 — partes cubiertas por la firma del baúl: el expediente las rotula como firmadas desde
  // el baúl en vez de hablar del certificado de validación de identidad.
  const [firmaBaulPartes, setFirmaBaulPartes] = useState<string[]>([]);
  // ADR-0053 (Múltiple Propietario) — cobertura del baúl POR ACTOR (documento del RL + ordinal),
  // dato real que reemplaza la aproximación por lado para `CopropietariosEstadoSection`.
  const [firmaBaulActores, setFirmaBaulActores] = useState<FirmaBaulActorCoberturaDto[]>([]);
  // Decisiones de prenda/gravamen vigentes (0-2, ADR-0055/HU #12129: constitución + levantamiento
  // pueden coexistir en PRENDA_INSCRIPCION/LEVANTAMIENTO_PRENDA con la acción complementaria activa).
  const [prenda, setPrenda] = useState<PrendaData[]>([]);
  // HU #10988 — fecha del trámite en el resumen (estampa FUR y documentos).
  const [fechaTramite, setFechaTramite] = useState(todayIsoDate);
  // HU #10536 — trámite prioritario, visible y accionable desde la cabecera del resumen (antes solo
  // se podía marcar en el paso 1 o desde el listado). Vive en una columna del expediente, no en
  // `fieldValues`: se hidrata de `getInstance` y se cambia con su propio endpoint idempotente.
  const [prioritario, setPrioritario] = useState(false);
  // HU #12792 — vigencia del consolidado del wizard para el indicador del `ExpedienteVisor`. Se
  // refresca tras cada generación (ver `refrescarVigencia`); `undefined` = backend sin el campo.
  const [consolidadoWizard, setConsolidadoWizard] = useState<ConsolidadoVigencia | null | undefined>(
    undefined,
  );
  // FEATURE 05 — resultado RNMC por actor (medidas correctivas). Se consulta al entrar a este paso
  // (cuando ya se capturó la fecha de expedición de cada actor), no en el pre-vuelo.
  const [rnmcChecks, setRnmcChecks] = useState<PreflightCheck[]>([]);
  const [rnmcLoading, setRnmcLoading] = useState(false);
  // Feature #11066 — pre-generación del paquete al entrar al paso (antes de Preparar).
  const [paqueteStatus, setPaqueteStatus] = useState<PaqueteDocsStatus>('idle');
  const paqueteKickoffRef = useRef(false);
  const onPaqueteStatusChangeRef = useRef(onPaqueteStatusChange);
  useEffect(() => {
    onPaqueteStatusChangeRef.current = onPaqueteStatusChange;
  }, [onPaqueteStatusChange]);

  const loadDetail = useCallback(async () => {
    if (!instanceId) return;
    try {
      const [d, prendas, actors] = await Promise.all([
        tramitesClient.getInstance(instanceId),
        tramitesClient.getPrenda(instanceId).catch(() => [] as PrendaData[]),
        tramitesClient.getActors(instanceId).catch(() => [] as ProcedureActor[]),
      ]);
      setDetail({
        fieldValues: d.fieldValues ?? [],
        actors: d.actors ?? [],
        status: d.status,
        procedureTypeId: d.procedureTypeId,
        rejectedFrom: d.rejectedFrom ?? null,
        statusHistory: d.statusHistory ?? [],
        improntaGeneracionHabilitada: d.improntaGeneracionHabilitada !== false,
      });
      setActorsContact(actors);
      // ADR-0055/HU #12129 — GET /prenda devuelve un ARRAY de 0-2 (una por familia). El resumen
      // (AC4, HU #12130) refleja TODAS las vigentes, no solo la primera: en `PRENDA_INSCRIPCION`/
      // `LEVANTAMIENTO_PRENDA` con la acción complementaria activada puede haber constitución +
      // levantamiento a la vez.
      setPrenda(prendas);
      setPrioritario(d.prioritario ?? false);
      setConsolidadoWizard(d.consolidadoWizard);
      // Siempre la fecha del día (no editable en el resumen).
      const fecha = todayIsoDate();
      setFechaTramite(fecha);
      try {
        await tramitesClient.patchFieldValues(instanceId, [
          { formFieldId: null, fieldKey: 'fur_processing_date', valueText: fecha },
        ]);
      } catch {
        // Best-effort: el resumen ya muestra hoy.
      }
    } catch {
      // El detalle es secundario para el resto del paso; los subbloques
      // muestran sus propios errores. No bloquea el render.
    }
  }, [instanceId]);

  const guardarFechaTramite = useCallback(async () => {
    if (!instanceId) return;
    try {
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'fur_processing_date', valueText: fechaTramite || null },
      ]);
    } catch {
      // Best-effort fuera de borrador.
    }
  }, [instanceId, fechaTramite]);

  // HU #10536 — optimista con reversión: es una preferencia de orden en la bandeja del OT, no un
  // requisito, y no merece bloquear el resumen. Mismo patrón que `handlePrioritario` del paso 1
  // (TramiteWizard → ConsultaStep).
  const handlePrioritarioChange = useCallback(
    (value: boolean) => {
      if (!instanceId) return;
      setPrioritario(value);
      void tramitesClient
        .setPriority(instanceId, value)
        .then(() => onRefresh?.())
        .catch(() => setPrioritario(!value));
    },
    [instanceId, onRefresh],
  );

  const loadExpediente = useCallback(async () => {
    if (!instanceId) return;
    try {
      // allSettled: si la biométrica o el checklist fallan (404 en estados tempranos) no se
      // pierde el listado de adjuntos, y viceversa. Los tres son informativos.
      const [att, bio, chk] = await Promise.allSettled([
        tramitesClient.getAttachments(instanceId),
        tramitesClient.listBiometricExpediente(instanceId),
        tramitesClient.getChecklist(instanceId),
      ]);
      if (att.status === 'fulfilled') setAttachments(att.value);
      if (bio.status === 'fulfilled') {
        setBiometric(bio.value.validations);
        setFirmaBaulPartes(bio.value.firmaBaulPartes);
        setFirmaBaulActores(bio.value.firmaBaulActores);
      }
      if (chk.status === 'fulfilled') setChecklist(chk.value.items);
    } catch {
      // El expediente es informativo; no bloquea el render del paso.
    }
  }, [instanceId]);

  // FEATURE 05 — al entrar a este paso (ya con la fecha de expedición de cada actor) se dispara la
  // consulta RNMC: POST corre la consulta por actor natural y persiste, y devuelve los checks. Si el
  // RNMC no aplica al trámite (rnmcEnabled=false) no se llama nada.
  const loadRnmc = useCallback(async () => {
    if (!instanceId || !rnmcEnabled) return;
    setRnmcLoading(true);
    try {
      const checks = await tramitesClient.runRnmc(instanceId);
      setRnmcChecks(checks);
    } catch {
      // El RNMC es informativo en este paso; su fallo no bloquea la firma/FUR.
    } finally {
      setRnmcLoading(false);
    }
  }, [instanceId, rnmcEnabled]);

  useEffect(() => {
    // Carga al montar: el setState ocurre tras el await (no es setState síncrono).
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void loadDetail();
    void loadExpediente();
    void loadRnmc();
  }, [loadDetail, loadExpediente, loadRnmc]);

  const fv = useCallback(
    (key: string): string =>
      detail?.fieldValues.find((f) => f.fieldKey === key)?.valueText ?? '',
    [detail],
  );

  const comprador = useMemo(
    () => detail?.actors.find((a) => a.actorType === 'comprador') ?? null,
    [detail],
  );
  // Vendedor: solo existe en traspaso (parte saliente). En matrícula → null.
  const vendedor = useMemo(
    () => detail?.actors.find((a) => a.actorType === 'vendedor') ?? null,
    [detail],
  );
  const compradorContact = useMemo(
    () => actorsContact.find((a) => a.rol === 'comprador') ?? null,
    [actorsContact],
  );
  const vendedorContact = useMemo(
    () => actorsContact.find((a) => a.rol === 'vendedor') ?? null,
    [actorsContact],
  );
  // Locatario: parte propia de los tipos con leasing (`requiresLessee`, DDL 88). Existe en el
  // expediente desde que se puede capturar, pero el resumen nunca lo armó: solo conocía comprador y
  // vendedor, así que el arrendatario del vehículo no aparecía en la pantalla donde el gestor revisa
  // el trámite antes de radicarlo. Null en los tipos que no lo tienen.
  const locatario = useMemo(
    () => detail?.actors.find((a) => a.actorType === 'locatario') ?? null,
    [detail],
  );
  const locatarioContact = useMemo(
    () => actorsContact.find((a) => a.rol === 'locatario') ?? null,
    [actorsContact],
  );

  // Múltiple Propietario (ADR-0053) — TODOS los actores de cada lado (no solo el ordinal=1 que
  // consumen `vendedor`/`comprador` arriba, para el resumen embebido que no cambia en este PR).
  // `actorsContact` (GET .../actors) ya trae `ordinal`; `CopropietariosEstadoSection` los ordena y
  // no pinta nada con un solo actor (cero regresión sobre el caso mayoritario).
  const vendedoresContact = useMemo(
    () => actorsContact.filter((a) => a.rol === 'vendedor'),
    [actorsContact],
  );
  const compradoresContact = useMemo(
    () => actorsContact.filter((a) => a.rol === 'comprador'),
    [actorsContact],
  );

  const toResumenActor = (a: Actor | null, contact: ProcedureActor | null) =>
    a
      ? {
          nombre: a.fullName,
          documento: a.documentNumber,
          tipoDoc: a.documentType,
          email: a.email ?? contact?.email ?? null,
          telefono: contact?.telefono ?? null,
          direccion: contact?.direccion ?? null,
          ciudad: contact?.ciudad ?? null,
        }
      : null;

  // Identidad aprobada si CUALQUIER validación está en estado 'aprobado'.
  const identidadAprobada = useMemo(
    () => biometric.some((b) => b.status === 'aprobado'),
    [biometric],
  );

  const organismo = useMemo(
    () => ({
      id: fv('transit_office_id'),
      code: fv('transit_office_code'),
      name: fv('transit_office_name'),
      city: fv('transit_office_city'),
    }),
    [fv],
  );
  const organismoSelected = organismo.code.trim() !== '' || organismo.name.trim() !== '';

  // HU5 (registro diferido 2026-11-09) — grupo de placa para el dígito de preferencia. MAQUINARIA y
  // REMOLQUES los decide el catálogo del backend (`GET /fur/template-format`, el mismo que elige la
  // plantilla del FUR); el resto, las listas exactas por clase. Si el formato no llega (error o aún
  // cargando), quedan solo las listas: el selector se comporta como hoy salvo moto/remolque.
  const vehicleClass = fv('vehicle_class');
  const [furTemplateFormat, setFurTemplateFormat] = useState<string | null>(null);
  useEffect(() => {
    if (!instanceId || modalidad !== 'matricula_inicial') return;
    let active = true;
    void Promise.resolve()
      .then(() => tramitesClient.getFurTemplateFormat(instanceId))
      .then((r) => {
        if (active) setFurTemplateFormat(r?.format ?? null);
      })
      .catch(() => {
        if (active) setFurTemplateFormat(null);
      });
    return () => {
      active = false;
    };
  }, [instanceId, modalidad, vehicleClass]);
  const grupoPlaca = grupoPlacaDesdeFormatoFur(furTemplateFormat, vehicleClass);
  // HU #11199 (AC4) — marca escrita al crear el trámite con la secretaría del primer paso. Su ausencia
  // (borradores anteriores al cambio) deja el comportamiento de siempre.
  const organismoElegidoEnPasoUno = fv('transit_office_origen') === 'paso_1' && organismoSelected;

  // Auto-abre el modal al entrar al paso si aún no hay organismo seleccionado.
  const [organismoModalOpen, setOrganismoModalOpen] = useState(false);
  const [autoOpened, setAutoOpened] = useState(false);
  useEffect(() => {
    if (!detail || autoOpened) return;
    // Auto-abrir una sola vez al cargar el detalle; el guard `autoOpened` evita el bucle.
    // En solo lectura nunca se abre el selector de organismo. B11 (HU #10659): en traspaso el OT
    // proviene del RUNT (auto-bind en preflight) y no se selecciona/cambia → nunca se auto-abre.
    // HU #11199 (AC4): con la secretaría elegida en el paso 1 tampoco hay nada que preguntar (y de
    // hecho `organismoSelected` ya es true, así que este guard es redundante pero explícito).
    const faltaElegirlo =
      !organismoSelected && !readOnly && modalidad !== 'traspaso' && !organismoElegidoEnPasoUno;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    if (faltaElegirlo) setOrganismoModalOpen(true);
    setAutoOpened(true);
  }, [detail, organismoSelected, autoOpened, readOnly, modalidad, organismoElegidoEnPasoUno]);

  const handleOrganismoConfirmed = async () => {
    setOrganismoModalOpen(false);
    await loadDetail();
    onRefresh?.();
  };

  // Tras generar la impronta o el FUR, refresca adjuntos para que el resumen y el
  // visor reflejen el nuevo documento sin remontar el paso.
  /**
   * Bug #11145 — <b>el aviso se decide por el expediente, no solo por la petición.</b>
   *
   * El estado solo pasaba a «listo» cuando respondía la generación del FUR, y esa petición puede
   * tardar bastante. El documento, en cambio, se materializa antes: el gestor veía el FUR en el
   * expediente mientras el aviso seguía girando. Con el FUR ya adjunto no hay nada en curso que
   * anunciar, así que el estado efectivo es «listo» pase lo que pase con la petición.
   */
  const furGenerado = useMemo(() => attachments.some((a) => a.tipo === 'fur'), [attachments]);
  const paqueteStatusEfectivo: PaqueteDocsStatus =
    paqueteStatus === 'loading' && furGenerado ? 'ready' : paqueteStatus;

  /**
   * …y para enterarse de que el documento ya está, hay que volver a mirar. Mientras la generación
   * sigue en vuelo se re-lista el expediente periódicamente: en cuanto aparece el FUR, el aviso se
   * retira y el gestor ve el documento sin esperar a que la petición cierre. El sondeo se detiene
   * solo (deja de cumplirse la condición) y nunca corre fuera de ese hueco.
   */
  useEffect(() => {
    if (paqueteStatus !== 'loading' || !instanceId || furGenerado) return;
    const intervalo = setInterval(() => {
      void loadExpediente();
    }, 3_000);
    return () => clearInterval(intervalo);
  }, [paqueteStatus, instanceId, furGenerado, loadExpediente]);

  // Feature #11066 — reporta al shell el estado del paquete (banner: no bloquea Preparar).
  useEffect(() => {
    onPaqueteStatusChangeRef.current?.(paqueteStatusEfectivo);
  }, [paqueteStatusEfectivo]);

  /**
   * Bug #11145 (endurecimiento) — la guarda de "ya no aplica" es el DESMONTAJE, no un cambio de
   * dependencias.
   *
   * Antes se usaba un `cancelled` por ejecución del efecto. Con el guard de arranque
   * (`paqueteKickoffRef`) eso abre un hueco: si una dependencia cambia mientras la generación está en
   * vuelo, React limpia y marca `cancelled`, la ejecución en curso descarta su resultado, y el efecto
   * que vuelve a entrar sale de inmediato porque el guard ya está activo. Nadie deja el estado en
   * «listo». No es el camino que reportó el negocio —ese era la espera larga, resuelta arriba— pero es
   * la misma avería esperando otra ocasión.
   */
  const montadoRef = useRef(true);
  useEffect(() => {
    montadoRef.current = true;
    return () => {
      montadoRef.current = false;
    };
  }, []);

  /** Estado del trámite como PRIMITIVO: `detail` es un objeto nuevo en cada recarga (ver arriba). */
  const estadoDetalle = detail?.status;
  /** HU #13403 — primitivo por la misma razón que `estadoDetalle`. */
  const improntaAutomatica = detail?.improntaGeneracionHabilitada !== false;

  // Feature #11066 — al entrar al paso FUR (con organismo y en borrador/subsanación) pre-genera
  // el paquete + impronta. Preparar/Guardar NO esperan a que termine; Radicar sí exige consolidado.
  useEffect(() => {
    if (!instanceId || readOnly || !organismoSelected) return;
    // Bug #11145 — depende del ESTADO del trámite, no del objeto `detail`: ese objeto se sustituye
    // en cada recarga del detalle y volvía a disparar la limpieza del efecto en mitad de la
    // generación.
    if (estadoDetalle !== 'borrador' && estadoDetalle !== 'subsanacion') return;
    if (paqueteKickoffRef.current) return;
    paqueteKickoffRef.current = true;

    void (async () => {
      setPaqueteStatus('loading');
      try {
        let atts: ProcedureAttachment[] = [];
        try {
          atts = await tramitesClient.getAttachments(instanceId);
          if (montadoRef.current) setAttachments(atts);
        } catch {
          // Si falla el listado, intentamos generar de todas formas.
        }

        const hasImpronta = atts.some((a) => a.tipo === 'impronta');

        // Siempre regenerar el paquete (FUR + mandato): si la placa ya está, hay que pintarla;
        // si aún no (matrícula), las casillas quedan vacías. Un FUR previo sin placa no se conserva.
        await tramitesClient.generarFur(instanceId);

        // La impronta opcional no se genera al entrar al resumen: solo el clic «Generar impronta»
        // del checklist. Obligatoria + generación habilitada conserva la pre-generación.
        let improntaObligatoria = false;
        try {
          const chk = await tramitesClient.getChecklist(instanceId);
          improntaObligatoria = improntaObligatoriaEnChecklist(chk.items);
          if (montadoRef.current) setChecklist(chk.items);
        } catch {
          // Sin checklist no se asume obligatoriedad: no se llama a Kyverum por debajo.
        }
        if (!hasImpronta && improntaAutomatica && improntaObligatoria) {
          try {
            await tramitesClient.generarImpronta(instanceId);
          } catch {
            // Best-effort: sin impronta no bloquea el paso ni Preparar.
          }
        }

        if (!montadoRef.current) return;
        setPaqueteStatus('ready');
        // Solo adjuntos locales — no onRefresh del wizard (evita remount / cambio de estado).
        void loadExpediente();
      } catch {
        if (!montadoRef.current) return;
        paqueteKickoffRef.current = false;
        setPaqueteStatus('error');
      }
    })();
  }, [instanceId, readOnly, organismoSelected, estadoDetalle, improntaAutomatica, loadExpediente]);

  // Transformaciones de vehículo declaradas (`VehicleTransformationsCard`, paso de Requisitos): la
  // reutiliza «Expediente consolidado» como su cuarta casilla de confirmación dinámica — «trámites
  // simultáneos» (captura Step5, `subs`) — porque este módulo no tiene su propio concepto de
  // sub-trámite. Se computa una sola vez para no repetir la lectura de `fieldValues`.
  const transformacionesDeclaradas = summarizeDeclaredTransformations(detail?.fieldValues ?? []);

  // «Organismo de tránsito y preasignación de placa» (captura Step5) — este módulo sigue siendo
  // quien tiene los datos (OT resuelto, catálogo de placas). Antes viajaba como `organismoSlot` para
  // que `MatriculaResumen` lo pintara junto a «Estado de validación de identidad», en la MISMA `grid
  // lg:grid-cols-2` de la captura; al retirarse esa tarjeta (rediseño, la identidad ya vive dentro de
  // cada actor), el organismo vuelve a su propia fila del paso, debajo del resumen — visible en las
  // DOS modalidades (HU #10659/#11199: en traspaso el OT lo fija el RUNT). HU #10799 — la
  // preasignación de placa (Flujo A) sigue exclusiva de matrícula inicial.
  // Sin envolver en un `div`: van como celdas hermanas de la rejilla de tres columnas que pinta
  // `MatriculaResumen`; envolverlas las volvería una sola celda apilada.
  const organismoRow =
    organismoSelected && instanceId ? (
      <>
        <OrganismoInfoCard name={organismo.name} />
        {modalidad === 'matricula_inicial' && organismo.id && (
          <PlacaPreasignadaSection
            instanceId={instanceId}
            plateValue={fv('plate')}
            plateSource={detail?.fieldValues.find((f) => f.fieldKey === 'plate')?.source ?? ''}
            preferredDigitValue={fv('plate_preferred_last_digit')}
            grupoPlaca={grupoPlaca}
            vehicleClass={vehicleClass}
            readOnly={readOnly}
            onRefresh={() => {
              void loadDetail();
              onRefresh?.();
            }}
          />
        )}
      </>
    ) : null;

  return (
    <div className="space-y-8">
      <MatriculaResumen
        resolverEdicion={resolverEdicion}
        modalidad={modalidad}
        partesBiometricas={partesBiometricas}
        rotulosPorRol={rotulosPorRol}
        status={detail?.status ?? 'borrador'}
        rejectedFrom={detail?.rejectedFrom ?? null}
        placa={fv('plate')}
        vehiculo={[fv('vehicle_brand'), fv('vehicle_line'), fv('vehicle_year')]
          .filter(Boolean)
          .join(' ')}
        vin={fv('vin')}
        especificaciones={{
          clase: fv('vehicle_class'),
          servicio: fv('vehicle_service'),
          cilindraje: fv('vehicle_engine_displacement'),
          combustible: fv('vehicle_fuel'),
          carroceria: fv('vehicle_body_type'),
          capacidad: fv('vehicle_passengers'),
          ejes: fv('vehicle_axles'),
          alto: fv('vehicle_height'),
          ancho: fv('vehicle_width'),
          largo: fv('vehicle_length'),
          llantas: fv('vehicle_tires'),
          estado: fv('vehicle_state'),
          motor: fv('vehicle_engine_number'),
          chasis: fv('vehicle_chassis'),
          serie: fv('vehicle_series'),
          // Casilla 19 del FUR — solo aplica con servicio Público o Especial (las dos modalidades).
          empresaVinculadoraRazonSocial: fv('empresa_vinculadora_razon_social'),
          empresaVinculadoraNit: fv('empresa_vinculadora_nit'),
        }}
        vendedor={toResumenActor(vendedor, vendedorContact)}
        comprador={toResumenActor(comprador, compradorContact)}
        locatario={toResumenActor(locatario, locatarioContact)}
        // Múltiple Propietario (ADR-0053) — mismas listas que ya alimentan
        // `CopropietariosEstadoSection` más abajo: el resumen embebido pinta una `ResumenCard` por
        // copropietario cuando el lado tiene 2+ (aditivo — con 0-1, sigue la tarjeta única de
        // siempre vía `vendedor`/`comprador`).
        vendedorActores={vendedoresContact}
        compradorActores={compradoresContact}
        biometric={biometric}
        firmaBaulActores={firmaBaulActores}
        archivosCount={attachments.length}
        identidadAprobada={identidadAprobada}
        firmaBaulPartes={firmaBaulPartes}
        soat={{ estado: fv('soat_estado'), vencimiento: fv('soat_vencimiento') }}
        transformaciones={transformacionesDeclaradas}
        // AC4 (HU #12130) — refleja TODAS las decisiones vigentes: en `PRENDA_INSCRIPCION`/
        // `LEVANTAMIENTO_PRENDA` con la acción complementaria activada llegan dos (constitución +
        // levantamiento), cada una con su propio acreedor/documento. `MatriculaResumen` acepta
        // array y pinta una tarjeta por elemento; con 0-1 elementos el comportamiento no cambia.
        prenda={prenda.map((p) => {
          const docTipo = prendaDocTipoFor(p.decision);
          const docAdj = docTipo ? attachments.find((a) => a.tipo === docTipo) : undefined;
          return {
            decisionLabel: PRENDA_DECISION_LABELS[p.decision],
            acreedorNombre: p.acreedorNombre,
            acreedorDocumento: p.acreedorDocumento,
            documentoLabel: docTipo ? prendaDocLabelFor(p.decision) : null,
            documento: docAdj
              ? {
                  id: docAdj.id,
                  tipo: docAdj.tipo,
                  filename: docAdj.filename,
                  mimetype: docAdj.mimetype,
                }
              : null,
          };
        })}
        fechaTramite={fechaTramite}
        instanceId={instanceId}
        compradorBio={
          biometric.find((b) => b.partyRole === 'comprador') ??
          biometric.find((b) => b.partyRole === null) ??
          null
        }
        vendedorBio={biometric.find((b) => b.partyRole === 'vendedor') ?? null}
        onBiometricRefresh={() => {
          void loadDetail();
          void loadExpediente();
          onRefresh?.();
        }}
        vaultCoveredPartes={vaultCoveredPartes}
        biometricForceEditable={biometricForceEditable}
        observacionesFur={fv('fur_observations') || null}
        prioritario={prioritario}
        onPrioritarioChange={instanceId ? handlePrioritarioChange : undefined}
        extrasSlot={organismoRow}
      />

      {/* Múltiple Propietario (ADR-0053) — visibilidad por copropietario, ver docstring de
          `CopropietariosEstadoSection`. Cada lado es independiente: un traspaso puede tener 3
          vendedores y 1 comprador, o viceversa. */}
      <CopropietariosEstadoSection
        titulo={rotulosPorRol?.vendedor?.trim() || 'Vendedor'}
        actores={vendedoresContact}
        biometric={biometric}
        firmaBaulActores={firmaBaulActores}
      />
      <CopropietariosEstadoSection
        titulo={rotulosPorRol?.comprador?.trim() || 'Comprador'}
        actores={compradoresContact}
        biometric={biometric}
        firmaBaulActores={firmaBaulActores}
      />

      <ExpedienteVisor
        editarDocumentos={resolverEdicion?.('documentos') ?? null}
        instanceId={instanceId}
        attachments={attachments}
        checklist={checklist}
        modalidad={modalidad}
        status={detail?.status ?? 'borrador'}
        onBeforeGenerateConsolidado={guardarFechaTramite}
        consolidadoWizard={consolidadoWizard}
        onAttachmentsChange={() => {
          void loadExpediente();
          // HU #12792 — solo la vigencia: `loadDetail` además reescribe la fecha del trámite.
          if (instanceId) {
            void Promise.resolve()
              .then(() => tramitesClient.getInstance(instanceId))
              .then((d) => setConsolidadoWizard(d?.consolidadoWizard))
              .catch(() => undefined);
          }
          onRefresh?.();
        }}
      />

      {instanceId ? (
        <CotizacionTramitePanel
          instanceId={instanceId}
          estado={detail?.status ?? estadoInicial ?? null}
          familia={familia ?? null}
          procedureTypeId={detail?.procedureTypeId}
        />
      ) : null}

      {/* Borrador: la cronología vive en el resumen. Otros estados: modal de detalle / badge listado. */}
      {(detail?.status ?? 'borrador') === 'borrador' ? (
        <ExpedienteCronologicoAccordion
          statusHistory={detail?.statusHistory ?? []}
          instanceId={instanceId ?? undefined}
        />
      ) : null}

      {rnmcEnabled && <RnmcSection checks={rnmcChecks} loading={rnmcLoading} />}

      {organismoModalOpen && instanceId && modalidad !== 'traspaso' && (
        <OrganismoModal
          instanceId={instanceId}
          suggestedName={fv('transit_office_name')}
          onClose={() => setOrganismoModalOpen(false)}
          onConfirmed={() => void handleOrganismoConfirmed()}
        />
      )}
    </div>
  );
}

// ── Placa (Epic #12550 — ruta decidida por el RUNT) ───────────────────

/**
 * Tarjeta «Placa» del paso FUR en matrícula inicial. Desde la Epic #12550 (ADR-0059 §Ruta Corta) la
 * placa NO la elige el gestor: o ya la trajo el RUNT (Ruta Corta, solo lectura) o la asigna el
 * organismo en Preasignación (Ruta Larga, donde lo único que se declara es el dígito de preferencia,
 * HU #10805). El selector de placas del inventario del OT (HU #10799/#10806) se retiró: elegir una
 * placa aquí dejaba el trámite con placa antes de radicar y lo mandaba a Entregado saltándose la
 * asignación del organismo, que es justo lo que #12549 puso en manos del OT. El inventario de rangos
 * sigue vivo en la consola del organismo, que es quien asigna.
 *
 * Un borrador anterior al cambio puede llegar con una placa elegida por el gestor (`source: 'user'`):
 * se muestra y se ofrece SOLO quitarla, para devolverlo a la Ruta Larga; nunca cambiarla por otra.
 */
export function PlacaPreasignadaSection({
  instanceId,
  plateValue,
  plateSource,
  preferredDigitValue = '',
  grupoPlaca = null,
  vehicleClass = '',
  readOnly,
  onRefresh,
}: {
  instanceId: string;
  plateValue: string;
  plateSource: string;
  /** HU #10805 — dígito de preferencia persistido (field_value `plate_preferred_last_digit`). */
  preferredDigitValue?: string;
  /** HU5 — grupo de placa de la clase: MOTO cambia el texto; REMOLQUE/MAQUINARIA quitan el dígito. */
  grupoPlaca?: GrupoPlaca | null;
  /** HU7 — `vehicle_class`, para que el aviso compare el primer número en motos. */
  vehicleClass?: string;
  readOnly: boolean;
  onRefresh?: () => void;
}) {
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // HU #10805 — dígito de preferencia (0-9) para radicar sin placa: guía para el OT al asignar.
  const [preferredDigit, setPreferredDigit] = useState(() => preferredDigitValue ?? '');
  const [savingDigit, setSavingDigit] = useState(false);

  const placa = plateValue.trim();
  // Ruta Corta — la placa la trajo la consulta del RUNT (no la eligió nadie).
  const vinTienePlacaRunt = placa !== '' && plateSource === 'consultation';
  // Borrador anterior a la Epic #12550 con una placa elegida por el gestor desde el inventario.
  const placaElegida = placa !== '' && plateSource === 'user';
  // Placa entregada por la integración (ICT): solo lectura, sin dígito ni opción de quitarla.
  const placaIct = placa !== '' && plateSource === PLATE_SOURCE_ICT;
  // Registro diferido 2026-11-09 (HU 3) — placa que asignó el organismo en Preasignación
  // (`source: 'ot'`, o placa con source vacío de las asignadas antes de marcar el origen). Se ve en
  // el asistente en solo lectura (enlace directo a /tramites/{id}); desde el listado, un trámite ya
  // asignado abre el detalle, donde `DetalleResumen` pinta el mismo aviso.
  const placaAsignadaPorOt = esPlacaAsignadaPorOt(placa, plateSource);
  // HU10 — moto y motocarro: el dígito es el primer número de la placa.
  const digitoPrimerNumero = grupoPlaca === 'MOTO' || grupoPlaca === 'MOTOCARRO';

  // Quitar una placa elegida por el gestor (borradores antiguos): limpia `plate` (='') y regenera el
  // FUR. Sin placa, el trámite vuelve a la Ruta Larga y el organismo la asigna en Preasignación.
  const clearPlate = async () => {
    setSaving(true);
    setError(null);
    try {
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'plate', valueText: '' },
      ]);
      await tramitesClient.generarFur(instanceId);
      onRefresh?.();
    } catch {
      setError('No se pudo quitar la placa. Inténtalo de nuevo.');
    } finally {
      setSaving(false);
    }
  };

  // HU #10805 — persiste el dígito de preferencia (o lo limpia con ''). Solo es una guía para el OT;
  // no cambia el enrutamiento: sin placa el trámite sigue cayendo por preasignación.
  const saveDigit = async (value: string) => {
    setPreferredDigit(value);
    setSavingDigit(true);
    setError(null);
    try {
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'plate_preferred_last_digit', valueText: value },
      ]);
      onRefresh?.();
    } catch {
      setError('No se pudo guardar el dígito de preferencia. Inténtalo de nuevo.');
    } finally {
      setSavingDigit(false);
    }
  };

  // Tarjeta siempre abierta (rediseño): en la propuesta, «Organismo de tránsito y preasignación de
  // placa» es una tarjeta fija, no un desplegable — el gestor la necesita visible junto al organismo,
  // no detrás de un clic. Mismo tratamiento que `ResumenCard` de `MatriculaResumen`.
  const shell = (children: ReactNode) => (
    <section aria-label="Placa" className={WIZARD_CARD}>
      <div className="mb-3 flex items-center gap-2">
        <span
          className="h-4 w-1 shrink-0 rounded-full"
          style={{ background: 'var(--color-flit-brand)' }}
          aria-hidden="true"
        />
        <WizardCardHeader title="Placa" level="h4" className="" />
      </div>
      {children}
    </section>
  );

  if (vinTienePlacaRunt) {
    return shell(
      <p className="mt-2 text-xs opacity-80" data-testid="fur-placa-ruta-corta">
        El vehículo ya tiene la placa <span className="font-mono font-semibold">{placa}</span>{' '}
        asignada según el RUNT. Llegará al organismo listo para su decisión; la placa y el organismo no
        se pueden modificar.
      </p>,
    );
  }

  if (placaIct) {
    return shell(
      <p className="mt-2 text-xs opacity-80" data-testid="fur-placa-ict">
        El vehículo llega con la placa <span className="font-mono font-semibold">{placa}</span>{' '}
        enviada por la integración. Llegará al organismo listo para su decisión.
      </p>,
    );
  }

  if (placaElegida) {
    return shell(
      <div className="mt-2 flex flex-col gap-2">
        <p className="text-xs opacity-80">
          Placa elegida antes del cambio de reglas: <span className="font-mono font-semibold">{placa}</span>.
          Desde ahora la placa la asigna el organismo de tránsito en Preasignación.
        </p>
        {error && (
          <p className="text-xs font-medium" style={{ color: 'var(--destructive)' }} role="alert">
            {error}
          </p>
        )}
        {!readOnly && (
          <button
            type="button"
            disabled={saving}
            onClick={() => void clearPlate()}
            className="self-start rounded-lg border px-3 py-1 text-xs font-semibold disabled:opacity-50"
          >
            Quitar placa
          </button>
        )}
      </div>,
    );
  }

  if (placaAsignadaPorOt) {
    return shell(
      <div className="mt-2 flex flex-col gap-2" data-testid="fur-placa-asignada-ot">
        <p className="text-xs opacity-80">
          El organismo de tránsito asignó la placa{' '}
          <span className="font-mono font-semibold uppercase tracking-wider">{placa}</span>.
        </p>
        <AvisoDigitoPlacaOt placa={placa} source={plateSource} digito={preferredDigitValue} clase={vehicleClass} />
      </div>,
    );
  }

  return shell(
    <div className="mt-2 flex flex-col gap-3" data-testid="fur-placa-ruta-larga">
      <p className="text-xs opacity-70">
        El vehículo no tiene placa. El organismo de tránsito la asignará en Preasignación.
      </p>
      {error && (
        <p className="text-xs font-medium" style={{ color: 'var(--destructive)' }} role="alert">
          {error}
        </p>
      )}
      {/* HU #10805 — dígito de preferencia para radicar sin placa (guía para el OT; opcional).
          HU5 (2026-11-09) — remolque y maquinaria no llevan dígito (D2); en motos es el primer
          número de la serie numérica. */}
      {grupoPlacaPideDigito(grupoPlaca) && (
        <label className="mt-1 flex flex-col gap-1 text-xs font-semibold">
          <span>
            {digitoPrimerNumero ? 'Dígito numérico de preferencia (opcional):' : 'Dígito de preferencia (opcional):'}{' '}
            <span className="font-normal opacity-70">
              {grupoPlaca === 'MOTOCARRO'
                ? 'Indica el número con el que prefieres que empiece la placa del motocarro (ej. X23ABC). El OT lo tomará como guía al preasignar.'
                : grupoPlaca === 'MOTO'
                ? 'Indica el número con el que prefieres que empiece la serie numérica de la moto (ej. ABCX2D o ABCX2). El OT lo tomará como guía al preasignar.'
                : 'Indica el número en el que prefieres que termine la placa. El OT lo toma como guía: puede asignar una placa que termine en ese dígito u otra.'}
            </span>
          </span>
          <select
            value={preferredDigit}
            disabled={readOnly || savingDigit}
            onChange={(e) => void saveDigit(e.target.value)}
            aria-label="Dígito de preferencia de placa"
            className="mt-1 w-44 rounded-lg border px-2 py-1 text-xs"
          >
            <option value="">Sin preferencia</option>
            {['0', '1', '2', '3', '4', '5', '6', '7', '8', '9'].map((d) => (
              <option key={d} value={d}>
                {/* D4 — en motos el dígito es el primer número de la placa. */}
                {digitoPrimerNumero ? `Inicia en ${d}` : `Termina en ${d}`}
              </option>
            ))}
          </select>
        </label>
      )}
    </div>,
  );
}

// ── Organismo de tránsito (modal de selección; no se muestra en el resumen) ─

function OrganismoModal({
  instanceId,
  suggestedName,
  onClose,
  onConfirmed,
}: {
  instanceId: string;
  suggestedName: string;
  onClose: () => void;
  onConfirmed: () => void;
}) {
  const [query, setQuery] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // OTs habilitados para la empresa (catálogo real filtrado por grants). El operador
  // solo puede elegir de esta lista; ya no es un catálogo estático del frontend.
  const [offices, setOffices] = useState<TransitOfficeOption[]>([]);
  const [loading, setLoading] = useState(true);
  // B5 (guardián de diseño) — trampa de foco + retorno de foco + Escape. El foco inicial va al
  // buscador (antes `autoFocus` nativo), no al primer focusable del DOM (el botón Cerrar).
  const dialogRef = useRef<HTMLDivElement>(null);
  const searchInputRef = useRef<HTMLInputElement>(null);
  useWizardFocusTrap(dialogRef, { active: true, onEscape: onClose, initialFocusRef: searchInputRef });
  useBloqueoScroll(true);

  useEffect(() => {
    let active = true;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setLoading(true);
    tramitesClient
      .listTransitOffices()
      .then((list) => {
        if (active) setOffices(list);
      })
      .catch(() => {
        if (active) setError('No se pudieron cargar los organismos habilitados.');
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, []);

  // Sugerencia desde RUNT: solo se ofrece si el organismo registrado en RUNT está
  // entre los HABILITADOS de la empresa (no se puede radicar en uno no habilitado).
  const runtSuggestion = useMemo<TransitOfficeOption | null>(() => {
    const n = suggestedName.trim().toLowerCase();
    if (!n) return null;
    return offices.find((o) => o.name.toLowerCase() === n) ?? null;
  }, [suggestedName, offices]);

  const results = useMemo(() => {
    const q = query.trim().toLowerCase();
    const list = q
      ? offices.filter(
          (o) =>
            o.name.toLowerCase().includes(q) || o.code.toLowerCase().includes(q),
        )
      : offices;
    return list.slice(0, 40);
  }, [query, offices]);

  const persist = async (org: TransitOfficeOption) => {
    setSaving(true);
    setError(null);
    try {
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: 'transit_office_id', valueText: org.id },
        { formFieldId: null, fieldKey: 'transit_office_code', valueText: org.code },
        { formFieldId: null, fieldKey: 'transit_office_name', valueText: org.name },
        { formFieldId: null, fieldKey: 'transit_office_city', valueText: org.cityCode },
      ]);
      // HU #10799 — la selección de placa (Flujo A) ya no vive aquí: es una SECCIÓN explícita del paso FUR
      // (PlacaPreasignadaSection). El modal solo confirma el OT.
      onConfirmed();
    } catch {
      setError('No se pudo guardar el organismo. Inténtalo de nuevo.');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div
      // Homologación #14507 — velo, panel y franja del Modal, en su sitio (mismo foco y Escape).
      className={`fixed inset-0 z-50 grid place-items-center px-4 ${MODAL_VELO_CLS}`}
      role="dialog"
      aria-modal="true"
      aria-label="Seleccionar organismo de tránsito"
    >
      <div
        ref={dialogRef}
        tabIndex={-1}
        className={`${DIALOGO_PANEL} p-6 w-full max-w-lg flex flex-col max-h-[85dvh] outline-none focus:ring-0`}
      >
        <div className={`${DIALOGO_FRANJA} -mx-6 -mt-6 mb-4 justify-between`}>
          <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
          <div className="relative z-[1] min-w-0">
            <h3 className={DIALOGO_FRANJA_TITULO}>Organismo de tránsito</h3>
            <p className="mt-1 text-xs leading-snug opacity-85">Elige dónde se radicará el trámite.</p>
          </div>
          <button type="button" onClick={onClose} aria-label="Cerrar" className={DIALOGO_FRANJA_CERRAR}>
            <Icono nombre="cerrar" className="h-5 w-5" />
          </button>
        </div>

        {runtSuggestion && (
          <button
            type="button"
            onClick={() => void persist(runtSuggestion)}
            disabled={saving}
            className="mb-3 w-full text-left rounded-xl border p-3 disabled:opacity-50"
            style={{ borderColor: 'var(--color-flit-brand)', background: 'color-mix(in srgb, var(--color-flit-brand) 6%, transparent)' }}
          >
            <p className="text-xs font-semibold uppercase" style={{ color: 'var(--color-flit-brand)' }}>
              Usar el organismo registrado en RUNT
            </p>
            <p className="text-xs font-semibold mt-0.5">{runtSuggestion.name}</p>
            {runtSuggestion.code && (
              <p className="text-xs opacity-70">{runtSuggestion.code}</p>
            )}
          </button>
        )}

        <div className="relative mb-3">
          <Icono nombre="buscar" className="absolute left-3 top-1/2 -translate-y-1/2 h-3.5 w-3.5 opacity-50" />
          <input
            ref={searchInputRef}
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Buscar por nombre o código…"
            aria-label="Buscar organismo de tránsito"
            className={`${INPUT_BASE} pl-9`}
          />
        </div>

        {error && (
          <p className="text-xs font-medium mb-2" style={{ color: 'var(--destructive)' }} role="alert">
            {error}
          </p>
        )}

        <ul className="space-y-1.5 overflow-y-auto overscroll-contain" aria-label="Catálogo de organismos">
          {results.map((o) => (
            <li key={o.id}>
              <button
                type="button"
                onClick={() => void persist(o)}
                disabled={saving}
                className="w-full text-left rounded-xl border p-2.5 hover:border-flit-brand disabled:opacity-50"
              >
                <p className="text-xs font-semibold">{o.name}</p>
                <p className="text-xs opacity-70">{o.code}</p>
              </button>
            </li>
          ))}
          {loading && (
            <li className="text-xs opacity-60 py-3 text-center">
              Cargando organismos habilitados…
            </li>
          )}
          {!loading && offices.length === 0 && (
            <li className="text-xs py-3 text-center" style={{ color: 'var(--badge-warning-fg)' }}>
              Tu compañía no tiene organismos de tránsito habilitados. Contacta al
              administrador para habilitarlos.
            </li>
          )}
          {!loading && offices.length > 0 && results.length === 0 && (
            <li className="text-xs opacity-60 py-3 text-center">
              Sin resultados para «{query}».
            </li>
          )}
        </ul>
      </div>
    </div>
  );
}

// ── Participantes (portal) ────────────────────────────────────────────
// Feature #11211 — fuera del camino feliz del wizard; se exporta para reactivación futura
// sin eliminar la UI (APIs listParticipantes / invitarParticipante intactas).

export function ParticipantesSection({ instanceId }: { instanceId: string | null }) {
  const readOnly = useWizardReadOnly();
  const [participants, setParticipants] = useState<Participant[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [lastLink, setLastLink] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!instanceId) return;
    try {
      const list = await tramitesClient.listParticipantes(instanceId);
      setParticipants(list);
      setError(() => null);
    } catch (err) {
      setError(() =>
        err instanceof Error ? err.message : 'Error al cargar los participantes.',
      );
    }
  }, [instanceId]);

  useEffect(() => {
    void load();
  }, [load]);

  const refresh = async () => {
    await load();
  };

  const [rol, setRol] = useState<ParticipantRol>('comprador');
  const [nombre, setNombre] = useState('');
  const [email, setEmail] = useState('');
  const [telefono, setTelefono] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);

  const handleInvite = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!instanceId) return;
    if (!nombre.trim() || !email.trim()) {
      setFormError('Completa nombre y correo.');
      return;
    }
    if (!EMAIL_RE.test(email.trim())) {
      setFormError('Correo no válido.');
      return;
    }
    setFormError(null);
    setSubmitting(true);
    try {
      const result = await tramitesClient.invitarParticipante(instanceId, {
        rol,
        nombre: nombre.trim(),
        email: email.trim(),
        telefono: telefono.trim() || null,
        whatsappOptIn: false,
      });
      setLastLink(absoluteLink(result.magicLinkPath));
      setNombre('');
      setEmail('');
      setTelefono('');
      await refresh();
    } catch (err) {
      const msg = err instanceof Error ? err.message : '';
      setFormError(
        msg.startsWith('409')
          ? 'Ya existe un participante activo para este rol.'
          : 'No se pudo invitar al participante.',
      );
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <section className="space-y-4" aria-label="Participantes del portal">
      <WizardCardHeader
        title="Participantes (portal)"
        subtitle="Invita a las partes a completar su parte vía un enlace de portal (consentimiento, documentos, biométrica y firma). En DEV el enlace se entrega manualmente (sin envío de correo)."
      />

      {error && (
        <div
          className="rounded-xl p-3 text-xs border"
          style={{ borderColor: 'var(--badge-danger-border)', background: 'var(--badge-danger-bg)', color: 'var(--badge-danger-fg)' }}
          role="alert"
          aria-live="polite"
        >
          {error}
        </div>
      )}

      {!readOnly && (
      <form
        onSubmit={handleInvite}
        className="rounded-xl border p-4 space-y-3"
        noValidate
      >
        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
          <div>
            <label htmlFor="part-rol" className="text-xs font-semibold mb-1.5 block">
              Rol
            </label>
            <select
              id="part-rol"
              value={rol}
              onChange={(e) => setRol(e.target.value as ParticipantRol)}
              className={INPUT_BASE}
            >
              {ROL_OPTIONS.map((o) => (
                <option key={o.value} value={o.value}>
                  {o.label}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label htmlFor="part-nombre" className="text-xs font-semibold mb-1.5 block">
              Nombre completo
            </label>
            <input
              id="part-nombre"
              type="text"
              value={nombre}
              onChange={(e) => setNombre(e.target.value)}
              className={INPUT_BASE}
            />
          </div>
          <div>
            <label htmlFor="part-email" className="text-xs font-semibold mb-1.5 block">
              Correo electrónico
            </label>
            <input
              id="part-email"
              type="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              className={INPUT_BASE}
            />
          </div>
          <div>
            <label htmlFor="part-telefono" className="text-xs font-semibold mb-1.5 block">
              Teléfono <span className="opacity-50 font-normal">(opcional)</span>
            </label>
            <input
              id="part-telefono"
              type="tel"
              value={telefono}
              onChange={(e) => setTelefono(e.target.value)}
              className={INPUT_BASE}
            />
          </div>
        </div>

        {formError && (
          <p className="text-xs font-medium" style={{ color: 'var(--destructive)' }} role="alert">
            {formError}
          </p>
        )}

        <div className="flex justify-end">
          <button
            type="submit"
            disabled={submitting || !instanceId}
            className="px-5 py-2 rounded-xl text-xs font-semibold text-white disabled:opacity-50"
            style={{ background: WIZARD_CTA_GRADIENT }}
          >
            {submitting ? 'Invitando…' : 'Invitar participante'}
          </button>
        </div>
      </form>
      )}

      {lastLink && (
        <div className="space-y-2">
          <p className="text-xs font-semibold" style={{ color: 'var(--flit-success-ink)' }}>
            Enlace de portal generado (DEV: sin envío de correo).
          </p>
          <CopyLink link={lastLink} label="Enlace de portal del participante" />
        </div>
      )}

      <ul className="space-y-2" aria-label="Lista de participantes">
        {(participants ?? []).map((p) => (
          <ParticipantRow
            key={p.id}
            instanceId={instanceId}
            participant={p}
            onReinvited={(link) => setLastLink(link)}
            onChanged={() => void refresh()}
          />
        ))}
        {participants !== null && participants.length === 0 && (
          <li className="text-xs opacity-60">Aún no hay participantes invitados.</li>
        )}
      </ul>
    </section>
  );
}

function ParticipantRow({
  instanceId,
  participant: p,
  onReinvited,
  onChanged,
}: {
  instanceId: string | null;
  participant: Participant;
  onReinvited: (link: string) => void;
  onChanged: () => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const readOnly = useWizardReadOnly();

  const handleReinvite = async () => {
    if (!instanceId) return;
    setBusy(true);
    setError(null);
    try {
      const result = await tramitesClient.reinvitarParticipante(instanceId, p.id);
      onReinvited(absoluteLink(result.magicLinkPath));
      onChanged();
    } catch (err) {
      const msg = err instanceof Error ? err.message : '';
      setError(
        msg.startsWith('429')
          ? 'Espera 24h antes de reenviar el recordatorio.'
          : msg.startsWith('409')
            ? 'El participante ya finalizó su parte.'
            : 'No se pudo reinvitar.',
      );
    } finally {
      setBusy(false);
    }
  };

  return (
    <li className="rounded-xl border p-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="text-xs font-semibold capitalize">
            {p.rol} · {p.nombre}
          </p>
          <p className="text-xs opacity-70 truncate">{p.email}</p>
          <div className="mt-1 flex flex-wrap gap-1.5">
            <StatusBadge
              label={p.consentDado ? 'Consentimiento dado' : 'Sin consentimiento'}
              tone={p.consentDado ? 'success' : 'neutral'}
            />
            {p.completado ? (
              <StatusBadge label="Completado" tone="success" />
            ) : p.expirado ? (
              <StatusBadge label="Expirado" tone="neutral" />
            ) : (
              <StatusBadge label="Pendiente" tone="warning" />
            )}
          </div>
        </div>
        {!p.completado && !readOnly && (
          <button
            type="button"
            onClick={() => void handleReinvite()}
            disabled={busy || !instanceId}
            className="rounded-xl border px-3 py-1.5 text-xs font-semibold shrink-0 disabled:opacity-50"
            style={{ borderColor: 'var(--color-flit-brand)', color: 'var(--color-flit-brand)' }}
          >
            {busy ? 'Reinvitando…' : 'Reinvitar'}
          </button>
        )}
      </div>
      {error && (
        <p className="text-xs font-medium mt-1.5" style={{ color: 'var(--destructive)' }} role="alert">
          {error}
        </p>
      )}
    </li>
  );
}

/** Feature #11066 — fecha local YYYY-MM-DD para precargar "Fecha del trámite". */
function todayIsoDate(): string {
  const d = new Date();
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${y}-${m}-${day}`;
}

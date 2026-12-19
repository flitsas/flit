import { StrictMode } from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

import type {
  CommercialData,
  PreflightSnapshot,
  ProcedureConfiguration,
  WizardState,
} from '@/lib/api/types/procedure-runtime';

// AC1 (HU #10882) — error mínimo con la misma forma `{ status, problem }` que
// TramitesApiError (lib/api/tramites-client.ts) para simular el 409 DUPLICATE_ACTIVE_PROCEDURE
// que devuelve el preflight (HU #10876). getDuplicateActiveProcedureId detecta por forma (duck
// typing), no por `instanceof`, así que esta clase local basta sin depender de la real.
class FakeTramitesApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    public readonly problem: Record<string, unknown> | null,
  ) {
    super(message);
  }
}

// ── Mock del cliente HTTP (sin red real) ───────────────────────────
const mocks = vi.hoisted(() => ({
  forzarMatricula: vi.fn(),
  listPublishedProcedureTypes: vi.fn(),
  getCamaraComercioRequirements: vi.fn(() => Promise.resolve([])),
  createInstance: vi.fn(),
  getInstance: vi.fn(),
  getWizardState: vi.fn(),
  patchFieldValues: vi.fn(),
  // HU #10883 — autosave del paso (PATCH current-step). Mockeado aquí también porque el wizard lo
  // dispara al avanzar de paso (goToStep/handleContinue), invocado por varios tests de este archivo
  // que no son específicos de HU #10883 (ver el archivo dedicado hu10883-autosave-current-step.test.tsx).
  setCurrentStep: vi.fn(),
  runPreflight: vi.fn(),
  getPreflight: vi.fn(),
  getConsultationConfig: vi.fn(),
  getCommercial: vi.fn(),
  putCommercial: vi.fn(),
  submitInstance: vi.fn(),
  transitionInstance: vi.fn(),
  finalizeDraft: vi.fn(),
  // dependencias de los componentes embebidos
  getActors: vi.fn(),
  saveActors: vi.fn(),
  getChecklist: vi.fn(),
  getAttachments: vi.fn(),
  uploadAttachment: vi.fn(),
  deleteAttachment: vi.fn(),
  listTransitOffices: vi.fn(),
  getBiometricState: vi.fn(),
  iniciarBiometric: vi.fn(),
  simulateBiometric: vi.fn(),
  ensureIdentity: vi.fn(),
  runtPersonLookup: vi.fn(),
  ruesPersonLookup: vi.fn(),
  lookupLegalRepresentativeByNit: vi.fn(),
  actorContactLookup: vi.fn(),
  // HU #10875 — panel consolidado de identidad (IdentityStatusPanel), montado por el wizard siempre
  // que hay instanceId.
  getInstanceIdentityValidationAlerts: vi.fn(),
  // dependencias del paso FUR (FirmaFurStep)
  listBiometric: vi.fn(),
  listFirmas: vi.fn(),
  listParticipantes: vi.fn(),
  // Feature #11066 — Preparar dispara FUR + impronta + consolidado.
  generarFur: vi.fn(),
  generarImpronta: vi.fn(),
  generarConsolidado: vi.fn(),
  getPrenda: vi.fn(),
  // HU #13146 — firmante previsto del mandato (solo lectura).
  getMandateSigner: vi.fn(),
  // Declaraciones del paso de requisitos (tipo de servicio, casilla 18 del FUR).
  listVehicleServiceTypes: vi.fn(),
  ruesPreview: vi.fn(),
}));

// AC1 (HU #10882) — el wizard también importa `getDuplicateActiveProcedureId` de este módulo; se
// reimplementa aquí (idéntica a lib/api/tramites-client.ts: duck-typing sobre `{status, problem}`,
// sin red) porque el módulo real está mockeado por completo más abajo.
function getDuplicateActiveProcedureId(err: unknown): string | null {
  if (!err || typeof err !== 'object') return null;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 409 || !problem || typeof problem !== 'object') return null;
  const { title, procedureInstanceId } = problem as { title?: unknown; procedureInstanceId?: unknown };
  if (title !== 'DUPLICATE_ACTIVE_PROCEDURE' || typeof procedureInstanceId !== 'string') return null;
  return procedureInstanceId;
}

// AC1/AC2 (HU #10884) — mismo patrón: reimplementación local (duck-typing sobre `{status, problem}`)
// de `getVehicleStateBlock` (lib/api/tramites-client.ts), porque el módulo real está mockeado abajo.
function getVehicleStateBlock(
  err: unknown,
): {
  vehicleStatus: string;
  procedureType: string;
  canForce: boolean;
  transitOfficeName: string | null;
  registrationDate: string | null;
} | null {
  if (!err || typeof err !== 'object') return null;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return null;
  const { title, vehicleStatus, procedureType, canForce, transitOfficeName, registrationDate } =
    problem as Record<string, unknown>;
  if (title !== 'VEHICLE_STATE_INVALID_FOR_TYPE' || typeof vehicleStatus !== 'string') return null;
  return {
    vehicleStatus,
    procedureType: typeof procedureType === 'string' ? procedureType : '',
    canForce: canForce === true,
    transitOfficeName: typeof transitOfficeName === 'string' ? transitOfficeName : null,
    registrationDate: typeof registrationDate === 'string' ? registrationDate : null,
  };
}

// HU #11199/#11200 — misma reimplementación local de `isTransitOfficeUnavailable`, por la misma razón.
function isTransitOfficeUnavailable(err: unknown): boolean {
  if (!err || typeof err !== 'object') return false;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return false;
  return (problem as { title?: unknown }).title === 'TRANSIT_OFFICE_NOT_AVAILABLE';
}

// Cambio de carrocería sobre un vehículo sin carrocería: misma reimplementación local, por la misma razón.
function isVehicleBodyTypeMissing(err: unknown): boolean {
  if (!err || typeof err !== 'object') return false;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return false;
  return (problem as { title?: unknown }).title === 'VEHICLE_BODY_TYPE_MISSING';
}

// Epic #12550 — Ruta Corta ante un organismo no habilitado: misma reimplementación local.
function getOrganismoRuntNoHabilitado(err: unknown): string | null {
  if (!err || typeof err !== 'object') return null;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return null;
  const { title, transitOfficeName } = problem as { title?: unknown; transitOfficeName?: unknown };
  if (title !== 'organismo_runt_no_habilitado') return null;
  return typeof transitOfficeName === 'string' ? transitOfficeName : 'el organismo reportado por el RUNT';
}

// Levantamiento de prenda sobre un vehículo sin gravamen: misma reimplementación local.
function isVehiclePrendaMissing(err: unknown): boolean {
  if (!err || typeof err !== 'object') return false;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return false;
  return (problem as { title?: unknown }).title === 'VEHICLE_PRENDA_MISSING';
}

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
  getDuplicateActiveProcedureId,
  getVehicleStateBlock,
  isTransitOfficeUnavailable,
  isVehicleBodyTypeMissing,
  isVehiclePrendaMissing,
  getOrganismoRuntNoHabilitado,
  // Mismo duck-typing que la implementación real (`err.status === 503`): lo importa
  // DeclaracionesTramite, que el paso de requisitos monta siempre.
  isRuesPreviewUnavailable: (err: unknown) =>
    !!err && typeof err === 'object' && (err as { status?: unknown }).status === 503,
}));

// El wizard usa useToast() para el aviso de "enviado a tránsito"; se stubea para
// no exigir <ToastProvider> en cada render y poder asertar el mensaje.
const toastShow = vi.hoisted(() => vi.fn());
vi.mock('@/components/admin/Toast', () => ({
  useToast: () => ({ show: toastShow }),
}));

// HU #10539 — el paso de consulta usa useRouter() para el CTA "Iniciar traspaso".
const routerPush = vi.hoisted(() => vi.fn());
vi.mock('next/navigation', () => ({
  useRouter: () => ({ push: routerPush, replace: vi.fn(), prefetch: vi.fn() }),
}));

import { TramiteWizard } from '@/components/operacion/TramiteWizard';

const CONFIG: ProcedureConfiguration = {
  id: 'type-1',
  code: 'TRASPASO_STD',
  name: 'Traspaso estándar',
  family: 'TRASPASO',
  publishedAt: '2026-06-18T00:00:00Z',
  conformationRules: [],
  steps: [],
};

const MATRICULA_WIZARD: WizardState = {
  modalidad: 'matricula_inicial',
  tipologiaCodigo: 'matricula_inicial',
  totalSteps: 5,
  canSubmit: false,
  blockers: ['documentos_incompletos'],
  status: 'borrador',
  allowedTransitions: ['anulado', 'preparado'],
  steps: [
    { index: 0, key: 'consulta_vin', label: 'Consulta VIN', status: 'complete', reasons: [] },
        { index: 1, key: 'documentos', label: 'Datos y Documentos del Trámite', status: 'incomplete', reasons: ['documentos_incompletos'] },
    { index: 2, key: 'comprador', label: 'Comprador', status: 'incomplete', reasons: ['runt_comprador'] },
    { index: 3, key: 'identidad', label: 'Identidad', status: 'locked', reasons: [] },
    { index: 4, key: 'fur', label: 'FUR', status: 'locked', reasons: [] },
  ],
};

const TRASPASO_WIZARD: WizardState = {
  modalidad: 'traspaso',
  tipologiaCodigo: 'traspaso',
  totalSteps: 6,
  canSubmit: false,
  blockers: ['preflight_red'],
  status: 'borrador',
  allowedTransitions: ['anulado', 'preparado'],
  // Orden real del backend (`WizardStateQuery.StepKey`): consulta → vendedor → comprador →
  // documentos → identidad → fur. Los datos comerciales dejaron de ser un paso propio y viven en
  // Requisitos (`documentos`); el hueco lo ocupa Identidad, que en traspaso valida a las dos partes.
  // Tras fusionar vendedor+comprador en "Actores", el asistente pinta CINCO pasos, los mismos de
  // matrícula: Consulta Vehículo · Actores · Requisitos · Validación de Identidad · Resumen.
  steps: [
    { index: 0, key: 'consulta', label: 'Consulta', status: 'complete', reasons: [] },
    { index: 1, key: 'vendedor', label: 'Vendedor', status: 'complete', reasons: [] },
    { index: 2, key: 'comprador', label: 'Comprador', status: 'complete', reasons: [] },
    { index: 3, key: 'documentos', label: 'Documentos', status: 'complete', reasons: [] },
    { index: 4, key: 'identidad', label: 'Identidad', status: 'complete', reasons: [] },
    { index: 5, key: 'fur', label: 'FUR', status: 'incomplete', reasons: ['fur_pendiente'] },
  ],
};

// Wizard con TODOS los pasos completos: el caso típico de un trámite ya enviado
// a tránsito (submitted), navegable de extremo a extremo en solo lectura.
const SUBMITTED_WIZARD: WizardState = {
  modalidad: 'matricula_inicial',
  tipologiaCodigo: 'matricula_inicial',
  totalSteps: 5,
  canSubmit: true,
  blockers: [],
  status: 'entregado',
  allowedTransitions: ['aprobado', 'rechazado'],
  steps: [
    { index: 0, key: 'consulta_vin', label: 'Consulta VIN', status: 'complete', reasons: [] },
    { index: 1, key: 'documentos', label: 'Datos y Documentos del Trámite', status: 'complete', reasons: [] },
    { index: 2, key: 'comprador', label: 'Comprador', status: 'complete', reasons: [] },
    { index: 3, key: 'identidad', label: 'Identidad', status: 'complete', reasons: [] },
    { index: 4, key: 'fur', label: 'FUR', status: 'complete', reasons: [] },
  ],
};

const GREEN_PREFLIGHT: PreflightSnapshot = {
  overall: 'green',
  checks: [
    { key: 'soat', label: 'SOAT', status: 'ok', source: 'RUNT', message: 'Vigente' },
  ],
  createdAt: '2026-06-18T00:00:00Z',
};

const EMPTY_COMMERCIAL: CommercialData = {
  valorVenta: null,
  causal: null,
  tasaImpuesto: null,
  derechos: null,
  metodoPago: null,
};

beforeEach(() => {
  vi.clearAllMocks();
  mocks.createInstance.mockResolvedValue({ id: 'inst-1' });
  mocks.getInstance.mockResolvedValue({ id: 'inst-1', fieldValues: [] });
  mocks.getWizardState.mockResolvedValue(MATRICULA_WIZARD);
  mocks.patchFieldValues.mockResolvedValue({ id: 'inst-1', fieldValues: [] });
  mocks.setCurrentStep.mockResolvedValue({ id: 'inst-1', currentStep: null });
  mocks.runPreflight.mockResolvedValue(GREEN_PREFLIGHT);
  mocks.getPreflight.mockResolvedValue(null);
  // HU #10478 — por defecto Kyverum-first (selector visible; consult legacy manda CC).
  mocks.getConsultationConfig.mockResolvedValue({
    vehicleVin: 'kyverum_runt',
    vehiclePlate: 'kyverum_runt',
    conductor: 'kyverum_runt_conductor',
  });
  mocks.getCommercial.mockResolvedValue(EMPTY_COMMERCIAL);
  mocks.putCommercial.mockResolvedValue(EMPTY_COMMERCIAL);
  mocks.submitInstance.mockResolvedValue({ id: 'inst-1' });
  mocks.transitionInstance.mockImplementation((_id: string, status: string) => Promise.resolve({ id: 'inst-1', status }));
  mocks.finalizeDraft.mockResolvedValue({ id: 'inst-1', status: 'borrador', draftFinalizedAt: '2026-06-24T12:00:00Z' });
  mocks.getActors.mockResolvedValue([]);
  mocks.saveActors.mockResolvedValue(undefined);
  mocks.lookupLegalRepresentativeByNit.mockResolvedValue(null);
  mocks.actorContactLookup.mockResolvedValue({ found: false });
  mocks.runtPersonLookup.mockResolvedValue({
    found: true,
    fullName: 'Pedro Vendedor',
    firstName: 'Pedro',
    lastName: 'Vendedor',
    documentType: 'CC',
    documentNumber: '999',
    source: 'RUNT',
    mode: 'mock',
  });
  mocks.ruesPersonLookup.mockResolvedValue({
    found: true,
    razonSocial: 'Empresa SAS',
    documentNumber: '900',
    source: 'RUES',
    mode: 'mock',
  });
  mocks.getChecklist.mockResolvedValue({ items: [], faltanObligatorios: 0, completo: true });
  mocks.getAttachments.mockResolvedValue([]);
  mocks.listTransitOffices.mockResolvedValue([]);
  mocks.getBiometricState.mockResolvedValue({ validations: [], provider: 'mock' });
  mocks.getInstanceIdentityValidationAlerts.mockResolvedValue({ alerts: [], total: 0 });
  mocks.simulateBiometric.mockResolvedValue({ id: 'bio-1', status: 'aprobado' });
  mocks.iniciarBiometric.mockResolvedValue({ validation: { id: 'bio-1', status: 'en_proceso' } });
  mocks.listBiometric.mockResolvedValue([]);
  mocks.listFirmas.mockResolvedValue([]);
  mocks.listParticipantes.mockResolvedValue([]);
  mocks.generarFur.mockResolvedValue({ documents: [] });
  mocks.generarImpronta.mockResolvedValue({
    attachmentId: 'imp-1',
    filename: 'impronta.pdf',
    sha256: 'imp',
    radicado: 'R-1',
    hash: 'h',
  });
  mocks.getPrenda.mockResolvedValue([]);
  mocks.getMandateSigner.mockResolvedValue({ estado: 'no_aplica', modo: 'block' });
  mocks.generarConsolidado.mockResolvedValue({
    document: { attachmentId: 'c-1', tipo: 'consolidado', filename: 'c.pdf', sha256: 'abc' },
    regenerado: true,
  });
  mocks.listVehicleServiceTypes.mockResolvedValue([
    { id: 'ts-1', code: 'PARTICULAR', name: 'Particular', sortOrder: 1 },
    { id: 'ts-2', code: 'PUBLICO', name: 'Público', sortOrder: 2 },
  ]);
  mocks.ruesPreview.mockResolvedValue({ found: false });
  // Por defecto la identidad ya está vigente (no dispara nueva validación al guardar la parte).
  mocks.ensureIdentity.mockResolvedValue({ outcome: 'ya_vigente' });
});

function renderWizard() {
  return render(
    <TramiteWizard configuration={CONFIG} procedureTypeId="type-1" onExit={() => {}} />,
  );
}

function renderWizardStrict() {
  return render(
    <StrictMode>
      <TramiteWizard configuration={CONFIG} procedureTypeId="type-1" onExit={() => {}} />
    </StrictMode>,
  );
}

describe('TramiteWizard — sidebar server-driven por modalidad', () => {
  it('matrícula pinta 5 pasos (VIN-first)', async () => {
    renderWizard();
    // 5 pasos en el sidebar, etiquetados por aria-label único.
    const stepButtons = await screen.findAllByRole('button', { name: /^Paso \d+:/ });
    expect(stepButtons).toHaveLength(5);
    expect(screen.getByRole('button', { name: /^Paso 1: Consulta Vehículo/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 2: Requisitos/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 3: Actores/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 4: Validación de Identidad/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 5: Resumen/ })).toBeInTheDocument();
  });

  // Traspaso trae SEIS pasos del backend, pero vendedor y comprador se fusionan en "Actores": el
  // gestor recorre los mismos cinco de matrícula, con los mismos nombres. Que el conteo visual no
  // sea el del servidor es justo lo que este caso fija.
  it('traspaso pinta los mismos 5 pasos que matrícula (placa-first)', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    renderWizard();
    const stepButtons = await screen.findAllByRole('button', { name: /^Paso \d+:/ });
    expect(stepButtons).toHaveLength(5);
    expect(screen.getByRole('button', { name: /^Paso 1: Consulta Vehículo/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 2: Actores/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 3: Requisitos/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 4: Validación de Identidad/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Paso 5: Resumen/ })).toBeInTheDocument();
    // "Requisitos" aparece UNA sola vez: dos pasos con el mismo rótulo significa que el backend
    // sigue emitiendo el paso `comercial` que ya no existe.
    expect(screen.getAllByRole('button', { name: /^Paso \d+: Requisitos/ })).toHaveLength(1);
  });
});

// El botón "Anular trámite" del pie SOLO llamaba a onExit(): el trámite seguía en `borrador` y
// reaparecía intacto en el listado, así que el gestor creía haberlo anulado y no era cierto.
// Anular es una transición de estado, no una forma de salir del asistente.
describe('TramiteWizard — anular trámite', () => {
  const abrirDialogo = async () => {
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-99" onExit={onExit} />);
    await screen.findAllByRole('button', { name: /^Paso \d+:/ });
    await user.click(screen.getByRole('button', { name: 'Anular trámite' }));
    return user;
  };

  const onExit = vi.fn();

  beforeEach(() => {
    onExit.mockClear();
  });

  it('pide el motivo y transiciona a `anulado` antes de salir', async () => {
    const user = await abrirDialogo();

    fireEvent.change(screen.getByLabelText('Motivo de la anulación'), {
      target: { value: 'El cliente desistió de la compra' },
    });
    await user.click(screen.getByRole('button', { name: 'Sí, anular' }));

    await waitFor(() =>
      expect(mocks.transitionInstance).toHaveBeenCalledWith(
        'inst-99',
        'anulado',
        'El cliente desistió de la compra',
      ),
    );
    // Y solo DESPUÉS de que la transición resuelve se cierra el asistente.
    await waitFor(() => expect(onExit).toHaveBeenCalled());
  });

  it('sin motivo no llama al backend: la máquina de estados lo exige para anular', async () => {
    const user = await abrirDialogo();

    await user.click(screen.getByRole('button', { name: 'Sí, anular' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(/motivo/i);
    expect(mocks.transitionInstance).not.toHaveBeenCalled();
    expect(onExit).not.toHaveBeenCalled();
  });

  it('si la transición falla NO cierra el asistente: cerrarlo repetiría el engaño en silencio', async () => {
    mocks.transitionInstance.mockRejectedValueOnce(new Error('El trámite ya fue entregado.'));
    const user = await abrirDialogo();

    fireEvent.change(screen.getByLabelText('Motivo de la anulación'), {
      target: { value: 'Duplicado' },
    });
    await user.click(screen.getByRole('button', { name: 'Sí, anular' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('El trámite ya fue entregado.');
    expect(onExit).not.toHaveBeenCalled();
  });

  // Bug #13194 punto 1 — el `onClose` inline del WizardModal cambiaba en cada render y la trampa de
  // foco re-enfocaba la X tras CADA tecla: el motivo solo aceptaba una letra.
  it('escribir varias letras en el motivo conserva el foco y el valor completo (Bug #13194)', async () => {
    const user = await abrirDialogo();
    const motivo = screen.getByLabelText('Motivo de la anulación');

    await user.click(motivo);
    await user.type(motivo, 'Error de digitación');

    expect(motivo).toHaveValue('Error de digitación');
    expect(document.activeElement).toBe(motivo);
  });

  it('Escape sigue cerrando el diálogo de anular tras escribir (Bug #13194)', async () => {
    const user = await abrirDialogo();
    const motivo = screen.getByLabelText('Motivo de la anulación');
    await user.type(motivo, 'Abc');

    await user.keyboard('{Escape}');

    await waitFor(() =>
      expect(screen.queryByLabelText('Motivo de la anulación')).not.toBeInTheDocument(),
    );
    expect(mocks.transitionInstance).not.toHaveBeenCalled();
  });
});

describe('TramiteWizard — instancia existente (Track B)', () => {
  it('con existingInstanceId NO crea instancia y carga el wizard de ese id', async () => {
    render(<TramiteWizard existingInstanceId="inst-99" onExit={() => {}} />);

    // El wizard server-driven se hidrata con el id de la URL...
    const stepButtons = await screen.findAllByRole('button', { name: /^Paso \d+:/ });
    expect(stepButtons).toHaveLength(5);
    // El tenant se resuelve dentro de tramitesClient (tenant activo del `?t=` → JWT), no se fuerza
    // desde el hook; por eso el 2º arg es undefined (antes se pasaba DEV_TENANT_ID hardcodeado).
    expect(mocks.getWizardState).toHaveBeenCalledWith('inst-99', undefined);
    // ...y NO dispara un POST /instances (F5 reabre, no re-crea).
    expect(mocks.createInstance).not.toHaveBeenCalled();
  });

  it('reanuda en la frontera (primer paso incompleto), no en el paso 1', async () => {
    // MATRICULA_WIZARD: paso 1 (Consulta VIN) completo, paso 2 (Documentos) incompleto.
    // Al abrir la instancia existente, el cuerpo debe arrancar en Documentos.
    render(<TramiteWizard existingInstanceId="inst-99" onExit={() => {}} />);

    // El título del paso activo (h2 del cuerpo) es "Datos y Documentos del Trámite", no "Consulta VIN".
    expect(
      await screen.findByRole('heading', { level: 2, name: 'Requisitos' }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('heading', { level: 2, name: 'Consulta Vehículo' }),
    ).not.toBeInTheDocument();
  });

  it('un trámite sin avance (paso 1 = frontera) abre en el paso 1', async () => {
    // Todos los pasos incompletos: la frontera es el paso 1 (Consulta VIN).
    mocks.getWizardState.mockResolvedValue({
      ...MATRICULA_WIZARD,
      steps: [
        { index: 0, key: 'consulta_vin', label: 'Consulta VIN', status: 'incomplete', reasons: [] },
        { index: 1, key: 'documentos', label: 'Datos y Documentos del Trámite', status: 'locked', reasons: [] },
        { index: 2, key: 'comprador', label: 'Comprador', status: 'locked', reasons: [] },
        { index: 3, key: 'identidad', label: 'Identidad', status: 'locked', reasons: [] },
        { index: 4, key: 'fur', label: 'FUR', status: 'locked', reasons: [] },
      ],
    });
    render(<TramiteWizard existingInstanceId="inst-77" onExit={() => {}} />);

    expect(
      await screen.findByRole('heading', { level: 2, name: 'Consulta Vehículo' }),
    ).toBeInTheDocument();
  });
});

describe('TramiteWizard — solo lectura (Track C)', () => {
  beforeEach(() => {
    mocks.getWizardState.mockResolvedValue(SUBMITTED_WIZARD);
    // El estado submitted activa el modo solo lectura.
    mocks.getInstance.mockResolvedValue({
      id: 'inst-sub',
      status: 'entregado',
      fieldValues: [],
    });
  });

  it('muestra el banner de solo lectura y oculta Continuar/Finalizar', async () => {
    render(<TramiteWizard existingInstanceId="inst-sub" onExit={() => {}} />);

    expect(await screen.findByText(/solo visualización/i)).toBeInTheDocument();
    // El botón de salida pasa a "Volver al listado".
    expect(
      screen.getByRole('button', { name: /Volver al listado/ }),
    ).toBeInTheDocument();
    // Sin acciones de edición en el footer.
    expect(screen.queryByRole('button', { name: 'Finalizar' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Continuar/ })).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: /Continuar y guardar/ }),
    ).not.toBeInTheDocument();
  });

  it('los inputs del paso de consulta están deshabilitados y sin Consultar RUNT', async () => {
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-sub" onExit={() => {}} />);

    // Consulta VIN es un paso completo → navegable en solo lectura.
    const consultaTab = await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(consultaTab);

    const vin = await screen.findByLabelText('Número VIN');
    expect(vin).toBeDisabled();
    expect(
      screen.queryByRole('button', { name: 'Consultar RUNT' }),
    ).not.toBeInTheDocument();
  });
});

// HU #11053 — el aviso superior describía siempre un envío a tránsito, incluso en trámites aprobados,
// rechazados o anulados, y ofrecía generar documentación que desde la HU #11051 el backend rechaza en
// estado final.
describe('TramiteWizard — aviso acorde al estado real (HU #11053)', () => {
  const renderEnEstado = (status: string) => {
    mocks.getWizardState.mockResolvedValue({ ...SUBMITTED_WIZARD, status });
    mocks.getInstance.mockResolvedValue({ id: 'inst-sub', status, fieldValues: [] });
    render(<TramiteWizard existingInstanceId="inst-sub" onExit={() => {}} />);
  };

  it('entregado: anuncia el envío a tránsito y que aún puede generar el consolidado', async () => {
    renderEnEstado('entregado');
    expect(await screen.findByText(/Enviado a tránsito — solo visualización/i)).toBeInTheDocument();
    expect(screen.getByText(/aún puedes generar o descargar el expediente consolidado/i)).toBeInTheDocument();
  });

  it('aprobado: anuncia la aprobación y que la documentación solo cambia si un administrador actualiza un documento', async () => {
    renderEnEstado('aprobado');
    expect(await screen.findByText(/Trámite aprobado — solo visualización/i)).toBeInTheDocument();
    expect(screen.getByText(/Solo cambia si un administrador actualiza un documento/i)).toBeInTheDocument();
    // Lo que el estado NO permite no debe anunciarse.
    expect(screen.queryByText(/Enviado a tránsito/i)).not.toBeInTheDocument();
  });

  it('rechazado sin subsanación: anuncia el rechazo y remite al motivo', async () => {
    renderEnEstado('rechazado');
    expect(await screen.findByText(/Trámite rechazado — solo visualización/i)).toBeInTheDocument();
    expect(screen.queryByText(/Enviado a tránsito/i)).not.toBeInTheDocument();
  });

  it('anulado: anuncia que quedó sin efecto y no ofrece generar', async () => {
    renderEnEstado('anulado');
    expect(await screen.findByText(/Trámite anulado — solo visualización/i)).toBeInTheDocument();
    expect(screen.getByText(/no editarlo ni regenerarlo/i)).toBeInTheDocument();
    expect(screen.queryByText(/Enviado a tránsito/i)).not.toBeInTheDocument();
  });
});

describe('TramiteWizard — status y reasons traducidos', () => {
  it('traduce los códigos de reason a copy amigable', async () => {
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    expect(screen.getByText(/Faltan documentos obligatorios/)).toBeInTheDocument();
    expect(screen.getByText(/Consulta RUNT del comprador/)).toBeInTheDocument();
  });

  it('los pasos locked no son clickables', async () => {
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    const locked = screen.getByRole('button', { name: /^Paso 4: Validación de Identidad \(locked\)/ });
    expect(locked).toBeDisabled();
  });
});

describe('TramiteWizard — navegación en cascada (frontera)', () => {
  it('Identidad no es clickeable cuando Comprador (paso previo) está incompleto', async () => {
    // Defensa de frontend: aunque el backend devolviera Identidad como 'incomplete'
    // (no 'locked'), solo se navega a pasos completos o a la frontera (primer
    // incompleto = Comprador). Identidad queda fuera de alcance → no clickeable.
    mocks.getWizardState.mockResolvedValue({
      ...MATRICULA_WIZARD,
      steps: [
        { index: 0, key: 'consulta_vin', label: 'Consulta VIN', status: 'complete', reasons: [] },
        { index: 1, key: 'documentos', label: 'Datos y Documentos del Trámite', status: 'complete', reasons: [] },
        { index: 2, key: 'comprador', label: 'Comprador', status: 'incomplete', reasons: ['runt_comprador'] },
        { index: 3, key: 'identidad', label: 'Identidad', status: 'incomplete', reasons: ['identidad_pendiente'] },
        { index: 4, key: 'fur', label: 'FUR', status: 'incomplete', reasons: ['fur_pendiente'] },
      ],
    });
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    // Comprador es la frontera → navegable.
    expect(screen.getByRole('button', { name: /^Paso 3: Actores/ })).toBeEnabled();
    // Identidad está más allá de la frontera → NO navegable, pese a no estar 'locked'.
    expect(screen.getByRole('button', { name: /^Paso 4: Validación de Identidad/ })).toBeDisabled();
  });
});

describe('TramiteWizard — Continuar', () => {
  it('Continuar habilitado en step complete', async () => {
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    // Paso activo inicial = consulta_vin (complete) → Continuar habilitado.
    expect(screen.getByRole('button', { name: /Continuar/ })).toBeEnabled();
  });

  it('Continuar deshabilitado al navegar a un step incompleto', async () => {
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    // Navega al paso "Datos y Documentos del Trámite" (incomplete).
    await user.click(screen.getByRole('button', { name: /^Paso 2: Requisitos/ }));
    expect(screen.getByRole('button', { name: /Continuar/ })).toBeDisabled();
  });
});

describe('TramiteWizard — Finalizar y blockers', () => {
  it('Finalizar deshabilitado con blockers y los muestra traducidos', async () => {
    // Wizard donde el último paso es alcanzable y canSubmit=false.
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    // Navega al último paso (FUR, índice 5).
    await user.click(screen.getByRole('button', { name: /^Paso 6: Resumen/ }));
    expect(screen.getByRole('button', { name: /Finalizar/ })).toBeDisabled();
    expect(screen.getByText(/Hay bloqueos críticos en la verificación del vehículo/)).toBeInTheDocument();
  });

  it('N 03 dos pasos — con identidad aprobada el botón es "Finalizar y enviar trámite" (borrador→preparado) y sale al listado (Feature #11211)', async () => {
    // Todos los pasos completos (incl. la biométrica → sin pendiente_biometria) ⇒ identidad
    // aprobada ⇒ el botón terminal es "Finalizar y enviar trámite" (no "Finalizar").
    const BORRADOR_COMPLETO: WizardState = {
      ...TRASPASO_WIZARD,
      canSubmit: true,
      blockers: [],
      steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
    };
    mocks.getWizardState.mockResolvedValue(BORRADOR_COMPLETO);
    // Organismo presente → al entrar al paso FUR se pre-genera el paquete.
    mocks.getInstance.mockResolvedValue({
      id: 'inst-1',
      status: 'borrador',
      fieldValues: [
        {
          formFieldId: null,
          fieldKey: 'transit_office_code',
          valueText: '11001',
          valueJson: null,
          source: 'runt',
        },
        {
          formFieldId: null,
          fieldKey: 'transit_office_name',
          valueText: 'OT Bogotá',
          valueJson: null,
          source: 'runt',
        },
      ],
      actors: [],
      statusHistory: [],
    });
    const onExit = vi.fn();
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={onExit} />);
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso 6: Resumen/ }));

    const radicar = await waitFor(() => {
      const btn = screen.getByRole('button', { name: /^Finalizar y enviar trámite$/ });
      expect(btn).toBeEnabled();
      return btn;
    });
    expect(screen.queryByRole('button', { name: /^Finalizar$/ })).not.toBeInTheDocument();
    await user.click(radicar);

    // La acción terminal ya no radica al primer clic: abre "Confirmar radicación" y solo
    // "Sí, radicar trámite" dispara la transición real.
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));

    await waitFor(() =>
      expect(mocks.transitionInstance).toHaveBeenCalledWith('inst-1', 'preparado'),
    );
    // ADR-0059: el destino (Entregado / Preasignación) lo decide el backend en `/submit`; el
    // wizard ya no pide `entregado` a secas.
    await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
    expect(mocks.transitionInstance).not.toHaveBeenCalledWith('inst-1', 'entregado');
    expect(mocks.finalizeDraft).not.toHaveBeenCalled();

    // Flujo del diseño: al radicar se abre el acuse de "trámite completado" en vez de salir con
    // un toast. La salida al listado la dispara el CTA del modal, no la transición.
    const acuse = await screen.findByText('¡Trámite completado!');
    expect(acuse).toBeInTheDocument();
    expect(onExit).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: /Ir al listado de trámites/ }));
    await waitFor(() => expect(onExit).toHaveBeenCalled());
  });

  // Bug #14631 — radicar desde `preparado` (misma ruta que "N 03 dos pasos"): el consolidado ya no
  // reintenta ni usa force, y una falla TÉCNICA no bloquea el /submit.
  async function radicarDesdePreparado() {
    const PREPARADO: WizardState = {
      ...TRASPASO_WIZARD,
      canSubmit: true,
      blockers: [],
      status: 'preparado',
      allowedTransitions: ['entregado'],
      steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
    };
    mocks.getWizardState.mockResolvedValue(PREPARADO);
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', status: 'preparado', draftFinalizedAt: null, fieldValues: [], actors: [] });
    mocks.submitInstance.mockResolvedValue({ id: 'inst-1', status: 'entregado' });
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={vi.fn()} />);
    const radicar = await screen.findByRole('button', { name: /Finalizar y enviar trámite/ });
    await waitFor(() => expect(radicar).toBeEnabled());
    await user.click(radicar);
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));
  }

  const AVISO_CONSOLIDADO = /Trámite enviado al OT\. El expediente consolidado se está generando/;

  it('Bug #14631 — fallo TÉCNICO del consolidado NO bloquea: 1 solo intento, se llama /submit y avisa', async () => {
    mocks.generarConsolidado.mockRejectedValue(new FakeTramitesApiError(502, 'Bad Gateway', null));
    await radicarDesdePreparado();

    await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
    expect(mocks.generarConsolidado).toHaveBeenCalledTimes(1);
    expect(toastShow).toHaveBeenCalledWith(expect.stringMatching(AVISO_CONSOLIDADO), 'success');
    expect(screen.queryByText(/No se puede radicar/i)).not.toBeInTheDocument();
    await screen.findByText('¡Trámite completado!');
  });

  it('Bug #14631 — consolidado OK: se radica sin force y sin aviso de generación pendiente', async () => {
    await radicarDesdePreparado();

    await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
    expect(mocks.generarConsolidado).toHaveBeenCalledTimes(1);
    expect(mocks.generarConsolidado).toHaveBeenCalledWith(
      'inst-1',
      undefined,
      false,
      expect.any(AbortSignal),
    );
    expect(toastShow).not.toHaveBeenCalledWith(expect.stringMatching(AVISO_CONSOLIDADO), 'success');
    await screen.findByText('¡Trámite completado!');
  });

  it('Bug #14631 — consolidado incompleto (regla de negocio) SÍ bloquea y no llama /submit', async () => {
    mocks.generarConsolidado.mockResolvedValue({
      incompleto: true,
      documentosFaltantes: ['Cédula'],
    });
    await radicarDesdePreparado();

    expect(await screen.findByText(/No se puede radicar: Expediente incompleto: faltan Cédula/)).toBeInTheDocument();
    expect(mocks.generarConsolidado).toHaveBeenCalledTimes(1);
    expect(mocks.submitInstance).not.toHaveBeenCalled();
  });

  it('Bug #14631 — un 4xx de negocio del consolidado (adjunto no disponible) SÍ bloquea con el detalle', async () => {
    mocks.generarConsolidado.mockRejectedValue(
      new FakeTramitesApiError(409, 'Un adjunto del expediente no está disponible.', {
        code: 'adjunto_no_disponible',
      }),
    );
    await radicarDesdePreparado();

    expect(
      await screen.findByText(/No se puede radicar: Un adjunto del expediente no está disponible\./),
    ).toBeInTheDocument();
    expect(mocks.generarConsolidado).toHaveBeenCalledTimes(1);
    expect(mocks.submitInstance).not.toHaveBeenCalled();
    expect(toastShow).not.toHaveBeenCalledWith(expect.stringMatching(AVISO_CONSOLIDADO), 'success');
  });

  it('Bug #14631 — timeout del cliente en el consolidado aborta la espera y se radica igual', async () => {
    // El consolidado nunca responde (simula el corte de nginx): solo el tope del cliente lo libera.
    let senal: AbortSignal | undefined;
    mocks.generarConsolidado.mockImplementation(
      (_id: string, _t?: string, _f?: boolean, signal?: AbortSignal) => {
        senal = signal;
        return new Promise(() => {});
      },
    );
    // El tope de 30 s se dispara de inmediato; el resto de timers corre normal.
    const realSetTimeout = globalThis.setTimeout;
    const spy = vi
      .spyOn(globalThis, 'setTimeout')
      .mockImplementation(((fn: TimerHandler, ms?: number, ...args: unknown[]) =>
        realSetTimeout(fn as () => void, ms === 30_000 ? 0 : ms, ...args)) as typeof setTimeout);
    try {
      await radicarDesdePreparado();
      await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
    } finally {
      spy.mockRestore();
    }
    expect(senal?.aborted).toBe(true);
    expect(mocks.generarConsolidado).toHaveBeenCalledTimes(1);
    expect(toastShow).toHaveBeenCalledWith(expect.stringMatching(AVISO_CONSOLIDADO), 'success');
    await screen.findByText('¡Trámite completado!');
  });

  it('N 03 dos pasos — en `preparado` el botón "Finalizar y enviar trámite" radica por /submit, avisa y sale', async () => {
    // Instancia existente ya preparada: wizard en solo lectura con la acción de radicar.
    const PREPARADO: WizardState = {
      ...TRASPASO_WIZARD,
      canSubmit: true,
      blockers: [],
      status: 'preparado',
      allowedTransitions: ['entregado'],
      steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
    };
    mocks.getWizardState.mockResolvedValue(PREPARADO);
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', status: 'preparado', draftFinalizedAt: null, fieldValues: [], actors: [] });
    mocks.submitInstance.mockResolvedValue({ id: 'inst-1', status: 'entregado' });
    const onExit = vi.fn();
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={onExit} />);

    // Reanuda en el paso de decisión (todo completo → frontera = último paso).
    const radicar = await screen.findByRole('button', { name: /Finalizar y enviar trámite/ });
    await waitFor(() => expect(radicar).toBeEnabled());
    await user.click(radicar);
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));

    await waitFor(() => {
      expect(mocks.generarConsolidado).toHaveBeenCalledWith('inst-1', undefined, false, expect.any(AbortSignal));
    });
    await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
    expect(mocks.transitionInstance).not.toHaveBeenCalledWith('inst-1', 'entregado');

    // Acuse de radicación del diseño: la salida al listado la dispara el CTA, no la transición.
    await screen.findByText('¡Trámite completado!');
    expect(
      screen.getByText(/enviado correctamente al organismo de tránsito/),
    ).toBeInTheDocument();
    expect(onExit).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: /Ir al listado de trámites/ }));
    expect(onExit).toHaveBeenCalledTimes(1);
  });

  it('ADR-0059 — Ruta Larga: si /submit deja el trámite en `preasignacion`, el acuse lo dice', async () => {
    const PREPARADO: WizardState = {
      ...TRASPASO_WIZARD,
      canSubmit: true,
      blockers: [],
      status: 'preparado',
      allowedTransitions: ['entregado', 'preasignacion'],
      steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
    };
    mocks.getWizardState.mockResolvedValue(PREPARADO);
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', status: 'preparado', draftFinalizedAt: null, fieldValues: [], actors: [] });
    mocks.submitInstance.mockResolvedValue({ id: 'inst-1', status: 'preasignacion' });
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={vi.fn()} />);

    const radicar = await screen.findByRole('button', { name: /Finalizar y enviar trámite/ });
    await waitFor(() => expect(radicar).toBeEnabled());
    await user.click(radicar);
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));

    await screen.findByText('¡Trámite completado!');
    expect(screen.getByText(/quedó en Preasignación/)).toBeInTheDocument();
    expect(screen.getByText(/La placa la asigna el organismo de tránsito/)).toBeInTheDocument();
  });

  it('Bug #14672 — OT Quipux: si /submit deja el trámite en `preparado`, el acuse dice que quedó en cola', async () => {
    const PREPARADO: WizardState = {
      ...TRASPASO_WIZARD,
      canSubmit: true,
      blockers: [],
      status: 'preparado',
      allowedTransitions: ['entregado'],
      steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
    };
    mocks.getWizardState.mockResolvedValue(PREPARADO);
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', status: 'preparado', draftFinalizedAt: null, fieldValues: [], actors: [] });
    mocks.submitInstance.mockResolvedValue({ id: 'inst-1', status: 'preparado' });
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={vi.fn()} />);

    const radicar = await screen.findByRole('button', { name: /Finalizar y enviar trámite/ });
    await waitFor(() => expect(radicar).toBeEnabled());
    await user.click(radicar);
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));

    await screen.findByText('¡Trámite enviado!');
    expect(screen.getByText(/quedó en cola para radicarse por Quipux/)).toBeInTheDocument();
    expect(screen.queryByText(/enviado correctamente al organismo de tránsito/)).not.toBeInTheDocument();
    expect(screen.queryByText('¡Trámite completado!')).not.toBeInTheDocument();
  });

  it('N 03 — Radicar bloquea si el consolidado queda incompleto', async () => {
    const PREPARADO: WizardState = {
      ...TRASPASO_WIZARD,
      canSubmit: true,
      blockers: [],
      status: 'preparado',
      allowedTransitions: ['entregado'],
      steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
    };
    mocks.getWizardState.mockResolvedValue(PREPARADO);
    mocks.getInstance.mockResolvedValue({
      id: 'inst-1',
      status: 'preparado',
      draftFinalizedAt: null,
      fieldValues: [],
      actors: [],
    });
    mocks.getPrenda.mockResolvedValue([]);
  mocks.generarConsolidado.mockResolvedValue({
      document: { attachmentId: 'c-1', tipo: 'consolidado', filename: 'c.pdf', sha256: 'abc' },
      regenerado: true,
      incompleto: true,
      documentosFaltantes: ['fur', 'impronta'],
    });
    const onExit = vi.fn();
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={onExit} />);

    await user.click(await screen.findByRole('button', { name: /Finalizar y enviar trámite/ }));
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));

    expect(
      await screen.findByText(/No se puede radicar: Expediente incompleto/i),
    ).toBeInTheDocument();
    expect(mocks.transitionInstance).not.toHaveBeenCalled();
    expect(onExit).not.toHaveBeenCalled();
  });

  // HU #13403 — generación de improntas deshabilitada: la impronta se carga a mano.
  describe('impronta con generación deshabilitada (HU #13403)', () => {
    const preparado = (extra: Record<string, unknown>) => {
      const PREPARADO: WizardState = {
        ...TRASPASO_WIZARD,
        canSubmit: true,
        blockers: [],
        status: 'preparado',
        allowedTransitions: ['entregado'],
        steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
      };
      mocks.getWizardState.mockResolvedValue(PREPARADO);
      mocks.getInstance.mockResolvedValue({
        id: 'inst-1',
        status: 'preparado',
        draftFinalizedAt: null,
        fieldValues: [],
        actors: [],
        ...extra,
      });
      mocks.submitInstance.mockResolvedValue({ id: 'inst-1', status: 'entregado' });
    };

    async function radicar() {
      const user = userEvent.setup();
      render(<TramiteWizard existingInstanceId="inst-1" onExit={vi.fn()} />);
      await user.click(await screen.findByRole('button', { name: /Finalizar y enviar trámite/ }));
      await screen.findByText('Confirmar radicación');
      await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));
    }

    it('AC1 — con improntaGeneracionHabilitada=false al radicar NO llama a generarImpronta', async () => {
      preparado({ improntaGeneracionHabilitada: false });
      await radicar();
      await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
      expect(mocks.generarFur).toHaveBeenCalled();
      expect(mocks.generarConsolidado).toHaveBeenCalledWith('inst-1', undefined, false, expect.any(AbortSignal));
      expect(mocks.generarImpronta).not.toHaveBeenCalled();
    });

    const checklistImpronta = (obligatorio: boolean) => {
      mocks.getChecklist.mockResolvedValue({
        items: [{ key: 'impronta', label: 'Impronta', obligatorio, docTipo: 'impronta', satisfied: false }],
        faltanObligatorios: obligatorio ? 1 : 0,
        completo: !obligatorio,
      });
    };

    it('AC4 — con el flag en true y la impronta obligatoria conserva la generación al radicar', async () => {
      preparado({ improntaGeneracionHabilitada: true });
      checklistImpronta(true);
      await radicar();
      await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
      expect(mocks.generarImpronta).toHaveBeenCalledWith('inst-1');
    });

    it('con el flag en true y la impronta opcional no la genera al radicar', async () => {
      preparado({ improntaGeneracionHabilitada: true });
      checklistImpronta(false);
      await radicar();
      await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
      expect(mocks.generarFur).toHaveBeenCalled();
      expect(mocks.generarImpronta).not.toHaveBeenCalled();
    });

    it('AC4 — sin el campo en el detalle y la impronta obligatoria se trata como habilitada', async () => {
      preparado({});
      checklistImpronta(true);
      await radicar();
      await waitFor(() => expect(mocks.submitInstance).toHaveBeenCalledWith('inst-1'));
      expect(mocks.generarImpronta).toHaveBeenCalledWith('inst-1');
    });

    it('AC3 — impronta obligatoria sin cargar: radicar queda bloqueado y el mensaje nombra la impronta', async () => {
      preparado({ improntaGeneracionHabilitada: false });
      mocks.generarConsolidado.mockResolvedValue({
        document: { attachmentId: 'c-1', tipo: 'consolidado', filename: 'c.pdf', sha256: 'abc' },
        regenerado: true,
        incompleto: true,
        documentosFaltantes: ['impronta'],
      });
      await radicar();
      expect(
        await screen.findByText(/No se puede radicar: Expediente incompleto: faltan impronta/i),
      ).toBeInTheDocument();
      expect(mocks.submitInstance).not.toHaveBeenCalled();
      expect(mocks.generarImpronta).not.toHaveBeenCalled();
    });
  });

  it('N 03 dos pasos — el error del gate al preparar se muestra y el wizard sigue en borrador', async () => {
    const BORRADOR_COMPLETO: WizardState = {
      ...TRASPASO_WIZARD,
      canSubmit: true,
      blockers: [],
      steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
    };
    mocks.getWizardState.mockResolvedValue(BORRADOR_COMPLETO);
    mocks.transitionInstance.mockRejectedValue(
      new Error('La validación de identidad no está aprobada o no está vigente.'),
    );
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso 6: Resumen/ }));
    await user.click(screen.getByRole('button', { name: /^Finalizar y enviar trámite$/ }));
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));

    expect(
      await screen.findByText(/validación de identidad no está aprobada/i),
    ).toBeInTheDocument();
    // Sigue en borrador: el botón "Preparar" continúa disponible para reintentar.
    expect(screen.getByRole('button', { name: /^Finalizar y enviar trámite$/ })).toBeEnabled();
  });
});

describe('TramiteWizard — desacople validación identidad async (HU #10350)', () => {
  // Matrícula con datos completos pero identidad pendiente: el FUR (5) ahora es ALCANZABLE (incomplete,
  // no locked), así que es el paso de decisión donde se finaliza/radica. Identidad (4) → "Continuar".
  // canSubmit=true (datos listos; identidad diferida).
  const MATRICULA_DATA_DONE_IDENTITY_PENDING: WizardState = {
    modalidad: 'matricula_inicial',
    tipologiaCodigo: 'matricula_inicial',
    totalSteps: 5,
    canSubmit: true,
    blockers: [],
    status: 'borrador',
    allowedTransitions: ['anulado', 'preparado'],
    steps: [
      { index: 0, key: 'consulta_vin', label: 'Consulta VIN', status: 'complete', reasons: [] },
      { index: 1, key: 'documentos', label: 'Datos y Documentos del Trámite', status: 'complete', reasons: [] },
      { index: 2, key: 'comprador', label: 'Comprador', status: 'complete', reasons: [] },
      { index: 3, key: 'identidad', label: 'Identidad', status: 'incomplete', reasons: ['identidad_pendiente', 'pendiente_biometria'] },
      { index: 4, key: 'fur', label: 'FUR', status: 'incomplete', reasons: ['fur_pendiente'] },
    ],
  };

  it('AC1 — el paso de decisión es FUR (5); Identidad ofrece "Continuar", no "Finalizar"', async () => {
    mocks.getWizardState.mockResolvedValue(MATRICULA_DATA_DONE_IDENTITY_PENDING);
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', status: 'borrador', draftFinalizedAt: null, fieldValues: [], actors: [] });
    render(<TramiteWizard existingInstanceId="inst-1" onExit={() => {}} />);

    // Reanuda en Identidad (frontera). Ya NO es paso terminal → "Continuar" (no "Finalizar").
    await screen.findByRole('heading', { level: 2, name: 'Validación de Identidad' });
    expect(screen.getByRole('button', { name: /^Continuar y guardar$/ })).toBeEnabled();
    expect(screen.queryByRole('button', { name: /^Finalizar$/ })).not.toBeInTheDocument();
    // El paso 5 (FUR) es navegable aunque la identidad esté pendiente.
    expect(screen.getByRole('button', { name: /^Paso 5: Resumen/ })).toBeEnabled();
  });

  it('AC1 — "Finalizar" en el paso FUR llama finalize-draft (no submit), avisa y vuelve al listado', async () => {
    mocks.getWizardState.mockResolvedValue(MATRICULA_DATA_DONE_IDENTITY_PENDING);
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', status: 'borrador', draftFinalizedAt: null, fieldValues: [], actors: [] });
    const onExit = vi.fn();
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={onExit} />);

    await screen.findByRole('heading', { level: 2, name: 'Validación de Identidad' });
    // Navega al paso 5 (FUR), el paso de decisión.
    await user.click(screen.getByRole('button', { name: /^Paso 5: Resumen/ }));

    // Aviso de que el FUR/firma se generan automáticamente.
    expect(await screen.findByText(/se generarán automáticamente/i)).toBeInTheDocument();
    const finalizar = await screen.findByRole('button', { name: /^Finalizar$/ });
    expect(finalizar).toBeEnabled();
    expect(screen.queryByRole('button', { name: /Finalizar y enviar trámite/ })).not.toBeInTheDocument();

    await user.click(finalizar);

    await waitFor(() => expect(mocks.finalizeDraft).toHaveBeenCalledWith('inst-1'));
    expect(mocks.submitInstance).not.toHaveBeenCalled();
    expect(toastShow).toHaveBeenCalledWith(expect.stringMatching(/pendiente validación del cliente/i), 'success');
    expect(onExit).toHaveBeenCalledTimes(1);
  });

  it('AC2 — borrador finalizado: datos en solo lectura, Identidad operable, Finalizar y enviar trámite deshabilitado', async () => {
    mocks.getWizardState.mockResolvedValue(MATRICULA_DATA_DONE_IDENTITY_PENDING);
    // draftFinalizedAt presente ⇒ modo borrador finalizado (readOnly parcial).
    mocks.getInstance.mockResolvedValue({
      id: 'inst-1',
      status: 'borrador',
      draftFinalizedAt: '2026-06-20T10:00:00Z',
      fieldValues: [],
      actors: [],
    });
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={() => {}} />);

    // Banner informativo de espera de validación (accesible: role=status).
    expect(await screen.findByText(/esperando validación del cliente/i)).toBeInTheDocument();

    // Identidad (frontera) sigue operable pese al readOnly parcial.
    await screen.findByRole('heading', { level: 2, name: 'Validación de Identidad' });
    expect(
      await screen.findByRole('button', { name: /Simular validación de identidad/ }),
    ).toBeEnabled();

    // Los datos quedan en solo lectura: el input del paso de consulta está deshabilitado.
    await user.click(screen.getByRole('button', { name: /^Paso 1: Consulta Vehículo/ }));
    expect(await screen.findByLabelText('Número VIN')).toBeDisabled();

    // En el paso FUR (decisión), "Finalizar y enviar trámite" deshabilitado hasta validar; sin "Finalizar" (ya finalizado).
    await user.click(screen.getByRole('button', { name: /^Paso 5: Resumen/ }));
    expect(await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ })).toBeDisabled();
    expect(screen.queryByRole('button', { name: /^Finalizar$/ })).not.toBeInTheDocument();
  });
});

describe('TramiteWizard — firma exenta por preasignación sin placa', () => {
  const AVISO = /Puedes enviar sin la firma\. Se pedirá cuando el organismo asigne la placa\./;
  const baseSteps: WizardState['steps'] = [
    { index: 0, key: 'consulta_vin', label: 'Consulta VIN', status: 'complete', reasons: [] },
    { index: 1, key: 'documentos', label: 'Datos y Documentos del Trámite', status: 'complete', reasons: [] },
    { index: 2, key: 'comprador', label: 'Comprador', status: 'complete', reasons: [] },
    { index: 3, key: 'identidad', label: 'Identidad', status: 'incomplete', reasons: ['pendiente_biometria'] },
    { index: 4, key: 'fur', label: 'FUR', status: 'incomplete', reasons: ['fur_pendiente'] },
  ];
  const wizardState = (over: Partial<WizardState>, identidadCompleta = false): WizardState => ({
    modalidad: 'matricula_inicial',
    tipologiaCodigo: 'matricula_inicial',
    totalSteps: 5,
    canSubmit: true,
    blockers: [],
    status: 'borrador',
    allowedTransitions: ['anulado', 'preparado'],
    steps: identidadCompleta
      ? baseSteps.map((s) => (s.key === 'identidad' ? { ...s, status: 'complete' as const, reasons: [] } : s))
      : baseSteps,
    ...over,
  });
  const abrirFur = async (finalizado = false) => {
    mocks.getInstance.mockResolvedValue({
      id: 'inst-1',
      status: 'borrador',
      draftFinalizedAt: finalizado ? '2026-06-20T10:00:00Z' : null,
      fieldValues: [],
      actors: [],
    });
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={() => {}} />);
    await screen.findByRole('heading', { level: 2, name: 'Validación de Identidad' });
    await user.click(screen.getByRole('button', { name: /^Paso 5: Resumen/ }));
  };

  it('exenta, sin identidad y canSubmit: enviar visible y habilitado, con aviso', async () => {
    mocks.getWizardState.mockResolvedValue(wizardState({ firmaExentaPorPreasignacion: true }));
    await abrirFur();
    expect(await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ })).toBeEnabled();
    expect(screen.getByText(AVISO)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Finalizar$/ })).not.toBeInTheDocument();
  });

  it('exenta con borrador ya finalizado: se puede enviar', async () => {
    mocks.getWizardState.mockResolvedValue(wizardState({ firmaExentaPorPreasignacion: true }));
    await abrirFur(true);
    expect(await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ })).toBeEnabled();
  });

  it('no exenta, sin identidad: comportamiento actual (Finalizar, sin enviar ni aviso)', async () => {
    mocks.getWizardState.mockResolvedValue(wizardState({}));
    await abrirFur();
    expect(await screen.findByRole('button', { name: /^Finalizar$/ })).toBeEnabled();
    expect(screen.queryByRole('button', { name: /Finalizar y enviar trámite/ })).not.toBeInTheDocument();
    expect(screen.queryByText(AVISO)).not.toBeInTheDocument();
  });

  it('exenta con canSubmit false: no se puede enviar', async () => {
    mocks.getWizardState.mockResolvedValue(
      wizardState({ firmaExentaPorPreasignacion: true, canSubmit: false }),
    );
    await abrirFur();
    await screen.findByRole('heading', { level: 2, name: /Resumen/ });
    expect(screen.queryByRole('button', { name: /Finalizar y enviar trámite/ })).not.toBeInTheDocument();
  });

  it('exenta con identidad aprobada: se envía sin aviso', async () => {
    mocks.getWizardState.mockResolvedValue(
      wizardState({ firmaExentaPorPreasignacion: true }, true),
    );
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', status: 'borrador', draftFinalizedAt: null, fieldValues: [], actors: [] });
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={() => {}} />);
    await user.click(await screen.findByRole('button', { name: /^Paso 5: Resumen/ }));
    expect(await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ })).toBeEnabled();
    expect(screen.queryByText(AVISO)).not.toBeInTheDocument();
  });
});

describe('TramiteWizard — consulta persiste antes de preflight', () => {
  it('persiste el VIN (PATCH field_values) ANTES de runPreflight, y refresca', async () => {
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    // 1 carga inicial del wizard.
    await waitFor(() => expect(mocks.getWizardState).toHaveBeenCalledTimes(1));

    // Captura el VIN en el input del paso consulta_vin (aria-label "Número VIN"
    // tras el rediseño del card de matrícula).
    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');

    // Orden de llamadas observado para verificar persist→preflight.
    const calls: string[] = [];
    mocks.patchFieldValues.mockImplementation(async () => {
      calls.push('patch');
      return { id: 'inst-1', fieldValues: [] };
    });
    mocks.runPreflight.mockImplementation(async () => {
      calls.push('preflight');
      return GREEN_PREFLIGHT;
    });

    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    // PATCH con el VIN.
    await waitFor(() =>
      expect(mocks.patchFieldValues).toHaveBeenCalledWith('inst-1', [
        { formFieldId: null, fieldKey: 'vin', valueText: '9BWZZZ377VT004251', valueJson: null },
      ]),
    );
    await waitFor(() => expect(mocks.runPreflight).toHaveBeenCalledWith('inst-1'));
    // El PATCH ocurre ANTES del preflight.
    expect(calls).toEqual(['patch', 'preflight']);
    // Tras correr preflight, el wizard se re-consulta (refresh()).
    await waitFor(() => expect(mocks.getWizardState).toHaveBeenCalledTimes(2));
  });

  it('no persiste ni corre preflight si el VIN está vacío', async () => {
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    // Sin identificador el disparo ni se ofrece: el botón está deshabilitado en vez de aceptar el
    // clic para devolver un error que el gestor ya ve mirando el campo vacío.
    const consultar = screen.getByRole('button', { name: /Consultar RUNT/ });
    expect(consultar).toBeDisabled();
    await user.click(consultar);

    expect(mocks.patchFieldValues).not.toHaveBeenCalled();
    expect(mocks.runPreflight).not.toHaveBeenCalled();
  });

  it('traspaso persiste placa + documento del propietario antes de preflight', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    // Proveedor de placa = Verifik: SÍ pide y envía el tipo de documento del propietario (HU #10478).
    mocks.getConsultationConfig.mockResolvedValue({
      vehicleVin: 'kyverum_runt',
      vehiclePlate: 'verifik',
      conductor: 'kyverum_runt_conductor',
    });
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText(/Placa del vehículo/), 'ABC123');
    await user.type(
      screen.getByLabelText(/Número documento del propietario/),
      '1020304050',
    );

    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    await waitFor(() =>
      expect(mocks.patchFieldValues).toHaveBeenCalledWith('inst-1', [
        { formFieldId: null, fieldKey: 'plate', valueText: 'ABC123', valueJson: null },
        { formFieldId: null, fieldKey: 'owner_document_type', valueText: 'CC', valueJson: null },
        {
          formFieldId: null,
          fieldKey: 'owner_document_number',
          valueText: '1020304050',
          valueJson: null,
        },
      ]),
    );
    await waitFor(() => expect(mocks.runPreflight).toHaveBeenCalledWith('inst-1'));
  });
});

describe('TramiteWizard — bloqueo de duplicidad de trámite en curso (HU #10882)', () => {
  it('AC1: el preflight con 409 DUPLICATE_ACTIVE_PROCEDURE muestra el aviso y el botón Retomar', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(409, 'Ya existe un trámite en proceso para este VIN/placa.', {
        title: 'DUPLICATE_ACTIVE_PROCEDURE',
        status: 409,
        detail: 'Ya existe un trámite en proceso para este VIN/placa.',
        procedureInstanceId: 'inst-existente-1',
      }),
    );
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(/Ya existe un trámite en curso para este vehículo/);
    expect(
      screen.getByRole('button', { name: /Retomar el trámite existente/ }),
    ).toBeInTheDocument();
    // El error genérico NO se muestra a la vez que el aviso específico de duplicidad.
    expect(screen.queryByText(/No se pudo consultar\./)).not.toBeInTheDocument();
  });

  it('el aviso de duplicidad se lleva a la vista', async () => {
    const llevarALaVista = vi.fn();
    const original = Element.prototype.scrollIntoView;
    Element.prototype.scrollIntoView = llevarALaVista;
    try {
      const user = userEvent.setup();
      mocks.runPreflight.mockRejectedValue(
        new FakeTramitesApiError(409, 'Duplicado', {
          title: 'DUPLICATE_ACTIVE_PROCEDURE',
          status: 409,
          procedureInstanceId: 'inst-existente-1',
        }),
      );
      renderWizard();
      await user.type(await screen.findByLabelText('Número VIN'), '9BWZZZ377VT004251');
      await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

      const aviso = await screen.findByRole('alert');
      expect(aviso).toHaveTextContent(/Ya existe un trámite en curso para este vehículo/);
      expect(llevarALaVista.mock.contexts).toContain(aviso.parentElement);
    } finally {
      Element.prototype.scrollIntoView = original;
    }
  });

  it('AC2: al pulsar Retomar navega al trámite existente devuelto por el bloqueo', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(409, 'Ya existe un trámite en proceso para este VIN/placa.', {
        title: 'DUPLICATE_ACTIVE_PROCEDURE',
        status: 409,
        detail: 'Ya existe un trámite en proceso para este VIN/placa.',
        procedureInstanceId: 'inst-existente-1',
      }),
    );
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    const retomarButton = await screen.findByRole('button', {
      name: /Retomar el trámite existente/,
    });
    await user.click(retomarButton);

    expect(routerPush).toHaveBeenCalledWith('/tramites/inst-existente-1');
  });

  it('un 409 de otro origen (no duplicidad) muestra el error genérico, sin el botón Retomar', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(409, 'Solo se puede correr preflight en estado borrador.', {
        title: 'Conflict',
        status: 409,
        detail: 'Solo se puede correr preflight en estado borrador.',
      }),
    );
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    expect(
      await screen.findByText(/Solo se puede correr preflight en estado borrador\./),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: /Retomar el trámite existente/ }),
    ).not.toBeInTheDocument();
  });
});

describe('TramiteWizard — forzar matrícula (paridad FLIT 1)', () => {
  const bloqueoForzable = (extra: Record<string, unknown> = {}) =>
    new FakeTramitesApiError(422, 'El vehículo ya se encuentra matriculado.', {
      title: 'VEHICLE_STATE_INVALID_FOR_TYPE',
      status: 422,
      vehicleStatus: 'ACTIVO',
      procedureType: 'matricula_inicial',
      canForce: true,
      transitOfficeName: 'Tránsito de Envigado',
      registrationDate: '2024-03-05',
      ...extra,
    });

  async function consultarVin(user: ReturnType<typeof userEvent.setup>) {
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));
  }

  it('SuperAdmin (canForce): muestra el modal con organismo y fecha DD/MM/YYYY', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(bloqueoForzable());
    await consultarVin(user);

    const dialog = await screen.findByRole('dialog', { name: /Vehículo ya matriculado/ });
    expect(dialog).toHaveTextContent('Tránsito de Envigado');
    expect(dialog).toHaveTextContent('05/03/2024');
    expect(screen.getByRole('button', { name: 'Ir a traspaso' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Forzar matrícula' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Cancelar' })).toBeEnabled();
  });

  it('canForce falso + ACTIVO: modal solo con Ir a traspaso, sin Forzar', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(bloqueoForzable({ canForce: false }));
    await consultarVin(user);

    const dialog = await screen.findByRole('dialog', { name: /Vehículo ya matriculado/ });
    expect(dialog).toHaveTextContent(
      'Este vehículo ya cuenta con una matrícula registrada. Para continuar, inicia un traspaso.',
    );
    expect(dialog).not.toHaveTextContent(/forzar la matrícula/i);
    expect(screen.getByRole('button', { name: 'Ir a traspaso' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Cancelar' })).toBeEnabled();
    expect(screen.queryByRole('button', { name: 'Forzar matrícula' })).not.toBeInTheDocument();

    // Cancelar deja el banner de bloqueo de siempre.
    await user.click(screen.getByRole('button', { name: 'Cancelar' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(await screen.findByRole('alert')).toHaveTextContent(/ya se encuentra matriculado según el RUNT/i);
  });

  it('DESCONOCIDO (RUNT sin dato): banner de siempre, sin modal', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(
      bloqueoForzable({ canForce: false, vehicleStatus: 'DESCONOCIDO' }),
    );
    await consultarVin(user);

    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ir a traspaso' })).not.toBeInTheDocument();
  });

  it('canForce verdadero: el aviso conserva el texto con forzar', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(bloqueoForzable());
    await consultarVin(user);

    expect(await screen.findByRole('dialog', { name: /Vehículo ya matriculado/ })).toHaveTextContent(
      'Puedes iniciar un traspaso o, si corresponde, forzar la matrícula.',
    );
  });

  it('Forzar con trámite creado: llama al endpoint de forzar y reintenta el preflight', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(bloqueoForzable()).mockResolvedValue(GREEN_PREFLIGHT);
    mocks.forzarMatricula.mockResolvedValue({ id: 'inst-1', forzada: true, preflight: null });
    await consultarVin(user);

    await user.click(await screen.findByRole('button', { name: 'Forzar matrícula' }));

    await waitFor(() => expect(mocks.forzarMatricula).toHaveBeenCalledWith('inst-1'));
    await waitFor(() => expect(mocks.runPreflight).toHaveBeenCalledTimes(2));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });

  it('Forzar rechazado (403): muestra el mensaje claro y no deja pasar', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(bloqueoForzable());
    mocks.forzarMatricula.mockRejectedValue(
      new FakeTramitesApiError(403, 'prohibido', { title: 'FORZAR_MATRICULA_SOLO_SUPERADMIN' }),
    );
    await consultarVin(user);

    await user.click(await screen.findByRole('button', { name: 'Forzar matrícula' }));

    expect(await screen.findByText(/Solo el Admin FLIT puede forzar la matrícula/)).toBeInTheDocument();
  });

  it('Ir a traspaso: navega a un traspaso nuevo, sin sembrar VIN ni placa', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(bloqueoForzable());
    mocks.listPublishedProcedureTypes.mockResolvedValue([
      { id: 't1', code: 'TRASPASO_STANDARD', name: 'Traspaso', family: 'TRASPASO', wizardEnabled: true },
    ]);
    await consultarVin(user);

    await user.click(await screen.findByRole('button', { name: 'Ir a traspaso' }));

    await waitFor(() => expect(routerPush).toHaveBeenCalledWith('/tramites/nuevo/TRASPASO_STANDARD'));
    expect(mocks.forzarMatricula).not.toHaveBeenCalled();
  });

  it('Cancelar: cierra el modal y queda el bloqueo actual', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValueOnce(bloqueoForzable());
    await consultarVin(user);

    await user.click(await screen.findByRole('button', { name: 'Cancelar' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.getByRole('alert')).toHaveTextContent(/ya se encuentra matriculado según el RUNT/i);
    expect(mocks.forzarMatricula).not.toHaveBeenCalled();
  });
});

describe('TramiteWizard — bloqueo por estado del vehículo (HU #10884)', () => {
  it('AC1: 422 VEHICLE_STATE_INVALID_FOR_TYPE con vehicleStatus ACTIVO informa "ya matriculado" y bloquea el avance', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(
        422,
        'El vehículo ya se encuentra matriculado: no es válido para este tipo de trámite.',
        {
          title: 'VEHICLE_STATE_INVALID_FOR_TYPE',
          status: 422,
          detail: 'El vehículo ya se encuentra matriculado: no es válido para este tipo de trámite.',
          vehicleStatus: 'ACTIVO',
          procedureType: 'matricula_inicial',
        },
      ),
    );
    // El paso de consulta arranca 'incomplete' (sin preflight persistido aún): sin avance posible.
    mocks.getWizardState.mockResolvedValue({
      ...MATRICULA_WIZARD,
      steps: MATRICULA_WIZARD.steps.map((s) =>
        s.key === 'consulta_vin' ? { ...s, status: 'incomplete' as const, reasons: [] } : s,
      ),
    });
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    // Todos los roles ven el modal con «Ir a traspaso»; al cancelar queda el banner de bloqueo.
    await user.click(await screen.findByRole('button', { name: 'Cancelar' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(/ya se encuentra matriculado según el RUNT/i);
    // Bloqueo no subsanable: sin botón de acción (a diferencia del aviso de duplicidad con "Retomar").
    expect(screen.queryByRole('button', { name: /Retomar/ })).not.toBeInTheDocument();
    // El error genérico NO se muestra a la vez que el aviso específico.
    expect(screen.queryByText(/No se pudo consultar\./)).not.toBeInTheDocument();
    // El preflight no se persistió (422): el paso sigue incompleto → "Continuar" deshabilitado.
    expect(screen.getByRole('button', { name: /Continuar/ })).toBeDisabled();
  });

  it('AC1 (variante FLIT): vehicleStatus APROBADO_FLIT también informa "ya matriculado"', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(422, 'El vehículo ya se encuentra matriculado.', {
        title: 'VEHICLE_STATE_INVALID_FOR_TYPE',
        status: 422,
        vehicleStatus: 'APROBADO_FLIT',
        procedureType: 'matricula_inicial',
      }),
    );
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    // Todos los roles ven el modal con «Ir a traspaso»; al cancelar queda el banner de bloqueo.
    await user.click(await screen.findByRole('button', { name: 'Cancelar' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(/ya cuenta con una matrícula aprobada/i);
  });

  it('AC2: vehicleStatus DESCONOCIDO informa que no se pudo confirmar el estado (RUNT sin dato) y bloquea', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(
        422,
        'No fue posible confirmar el estado del vehículo en el RUNT. Vuelve a intentarlo.',
        {
          title: 'VEHICLE_STATE_INVALID_FOR_TYPE',
          status: 422,
          vehicleStatus: 'DESCONOCIDO',
          procedureType: 'matricula_inicial',
        },
      ),
    );
    mocks.getWizardState.mockResolvedValue({
      ...MATRICULA_WIZARD,
      steps: MATRICULA_WIZARD.steps.map((s) =>
        s.key === 'consulta_vin' ? { ...s, status: 'incomplete' as const, reasons: [] } : s,
      ),
    });
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(/no fue posible confirmar el estado del vehículo en el runt/i);
    expect(screen.getByRole('button', { name: /Continuar/ })).toBeDisabled();
  });

  it('422 VEHICLE_BODY_TYPE_MISSING avisa que no hay carrocería que cambiar y bloquea el avance', async () => {
    // El vehículo no tiene carrocería registrada en el RUNT: el cambio de carrocería no tiene qué
    // sustituir. No es subsanable —falta el atributo, no un documento— así que el aviso dice qué
    // hacer en su lugar y no se ofrece continuar.
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(
        422,
        'El vehículo no tiene carrocería registrada en el RUNT: no es posible radicar un cambio de carrocería.',
        {
          title: 'VEHICLE_BODY_TYPE_MISSING',
          status: 422,
          procedureType: 'cambio_carroceria',
        },
      ),
    );
    mocks.getWizardState.mockResolvedValue({
      ...MATRICULA_WIZARD,
      steps: MATRICULA_WIZARD.steps.map((s) =>
        s.key === 'consulta_vin' ? { ...s, status: 'incomplete' as const, reasons: [] } : s,
      ),
    });
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    expect(
      await screen.findByText(/no tiene carrocería registrada en el RUNT/i),
    ).toBeInTheDocument();
    expect(screen.queryByText(/No se pudo consultar\./)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Continuar/ })).toBeDisabled();
  });

  it('un 422 de otro código (no VEHICLE_STATE_INVALID_FOR_TYPE) muestra el error genérico', async () => {
    const user = userEvent.setup();
    mocks.runPreflight.mockRejectedValue(
      new FakeTramitesApiError(422, 'Dato inválido en el payload.', {
        title: 'OTRO_CODIGO',
        status: 422,
      }),
    );
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    await user.type(screen.getByLabelText('Número VIN'), '9BWZZZ377VT004251');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    expect(await screen.findByText(/Dato inválido en el payload\./)).toBeInTheDocument();
  });
});

describe('TramiteWizard — aceptar riesgo de preflight rojo', () => {
  const RED_PREFLIGHT: PreflightSnapshot = {
    overall: 'red',
    checks: [
      {
        key: 'estado_vehiculo',
        label: 'Estado del vehículo',
        status: 'fail',
        source: 'RUNT',
        message: 'Estado: registrado',
      },
    ],
    createdAt: '2026-06-18T00:00:00Z',
  };

  it('marca el checkbox y persiste riesgo_aceptado + refresca el wizard', async () => {
    // Preflight rojo en el paso 1 → aparece el checkbox "Asumo el riesgo…".
    mocks.getPreflight.mockResolvedValue(RED_PREFLIGHT);
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    const checkbox = await screen.findByRole('checkbox', {
      name: /Asumo el riesgo de rechazo en el organismo de tránsito/i,
    });
    expect(checkbox).not.toBeChecked();

    await user.click(checkbox);

    // Persiste el flag en field_values…
    await waitFor(() =>
      expect(mocks.patchFieldValues).toHaveBeenCalledWith('inst-1', [
        { formFieldId: null, fieldKey: 'riesgo_aceptado', valueText: 'true', valueJson: null },
      ]),
    );
    // …y refresca el estado autoritativo del wizard para desbloquear el paso 2.
    await waitFor(() => expect(mocks.getWizardState).toHaveBeenCalled());
  });

  it('refleja riesgo ya aceptado (checkbox marcado) desde field_values', async () => {
    mocks.getPreflight.mockResolvedValue(RED_PREFLIGHT);
    mocks.getInstance.mockResolvedValue({
      id: 'inst-1',
      fieldValues: [{ fieldKey: 'riesgo_aceptado', valueText: 'true', valueJson: null }],
    });
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    const checkbox = await screen.findByRole('checkbox', {
      name: /Asumo el riesgo de rechazo en el organismo de tránsito/i,
    });
    await waitFor(() => expect(checkbox).toBeChecked());
  });
});

describe('TramiteWizard — creación única de instancia (StrictMode)', () => {
  it('crea la instancia UNA sola vez aunque el efecto se re-invoque (StrictMode)', async () => {
    renderWizardStrict();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    // StrictMode monta→desmonta→remonta y doble-invoca el efecto; la guardia
    // con useRef debe evitar el segundo POST /instances.
    await waitFor(() => expect(mocks.createInstance).toHaveBeenCalledTimes(1));
  });

  it('muestra error visible si la creación de la instancia falla', async () => {
    mocks.createInstance.mockRejectedValueOnce(new Error('reference_number duplicado'));
    renderWizard();
    expect(await screen.findByRole('alert')).toHaveTextContent(/reference_number duplicado/);
  });
});

describe('TramiteWizard — Guardar y continuar (pasos de actores)', () => {
  // Traspaso con consulta+documentos completos y vendedor como frontera.
  const VENDEDOR_FRONTIER: WizardState = {
    modalidad: 'traspaso',
    tipologiaCodigo: 'traspaso',
    totalSteps: 6,
    canSubmit: false,
    blockers: [],
    status: 'borrador',
    allowedTransitions: ['anulado', 'preparado'],
    steps: [
      { index: 0, key: 'consulta', label: 'Consulta', status: 'complete', reasons: [] },
      { index: 1, key: 'documentos', label: 'Datos y Documentos del Trámite', status: 'complete', reasons: [] },
      { index: 2, key: 'vendedor', label: 'Vendedor', status: 'incomplete', reasons: ['vendedor_incompleto'] },
      { index: 3, key: 'comprador', label: 'Comprador', status: 'locked', reasons: [] },
      { index: 4, key: 'comercial', label: 'Comercial', status: 'locked', reasons: [] },
      { index: 5, key: 'fur', label: 'FUR', status: 'locked', reasons: [] },
    ],
  };
  // Tras guardar el vendedor: vendedor complete, comprador pasa a ser la frontera.
  const VENDEDOR_DONE: WizardState = {
    ...VENDEDOR_FRONTIER,
    steps: VENDEDOR_FRONTIER.steps.map((s) =>
      s.index === 2
        ? { ...s, status: 'complete', reasons: [] as string[] }
        : s.index === 3
          ? { ...s, status: 'incomplete', reasons: ['comprador_incompleto'] }
          : s,
    ),
  };

  it('Continuar en paso vendedor dispara save (PUT actors) ANTES de refrescar y avanzar', async () => {
    const user = userEvent.setup();
    const order: string[] = [];
    let wizardCalls = 0;
    mocks.getWizardState.mockImplementation(async () => {
      wizardCalls += 1;
      order.push('wizard');
      return wizardCalls === 1 ? VENDEDOR_FRONTIER : VENDEDOR_DONE;
    });
    mocks.getActors.mockResolvedValue([
      { rol: 'vendedor', tipoDocumento: 'CC', numeroDocumento: '999', nombreCompleto: 'Pedro Vendedor', email: 'pedro@x.com' },
    ]);
    mocks.saveActors.mockImplementation(async () => {
      order.push('save');
    });

    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });

    // Navega al paso Vendedor (frontera).
    await user.click(screen.getByRole('button', { name: /^Paso 3: Actores/ }));
    // El form hidrata al vendedor cargado y auto-consulta RUNT.
    await screen.findByDisplayValue('Pedro Vendedor');
    await screen.findByText(/Persona encontrada en RUNT/i);

    // Footer del wizard: "Guardar y continuar" (no el botón propio del form).
    await user.click(screen.getByRole('button', { name: /Guardar y continuar/ }));

    // 1) Se guardó el set de actores con el vendedor.
    await waitFor(() => expect(mocks.saveActors).toHaveBeenCalledTimes(1));
    const [instanceId, actors] = mocks.saveActors.mock.calls[0];
    expect(instanceId).toBe('inst-1');
    expect(actors[0]).toMatchObject({ rol: 'vendedor', numeroDocumento: '999' });

    // 2) El save ocurre ANTES del refresh que decide el avance.
    expect(order.indexOf('save')).toBeLessThan(order.lastIndexOf('wizard'));

    // 3) Con el vendedor ya complete, el wizard avanza al paso Comprador.
    expect(await screen.findByText(/Datos del comprador/)).toBeInTheDocument();
  });

  // HU #10350 — al guardar la parte, el wizard asegura su identidad (reuso vigente o auto-validación).
  async function guardarVendedor() {
    const user = userEvent.setup();
    mocks.getWizardState.mockResolvedValue(VENDEDOR_FRONTIER);
    mocks.getActors.mockResolvedValue([
      { rol: 'vendedor', tipoDocumento: 'CC', numeroDocumento: '999', nombreCompleto: 'Pedro Vendedor', email: 'pedro@x.com' },
    ]);
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso 3: Actores/ }));
    await screen.findByDisplayValue('Pedro Vendedor');
    await screen.findByText(/Persona encontrada en RUNT/i);
    await user.click(screen.getByRole('button', { name: /Guardar y continuar/ }));
  }

  it('sin identidad vigente + provider mock → simula la validación automáticamente (sin clic)', async () => {
    mocks.ensureIdentity.mockResolvedValue({ outcome: 'requiere_validacion' });
    mocks.getBiometricState.mockResolvedValue({ validations: [], provider: 'mock' });

    await guardarVendedor();

    await waitFor(() => expect(mocks.ensureIdentity).toHaveBeenCalledWith('inst-1', 'vendedor'));
    await waitFor(() => expect(mocks.simulateBiometric).toHaveBeenCalledWith('inst-1', { parte: 'vendedor' }));
    expect(mocks.iniciarBiometric).not.toHaveBeenCalled();
  });

  it('sin identidad vigente + provider kyverum → inicia la validación (envía enlace) automáticamente', async () => {
    mocks.ensureIdentity.mockResolvedValue({ outcome: 'requiere_validacion' });
    mocks.getBiometricState.mockResolvedValue({ validations: [], provider: 'kyverum' });

    await guardarVendedor();

    await waitFor(() => expect(mocks.iniciarBiometric).toHaveBeenCalledWith('inst-1', { parte: 'vendedor' }));
    expect(mocks.simulateBiometric).not.toHaveBeenCalled();
  });

  it('identidad vigente reutilizada → NO dispara una nueva validación', async () => {
    mocks.ensureIdentity.mockResolvedValue({ outcome: 'reusada' });

    await guardarVendedor();

    await waitFor(() => expect(mocks.ensureIdentity).toHaveBeenCalledWith('inst-1', 'vendedor'));
    expect(mocks.simulateBiometric).not.toHaveBeenCalled();
    expect(mocks.iniciarBiometric).not.toHaveBeenCalled();
  });

  it('si el ensure de identidad falla → avisa al gestor (toast) en vez de fallar en silencio', async () => {
    // Fix #2 (auditoría QA): el error de ensureIdentity ya NO se traga silenciosamente. Se avisa al
    // gestor con un toast (y se deja traza en consola) para que no continúe creyendo que la identidad
    // quedó encaminada. No bloquea el avance.
    mocks.ensureIdentity.mockRejectedValue(new Error('network'));

    await guardarVendedor();

    await waitFor(() => expect(mocks.ensureIdentity).toHaveBeenCalledWith('inst-1', 'vendedor'));
    await waitFor(() =>
      expect(toastShow).toHaveBeenCalledWith(
        expect.stringContaining('No se pudo iniciar automáticamente la validación de identidad'),
        'error',
      ),
    );
    // El fallo corta la orquestación (no se fuerza simular/iniciar tras el error) pero no rompe el flujo.
    expect(mocks.simulateBiometric).not.toHaveBeenCalled();
    expect(mocks.iniciarBiometric).not.toHaveBeenCalled();
  });
});

describe('TramiteWizard — traspaso journey (paso 2 documentos + vendedor split)', () => {
  const traspasoSteps = (vendedorStatus: 'locked' | 'incomplete'): WizardState => ({
    modalidad: 'traspaso',
    tipologiaCodigo: 'traspaso',
    totalSteps: 6,
    canSubmit: false,
    blockers: [],
    status: 'borrador',
    allowedTransitions: ['anulado', 'preparado'],
    steps: [
      { index: 0, key: 'consulta', label: 'Consulta', status: 'complete', reasons: [] },
      {
        index: 1,
        key: 'documentos',
        label: 'Datos y Documentos del Trámite',
        status: vendedorStatus === 'locked' ? 'incomplete' : 'complete',
        reasons: vendedorStatus === 'locked' ? ['documentos_incompletos'] : [],
      },
      { index: 2, key: 'vendedor', label: 'Vendedor', status: vendedorStatus, reasons: [] },
      { index: 3, key: 'comprador', label: 'Comprador', status: 'locked', reasons: [] },
      { index: 4, key: 'comercial', label: 'Comercial', status: 'locked', reasons: [] },
      { index: 5, key: 'fur', label: 'FUR', status: 'locked', reasons: [] },
    ],
  });

  it('el paso 2 (documentos) renderiza el checklist de documentos, no el preflight', async () => {
    mocks.getWizardState.mockResolvedValue(traspasoSteps('locked'));
    const user = userEvent.setup();
    renderWizard();
    // Traspaso: la clave `documentos` se llama "Documentos" (en matrícula es "Requisitos").
    await user.click(await screen.findByRole('button', { name: /^Paso 2: Requisitos/ }));

    expect(
      await screen.findByRole('region', { name: 'Documentos del trámite' }),
    ).toBeInTheDocument();
    expect(mocks.getChecklist).toHaveBeenCalled();
  });

  it('el paso vendedor usa layout split (Datos del vendedor + Datos de contacto)', async () => {
    mocks.getWizardState.mockResolvedValue(traspasoSteps('incomplete'));
    const user = userEvent.setup();
    renderWizard();
    await user.click(await screen.findByRole('button', { name: /^Paso 3: Actores/ }));

    expect(await screen.findByText(/Datos del vendedor/)).toBeInTheDocument();
    expect(screen.getByText('Datos de contacto')).toBeInTheDocument();
  });
});

// Los datos comerciales dejaron de tener paso propio: se capturan en Requisitos, junto al tipo de
// servicio, la prenda y el checklist documental.
describe('TramiteWizard — datos comerciales dentro de Requisitos', () => {
  it('renderiza el form comercial en traspaso', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso 3: Requisitos/ }));
    expect(
      await screen.findByRole('form', { name: 'Datos comerciales del trámite' }),
    ).toBeInTheDocument();
    expect(screen.getByLabelText(/Valor de venta/)).toBeInTheDocument();
    expect(screen.queryByLabelText(/Causal/)).toBeNull();
  });

  it('embebido: no muestra el botón propio "Guardar datos comerciales"', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso 3: Requisitos/ }));
    await screen.findByRole('form', { name: 'Datos comerciales del trámite' });
    // El guardado vive en el footer del wizard, no en un botón propio del form.
    expect(
      screen.queryByRole('button', { name: /Guardar datos comerciales/ }),
    ).toBeNull();
    expect(
      screen.getByRole('button', { name: /Continuar y guardar/ }),
    ).toBeInTheDocument();
  });

  it('"Continuar y guardar" persiste los datos comerciales (PUT) vía el footer', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    mocks.getCommercial.mockResolvedValue({
      valorVenta: 50_000_000,
      causal: 'COMPRAVENTA',
      tasaImpuesto: null,
      derechos: null,
      metodoPago: null,
    });
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso 3: Requisitos/ }));
    // El form hidrata el valor formateado (COP agrupado).
    await screen.findByDisplayValue('50.000.000');

    await user.click(screen.getByRole('button', { name: /Continuar y guardar/ }));

    await waitFor(() => expect(mocks.putCommercial).toHaveBeenCalledTimes(1));
    const [instanceId, data] = mocks.putCommercial.mock.calls[0];
    expect(instanceId).toBe('inst-1');
    expect(data).toMatchObject({ valorVenta: 50_000_000, causal: 'COMPRAVENTA' });
  });

  // El bloqueo real que sufrió el gestor: sin valor de venta el backend deja Requisitos
  // `incomplete` (`comercial_valor`) y el paso siguiente `locked`. Si el pie no reconoce Requisitos
  // como paso guardable, "Continuar y guardar" queda deshabilitado y el único disparador de
  // persistencia del formulario embebido desaparece: el dato solo se guarda al continuar y solo se
  // puede continuar con el dato guardado.
  it('con Requisitos incompleto por falta de valor de venta, el pie sigue pudiendo guardar', async () => {
    const sinValorVenta: WizardState = {
      ...TRASPASO_WIZARD,
      steps: TRASPASO_WIZARD.steps.map((s) =>
        s.key === 'documentos'
          ? { ...s, status: 'incomplete' as const, reasons: ['comercial_valor'] }
          : s.key === 'identidad' || s.key === 'fur'
            ? { ...s, status: 'locked' as const, reasons: [] as string[] }
            : s,
      ),
    };
    mocks.getWizardState.mockResolvedValue(sinValorVenta);
    mocks.getCommercial.mockResolvedValue({
      valorVenta: null,
      causal: null,
      tasaImpuesto: null,
      derechos: null,
      metodoPago: null,
    });
    const user = userEvent.setup();
    renderWizard();
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso 3: Requisitos/ }));
    await screen.findByRole('form', { name: 'Datos comerciales del trámite' });

    const continuar = screen.getByRole('button', { name: /Continuar y guardar/ });
    expect(continuar).toBeEnabled();

    await user.type(screen.getByLabelText(/Valor de venta/), '50000000');
    await user.click(continuar);

    await waitFor(() => expect(mocks.putCommercial).toHaveBeenCalledTimes(1));
    expect(mocks.putCommercial.mock.calls[0][1]).toMatchObject({
      valorVenta: 50_000_000,
      causal: 'COMPRAVENTA',
    });
  });
});

/**
 * Hotfix tipo-documento-visible (gap sin HU ADO — QA no certificado):
 *
 * AC1 — Given proveedor placa Kyverum, When abro consulta traspaso,
 *       Then veo selector Tipo documento (default CC) junto a placa y número.
 * AC2 — Given Kyverum y tipo UI = NIT, When consulto,
 *       Then el patch/preflight de consulta manda owner_document_type=CC (payload legacy)
 *       And después persiste owner_document_type=NIT para Actores/RUES.
 * AC3 — Given Verifik, When consulto con NIT, Then el patch manda NIT (sin legacy CC).
 * AC4 — Given Kyverum default CC, When consulto, Then el payload incluye owner_document_type=CC
 *       (fallback Verifik; regresión HU #10478).
 */
describe('TramiteWizard — tipo de documento del propietario según proveedor (HU #10478 + hotfix visible)', () => {
  beforeEach(() => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    mocks.getInstance.mockResolvedValue({ id: 'inst-tr', status: 'borrador', fieldValues: [] });
  });

  async function abrirPasoConsulta() {
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-tr" onExit={() => {}} />);
    const consultaTab = await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(consultaTab);
    // Espera a que el form de placa (traspaso) se pinte.
    await screen.findByLabelText('Placa del vehículo');
    return user;
  }

  it('con Kyverum RUNT (default) SÍ muestra el tipo, placa y número', async () => {
    await abrirPasoConsulta();

    expect(screen.getByLabelText('Placa del vehículo')).toBeInTheDocument();
    expect(screen.getByLabelText('Número documento del propietario')).toBeInTheDocument();
    expect(
      await screen.findByLabelText('Tipo documento propietario'),
    ).toBeInTheDocument();
    expect(screen.getByLabelText('Tipo documento propietario')).toHaveValue('CC');
  });

  it('con Verifik SÍ pide el tipo de documento del propietario', async () => {
    mocks.getConsultationConfig.mockResolvedValue({
      vehicleVin: 'kyverum_runt',
      vehiclePlate: 'verifik',
      conductor: 'kyverum_runt_conductor',
    });

    await abrirPasoConsulta();

    expect(
      await screen.findByLabelText('Tipo documento propietario'),
    ).toBeInTheDocument();
  });

  // Regresión HU #10478: el payload de consulta SIEMPRE envía owner_document_type (default CC)
  // — el fallback a Verifik lo exige; omitirlo devolvía "requiere documento" (unknown).
  it('con Kyverum el payload igual incluye owner_document_type (para el fallback a Verifik)', async () => {
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-tr" onExit={() => {}} />);
    // Instancia existente: reanuda en la frontera, así que hay que abrir el paso de consulta.
    await user.click(await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ }));
    await screen.findByLabelText('Placa del vehículo');

    await user.type(screen.getByLabelText(/Placa del vehículo/), 'PWL160');
    await user.type(screen.getByLabelText(/Número documento del propietario/), '890903938');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    await waitFor(() =>
      expect(mocks.patchFieldValues).toHaveBeenCalledWith('inst-tr', [
        { formFieldId: null, fieldKey: 'plate', valueText: 'PWL160', valueJson: null },
        { formFieldId: null, fieldKey: 'owner_document_type', valueText: 'CC', valueJson: null },
        {
          formFieldId: null,
          fieldKey: 'owner_document_number',
          valueText: '890903938',
          valueJson: null,
        },
      ]),
    );
  });

  it('con Kyverum y tipo UI NIT: consulta manda CC y luego persiste NIT', async () => {
    const user = await abrirPasoConsulta();
    await screen.findByLabelText('Tipo documento propietario');

    await user.selectOptions(screen.getByLabelText('Tipo documento propietario'), 'NIT');
    await user.type(screen.getByLabelText(/Placa del vehículo/), 'PWL160');
    await user.type(screen.getByLabelText(/Número documento del propietario/), '890903938');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    // Payload de consulta legacy (CC), aunque la UI tenga NIT.
    await waitFor(() =>
      expect(mocks.patchFieldValues).toHaveBeenCalledWith('inst-tr', [
        { formFieldId: null, fieldKey: 'plate', valueText: 'PWL160', valueJson: null },
        { formFieldId: null, fieldKey: 'owner_document_type', valueText: 'CC', valueJson: null },
        {
          formFieldId: null,
          fieldKey: 'owner_document_number',
          valueText: '890903938',
          valueJson: null,
        },
      ]),
    );
    // Tras el preflight, persiste el tipo de UI para Actores/RUES.
    await waitFor(() =>
      expect(mocks.patchFieldValues).toHaveBeenCalledWith('inst-tr', [
        {
          formFieldId: null,
          fieldKey: 'owner_document_type',
          valueText: 'NIT',
          valueJson: null,
        },
      ]),
    );
  });

  it('con Verifik y tipo UI NIT: la consulta manda NIT (sin legacy CC)', async () => {
    mocks.getConsultationConfig.mockResolvedValue({
      vehicleVin: 'kyverum_runt',
      vehiclePlate: 'verifik',
      conductor: 'kyverum_runt_conductor',
    });
    const user = await abrirPasoConsulta();
    await screen.findByLabelText('Tipo documento propietario');

    await user.selectOptions(screen.getByLabelText('Tipo documento propietario'), 'NIT');
    await user.type(screen.getByLabelText(/Placa del vehículo/), 'PWL160');
    await user.type(screen.getByLabelText(/Número documento del propietario/), '890903938');
    await user.click(screen.getByRole('button', { name: /Consultar RUNT/ }));

    await waitFor(() =>
      expect(mocks.patchFieldValues).toHaveBeenCalledWith('inst-tr', [
        { formFieldId: null, fieldKey: 'plate', valueText: 'PWL160', valueJson: null },
        { formFieldId: null, fieldKey: 'owner_document_type', valueText: 'NIT', valueJson: null },
        {
          formFieldId: null,
          fieldKey: 'owner_document_number',
          valueText: '890903938',
          valueJson: null,
        },
      ]),
    );
    // Sin patch post-consulta de solo tipo: tipoUi === tipoConsulta.
    expect(
      mocks.patchFieldValues.mock.calls.some(
        ([, items]) =>
          Array.isArray(items) &&
          items.length === 1 &&
          items[0]?.fieldKey === 'owner_document_type',
      ),
    ).toBe(false);
  });
});

/**
 * INVENTARIO DEL PASO DE REQUISITOS (`documentos`).
 *
 * Red de seguridad del rediseño visual: fija QUÉ tiene que seguir estando en el paso, no cómo se
 * ve. El rediseño reordena tarjetas, cambia rejillas y mete acordeones; nada de eso puede hacer
 * desaparecer una declaración, un documento ni las observaciones del FUR.
 *
 * Se consulta por rótulo y por región accesible a propósito: son los dos contratos que sobreviven
 * a un cambio de maquetación. Si un campo deja de tener rótulo, el test cae — que es exactamente
 * lo que se quiere, porque un campo sin rótulo ya está roto para el lector de pantalla.
 */
describe('TramiteWizard — inventario del paso de Requisitos', () => {
  /** Lleva el asistente de matrícula al paso 2 (`documentos`, rotulado "Requisitos"). */
  async function irARequisitos() {
    const user = userEvent.setup();
    renderWizard();
    await user.click(await screen.findByRole('button', { name: /^Paso 2: Requisitos/ }));
    return user;
  }

  it('matrícula: mantiene las cuatro secciones del paso', async () => {
    // La tarjeta de trámites simultáneos, como `VehicleDataCard`, solo se pinta con datos del
    // vehículo ya consultados (paridad con el paso 1) — a diferencia del viejo acordeón, que
    // mostraba su cabecera aunque el contenido estuviera vacío.
    mocks.getInstance.mockResolvedValue({
      id: 'inst-1',
      fieldValues: [
        { formFieldId: '', fieldKey: 'plate', valueText: 'ABC123', valueJson: null, source: 'consultation' },
        { formFieldId: '', fieldKey: 'vehicle_color', valueText: 'PLATA', valueJson: null, source: 'consultation' },
      ],
    });
    await irARequisitos();

    // 1 · Declaraciones: tipo de servicio (casilla 18 del FUR).
    expect(await screen.findByLabelText('Tipo de servicio')).toBeInTheDocument();
    // 2 · Trámites simultáneos (color/combustible/carrocería), checks independientes.
    expect(screen.getByRole('switch', { name: 'Cambio de Color' })).toBeInTheDocument();
    // 3 · Observaciones que viajan al FUR.
    expect(screen.getByLabelText(/Observaciones del trámite/)).toBeInTheDocument();
    // 4 · Checklist de documentos.
    expect(screen.getByRole('region', { name: 'Documentos del trámite' })).toBeInTheDocument();
  });

  // Bug #13194 punto 2 — decisión de producto: la empresa vinculadora en público es OPCIONAL (aviso).
  it('matrícula: el tipo de servicio ofrece el catálogo completo y en público ofrece la empresa vinculadora opcional con aviso', async () => {
    const user = await irARequisitos();
    const select = await screen.findByLabelText('Tipo de servicio');

    expect(screen.getByRole('option', { name: 'Particular' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Público' })).toBeInTheDocument();

    // Servicio público ⇒ casilla 19: NIT de la empresa vinculadora y su consulta.
    await user.selectOptions(select, 'PUBLICO');
    expect(await screen.findByLabelText(/NIT empresa vinculadora/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Buscar empresa en RUES' })).toBeInTheDocument();
    expect(screen.getByRole('note')).toHaveTextContent(/exige la empresa vinculadora/);
  });

  it('traspaso: sin tipo de servicio (lo hidrata el RUNT) ni leasing en requisitos', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    const user = userEvent.setup();
    renderWizard();
    await user.click(await screen.findByRole('button', { name: /^Paso 3: Requisitos/ }));

    expect(await screen.findByRole('region', { name: 'Documentos del trámite' })).toBeInTheDocument();
    expect(screen.queryByLabelText('Tipo de servicio')).toBeNull();
    expect(screen.queryByText('Vehículo en leasing')).toBeNull();
    expect(screen.queryByText('Condiciones del Trámite')).toBeNull();
  });
});

/**
 * PARIDAD ENTRE MODALIDADES — dónde viven los datos del vehículo tras consultar.
 *
 * Vivían en sitios distintos: en matrícula dentro de la tarjeta "Consulta del Vehículo", y en
 * traspaso en un acordeón propio, "Datos consolidados del vehículo (RUNT)". La diferencia no venía
 * de ninguna regla de negocio sino de que cada modalidad se portó de una pantalla distinta del repo
 * de propuesta. Un mismo dato, un mismo domicilio: el resultado se queda dentro de la tarjeta que
 * lo trajo, y sin desplegable de por medio — es justo lo que el gestor viene a ver.
 */
describe('TramiteWizard — datos del vehículo tras consultar', () => {
  const CON_VEHICULO = {
    id: 'inst-1',
    fieldValues: [
      { formFieldId: '', fieldKey: 'plate', valueText: 'PWL160', valueJson: null, source: 'consultation' },
      { formFieldId: '', fieldKey: 'vehicle_brand', valueText: 'RENAULT', valueJson: null, source: 'consultation' },
    ],
  };

  it('traspaso ya no los saca a un acordeón propio', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    mocks.getInstance.mockResolvedValue(CON_VEHICULO);
    renderWizard();

    await screen.findByRole('button', { name: /^Paso 1:/ });
    expect(screen.queryByText(/Datos consolidados del vehículo/)).toBeNull();
  });

  it.each([
    ['traspaso', TRASPASO_WIZARD],
    ['matrícula', MATRICULA_WIZARD],
  ])('en %s los datos se pintan dentro de la tarjeta de consulta', async (_nombre, wizard) => {
    mocks.getWizardState.mockResolvedValue(wizard);
    mocks.getInstance.mockResolvedValue(CON_VEHICULO);
    renderWizard();

    // La tarjeta de consulta es la que rotula la sección; los datos cuelgan de ella. Se espera al
    // dato y no solo a la tarjeta: la hidratación de la instancia llega después del primer pintado.
    await screen.findByText('Consulta del Vehículo');
    await waitFor(() => {
      const tarjeta = screen.getByText('Consulta del Vehículo').closest('div.rounded-2xl');
      expect(within(tarjeta as HTMLElement).getByText('PWL160')).toBeInTheDocument();
    });
  });

  it('sin datos no se anuncia ninguna sección de resultado', async () => {
    mocks.getWizardState.mockResolvedValue(TRASPASO_WIZARD);
    mocks.getInstance.mockResolvedValue({ id: 'inst-1', fieldValues: [] });
    renderWizard();

    await screen.findByRole('button', { name: /^Paso 1:/ });
    expect(screen.queryByText(/Consulta la placa y el documento del propietario/)).toBeNull();
    expect(screen.queryByText('PWL160')).toBeNull();
  });
});

describe('TramiteWizard — HU #13146 quién firmará el mandato', () => {
  const BORRADOR_COMPLETO: WizardState = {
    ...TRASPASO_WIZARD,
    canSubmit: true,
    blockers: [],
    steps: TRASPASO_WIZARD.steps.map((s) => ({ ...s, status: 'complete', reasons: [] as string[] })),
  };

  async function abrirResumen() {
    mocks.getWizardState.mockResolvedValue(BORRADOR_COMPLETO);
    mocks.getInstance.mockResolvedValue({
      id: 'inst-1',
      status: 'borrador',
      fieldValues: [
        { formFieldId: null, fieldKey: 'transit_office_code', valueText: '11001', valueJson: null, source: 'runt' },
        { formFieldId: null, fieldKey: 'transit_office_name', valueText: 'OT Bogotá', valueJson: null, source: 'runt' },
      ],
      actors: [],
      statusHistory: [],
    });
    const user = userEvent.setup();
    render(<TramiteWizard existingInstanceId="inst-1" onExit={vi.fn()} />);
    await screen.findByRole('button', { name: /^Paso 1: Consulta Vehículo/ });
    await user.click(screen.getByRole('button', { name: /^Paso \d: Resumen/ }));
    return user;
  }

  it('AC1: con mandatario válido dice en una frase quién firmará el mandato, sin controles para cambiarlo', async () => {
    mocks.getMandateSigner.mockResolvedValue({
      estado: 'valido',
      nombre: 'Ana Restrepo',
      formaFirma: 'baul',
      modo: 'block',
    });
    await abrirResumen();
    const ind = await screen.findByTestId('mandatario-firma-valido');
    expect(ind).toHaveTextContent(
      'Ana Restrepo firmará el contrato de mandato con la firma que ya tiene guardada.',
    );
    expect(within(ind).queryByRole('button')).not.toBeInTheDocument();
    expect(within(ind).queryByRole('combobox')).not.toBeInTheDocument();
    expect(await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ })).toBeEnabled();
  });

  it('AC2: sin mandatario en block muestra la alerta con motivo y deshabilita Radicar con explicación', async () => {
    mocks.getMandateSigner.mockResolvedValue({
      estado: 'sin_mandatario',
      motivo: 'sin_mandatario_configurado',
      modo: 'block',
    });
    await abrirResumen();
    expect(
      await screen.findByText('Sin mandatario configurado — no se puede radicar'),
    ).toBeInTheDocument();
    expect(screen.getByTestId('mandatario-firma-bloqueo')).toHaveTextContent(
      /No hay un mandatario registrado.*organismo de tránsito o al administrador de tu compañía/,
    );
    const radicar = screen.getByRole('button', { name: /^Finalizar y enviar trámite$/ });
    expect(radicar).toBeDisabled();
    expect(radicar).toHaveAttribute('aria-describedby', 'mandatario-firma-alerta');
    expect(radicar).toHaveAttribute('title', expect.stringMatching(/no se puede radicar/));
  });

  it('AC3: en warn la alerta es advertencia y se puede radicar', async () => {
    mocks.getMandateSigner.mockResolvedValue({
      estado: 'firma_invalida',
      motivo: 'sin_validacion_aprobada',
      modo: 'warn',
    });
    await abrirResumen();
    expect(await screen.findByText('Mandatario sin firma válida')).toBeInTheDocument();
    expect(screen.getByTestId('mandatario-firma-aviso')).toHaveTextContent(/no tiene una validación de identidad aprobada.*Puedes radicar/);
    expect(screen.getByRole('button', { name: /^Finalizar y enviar trámite$/ })).toBeEnabled();
  });

  it.each([
    ['no_aplica', { estado: 'no_aplica', modo: 'block' }],
    ['pendiente_organismo', { estado: 'pendiente_organismo', modo: 'block' }],
    ['validación apagada (off)', { estado: 'sin_mandatario', motivo: 'sin_mandatario_configurado', modo: 'off' }],
  ])('AC4: %s no muestra alerta ni indicador y se puede radicar', async (_n, resp) => {
    mocks.getMandateSigner.mockResolvedValue(resp);
    await abrirResumen();
    const radicar = await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ });
    await waitFor(() => expect(mocks.getMandateSigner).toHaveBeenCalled());
    expect(screen.queryByTestId('mandatario-firma-valido')).not.toBeInTheDocument();
    expect(screen.queryByTestId('mandatario-firma-bloqueo')).not.toBeInTheDocument();
    expect(screen.queryByTestId('mandatario-firma-aviso')).not.toBeInTheDocument();
    expect(radicar).toBeEnabled();
  });

  it('AC4: un fallo al consultar el firmante no bloquea ni muestra alerta', async () => {
    mocks.getMandateSigner.mockRejectedValue(new Error('boom'));
    await abrirResumen();
    const radicar = await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ });
    await waitFor(() => expect(mocks.getMandateSigner).toHaveBeenCalled());
    expect(screen.queryByTestId('mandatario-firma-bloqueo')).not.toBeInTheDocument();
    expect(radicar).toBeEnabled();
  });

  it('AC5: el 409 mandatario_no_configurado del backend se muestra con su motivo, no genérico', async () => {
    mocks.submitInstance.mockRejectedValue(
      new FakeTramitesApiError(409, 'No hay mandatario configurado para este organismo.', {
        title: 'mandatario_no_configurado',
        detail: 'No hay mandatario configurado para este organismo.',
      }),
    );
    const user = await abrirResumen();
    await user.click(await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ }));
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));
    expect(
      await screen.findByText('No hay mandatario configurado para este organismo.'),
    ).toBeInTheDocument();
  });

  it('AC5: sin detalle, mandatario_firma_invalida explica qué hacer', async () => {
    mocks.submitInstance.mockRejectedValue(
      new FakeTramitesApiError(409, 'No se pudo completar la solicitud.', {
        title: 'mandatario_firma_invalida',
      }),
    );
    const user = await abrirResumen();
    await user.click(await screen.findByRole('button', { name: /^Finalizar y enviar trámite$/ }));
    await screen.findByText('Confirmar radicación');
    await user.click(screen.getByRole('button', { name: /^Sí, radicar trámite$/ }));
    expect(await screen.findByText(/la firma del mandatario no es válida/)).toBeInTheDocument();
  });
});

import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

import type { WizardState } from '@/lib/api/types/procedure-runtime';

// Forzar matrícula — «Número VIN» acepta también número de serie. (Setup de hu5.) El dígito del paso 1 depende de la clase consultada:
// MOTO (lista exacta) cambia el texto al primer número; REMOLQUE (lista exacta; maquinaria no se
// puede saber aquí sin trámite creado) oculta el selector y el gate HU #11628 no aplica.
// Uso de ejemplo: consultar un VIN cuyo `vehicle_class` es «SEMIRREMOLQUE» → «Continuar» habilitado
// sin dígito y sin escribir `plate_preferred_last_digit`.
// Setup copiado de radicacion-paso-uno.test.tsx.
/**
 * Dígito de preferencia de placa (HU #10805) declarado en el PASO 1, en la tarjeta de radicación,
 * donde lo ubica el repo de diseño. Es el mismo dato que el paso del FUR sigue ofreciendo al radicar
 * sin placa (`plate_preferred_last_digit`): una guía para que el organismo, al asignar una placa de
 * su rango, prefiera una terminada en ese número.
 *
 * Solo se ofrece si la ruta de preasignación está activa para la compañía en ESE organismo
 * (HU #10806, `GET /plate-preassign/status`); si no, el trámite se entrega de forma estándar y el
 * dígito no tendría a quién guiar. Sin trámite creado todavía, la preferencia viaja con la creación.
 */
const mocks = vi.hoisted(() => ({
  getCamaraComercioRequirements: vi.fn(() => Promise.resolve([])),
  createInstance: vi.fn(),
  createInstanceFromConsulta: vi.fn(),
  runPreflightPreview: vi.fn(),
  getWizardPreview: vi.fn(),
  getWizardState: vi.fn(),
  getInstance: vi.fn(),
  patchFieldValues: vi.fn(),
  setCurrentStep: vi.fn(),
  setPriority: vi.fn(),
  runPreflight: vi.fn(),
  getPreflight: vi.fn(),
  getConsultationConfig: vi.fn(),
  listTransitOffices: vi.fn(),
  listVehicleServiceTypes: vi.fn(),
}));

/** Epic #12550 — organismo que devolvería `getOrganismoRuntNoHabilitado` para el error del preview. */
const rutaMocks = vi.hoisted(() => ({ organismoNoHabilitado: null as string | null }));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
  getDuplicateActiveProcedureId: () => null,
  getVehicleStateBlock: () => null,
  isTransitOfficeUnavailable: () => false,
  // Epic #12550 — organismo del RUNT no habilitado (Ruta Corta); null = no es ese error.
  getOrganismoRuntNoHabilitado: () => rutaMocks.organismoNoHabilitado,
  isVehicleBodyTypeMissing: () => false,
  isVehiclePrendaMissing: () => false,
}));

vi.mock('@/components/admin/Toast', () => ({
  useToast: () => ({ show: vi.fn() }),
}));

vi.mock('next/navigation', () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));

import { TramiteWizard } from '@/components/operacion/TramiteWizard';

const SECRETARIA_ID = 'ot-medellin';
const SECRETARIAS = [
  { id: SECRETARIA_ID, code: '05001000', name: 'Secretaría de Movilidad de Medellín', cityCode: '05001' },
  { id: 'ot-envigado', code: '05266000', name: 'Tránsito de Envigado', cityCode: '05266' },
];

const VIN_VALIDO = '9BWZZZ377VT004251';

function wizard(): WizardState {
  return {
    modalidad: 'matricula_inicial',
    tipologiaCodigo: 'matricula_inicial',
    totalSteps: 3,
    canSubmit: false,
    blockers: [],
    status: 'borrador',
    allowedTransitions: [],
    steps: [
      { index: 1, key: 'consulta_vin', label: 'Consulta VIN', status: 'incomplete', reasons: [] },
      { index: 2, key: 'documentos', label: 'Documentos', status: 'locked', reasons: [] },
      { index: 3, key: 'fur', label: 'FUR', status: 'locked', reasons: [] },
    ],
  };
}

const PREVIEW_RESULT = {
  previewToken: 'token-abc',
  preflight: {
    overall: 'green' as const,
    checks: [{ key: 'soat', label: 'SOAT', status: 'ok' as const, source: 'RUNT' }],
    createdAt: '2026-08-13T18:00:00Z',
  },
  vehicleFields: [
    { formFieldId: '', fieldKey: 'vehicle_brand', valueText: 'RENAULT', valueJson: null, source: 'consultation' },
  ],
  // Epic #12550 — sin placa el RUNT decide Ruta Larga: el gestor elige secretaría y dígito.
  route: 'larga' as const,
  transitOffice: null,
};

function renderNuevo() {
  mocks.getWizardPreview.mockResolvedValue(wizard());
  return render(
    <TramiteWizard
      procedureTypeCode="MATRICULA_NUEVA"
        family="MATRICULAS"
      title="Nuevo trámite"
      onCreated={() => {}}
      onExit={() => {}}
    />,
  );
}

/** Deja el paso 1 con la consulta RUNT ya resuelta (la tarjeta de radicación aparece con ella). */
async function consultarVehiculo(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText(/Número VIN/i), VIN_VALIDO);
  await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
  await waitFor(() => expect(mocks.runPreflightPreview).toHaveBeenCalled());
}

beforeEach(() => {
  vi.clearAllMocks();
  rutaMocks.organismoNoHabilitado = null;
  mocks.runPreflightPreview.mockResolvedValue(PREVIEW_RESULT);
  mocks.getConsultationConfig.mockResolvedValue({ vehiclePlate: 'kyverum_runt', onlyOwnVehicles: false });
  mocks.listTransitOffices.mockResolvedValue(SECRETARIAS);
  mocks.setCurrentStep.mockResolvedValue({ id: 'inst-1', currentStep: 'documentos' });
  mocks.patchFieldValues.mockResolvedValue({ id: 'inst-1', fieldValues: [] });
  mocks.createInstanceFromConsulta.mockResolvedValue({
    instance: {
      id: 'inst-1',
      referenceNumber: 'MAT-2026-000001',
      status: 'borrador',
      procedureTypeId: 'type-1',
      tenantId: 'tenant-1',
      createdAt: '2026-08-13T18:00:00Z',
    },
    preflight: PREVIEW_RESULT.preflight,
  });
  mocks.setPriority.mockResolvedValue({ id: 'inst-1', prioritario: true });
});



const consultar = () => screen.getByRole('button', { name: 'Consultar RUNT' });

describe('Paso 1 matrícula — «Número VIN» acepta VIN o número de serie', () => {
  it('el label sigue siendo «Número VIN»', async () => {
    renderNuevo();
    expect(await screen.findByLabelText('Número VIN')).toBeInTheDocument();
  });

  it('VIN de 17 caracteres: consulta sin aviso de serie', async () => {
    const user = userEvent.setup();
    renderNuevo();
    await consultarVehiculo(user);
    expect(screen.queryByTestId('consulta-vin-serie-aviso')).not.toBeInTheDocument();
    expect(mocks.runPreflightPreview).toHaveBeenCalledTimes(1);
  });

  it('número de serie A5AD01144: consulta y muestra el aviso asociado al campo', async () => {
    const user = userEvent.setup();
    renderNuevo();
    const campo = await screen.findByLabelText('Número VIN');
    await user.type(campo, 'a5ad01144');
    expect(campo).toHaveValue('A5AD01144');
    const aviso = screen.getByText('Se consultará como número de serie.');
    expect(campo).toHaveAttribute('aria-describedby', aviso.id);
    await user.click(consultar());
    await waitFor(() => expect(mocks.runPreflightPreview).toHaveBeenCalled());
    expect(screen.queryByText(/Ingresa un VIN de 17/)).not.toBeInTheDocument();
  });

  it('5 caracteres: error con ambas opciones y no consulta', async () => {
    const user = userEvent.setup();
    renderNuevo();
    await user.type(await screen.findByLabelText('Número VIN'), 'AB123');
    await user.click(consultar());
    expect(
      await screen.findByText('Ingresa un VIN de 17 caracteres o un número de serie de 6 a 16.'),
    ).toBeInTheDocument();
    expect(mocks.runPreflightPreview).not.toHaveBeenCalled();
  });

  it('17 caracteres con I/O/Q: error', async () => {
    const user = userEvent.setup();
    renderNuevo();
    await user.type(await screen.findByLabelText('Número VIN'), 'IHGCM82633A004352');
    await user.click(consultar());
    expect(await screen.findByText(/Ingresa un VIN de 17/)).toBeInTheDocument();
    expect(mocks.runPreflightPreview).not.toHaveBeenCalled();
  });
});

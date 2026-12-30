// Bug #15314 — corregir datos desde Validaciones: las validaciones SIN trámite (Kyverum o manual) se editan
// aquí; las ASOCIADAS a un trámite solo informan el trámite (o trámites) donde se corrigen.
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { BiometricValidation } from '@/lib/api/types/procedure-runtime';

const mocks = vi.hoisted(() => ({
  listTenantBiometricPersons: vi.fn(),
  listPersonBiometricValidations: vi.fn(),
  listStuckIdentityValidations: vi.fn(),
  getBiometricAuditByValidation: vi.fn(),
  editPrevalidacion: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  ALL_TENANTS: '*',
  tramitesClient: mocks,
  setActiveTramitesTenant: vi.fn(),
  TramitesApiError: class TramitesApiError extends Error {},
  getIdentitySendConflict: () => null,
}));
vi.mock('@/hooks/useNetworkScope', () => ({
  useNetworkScope: () => ({
    isGroupParent: false,
    scope: { mode: 'own' },
    setScope: () => {},
    networkActive: false,
    children: [],
    childrenStatus: 'idle',
    ready: true,
    saving: false,
  }),
}));
vi.mock('@/lib/api/superadmin-client', () => ({ superadminClient: { listCompanies: vi.fn() } }));
vi.mock('@/lib/api/client', () => ({ getToken: () => 'token-de-prueba' }));
vi.mock('@/lib/auth/jwt', () => ({
  isAdminCompany: () => false,
  decodeJwtPayload: () => ({}),
  isSuperAdmin: () => false,
  hasPermission: () => true,
}));
vi.mock('@/components/atom/modules/CapturasIdentidadSuperAdmin', () => ({ CapturasIdentidadSuperAdmin: () => null }));
vi.mock('@/components/atom/modules/IdentidadTrackingTimeline', () => ({ IdentidadTrackingTimeline: () => null }));

import { ToastProvider } from '@/components/admin/Toast';
import { Validaciones } from '@/components/atom/modules/Validaciones';

function persona(over: Record<string, unknown> = {}) {
  return {
    documentType: 'CC',
    documentNumber: '123',
    name: 'Ana Persona',
    status: 'en_proceso',
    validationCount: 1,
    worstAlertKind: null,
    latestValidationId: 'v-1',
    instanceId: null,
    referenceNumber: null,
    modalidad: null,
    partyRole: null,
    email: 'ana@old.co',
    provider: 'kyverum',
    score: null,
    captureUrl: null,
    expired: false,
    createdAt: '2026-12-01T10:00:00Z',
    validatedAt: null,
    validUntil: null,
    daysRemaining: null,
    linkExpiresAt: null,
    ...over,
  };
}

function validacion(over: Partial<BiometricValidation> = {}): BiometricValidation {
  return {
    id: 'v-1',
    partyRole: null,
    name: 'Ana Persona',
    documentType: 'CC',
    documentNumber: '123',
    email: 'ana@old.co',
    status: 'en_proceso',
    intentos: 0,
    maxIntentos: 3,
    score: null,
    expiresAt: '2099-01-01T00:00:00Z',
    validatedAt: null,
    expired: false,
    provider: 'kyverum',
    captureUrl: null,
    createdAt: '2026-12-01T10:00:00Z',
    procedureInstanceId: null,
    ...over,
  };
}

function preparar(p: Record<string, unknown>, validaciones: BiometricValidation[]) {
  mocks.listTenantBiometricPersons.mockResolvedValue({
    persons: [persona(p)],
    stats: { total: 1, aprobadas: 0, enProceso: 1, rechazadas: 0, expiradas: 0 },
    page: 1,
    pageSize: 10,
    total: 1,
  });
  mocks.listPersonBiometricValidations.mockResolvedValue({
    name: 'Ana Persona',
    allTerminal: true,
    validations: validaciones,
    total: validaciones.length,
    page: 1,
    pageSize: 50,
  });
}

async function accion(nombre: string) {
  const user = userEvent.setup();
  render(
    <ToastProvider>
      <Validaciones />
    </ToastProvider>,
  );
  await user.click(await screen.findByRole('button', { name: 'Acciones de validación de Ana Persona' }));
  await user.click(await screen.findByRole('menuitem', { name: nombre }));
  return user;
}

const EN_DOS_TRAMITES = validacion({
  procedureInstanceId: 'inst-1',
  referenceNumber: 'FT-0001',
  linkedProcedures: [{ instanceId: 'inst-2', referenceNumber: 'FT-0002', status: 'borrador' }],
});

beforeEach(() => {
  vi.clearAllMocks();
  mocks.listStuckIdentityValidations.mockResolvedValue({ stuck: [], total: 0, maxDeliveryAttempts: 5 });
  mocks.getBiometricAuditByValidation.mockResolvedValue({ events: [] });
});

describe('Validaciones — editar (Bug #15314)', () => {
  it('validación de trámite: «Editar» informa todos los trámites con enlace y no abre formulario', async () => {
    preparar({ instanceId: 'inst-1', referenceNumber: 'FT-0001' }, [EN_DOS_TRAMITES]);
    await accion('Editar');

    const dialog = await screen.findByRole('dialog', { name: 'Los datos se corrigen desde el trámite' });
    expect(within(dialog).getByRole('link', { name: /FT-0001/ })).toHaveAttribute('href', expect.stringContaining('inst-1'));
    expect(await within(dialog).findByRole('link', { name: /FT-0002/ })).toBeInTheDocument();
    expect(dialog).toHaveTextContent('hay que devolverlo a subsanación');
    expect(screen.queryByRole('dialog', { name: 'Editar prevalidación' })).not.toBeInTheDocument();
  });

  it('si no se pueden consultar los demás trámites, deja el de la fila y permite reintentar', async () => {
    preparar({ instanceId: 'inst-1', referenceNumber: 'FT-0001' }, [EN_DOS_TRAMITES]);
    mocks.listPersonBiometricValidations.mockRejectedValueOnce(new Error('caído'));
    const user = await accion('Editar');

    const dialog = await screen.findByRole('dialog', { name: 'Los datos se corrigen desde el trámite' });
    expect(within(dialog).getByRole('link', { name: /FT-0001/ })).toBeInTheDocument();
    await user.click(await within(dialog).findByRole('button', { name: 'Reintentar' }));
    expect(await within(dialog).findByRole('link', { name: /FT-0002/ })).toBeInTheDocument();
  });

  it('manual sin trámite: edita con documento bloqueado y avisa el enlace nuevo; sin rondas en el resultado', async () => {
    const manual = validacion({ provider: 'manual', status: 'manual_activo' });
    preparar({ provider: 'manual', status: 'manual_activo' }, [manual]);
    mocks.editPrevalidacion.mockResolvedValue({
      validation: { ...manual, email: 'ana@new.co' },
      captureUrl: null,
      resent: true,
    });
    const user = await accion('Editar');

    const form = await screen.findByRole('dialog', { name: 'Editar prevalidación' });
    expect(within(form).getByLabelText('Número de documento')).toBeDisabled();
    await user.type(within(form).getByLabelText('Nuevo correo electrónico'), 'ana@new.co');
    expect(within(form).getByText(/enlace nuevo de captura al correo nuevo/)).toBeInTheDocument();
    await user.click(within(form).getByRole('button', { name: 'Guardar y reenviar' }));

    await waitFor(() => expect(mocks.editPrevalidacion).toHaveBeenCalledWith('v-1', { email: 'ana@new.co' }));
    const resultado = await screen.findByRole('dialog', { name: 'Validación reenviada' });
    expect(within(resultado).queryByText(/Rondas:/)).not.toBeInTheDocument();
  });

  it('manual sin trámite: si el correo no salió, lo avisa y dice que el enlace anterior no vale', async () => {
    const manual = validacion({ provider: 'manual', status: 'manual_activo' });
    preparar({ provider: 'manual', status: 'manual_activo' }, [manual]);
    mocks.editPrevalidacion.mockResolvedValue({
      validation: { ...manual, email: 'ana@new.co' },
      captureUrl: null,
      resent: true,
      enlaceManualEnviado: false,
    });
    const user = await accion('Editar');
    const form = await screen.findByRole('dialog', { name: 'Editar prevalidación' });
    await user.type(within(form).getByLabelText('Nuevo correo electrónico'), 'ana@new.co');
    await user.click(within(form).getByRole('button', { name: 'Guardar y reenviar' }));

    const resultado = await screen.findByRole('dialog', { name: 'El enlace nuevo no se envió' });
    expect(within(resultado).getByRole('alert')).toHaveTextContent('El enlace anterior ya no es válido');
  });

  it('manual rechazada que espera captura: se corrigen nombre y correo y avisa el enlace nuevo', async () => {
    preparar({ provider: 'manual', status: 'rechazado' }, [validacion({ provider: 'manual', status: 'rechazado' })]);
    await accion('Editar');
    const form = await screen.findByRole('dialog', { name: 'Editar prevalidación' });
    const user = userEvent.setup();
    await user.type(within(form).getByLabelText('Nuevo correo electrónico'), 'ana@new.co');
    expect(within(form).getByText(/enlace nuevo de captura al correo nuevo/)).toBeInTheDocument();
    expect(within(form).getByLabelText('Nombre')).toBeEnabled();
    expect(within(form).queryByLabelText(/Teléfono/)).not.toBeInTheDocument();
  });

  it('manual pendiente de revisión: no ofrece editar', async () => {
    preparar({ provider: 'manual', status: 'pendiente_revision_manual' }, []);
    const user = userEvent.setup();
    render(
      <ToastProvider>
        <Validaciones />
      </ToastProvider>,
    );
    await user.click(await screen.findByRole('button', { name: 'Acciones de validación de Ana Persona' }));
    expect(await screen.findByRole('menuitem', { name: 'Ver proceso' })).toBeInTheDocument();
    expect(screen.queryByRole('menuitem', { name: 'Editar' })).not.toBeInTheDocument();
  });

  it('detalle sin trámite: «Editar datos» abre el formulario y Escape no cierra el detalle', async () => {
    preparar({}, [validacion()]);
    const user = await accion('Ver proceso');

    await user.click(await screen.findByRole('button', { name: 'Editar datos' }));
    expect(await screen.findByRole('dialog', { name: 'Editar prevalidación' })).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(screen.getByRole('button', { name: 'Editar datos' })).toBeInTheDocument();
  });

  it('detalle de trámite: informa los trámites con enlace y no ofrece formulario', async () => {
    preparar({ instanceId: 'inst-1', referenceNumber: 'FT-0001' }, [EN_DOS_TRAMITES]);
    const user = await accion('Ver proceso');

    const titulo = await screen.findByText('Los datos se corrigen desde el trámite');
    const aviso = titulo.closest('[role]') as HTMLElement;
    // Bug #15279 — los trámites van en un desplegable aparte, cerrado al abrir el detalle.
    await user.click(await screen.findByRole('button', { name: /Trámites asociados/ }));
    expect(screen.getByRole('link', { name: /FT-0001/ })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /FT-0002/ })).toBeInTheDocument();
    expect(aviso).toHaveTextContent('hay que devolverlo a subsanación');
    expect(screen.queryByRole('button', { name: 'Editar datos' })).not.toBeInTheDocument();
  });
});

/**
 * Bug #15279 — el mismo «Reenviar validación» para prevalidación vencida y para el mandatario. La prevalidación
 * vencida crea la nueva con los mismos datos; el mandatario usa el reenvío por id y solo lo ve un administrador.
 */
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  superAdmin: false,
  listTenantBiometricPersons: vi.fn(),
  createPrevalidacion: vi.fn(),
  resendPrevalidacion: vi.fn(),
}));

vi.mock('@/hooks/useNetworkScope', () => ({
  useNetworkScope: () => ({
    isGroupParent: false,
    scope: { mode: 'own' },
    networkActive: false,
    setScope: vi.fn(),
    children: [],
    childrenStatus: 'ready',
    ready: true,
    saving: false,
  }),
}));
vi.mock('@/lib/api/superadmin-client', () => ({ superadminClient: { listCompanies: vi.fn().mockResolvedValue([]) } }));
vi.mock('@/lib/api/client', () => ({ getToken: () => 'token' }));
vi.mock('@/lib/auth/jwt', () => ({
  decodeJwtPayload: () => ({ tenant_id: 't-1' }),
  isSuperAdmin: () => false,
  isAdminCompany: () => mocks.superAdmin,
  hasPermission: () => false,
}));
vi.mock('@/lib/api/ui-preferences', () => ({
  uiPreferencesClient: {
    get: vi.fn().mockResolvedValue({ scope: 'identidad.columns', value: {} }),
    put: vi.fn().mockResolvedValue({ scope: 'identidad.columns', value: {} }),
  },
}));
vi.mock('@/lib/api/tramites-client', () => ({
  ALL_TENANTS: '*',
  tramitesClient: {
    listTenantBiometricPersons: mocks.listTenantBiometricPersons,
    listStuckIdentityValidations: vi.fn().mockResolvedValue({ stuck: [], total: 0, maxDeliveryAttempts: 5 }),
    createPrevalidacion: mocks.createPrevalidacion,
    resendPrevalidacion: mocks.resendPrevalidacion,
  },
  setActiveTramitesTenant: vi.fn(),
  TramitesApiError: class TramitesApiError extends Error {},
  getIdentitySendConflict: () => null,
}));

import { ToastProvider } from '@/components/admin/Toast';
import { Validaciones } from '@/components/atom/modules/Validaciones';

function lista(extra: Record<string, unknown>) {
  return {
    persons: [
      {
        documentType: 'CC',
        documentNumber: '1000000001',
        name: 'Persona de prueba',
        status: 'aprobado',
        validationCount: 1,
        worstAlertKind: null,
        latestValidationId: 'val-1',
        instanceId: null,
        referenceNumber: null,
        modalidad: null,
        partyRole: null,
        email: 'prueba@example.com',
        provider: 'kyverum',
        score: null,
        captureUrl: null,
        expired: false,
        createdAt: '2026-09-10T10:00:00Z',
        validatedAt: '2026-09-10T10:00:00Z',
        validUntil: '2026-10-10T10:00:00Z',
        daysRemaining: 0,
        linkExpiresAt: null,
        ...extra,
      },
    ],
    stats: { total: 1, aprobadas: 1, enProceso: 0, rechazadas: 0, expiradas: 0 },
    page: 1,
    pageSize: 10,
    total: 1,
  };
}

async function abrirAcciones(user: ReturnType<typeof userEvent.setup>) {
  render(
    <ToastProvider>
      <Validaciones />
    </ToastProvider>,
  );
  await user.click(await screen.findByRole('button', { name: 'Acciones de validación de Persona de prueba' }));
}

const reenviar = () => screen.queryByRole('menuitem', { name: 'Reenviar validación' });
const mandatario = { esMandatario: true, partyRole: 'mandatario', status: 'expirado', expired: true, daysRemaining: null };

beforeEach(() => {
  vi.clearAllMocks();
  mocks.superAdmin = false;
});

describe('Bug #15279 — prevalidación vencida', () => {
  it('ofrece «Reenviar validación» y crea la nueva con los mismos datos, sin formulario', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(lista({}));
    mocks.createPrevalidacion.mockResolvedValue({ validationId: 'val-2', captureUrl: null, status: 'enviado' });
    await abrirAcciones(user);

    expect(screen.queryByRole('menuitem', { name: 'Nueva prevalidación' })).not.toBeInTheDocument();
    await user.click(reenviar()!);
    await user.click(screen.getByRole('button', { name: 'Confirmar reenvío' }));

    await waitFor(() => expect(mocks.createPrevalidacion).toHaveBeenCalledTimes(1));
    expect(mocks.createPrevalidacion.mock.calls[0]![0]).toEqual({
      documentType: 'CC',
      documentNumber: '1000000001',
      name: 'Persona de prueba',
      email: 'prueba@example.com',
    });
    expect(mocks.resendPrevalidacion).not.toHaveBeenCalled();
  });

  it('vigente sigue ofreciendo «Nueva prevalidación» y no reenvía', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(lista({ daysRemaining: 12 }));
    await abrirAcciones(userEvent.setup());

    expect(screen.getByRole('menuitem', { name: 'Nueva prevalidación' })).toBeInTheDocument();
    expect(reenviar()).not.toBeInTheDocument();
  });
});

describe('Bug #15279 — mandatario', () => {
  it('con enlace expirado un administrador lo reenvía por el id de la validación', async () => {
    const user = userEvent.setup();
    mocks.superAdmin = true;
    mocks.listTenantBiometricPersons.mockResolvedValue(lista(mandatario));
    mocks.resendPrevalidacion.mockResolvedValue({ validation: { email: 'prueba@example.com' }, queued: false });
    await abrirAcciones(user);

    expect(screen.queryByRole('menuitem', { name: 'Editar' })).not.toBeInTheDocument();
    await user.click(reenviar()!);
    await user.click(screen.getByRole('button', { name: 'Confirmar reenvío' }));

    await waitFor(() => expect(mocks.resendPrevalidacion).toHaveBeenCalledWith('val-1', undefined));
  });

  it('otro rol solo puede ver el proceso', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(lista(mandatario));
    await abrirAcciones(userEvent.setup());

    expect(reenviar()).not.toBeInTheDocument();
  });

  it('aprobado y vencido no se reenvía: lo gobierna su rango', async () => {
    mocks.superAdmin = true;
    mocks.listTenantBiometricPersons.mockResolvedValue(lista({ esMandatario: true, partyRole: 'mandatario' }));
    await abrirAcciones(userEvent.setup());

    expect(reenviar()).not.toBeInTheDocument();
  });
});

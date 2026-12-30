/**
 * Bug #15279 — módulo Validaciones: una persona con `puedeRevalidar` ofrece «Reenviar validación» y abre el
 * reenvío del trámite; sin la marca, o sin el permiso, no aparece.
 */
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  permiso: true,
  listTenantBiometricPersons: vi.fn(),
  listStuckIdentityValidations: vi.fn(),
  adminListValidacionesReenviables: vi.fn(),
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
vi.mock('@/lib/api/superadmin-client', () => ({ superadminClient: { listCompanies: vi.fn() } }));
vi.mock('@/lib/api/client', () => ({ getToken: () => 'token' }));
vi.mock('@/lib/auth/jwt', () => ({
  isAdminCompany: () => false,
  decodeJwtPayload: () => ({ tenant_id: 't-1' }),
  isSuperAdmin: () => false,
  hasPermission: () => mocks.permiso,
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
    listStuckIdentityValidations: mocks.listStuckIdentityValidations,
    adminListValidacionesReenviables: mocks.adminListValidacionesReenviables,
  },
  setActiveTramitesTenant: vi.fn(),
  TramitesApiError: class TramitesApiError extends Error {},
  getIdentitySendConflict: () => null,
}));

import { ToastProvider } from '@/components/admin/Toast';
import { Validaciones } from '@/components/atom/modules/Validaciones';

function lista(puedeRevalidar: boolean) {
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
        instanceId: 'inst-1',
        referenceNumber: 'TR-0001',
        modalidad: 'MATRICULAS',
        partyRole: 'comprador',
        email: 'prueba@example.com',
        provider: 'kyverum',
        score: null,
        captureUrl: null,
        // Una aprobada vencida también puede llegar con `expired`: no debe caer en el reintento por parte.
        expired: true,
        createdAt: '2026-09-10T10:00:00Z',
        validatedAt: '2026-09-10T10:00:00Z',
        validUntil: '2026-10-10T10:00:00Z',
        daysRemaining: 0,
        linkExpiresAt: null,
        puedeRevalidar,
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

beforeEach(() => {
  vi.clearAllMocks();
  mocks.permiso = true;
  mocks.listStuckIdentityValidations.mockResolvedValue({ stuck: [], total: 0, maxDeliveryAttempts: 5 });
  mocks.adminListValidacionesReenviables.mockResolvedValue({ personas: [] });
});

describe('Bug #15279 — Validaciones', () => {
  it('ofrece «Reenviar validación» y abre el reenvío del trámite', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(lista(true));
    await abrirAcciones(user);

    await user.click(screen.getByRole('menuitem', { name: 'Reenviar validación' }));
    expect(await screen.findByRole('dialog', { name: 'Reenviar validación de identidad' })).toBeInTheDocument();
    await waitFor(() => expect(mocks.adminListValidacionesReenviables).toHaveBeenCalled());
    expect(mocks.adminListValidacionesReenviables.mock.calls[0]![0]).toBe('inst-1');
  });

  it('sin el permiso de reenviar no aparece', async () => {
    mocks.permiso = false;
    mocks.listTenantBiometricPersons.mockResolvedValue(lista(true));
    await abrirAcciones(userEvent.setup());

    expect(screen.queryByRole('menuitem', { name: 'Reenviar validación' })).not.toBeInTheDocument();
  });

  it('sin `puedeRevalidar` no aparece', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(lista(false));
    await abrirAcciones(userEvent.setup());

    expect(screen.queryByRole('menuitem', { name: 'Reenviar validación' })).not.toBeInTheDocument();
  });
});

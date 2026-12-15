import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { TOKEN_STORAGE_KEY } from '@/lib/auth/jwt';

const mocks = vi.hoisted(() => ({
  listInstances: vi.fn().mockResolvedValue([]),
  searchInstances: vi.fn().mockResolvedValue({ items: [], total: 0 }),
  searchEstadoCounts: vi.fn().mockResolvedValue({}),
  listFilterFields: vi.fn().mockResolvedValue([]),
  listInstanceEstadoCounts: vi.fn().mockResolvedValue({}),
  getConsultationConfig: vi.fn().mockResolvedValue({
    vehiclePlate: 'kyverum_runt',
    onlyOwnVehicles: false,
    blockProcedureFamily: { matriculas: false, traspaso: false, otros: false },
  }),
  getInstance: vi.fn(),
  getStatusHistory: vi.fn().mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 50 }),
}));
vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
  apiUrl: (path: string) => new URL(path, 'http://localhost:3000').toString(),
  tenantHeader: () => ({}),
}));
vi.mock('@/lib/api/ui-preferences', () => ({
  uiPreferencesClient: {
    get: vi.fn().mockResolvedValue({ scope: 'tramites.columns', value: {} }),
    put: vi.fn().mockResolvedValue({ scope: 'tramites.columns', value: { visible: [] } }),
  },
}));
vi.mock('next/navigation', () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));

import { TramitesTable } from '@/components/operacion/TramitesTable';
import { ToastProvider } from '@/components/admin/Toast';

function token(permissions: string[], extra: object = {}) {
  const b = (o: unknown) => Buffer.from(JSON.stringify(o)).toString('base64url');
  return `${b({ alg: 'none' })}.${b({ sub: 'u', role: 'Gestor', permissions, ...extra })}.`;
}

async function abrirAcciones() {
  await userEvent.click(await screen.findByRole('button', { name: 'Acciones masivas de trámites' }));
}

describe('TramitesTable — acción «Cambio masivo a entregado» (HU #14910)', () => {
  beforeEach(() => sessionStorage.clear());
  afterEach(() => window.localStorage.clear());

  it('se ofrece con el permiso tramites.enviar-al-ot.masivo', async () => {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, token(['tramites.enviar-al-ot.masivo']));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await abrirAcciones();
    expect(await screen.findByTestId('tramites-cambio-masivo-entregado')).toBeInTheDocument();
  });

  it('SuperAdmin sin el slug también la ve (bypass del backend)', async () => {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, token([], { role: 'SuperAdmin' }));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await abrirAcciones();
    expect(await screen.findByTestId('tramites-cambio-masivo-entregado')).toBeInTheDocument();
  });

  it('no se ofrece sin el permiso', async () => {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, token(['tramites.create']));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByTestId('tramites-export-xlsx');
    // Sin permiso de ninguna acción masiva, «Acciones» ni existe.
    expect(screen.queryByRole('button', { name: 'Acciones masivas de trámites' })).toBeNull();
    expect(screen.queryByTestId('tramites-cambio-masivo-entregado')).toBeNull();
  });
});

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

import type { InstanceSummary } from '@/lib/api/types/procedure-runtime';
import { TOKEN_STORAGE_KEY } from '@/lib/auth/jwt';
import { LoteDescargaTrackerProvider } from '@/components/shared/LoteDescargaTracker';

// Épica #14676 · HU 5.1 — «Cargar documentos» en la barra de selección del listado (cambio aditivo).
//
const TENANT_INTERNO = '22222222-2222-2222-2222-222222222222';

const mocks = vi.hoisted(() => ({
  listInstances: vi.fn(),
  searchInstances: vi.fn(),
  searchEstadoCounts: vi.fn(),
  listFilterFields: vi.fn(),
  listInstanceEstadoCounts: vi.fn().mockResolvedValue({}),
  getConsultationConfig: vi.fn(),
  getInstance: vi.fn(),
  getStatusHistory: vi.fn().mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 50 }),
}));
vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
  apiUrl: (path: string) => new URL(path, 'http://localhost:3000').toString(),
  tenantHeader: () => ({ 'X-Tenant-Id': '22222222-2222-2222-2222-222222222222' }),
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

function makeToken(payload: Record<string, unknown>): string {
  const header = Buffer.from(JSON.stringify({ alg: 'none', typ: 'JWT' })).toString('base64url');
  const body = Buffer.from(JSON.stringify(payload)).toString('base64url');
  return `${header}.${body}.`;
}
/** Trámites sintéticos (sin PII) de la compañía B. */
function makeInstances(n: number): InstanceSummary[] {
  return Array.from({ length: n }, (_, i) => {
    const num = String(i + 1).padStart(4, '0');
    return {
      id: `inst-${num}`,
      referenceNumber: `TR-${num}`,
      modalidad: 'TRASPASO',
      estado: i === 2 ? 'preparado' : 'borrador',
      placa: `P${num}`,
      vin: `VIN-${num}`,
      vehiculoMarca: 'Marca',
      vehiculoLinea: 'Linea',
      compradorNombre: `Comprador ${num}`,
      compradorDocumento: `100${num}`,
      vendedorNombre: `Vendedor ${num}`,
      vendedorDocumento: `200${num}`,
      organismoTransito: null,
      pasoActual: 6,
      totalPasos: 6,
      createdAt: '2026-06-18T00:00:00Z',
      draftFinalizedAt: null,
      identityValidationStatus: null,
      signaturePending: false,
      canSubmit: false,
      prioritario: false,
      tenantId: '55555555-5555-5555-5555-55555555555b',
      companiaNombre: 'Compañía B',
      subsanacionActiva: false,
      subsanacionCount: 0,
      ultimoRechazoMotivo: null,
      updatedAt: null,
      gestorNombre: null,
      fuente: 'dashboard',
      firmaVendedorEstado: 'pendiente',
      firmaCompradorEstado: 'pendiente',
      consolidadoAttachmentId: null,
    } satisfies InstanceSummary;
  });
}



const SA = { sub: 'sa', role: 'SuperAdmin', tenant_id: TENANT_INTERNO };
const ADJUNTA = { sub: 'g', role: 'Gestor', tenant_id: TENANT_INTERNO, permissions: ['tramites.create'] };
const DESCARGA = { sub: 'd', role: 'Gestor', tenant_id: TENANT_INTERNO, permissions: ['consolidado-masivo.download'] };
const SOLO_LEE = { sub: 'r', role: 'Gestor', tenant_id: TENANT_INTERNO, permissions: ['tramites.read'] };

describe('TramitesTable — «Cargar documentos» (épica #14676, HU 5.1)', { timeout: 30_000 }, () => {
  beforeEach(() => {
    vi.clearAllMocks();
    sessionStorage.clear();
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));
    const todos = makeInstances(120);
    mocks.searchInstances.mockImplementation(async (params?: { skip?: number; take?: number }) => {
      const skip = params?.skip ?? 0;
      const take = params?.take ?? 10;
      return { items: todos.slice(skip, skip + take), total: todos.length };
    });
    mocks.listInstances.mockResolvedValue(todos);
    mocks.searchEstadoCounts.mockResolvedValue({});
    mocks.listFilterFields.mockResolvedValue([]);
    mocks.getConsultationConfig.mockResolvedValue({
      vehiclePlate: 'kyverum_runt',
      onlyOwnVehicles: false,
      blockProcedureFamily: { matriculas: false, traspaso: false, otros: false },
    });
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    window.localStorage.clear();
  });

  const token = (payload: Record<string, unknown>) =>
    window.localStorage.setItem(TOKEN_STORAGE_KEY, makeToken(payload));
  const montar = () =>
    render(
      <ToastProvider>
        <LoteDescargaTrackerProvider habilitado>
          <TramitesTable />
        </LoteDescargaTrackerProvider>
      </ToastProvider>,
    );

  it('con el permiso de adjuntar (sin descarga masiva): casillas y botón; con 2 borradores abre la ventana', async () => {
    const user = userEvent.setup();
    token(ADJUNTA);
    montar();
    await screen.findByText('P0001');
    expect(screen.queryByRole('checkbox', { name: /Seleccionar todos/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Descargar ZIP/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('checkbox', { name: /TR-0001/ }));
    await user.click(screen.getByRole('checkbox', { name: /TR-0002/ }));
    await user.click(screen.getByRole('button', { name: 'Cargar documentos' }));
    expect(screen.getByRole('dialog', { name: 'Cargar documentos · 2 trámites' })).toBeInTheDocument();
  });

  it('un trámite preparado marcado no cuenta: aviso de recorte en la ventana', async () => {
    const user = userEvent.setup();
    token(ADJUNTA);
    montar();
    await screen.findByText('P0001');
    await user.click(screen.getByRole('checkbox', { name: /TR-0001/ }));
    await user.click(screen.getByRole('checkbox', { name: /TR-0003/ }));
    await user.click(screen.getByRole('button', { name: 'Cargar documentos (1)' }));
    expect(screen.getByRole('dialog', { name: 'Cargar documentos · 1 trámite' })).toBeInTheDocument();
    expect(screen.getByText(/1 trámite no admite carga/)).toBeInTheDocument();
  });

  it('solo preparados marcados: botón deshabilitado', async () => {
    const user = userEvent.setup();
    token(ADJUNTA);
    montar();
    await screen.findByText('P0001');
    await user.click(screen.getByRole('checkbox', { name: /TR-0003/ }));
    expect(screen.getByRole('button', { name: /Cargar documentos/ })).toBeDisabled();
  });

  it('sin el permiso de adjuntar: ni casillas ni botón', async () => {
    token(SOLO_LEE);
    montar();
    await screen.findByText('P0001');
    expect(screen.queryByRole('checkbox', { name: /TR-0001/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Cargar documentos/ })).not.toBeInTheDocument();
  });

  it('regresión: con descarga masiva (sin adjuntar) todo sigue igual y no aparece «Cargar documentos»', async () => {
    const user = userEvent.setup();
    token(DESCARGA);
    montar();
    await screen.findByText('P0001');
    await user.click(screen.getByRole('checkbox', { name: /TR-0001/ }));
    expect(screen.getByRole('button', { name: /Descargar ZIP/ })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Cargar documentos/ })).not.toBeInTheDocument();
  });

  it('con ambos permisos: «Descargar ZIP» y «Cargar documentos» conviven; «todos del filtro» explica el límite', async () => {
    const user = userEvent.setup();
    token(SA);
    montar();
    await screen.findByText('P0001');
    await user.click(screen.getByRole('checkbox', { name: /TR-0001/ }));
    expect(screen.getByRole('button', { name: /Descargar ZIP/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Cargar documentos' })).toBeInTheDocument();
    await user.click(screen.getByRole('checkbox', { name: /Seleccionar todos \(del filtro\)/ }));
    expect(screen.queryByRole('button', { name: /Cargar documentos/ })).not.toBeInTheDocument();
    expect(screen.getByText(/«Cargar documentos» aplica a trámites marcados uno a uno/)).toBeInTheDocument();
  });
});

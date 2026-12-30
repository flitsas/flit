import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

import type {
  TenantBiometricPerson,
  TenantBiometricPersonsResponse,
  TenantBiometricValidation,
} from '@/lib/api/types/procedure-runtime';

// ── Mock del cliente HTTP (sin red real) ───────────────────────────
const mocks = vi.hoisted(() => ({
  listTenantBiometricPersons: vi.fn(),
  listPersonBiometricValidations: vi.fn(),
  listStuckIdentityValidations: vi.fn(),
  requeueStuckIdentityValidation: vi.fn(),
  requeueAllStuckIdentityValidations: vi.fn(),
  getBiometricAuditByValidation: vi.fn(),
  createPrevalidacion: vi.fn(),
  editPrevalidacion: vi.fn(),
  resendPrevalidacion: vi.fn(),
  iniciarBiometric: vi.fn(),
  simulateBiometric: vi.fn(),
  setActiveTramitesTenant: vi.fn(),
  listCompanies: vi.fn(),
  isSuperAdmin: vi.fn(),
  hasPermission: vi.fn(),
  // HU #12164 — reenvío administrativo de validación de identidad (mismo mecanismo del Dashboard).
  listBiometricExpediente: vi.fn(),
  adminReenviarValidacionIdentidad: vi.fn(),
  vencerIdentidad: vi.fn(),
  adminReenviarValidacionesLote: vi.fn(),
  adminListValidacionesReenviables: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  // HU #12706 — «todas las compañías» del SuperAdmin.
  ALL_TENANTS: '*',
  tramitesClient: {
    listTenantBiometricPersons: mocks.listTenantBiometricPersons,
    listPersonBiometricValidations: mocks.listPersonBiometricValidations,
    listStuckIdentityValidations: mocks.listStuckIdentityValidations,
    requeueStuckIdentityValidation: mocks.requeueStuckIdentityValidation,
    requeueAllStuckIdentityValidations: mocks.requeueAllStuckIdentityValidations,
    getBiometricAuditByValidation: mocks.getBiometricAuditByValidation,
    createPrevalidacion: mocks.createPrevalidacion,
    editPrevalidacion: mocks.editPrevalidacion,
    resendPrevalidacion: mocks.resendPrevalidacion,
    iniciarBiometric: mocks.iniciarBiometric,
    simulateBiometric: mocks.simulateBiometric,
    listBiometricExpediente: mocks.listBiometricExpediente,
    adminReenviarValidacionIdentidad: mocks.adminReenviarValidacionIdentidad,
    vencerIdentidad: mocks.vencerIdentidad,
    adminReenviarValidacionesLote: mocks.adminReenviarValidacionesLote,
    adminListValidacionesReenviables: mocks.adminListValidacionesReenviables,
  },
  setActiveTramitesTenant: mocks.setActiveTramitesTenant,
  TramitesApiError: class TramitesApiError extends Error {
    constructor(
      public readonly status: number,
      message: string,
      public readonly problem: Record<string, unknown> | null = null,
    ) {
      super(message);
      this.name = 'TramitesApiError';
    }
  },
  getIdentitySendConflict: (err: unknown) => {
    if (!err || typeof err !== 'object') return null;
    const { status, problem } = err as { status?: unknown; problem?: unknown };
    if (status !== 409 || !problem || typeof problem !== 'object') return null;
    const p = problem as Record<string, unknown>;
    if (typeof p.motivo !== 'string' || !p.motivo) return null;
    return {
      motivo: p.motivo,
      status: typeof p.status === 'string' ? p.status : null,
      validatedAt: typeof p.validatedAt === 'string' ? p.validatedAt : null,
      validUntil: typeof p.validUntil === 'string' ? p.validUntil : null,
      validationId: typeof p.validationId === 'string' ? p.validationId : null,
      origen: typeof p.origen === 'string' ? p.origen : null,
    };
  },
}));

// El selector de empresa solo existe para el admin FLIT: se controla el rol desde el JWT.
// HU #12709 — estas pruebas son de un usuario que no es cabeza de red: alcance siempre «Mi compañía».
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
vi.mock('@/lib/api/superadmin-client', () => ({
  superadminClient: { listCompanies: mocks.listCompanies },
}));
// HU #14952 — las capturas del certificado tienen su propio test (CapturasIdentidadSuperAdmin.test.tsx).
vi.mock('@/components/atom/modules/CapturasIdentidadSuperAdmin', () => ({ CapturasIdentidadSuperAdmin: () => null }));
vi.mock('@/lib/api/client', () => ({ getToken: () => 'token-de-prueba' }));
vi.mock('@/lib/auth/jwt', () => ({
  isAdminCompany: () => false,
  decodeJwtPayload: () => ({}),
  isSuperAdmin: () => mocks.isSuperAdmin(),
  // HU #12164 — permiso `AdminTramiteReenviarValidacion` leído del JWT (mismo helper que
  // `AdminTramiteAcciones.tsx`). Por defecto sin permiso; cada test lo activa si lo necesita.
  hasPermission: (...args: unknown[]) => mocks.hasPermission(...args),
}));

import { TramitesApiError } from '@/lib/api/tramites-client';
import { ToastProvider } from '@/components/admin/Toast';
import { Validaciones } from '@/components/atom/modules/Validaciones';

const ROW_APROBADA: TenantBiometricValidation = {
  id: 'v-1',
  instanceId: 'inst-1',
  referenceNumber: 'TRM-2026-000001',
  modalidad: 'traspaso',
  partyRole: 'comprador',
  name: 'Ana Compradora',
  documentType: 'CC',
  documentNumber: '1020304050',
  status: 'aprobado',
  score: 95,
  provider: 'kyverum',
  expired: false,
  rejectionReason: null,
  createdAt: '2026-06-20T15:30:00Z',
  validatedAt: '2026-06-20T15:40:00Z',
  validUntil: '2026-07-20T00:00:00-05:00',
  daysRemaining: 20,
  // Aprobada: no hay enlace vigente que reenviar (el backend lo devuelve null en estados terminales).
  captureUrl: null,
  linkExpiresAt: '2026-06-21T15:30:00Z',
  email: 'ana.compradora@correo.co', // CF-05 (HU #11006)
};

const ROW_RECHAZADA: TenantBiometricValidation = {
  id: 'v-2',
  instanceId: 'inst-2',
  referenceNumber: 'TRM-2026-000002',
  modalidad: 'matricula_inicial',
  partyRole: null,
  name: 'Luis Vendedor',
  documentType: 'CC',
  documentNumber: '7788',
  status: 'rechazado',
  score: 30,
  provider: 'kyverum',
  expired: false,
  rejectionReason: 'La verificación del documento no fue exitosa.',
  createdAt: '2026-06-21T10:00:00Z',
  validatedAt: null,
  validUntil: null,
  daysRemaining: null,
  captureUrl: null,
  linkExpiresAt: null,
  email: null, // CF-05 (HU #11006) — BE aún no lo envía para esta fila (fixture de borde)
};

/** Enlace que todavía no ha vencido: el vencimiento se compara contra el reloj real, no contra fixtures. */
const LINK_FUTURO = new Date(Date.now() + 12 * 60 * 60 * 1000).toISOString();
const LINK_VENCIDO = new Date(Date.now() - 60 * 60 * 1000).toISOString();

/** CF-05 (HU #10886, AC2) — validación EN CURSO: es la única que trae enlace vigente. */
const ROW_EN_PROCESO: TenantBiometricValidation = {
  id: 'v-3',
  instanceId: 'inst-3',
  referenceNumber: 'TRM-2026-000003',
  modalidad: 'traspaso',
  partyRole: 'vendedor',
  name: 'Carlos Vendedor',
  documentType: 'CC',
  documentNumber: '5566',
  status: 'en_proceso',
  score: null,
  provider: 'kyverum',
  expired: false,
  rejectionReason: null,
  createdAt: '2026-06-22T09:00:00Z',
  validatedAt: null,
  validUntil: null,
  daysRemaining: null,
  captureUrl: 'https://capture.kyverum.co/kyv_123',
  linkExpiresAt: LINK_FUTURO,
  email: 'carlos.vendedor@correo.co', // CF-05 (HU #11006)
};

/**
 * El módulo unificado de Identidad tiene UNA sola grilla, agrupada POR PERSONA (una fila por
 * documento, sin repetir cédula) — GET /biometric-validations/by-person. Los fixtures se escriben
 * como validaciones (que es lo que pinta la fila) y se proyectan al DTO de persona con este mapper;
 * el desglose por validación vive en el detalle de la persona, no en la grilla.
 */
function toPerson(v: TenantBiometricValidation, validationCount = 1): TenantBiometricPerson {
  return {
    documentType: v.documentType,
    documentNumber: v.documentNumber,
    name: v.name,
    status: v.status,
    validationCount,
    worstAlertKind: null,
    latestValidationId: v.id,
    instanceId: v.instanceId,
    referenceNumber: v.referenceNumber,
    modalidad: v.modalidad,
    partyRole: v.partyRole,
    email: v.email ?? '',
    provider: v.provider as TenantBiometricPerson['provider'],
    score: v.score,
    captureUrl: v.captureUrl,
    expired: v.expired,
    createdAt: v.createdAt,
    validatedAt: v.validatedAt,
    validUntil: v.validUntil,
    daysRemaining: v.daysRemaining,
    linkExpiresAt: v.linkExpiresAt,
    // HU #11505 — opcionales; solo se propagan si el fixture de validación los trae.
    intentos: v.intentos,
    maxIntentos: v.maxIntentos,
    rondas: v.rondas,
    rondasMaximas: v.rondasMaximas,
  };
}

/** Respuesta agrupada a partir de fixtures de validación. */
function personsResponse(
  rows: TenantBiometricValidation[],
  overrides: Partial<TenantBiometricPersonsResponse> = {},
): TenantBiometricPersonsResponse {
  return {
    persons: rows.map((r) => toPerson(r)),
    stats: { total: 8, aprobadas: 3, enProceso: 3, rechazadas: 1, expiradas: 1 },
    page: 1,
    pageSize: 20,
    total: rows.length,
    ...overrides,
  };
}

const FULL: TenantBiometricPersonsResponse = personsResponse([ROW_APROBADA, ROW_RECHAZADA]);

const EMPTY: TenantBiometricPersonsResponse = personsResponse([], {
  stats: { total: 0, aprobadas: 0, enProceso: 0, rechazadas: 0, expiradas: 0 },
});

const NO_STUCK = { stuck: [], total: 0, maxDeliveryAttempts: 5 };

/** Historial vacío por persona: evita que el drawer de detalle falle cuando no se está probando. */
const EMPTY_PERSON_HISTORY = {
  documentType: 'CC',
  documentNumber: '0',
  name: null,
  validations: [],
  page: 1,
  pageSize: 50,
  total: 0,
  allTerminal: true,
};

function renderValidaciones() {
  // `useToast` (HU #12164) exige un `<ToastProvider>` ancestro — igual que en la app real
  // (`frontend/app/page.tsx` envuelve todo el shell).
  return render(
    <ToastProvider>
      <Validaciones />
    </ToastProvider>,
  );
}

/**
 * HU #12707 — la barra de Trámites no tiene panel que desplegar: los controles están siempre a la vista.
 * Se conserva el ayudante para no reescribir cada prueba; ya no hace nada salvo dar el `user`.
 */
async function abrirFiltros(user = userEvent.setup()) {
  return user;
}

/** HU #12707 — «+ Filtro» › campo › valor › «Agregar filtro» › «Aplicar». */
async function aplicarFiltro(
  user: ReturnType<typeof userEvent.setup>,
  campo: string,
  llenar: () => Promise<void>,
) {
  await user.click(screen.getByRole('button', { name: /^(\+ filtro|filtros \(\d+\))$/i }));
  await user.click(screen.getByRole('button', { name: campo }));
  await llenar();
  await user.click(screen.getByRole('button', { name: 'Agregar filtro' }));
  await user.click(screen.getByRole('button', { name: 'Aplicar' }));
}

async function aplicarOpcion(user: ReturnType<typeof userEvent.setup>, campo: string, opcion: string) {
  await aplicarFiltro(user, campo, () => user.click(screen.getByRole('radio', { name: opcion })));
}

async function abrirIncidencias(user = userEvent.setup()) {
  await user.click(screen.getByRole('button', { name: /ver alertas de validación/i }));
  return screen.getByRole('dialog', { name: /gestión de incidencias/i });
}

/** HU #12707 — el buscador aplica solo, tras el retardo: ya no hay botón «Buscar». */
async function buscar(user = userEvent.setup()) {
  return user;
}

beforeEach(() => {
  vi.clearAllMocks();
  // Por defecto no hay eventos atascados (el banner no aparece); cada test puede sobreescribirlo.
  mocks.listStuckIdentityValidations.mockResolvedValue(NO_STUCK);
  mocks.listTenantBiometricPersons.mockResolvedValue(EMPTY);
  mocks.listPersonBiometricValidations.mockResolvedValue(EMPTY_PERSON_HISTORY);
  mocks.requeueStuckIdentityValidation.mockResolvedValue({ requeued: true });
  mocks.requeueAllStuckIdentityValidations.mockResolvedValue({ requeued: 2 });
  // Por defecto, usuario de compañía: sin selector de empresa.
  mocks.isSuperAdmin.mockReturnValue(false);
  mocks.listCompanies.mockResolvedValue({ data: [] });
  // HU #12164 — sin el permiso `AdminTramiteReenviarValidacion` por defecto; cada test lo activa.
  mocks.hasPermission.mockReturnValue(false);
});

describe('Validaciones — AC8 estados de UI', () => {
  it('Cargando: muestra el placeholder accesible antes de la primera respuesta', async () => {
    // La carga inicial usa la vista por persona: es esa promesa la que debe quedar pendiente para
    // ver el placeholder de la grilla.
    let resolveFn: (v: TenantBiometricPersonsResponse) => void = () => {};
    const pending = new Promise<TenantBiometricPersonsResponse>((r) => {
      resolveFn = r;
    });
    mocks.listTenantBiometricPersons.mockReturnValue(pending);

    renderValidaciones(); // sin conmutar de vista: se mide el primer render

    // role="status" con el texto sr-only de carga (la grilla; el panel de atascadas tiene el suyo).
    const status = screen.getByText(/cargando validaciones de identidad/i).closest('[role="status"]');
    expect(status).toBeTruthy();

    await act(async () => {
      resolveFn(EMPTY);
      await pending;
    });
  });

  it('Vacío: muestra mensaje explícito cuando no hay validaciones', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(EMPTY);

    renderValidaciones();

    expect(await screen.findByText(/aún no hay validaciones de identidad/i)).toBeInTheDocument();
  });

  it('Error: muestra role="alert" con reintento cuando falla la carga', async () => {
    mocks.listTenantBiometricPersons.mockRejectedValue(new Error('500 Internal Server Error'));

    renderValidaciones();

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(/no se pudieron cargar las validaciones/i);
    expect(within(alert).getByRole('button', { name: /reintentar/i })).toBeInTheDocument();
  });

  it('Lleno: pinta KPIs reales y una fila por persona', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();

    // KPIs reales (no mock).
    expect(await screen.findByText('TRM-2026-000001')).toBeInTheDocument();
    expect(screen.getByText('TRM-2026-000002')).toBeInTheDocument();

    // El contador principal cuenta PERSONAS (`total` del endpoint agrupado = 2 filas), no las 8
    // validaciones de `stats`: tiene que cuadrar con lo que se ve en la grilla.
    const totalCard = screen.getByText('Total personas').closest('div')!;
    expect(within(totalCard).getByText('2')).toBeInTheDocument();
    expect(screen.queryByText('Total validaciones')).not.toBeInTheDocument();

    // Badges de estado (dentro de la tabla; el toolbar también tiene chips con esos textos).
    const list = screen.getByRole('table', { name: /^validaciones de identidad$/i });
    expect(within(list).getByText('Aprobado')).toBeInTheDocument();
    expect(within(list).getByText('Rechazado')).toBeInTheDocument();
  });
});

describe('Validaciones — datos y accesibilidad', () => {
  beforeEach(() => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
  });

  it('cada fila es no navegable y expone aria-label descriptivo (sin enlace al trámite)', async () => {
    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de ana compradora/i);
    expect(row.closest('a')).toBeNull();
    expect(screen.queryByRole('link', { name: /validación de ana compradora/i })).toBeNull();
    expect(row.getAttribute('aria-label')).toMatch(/trámite trm-2026-000001/i);
    expect(row.getAttribute('aria-label')).not.toMatch(/abrir trámite/i);
  });

  it('CF-04 (HU #11006): muestra el documento completo en la tabla, sin enmascarar', async () => {
    renderValidaciones();

    expect(await screen.findByText('CC 1020304050')).toBeInTheDocument();
    expect(screen.queryByText(/CC ••••4050/)).not.toBeInTheDocument();
  });

  it('CF-05 (HU #11006): muestra la columna Correo con el valor del backend y "—" si aún no llega', async () => {
    renderValidaciones();

    await screen.findByText('TRM-2026-000001');
    expect(screen.getByText('ana.compradora@correo.co')).toBeInTheDocument();

    // ROW_RECHAZADA no trae email todavía (BE en curso, HU #11005) — se muestra "—" sin romper la fila.
    const rechazadaRow = screen.getByLabelText(/^validación de luis vendedor/i);
    expect(rechazadaRow.getAttribute('aria-label')).toMatch(/correo —/i);
  });

  it('AC5 (HU #11006, CF-03, regresión): Validaciones sigue listando ambos tipos, sin enviar standalone', async () => {
    renderValidaciones();

    await waitFor(() => {
      expect(mocks.listTenantBiometricPersons).toHaveBeenCalled();
    });
    const lastArg = mocks.listTenantBiometricPersons.mock.calls.at(-1)?.[0];
    expect(lastArg).not.toHaveProperty('standalone');
  });

  it('el motivo de rechazo no se pinta en la grilla agrupada: vive en el detalle de la persona', async () => {
    renderValidaciones();

    // La fila agrupada muestra el ESTADO de la validación más reciente; el motivo del rechazo es un
    // dato de esa validación concreta y se consulta abriendo el proceso de la persona.
    const row = await screen.findByLabelText(/^validación de luis vendedor/i);
    expect(within(row).getByText('Rechazado')).toBeInTheDocument();
    expect(
      screen.queryByText('La verificación del documento no fue exitosa.'),
    ).not.toBeInTheDocument();
  });

  it('muestra aprobación, expiración y días restantes de vigencia en la fila aprobada', async () => {
    renderValidaciones();

    // La fila aprobada expone la fecha de fin de vigencia y el estado "Vigente" (>7 días).
    const row = await screen.findByLabelText(/^validación de ana compradora/i);
    // Columnas desacopladas: la grilla expone cabeceras separadas Registro / Aprobación / Vigencia.
    expect(screen.getByText('Aprobación')).toBeInTheDocument();
    // "Vigencia" aparece como cabecera de columna Y como label del filtro → debe haber ≥1.
    expect(screen.getAllByText('Vigencia').length).toBeGreaterThan(0);
    // La fila aprobada muestra el estado de vigencia (en la columna Vigencia).
    expect(within(row).getByText('Vigente')).toBeInTheDocument();
    // El aria-label resume la vigencia para lectores de pantalla.
    expect(row.getAttribute('aria-label')).toMatch(/vigente hasta/i);
    expect(row.getAttribute('aria-label')).toMatch(/vigencia: Vigente, 20 días restantes/i);
  });

  it('la fila sin aprobación no muestra días de vigencia (—)', async () => {
    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de luis vendedor/i);
    expect(within(row).queryByText(/día/)).not.toBeInTheDocument();
    expect(row.getAttribute('aria-label')).not.toMatch(/vigente hasta/i);
  });

  it('la barra de filtros tiene nombre accesible (HU #12707: reemplaza al acordeón)', async () => {
    renderValidaciones();

    await screen.findByText('TRM-2026-000001');
    expect(screen.getByRole('search', { name: /filtros de validaciones/i })).toBeInTheDocument();
  });
});

/**
 * HU #11505 — Bug #11503: el gestor necesita distinguir de un vistazo un rechazo legítimo (intentos
 * agotados) de uno prematuro (congelado al primer intento fallido, con intentos aún disponibles), sin
 * abrir el detalle. El contador se lee con el mismo criterio que PersonIdentityDetailDrawer
 * (`${v.intentos} / ${v.maxIntentos}`).
 */
describe('Validaciones — HU #11505 intentos consumidos en la grilla', () => {
  it('Bug 14720: la columna Rondas no usa el contador de intentos del enlace', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(
      personsResponse([{ ...ROW_APROBADA, intentos: 2, maxIntentos: 3, rondas: 1, rondasMaximas: 3 }]),
    );

    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de ana compradora/i);
    expect(within(row).getByText('2 / 3 intentos')).toBeInTheDocument();
    expect(within(row).getByText('1 / 3')).toBeInTheDocument();
    expect(row.getAttribute('aria-label')).toMatch(/rondas 1 de 3/i);
  });

  it('AC1: muestra el contador "intentos / maxIntentos" cuando el backend los envía', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(
      personsResponse([{ ...ROW_APROBADA, intentos: 1, maxIntentos: 3 }]),
    );

    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de ana compradora/i);
    expect(within(row).getByText('1 / 3 intentos')).toBeInTheDocument();
    expect(row.getAttribute('aria-label')).toMatch(/intentos 1 de 3/i);
  });

  it('AC2: rechazo con intentos AGOTADOS se distingue por texto de uno con intentos disponibles', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(
      personsResponse([{ ...ROW_RECHAZADA, intentos: 3, maxIntentos: 3 }]),
    );

    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de luis vendedor/i);
    // Rechazo final: la etiqueta es solo «Rechazado»; el conteo 3 / 3 intentos lo explica.
    expect(within(row).getByText('Rechazado')).toBeInTheDocument();
    expect(within(row).queryByText(/intentos agotados/i)).not.toBeInTheDocument();
    expect(within(row).getByText('3 / 3 intentos')).toBeInTheDocument();
    expect(row.getAttribute('aria-label')).toMatch(/estado rechazado/i);
    expect(row.getAttribute('aria-label')).not.toMatch(/rechazo con intentos disponibles/i);
  });

  it('AC2: rechazo con intentos DISPONIBLES se muestra como Rechazado, sin texto de intentos disponibles', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(
      personsResponse([{ ...ROW_RECHAZADA, intentos: 1, maxIntentos: 3 }]),
    );

    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de luis vendedor/i);
    expect(within(row).getByText('Rechazado')).toBeInTheDocument();
    expect(within(row).queryByText(/intentos disponibles/i)).not.toBeInTheDocument();
    expect(within(row).getByText('1 / 3 intentos')).toBeInTheDocument();
    expect(row.getAttribute('aria-label')).not.toMatch(/intentos disponibles/i);
  });

  it('AC4: sin `intentos`/`maxIntentos` la celda omite el contador y conserva estado y motivo, sin NaN/undefined', async () => {
    // ROW_RECHAZADA no trae intentos/maxIntentos (backend aún no los envía) — comportamiento actual intacto.
    mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([ROW_RECHAZADA]));

    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de luis vendedor/i);
    expect(within(row).getByText('Rechazado')).toBeInTheDocument();
    expect(within(row).queryByText('Rechazado (intentos agotados)')).not.toBeInTheDocument();
    expect(within(row).queryByText('Rechazado (intentos disponibles)')).not.toBeInTheDocument();
    expect(within(row).queryByText(/intentos$/)).not.toBeInTheDocument();
    expect(row.textContent).not.toMatch(/NaN/);
    expect(row.textContent).not.toMatch(/undefined/);
    expect(row.textContent).not.toMatch(/0 \/ 0/);
  });

  it('AC4: `intentos` sin `maxIntentos` (dato parcial) tampoco pinta el contador', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(
      personsResponse([{ ...ROW_APROBADA, intentos: 2 }]),
    );

    renderValidaciones();

    const row = await screen.findByLabelText(/^validación de ana compradora/i);
    expect(within(row).queryByText(/intentos$/)).not.toBeInTheDocument();
    expect(row.textContent).not.toMatch(/NaN/);
    expect(row.textContent).not.toMatch(/undefined/);
  });

  it('AC5: no toca "Ver proceso" — sigue abriendo el detalle de la persona con intentos presentes', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(
      personsResponse([{ ...ROW_APROBADA, intentos: 1, maxIntentos: 3 }]),
    );
    mocks.listPersonBiometricValidations.mockResolvedValue({
      documentType: ROW_APROBADA.documentType,
      documentNumber: ROW_APROBADA.documentNumber,
      name: ROW_APROBADA.name,
      validations: [],
      page: 1,
      pageSize: 50,
      total: 0,
      allTerminal: true,
    });

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');

    await user.click(screen.getByRole('button', { name: /acciones de validación de ana compradora/i }));
    await user.click(screen.getByRole('menuitem', { name: /ver proceso/i }));

    expect(await screen.findByRole('dialog', { name: /historial y tracking de identidad/i })).toBeInTheDocument();
  });
});

/**
 * El admin FLIT necesita mirar las validaciones de UNA empresa a la vez (soporte). El tenant elegido
 * se fija en el cliente de trámites, que resuelve el header de toda la pantalla; al salir del módulo
 * se devuelve al tenant propio para no arrastrar la selección a Trámites o Dashboard.
 */
describe('Validaciones — selector de empresa del admin FLIT', () => {
  const EMPRESAS = {
    data: [
      { id: 'tenant-a', nit: '900', razonSocial: 'Movilidad Bogotá', estadoActivo: true },
      { id: 'tenant-b', nit: '901', razonSocial: 'Tránsito Medellín', estadoActivo: true },
    ],
  };

  it('un usuario de compañía no ve el selector', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    await abrirFiltros();

    expect(screen.queryByRole('combobox', { name: 'Compañía' })).not.toBeInTheDocument();
    expect(mocks.listCompanies).not.toHaveBeenCalled();
  });

  it('el admin FLIT ve el selector con las empresas disponibles', async () => {
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listCompanies.mockResolvedValue(EMPRESAS);
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();

    const user = await abrirFiltros();
    const selector = await screen.findByRole('combobox', { name: 'Compañía' });
    await user.click(selector);

    // HU #12706/#12707 — arranca en «Todas las compañías», no en la empresa propia del admin.
    const lista = screen.getByRole('listbox');
    expect(within(lista).getByRole('option', { name: /Todas las compañías/ })).toBeInTheDocument();
    expect(within(lista).getByRole('option', { name: /Movilidad Bogotá/ })).toBeInTheDocument();
  });

  it('se puede buscar la empresa por nombre en vez de recorrer la lista', async () => {
    const user = userEvent.setup();
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listCompanies.mockResolvedValue(EMPRESAS);
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await abrirFiltros(user);
    await user.click(await screen.findByRole('combobox', { name: 'Compañía' }));
    await user.keyboard('medell');

    const opciones = within(screen.getByRole('listbox')).getAllByRole('option');
    expect(opciones).toHaveLength(1);
    expect(opciones[0]).toHaveTextContent('Tránsito Medellín');
  });

  it('al escoger una empresa consulta sus validaciones con ese tenant', async () => {
    const user = userEvent.setup();
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listCompanies.mockResolvedValue(EMPRESAS);
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await abrirFiltros(user);
    const selector = await screen.findByRole('combobox', { name: 'Compañía' });
    mocks.listTenantBiometricPersons.mockClear();

    await user.click(selector);
    await user.click(screen.getByRole('option', { name: /Tránsito Medellín/ }));

    // HU #12707 — el alcance viaja EXPLÍCITO en la petición del listado (no como override global del
    // cliente): en «Todas» cada fila es de una compañía distinta.
    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(expect.any(Object), 'tenant-b'),
    );
    expect(mocks.listStuckIdentityValidations).toHaveBeenLastCalledWith('tenant-b');
  });

  it('volver a «Todas las compañías» vuelve a pedir sin compañía', async () => {
    const user = userEvent.setup();
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listCompanies.mockResolvedValue(EMPRESAS);
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await abrirFiltros(user);
    const selector = await screen.findByRole('combobox', { name: 'Compañía' });
    await user.click(selector);
    await user.click(screen.getByRole('option', { name: /Movilidad Bogotá/ }));
    await user.click(selector);
    await user.click(screen.getByRole('option', { name: /Todas las compañías/ }));

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(expect.any(Object), '*'),
    );
  });

  it('al mirar otra empresa lo dice explícitamente, para no operar sobre datos ajenos por descuido', async () => {
    const user = userEvent.setup();
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listCompanies.mockResolvedValue(EMPRESAS);
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await abrirFiltros(user);
    const selector = await screen.findByRole('combobox', { name: 'Compañía' });

    // En «Todas» no hay aviso: cada fila dice su compañía en la columna.
    expect(screen.queryByText(/estás viendo los datos de/i)).not.toBeInTheDocument();

    await user.click(selector);
    await user.click(screen.getByRole('option', { name: /Movilidad Bogotá/ }));

    const aviso = await screen.findByText(/estás viendo los datos de/i);
    expect(aviso).toHaveTextContent('Movilidad Bogotá');
    expect(aviso).toHaveTextContent(/afecta a esa empresa/i);
  });

  it('al salir del módulo se devuelve el cliente al tenant propio', async () => {
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listCompanies.mockResolvedValue(EMPRESAS);
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    const { unmount } = renderValidaciones();
    await abrirFiltros();
    await screen.findByRole('combobox', { name: 'Compañía' });
    mocks.setActiveTramitesTenant.mockClear();

    unmount();

    expect(mocks.setActiveTramitesTenant).toHaveBeenCalledWith(undefined);
  });

  it('si falla el listado de empresas la pantalla sigue funcionando, sin selector', async () => {
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listCompanies.mockRejectedValue(new Error('503'));
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();

    expect(await screen.findByText('TRM-2026-000001')).toBeInTheDocument();
    await abrirFiltros();
    expect(screen.queryByRole('combobox', { name: 'Compañía' })).not.toBeInTheDocument();
  });
});

describe('Validaciones — filtros (HU #10348)', () => {
  it('filtra por estado: al elegir un valor re-consulta el backend con ese estado', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001'); // carga inicial
    await abrirFiltros(user);

    await aplicarOpcion(user, 'Estado', 'Aprobado');

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenCalledWith(
        expect.objectContaining({ status: 'aprobado' }),
        undefined,
      ),
    );
    // Las cifras de la franja salen del conjunto SIN el filtro de estado (una consulta de una fila).
    expect(mocks.listTenantBiometricPersons).toHaveBeenCalledWith(
      expect.objectContaining({ status: undefined, pageSize: 1 }),
      undefined,
    );
  });

  it('filtra por vigencia: al elegir "Por vencer" re-consulta con vigenciaEstado', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    await abrirFiltros(user);

    await aplicarOpcion(user, 'Vigencia', 'Por vencer (≤7 días)');

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ vigenciaEstado: 'por_vencer' }),
        undefined,
      ),
    );
  });

  it('filtra por rango de expiración: "Vence desde/hasta" viajan como expiraDesde/expiraHasta', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    await abrirFiltros(user);

    await aplicarFiltro(user, 'Vence entre…', async () => {
      await user.type(screen.getByLabelText('Desde'), '2026-07-01');
      await user.type(screen.getByLabelText('Hasta'), '2026-07-31');
    });

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({
          expiraDesde: '2026-07-01T00:00:00',
          expiraHasta: '2026-07-31T23:59:59',
        }),
        undefined,
      ),
    );
  });

  it('filtra por "Vence en ≤ N días": el número viaja como venceEnDias', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    await abrirFiltros(user);

    await aplicarFiltro(user, 'Vence en ≤ N días', () => user.type(screen.getByLabelText('Días'), '3'));

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ venceEnDias: 3 }),
        undefined,
      ),
    );
  });

  it('combina filtros de texto (nombre + documento) y los envía al backend', async () => {
    const user = userEvent.setup({ delay: null });
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    await abrirFiltros(user);
    const q = screen.getByPlaceholderText('Nombre, documento o radicado');
    await user.clear(q);
    await user.type(q, 'Ana');
    await buscar(user);

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ name: 'Ana' }),
        undefined,
      ),
    );

    await user.clear(q);
    await user.type(q, '1020304050');
    await buscar(user);

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ documentNumber: '1020304050' }),
        undefined,
      ),
    );
  }, 15_000);

  // Ajuste 2026-11-10 (D1=a) — la caja única también busca por radicado FT.
  it('un radicado FT en el buscador viaja como referenceNumber, no como documento', async () => {
    const user = userEvent.setup({ delay: null });
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    const q = screen.getByPlaceholderText('Nombre, documento o radicado');
    await user.clear(q);
    await user.type(q, 'ft1-0000012');

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ referenceNumber: 'FT1-0000012' }),
        undefined,
      ),
    );
    const lastArg = mocks.listTenantBiometricPersons.mock.calls.at(-1)?.[0];
    expect(lastArg?.documentNumber).toBeUndefined();
    expect(lastArg?.name).toBeUndefined();
  }, 15_000);

  it('un enlace con ?q=FT… llega aplicado como radicado', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    window.history.pushState({}, '', '/?q=FT1-0000012');
    try {
      renderValidaciones();
      await waitFor(() =>
        expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
          expect.objectContaining({ referenceNumber: 'FT1-0000012' }),
          undefined,
        ),
      );
      expect(screen.getByPlaceholderText('Nombre, documento o radicado')).toHaveValue('FT1-0000012');
    } finally {
      window.history.pushState({}, '', '/');
    }
  });

  it('la grilla por persona NO ofrece filtros de una validación concreta', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');

    // Trámite, modalidad, parte, proveedor y score describen UNA validación, no a la persona:
    // se consultan en el detalle, no aquí.
    expect(screen.queryByLabelText(/filtrar por número de trámite/i)).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Modalidad')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Parte')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Proveedor')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Score mín.')).not.toBeInTheDocument();
  });

  it('sin resultados: con filtros activos y respuesta vacía muestra "Sin resultados"', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons
      .mockResolvedValueOnce(FULL) // carga inicial con datos
      .mockResolvedValue(EMPTY); // tras filtrar, sin coincidencias

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    await abrirFiltros(user);

    await aplicarOpcion(user, 'Estado', 'Expirado');

    expect(await screen.findByText(/sin resultados\./i)).toBeInTheDocument();
    // NO debe mostrar el vacío inicial.
    expect(
      screen.queryByText(/aún no hay validaciones de identidad/i),
    ).not.toBeInTheDocument();
  });

  it('limpiar todo: quita los chips y recarga sin query params', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');
    await aplicarOpcion(user, 'Estado', 'Aprobado');
    expect(await screen.findByText('Estado: Aprobado')).toBeInTheDocument();

    mocks.listTenantBiometricPersons.mockClear();
    await user.click(screen.getByRole('button', { name: 'Limpiar todo' }));

    await waitFor(() => {
      expect(mocks.listTenantBiometricPersons).toHaveBeenCalled();
      const lastArg = mocks.listTenantBiometricPersons.mock.calls.at(-1)?.[0];
      expect(lastArg?.status).toBeUndefined();
    });
    // El chip desaparece y el disparador vuelve a su estado de reposo.
    expect(screen.queryByText('Estado: Aprobado')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^\+ filtro$/i })).toBeInTheDocument();
  });

  it('auto-refresca la grilla en vivo por intervalo (suscripción), sin pulsar Actualizar', async () => {
    vi.useFakeTimers();
    try {
      mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
      renderValidaciones();

      // Resuelve la carga inicial. Con timers falsos se usa act + advanceTimers: userEvent
      // espera timers reales para su delay interno.
      await act(async () => {
        await vi.advanceTimersByTimeAsync(0);
      });
      expect(mocks.listTenantBiometricPersons).toHaveBeenCalledTimes(1);

      // Al cumplirse el intervalo de auto-refresco, vuelve a consultar el backend sin interacción.
      await act(async () => {
        await vi.advanceTimersByTimeAsync(15_000);
      });
      expect(mocks.listTenantBiometricPersons).toHaveBeenCalledTimes(2);

      // La consulta automática se hace en segundo plano (último parámetro de filtros, sin query).
      const lastArg = mocks.listTenantBiometricPersons.mock.calls.at(-1)?.[0];
      expect(lastArg?.status).toBeUndefined();
    } finally {
      vi.useRealTimers();
    }
  });
});

describe('Validaciones — franja de estados con el embudo del kit (2026-11-19)', () => {
  it('pinta los discos del kit y las cifras de personas', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    renderValidaciones();
    const franja = await screen.findByRole('group', { name: 'Personas por estado de identidad' });
    const aprobadas = within(franja).getByRole('button', { name: /^Aprobadas: 3 personas/ });
    expect(aprobadas.querySelector('img')).toHaveAttribute('src', '/assets/estados/aprobado.svg');
    const enProceso = within(franja).getByRole('button', { name: /^En proceso: 3 personas/ });
    expect(enProceso.querySelector('img')).toHaveAttribute('src', '/assets/kit/estado-pendiente.svg');
    expect(within(franja).getByRole('button', { name: /^Rechazadas: 1 persona\./ })).toBeInTheDocument();
    expect(within(franja).getByRole('button', { name: /^Total personas/ }).querySelector('img')).toHaveAttribute(
      'src',
      '/assets/kit/modulo/identidad.svg',
    );
  });

  it('pulsar una cifra filtra la lista por ese estado y pulsarla otra vez lo quita', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    renderValidaciones();
    const franja = await screen.findByRole('group', { name: 'Personas por estado de identidad' });

    await user.click(within(franja).getByRole('button', { name: /^Aprobadas/ }));
    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenCalledWith(
        expect.objectContaining({ status: 'aprobado' }),
        undefined,
      ),
    );
    expect(within(franja).getByRole('button', { name: /^Aprobadas/ })).toHaveAttribute('aria-pressed', 'true');

    mocks.listTenantBiometricPersons.mockClear();
    await user.click(within(franja).getByRole('button', { name: /^Aprobadas/ }));
    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ status: undefined }),
        undefined,
      ),
    );
    expect(within(franja).getByRole('button', { name: /^Aprobadas/ })).toHaveAttribute('aria-pressed', 'false');
  });

  it('«En proceso» filtra enviado + en_proceso, que es lo que suma su cifra', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    renderValidaciones();
    const franja = await screen.findByRole('group', { name: 'Personas por estado de identidad' });
    await user.click(within(franja).getByRole('button', { name: /^En proceso/ }));
    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenCalledWith(
        expect.objectContaining({ status: 'enviado,en_proceso' }),
        undefined,
      ),
    );
    expect(await screen.findByText('Estado: En proceso (enviado o en proceso)')).toBeInTheDocument();
  });
});

describe('Validaciones — eventos atascados (dead-letter, HU #10349 / #11268)', () => {
  const STUCK = {
    stuck: [
      {
        id: 'evt-1',
        validationId: 'val-12345678',
        eventType: 'identity_validation.completed',
        attempts: 5,
        occurredAt: '2026-06-20T10:00:00Z',
        createdAt: '2026-06-20T10:00:00Z',
        name: 'Maria Compradora',
        documentType: 'CC',
        documentNumber: '1020304050',
      },
    ],
    total: 1,
    maxDeliveryAttempts: 5,
  };

  /**
   * El banner nace PLEGADO (es una alerta de fondo, no la tarea del gestor): solo muestra el aviso y
   * "Reintentar todos". El detalle por persona se despliega desde el propio título.
   */
  async function abrirPanelAtascadas() {
    const dialog = await abrirIncidencias();
    return dialog;
  }

  async function expandStuckGroup(label: RegExp | string) {
    const banner = await abrirPanelAtascadas();
    const toggle = within(banner).getByRole('button', {
      name: typeof label === 'string' ? new RegExp(label, 'i') : label,
    });
    await userEvent.click(toggle);
    return banner;
  }

  it('nace plegado: la campana no abre el detalle hasta pulsarla; los grupos salen colapsados', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations.mockResolvedValue(STUCK);

    renderValidaciones();
    await screen.findByRole('button', { name: /ver alertas de validación/i });
    expect(screen.queryByRole('dialog', { name: /gestión de incidencias/i })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /maria compradora/i })).not.toBeInTheDocument();

    const dialog = await abrirIncidencias();
    const maria = within(dialog).getByRole('button', { name: /maria compradora/i });
    expect(maria).toHaveAttribute('aria-expanded', 'false');
    expect(
      within(dialog).queryByRole('button', { name: /reintentar la validación de maria/i }),
    ).not.toBeInTheDocument();
  }, 15_000);

  it('muestra el banner con el nombre y el documento enmascarado de la persona', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations.mockResolvedValue(STUCK);

    renderValidaciones();
    await abrirIncidencias();
    expect(await screen.findByText(/de identidad atascada/i)).toBeInTheDocument();
    const banner = await expandStuckGroup(/maria compradora/i);
    expect(within(banner).getAllByText(/Maria Compradora/).length).toBeGreaterThanOrEqual(1);
    expect(within(banner).getByText(/CC ••••4050/)).toBeInTheDocument();
    expect(within(banner).queryByText(/val-12345678/)).not.toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: /reintentar la validación de maria compradora/i }),
    ).toBeInTheDocument();
  });

  it('etiqueta cada fila según la cola atascada (envío al proveedor vs. firma·FUR)', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations.mockResolvedValue({
      stuck: [
        { ...STUCK.stuck[0], id: 'evt-envio', kind: 'envio', name: 'Pedro Envio' },
        {
          ...STUCK.stuck[0],
          id: 'evt-cad',
          validationId: 'val-bbbbbbbb',
          kind: 'encadenamiento',
          name: 'Ana Cadena',
          documentNumber: '9999',
        },
      ],
      total: 2,
      maxDeliveryAttempts: 5,
    });

    renderValidaciones();

    const banner = await abrirPanelAtascadas();
    await userEvent.click(within(banner).getByRole('button', { name: /pedro envio/i }));
    await userEvent.click(within(banner).getByRole('button', { name: /ana cadena/i }));
    expect(within(banner).getByText('Envío a proveedor')).toBeInTheDocument();
    expect(within(banner).getByText('Firma · FUR')).toBeInTheDocument();
  });

  it('Reintentar reencola el evento en el backend y el banner desaparece al refrescar', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations
      .mockResolvedValueOnce(STUCK) // carga inicial: hay un atascado
      .mockResolvedValue(NO_STUCK); // tras reencolar: ya no

    renderValidaciones();
    await expandStuckGroup(/maria compradora/i);
    const btn = await screen.findByRole('button', {
      name: /reintentar la validación de maria compradora/i,
    });

    await user.click(btn);

    await waitFor(() =>
      // Usuario de compañía: la compañía no viaja (el backend impone la suya), igual que antes.
      expect(mocks.requeueStuckIdentityValidation).toHaveBeenCalledWith('evt-1', undefined),
    );
    await waitFor(() => expect(screen.queryByRole('tab', { name: /sin procesar/i })).not.toBeInTheDocument());
  });

  it('no muestra el banner cuando no hay atascados', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    // listStuckIdentityValidations usa el default NO_STUCK del beforeEach.

    renderValidaciones();

    await screen.findByText('TRM-2026-000001');
    expect(screen.queryByText(/de identidad atascada/i)).not.toBeInTheDocument();
  });

  it('Reintentar todos reencola en lote y el banner desaparece', async () => {
    const user = userEvent.setup();
    const STUCK_MANY = {
      stuck: [
        { ...STUCK.stuck[0], id: 'evt-1', validationId: 'val-aaaaaaaa' },
        {
          id: 'evt-2',
          validationId: 'val-bbbbbbbb',
          eventType: 'identity_validation.completed',
          attempts: 5,
          occurredAt: '2026-06-20T11:00:00Z',
          createdAt: '2026-06-20T11:00:00Z',
          name: 'Luis Vendedor',
          documentType: 'CC',
          documentNumber: '7788',
        },
      ],
      total: 2,
      maxDeliveryAttempts: 5,
    };
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations
      .mockResolvedValueOnce(STUCK_MANY) // hay 2 atascados
      .mockResolvedValue(NO_STUCK); // tras reencolar todos: ninguno

    renderValidaciones();
    await abrirIncidencias(user);
    const btn = await screen.findByRole('button', {
      name: /reintentar todas las validaciones atascadas/i,
    });

    await user.click(btn);

    await waitFor(() => expect(mocks.requeueAllStuckIdentityValidations).toHaveBeenCalled());
    await waitFor(() => expect(screen.queryByRole('tab', { name: /sin procesar/i })).not.toBeInTheDocument());
  });

  // HU #11268 — acordeón por persona
  it('agrupa por persona en grupos colapsados con contador (AC1)', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations.mockResolvedValue({
      stuck: [
        { ...STUCK.stuck[0], id: 'e1' },
        { ...STUCK.stuck[0], id: 'e2', validationId: 'v2' },
        { ...STUCK.stuck[0], id: 'e3', validationId: 'v3' },
        {
          id: 'e4',
          validationId: 'v4',
          eventType: 'identity_validation.completed',
          attempts: 5,
          occurredAt: '2026-06-20T12:00:00Z',
          createdAt: '2026-06-20T12:00:00Z',
          name: 'Luis Solo',
          documentType: 'CC',
          documentNumber: '1111',
        },
      ],
      total: 4,
      maxDeliveryAttempts: 5,
    });

    renderValidaciones();
    const banner = await abrirPanelAtascadas();
    const maria = within(banner).getByRole('button', { name: /maria compradora.*3 eventos/i });
    const luis = within(banner).getByRole('button', { name: /luis solo.*1 evento/i });
    expect(maria).toHaveAttribute('aria-expanded', 'false');
    expect(luis).toHaveAttribute('aria-expanded', 'false');
    // Filas no visibles mientras está colapsado
    expect(
      within(banner).queryByRole('button', { name: /reintentar la validación de maria/i }),
    ).not.toBeInTheDocument();
  });

  it('conserva Reintentar por fila y Reintentar todos al expandir (AC2)', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations.mockResolvedValue({
      stuck: [
        { ...STUCK.stuck[0], id: 'e1' },
        {
          id: 'e2',
          validationId: 'v2',
          eventType: 'identity_validation.completed',
          attempts: 5,
          occurredAt: '2026-06-20T11:00:00Z',
          createdAt: '2026-06-20T11:00:00Z',
          name: 'Otra Persona',
          documentType: 'CC',
          documentNumber: '2222',
        },
      ],
      total: 2,
      maxDeliveryAttempts: 5,
    });

    renderValidaciones();
    const banner = await abrirPanelAtascadas();
    expect(
      within(banner).getByRole('button', { name: /reintentar todas las validaciones atascadas/i }),
    ).toBeInTheDocument();
    await user.click(within(banner).getByRole('button', { name: /maria compradora/i }));
    expect(
      within(banner).getByRole('button', { name: /reintentar la validación de maria compradora/i }),
    ).toBeInTheDocument();
  });

  it('agrupa eventos sin nombre ni documento como No identificados (AC3)', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    mocks.listStuckIdentityValidations.mockResolvedValue({
      stuck: [
        { ...STUCK.stuck[0], id: 'e1' },
        {
          id: 'e-orphan',
          validationId: 'v-gone',
          eventType: 'identity_validation.completed',
          attempts: 5,
          occurredAt: '2026-06-20T11:00:00Z',
          createdAt: '2026-06-20T11:00:00Z',
          name: null,
          documentType: null,
          documentNumber: null,
        },
      ],
      total: 2,
      maxDeliveryAttempts: 5,
    });

    renderValidaciones();
    const banner = await abrirPanelAtascadas();
    expect(within(banner).getByRole('button', { name: /no identificados/i })).toBeInTheDocument();
    expect(within(banner).getByRole('button', { name: /maria compradora/i })).toBeInTheDocument();
  });

  it('muestra estado de carga y de error del panel de atascadas (AC4)', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    let resolveStuck!: (v: typeof NO_STUCK) => void;
    mocks.listStuckIdentityValidations.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveStuck = resolve;
        }),
    );

    const { unmount } = renderValidaciones();
    expect(screen.getByRole('status', { name: /cargando validaciones atascadas/i })).toBeInTheDocument();
    resolveStuck(NO_STUCK);
    await waitFor(() =>
      expect(screen.queryByRole('status', { name: /cargando validaciones atascadas/i })).not.toBeInTheDocument(),
    );
    unmount();

    mocks.listStuckIdentityValidations.mockRejectedValue(new Error('cola caída'));
    renderValidaciones();
    await abrirIncidencias();
    expect(
      await screen.findByRole('alert', { name: /error al cargar validaciones atascadas/i }),
    ).toBeInTheDocument();
    expect(screen.getByText(/cola caída/i)).toBeInTheDocument();
  });
});

describe('Validaciones — paginación', () => {
  const PAGED: TenantBiometricPersonsResponse = {
    ...FULL,
    total: 45, // 45 / 10 = 5 páginas (HU #12707: 10 por defecto, como Trámites)
  };

  it('navega a la página siguiente y consulta el backend con esa página', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(PAGED);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');

    // HU #12707 (AC9) — pie de Trámites: navegación numerada + «Mostrando X–Y de N».
    expect(screen.getByRole('button', { name: 'Página 1' })).toHaveAttribute('aria-current', 'page');
    expect(screen.getByText(/de 45$/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /página siguiente/i }));

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ page: 2, pageSize: 10 }),
        undefined,
      ),
    );
  });

  it('cambiar filas por página vuelve a la página 1 con el nuevo tamaño', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(PAGED);

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');

    await user.selectOptions(screen.getByLabelText('Filas por página'), '50');

    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons).toHaveBeenLastCalledWith(
        expect.objectContaining({ page: 1, pageSize: 50 }),
        undefined,
      ),
    );
  });

  // CF-05 (HU #10886, AC2) — el módulo de identidad muestra el enlace vigente para reenviarlo por
  // otros medios, con su estado y su expiración.
  describe('enlace de validación vigente', () => {
    it('Bug #14674 AC4: en curso NO ofrece "Copiar enlace" ni "Abrir captura" (la fila conserva Ver proceso)', async () => {
      const user = userEvent.setup();
      mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([ROW_EN_PROCESO]));

      renderValidaciones();
      await screen.findByText('TRM-2026-000003');

      expect(screen.queryByText('No disponible')).not.toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: /acciones de validación de carlos vendedor/i }));
      expect(screen.getByRole('menuitem', { name: /ver proceso/i })).toBeInTheDocument();
      expect(screen.queryByRole('menuitem', { name: /copiar enlace/i })).not.toBeInTheDocument();
      expect(screen.queryByRole('menuitem', { name: /abrir captura/i })).not.toBeInTheDocument();
      expect(screen.queryByText(/kyv_123/)).not.toBeInTheDocument();
      // El estado sigue mostrándose (la fila y el KPI comparten la etiqueta).
      expect(screen.getAllByText('En proceso').length).toBeGreaterThan(0);
    });

    it('no ofrece enlace cuando la validación ya está en estado terminal', async () => {
      const user = userEvent.setup();
      mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([ROW_APROBADA]));

      renderValidaciones();
      await screen.findByText('TRM-2026-000001');

      await user.click(screen.getByRole('button', { name: /acciones de validación de ana compradora/i }));
      expect(screen.queryByRole('menuitem', { name: /copiar enlace/i })).not.toBeInTheDocument();
    });

    it('la columna "Enlace vigente" muestra Sí / No y conserva Acciones', async () => {
      mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([ROW_EN_PROCESO]));

      renderValidaciones();
      await screen.findByText('TRM-2026-000003');

      expect(screen.getByText('Enlace vigente')).toBeInTheDocument();
      expect(screen.getAllByText('Acciones').length).toBeGreaterThan(0);
      const grilla = screen.getByRole('table', { name: /^validaciones de identidad$/i });
      expect(within(grilla).getByText('Sí')).toBeInTheDocument();
      expect(
        screen.getByRole('button', { name: /acciones de validación de carlos vendedor/i }),
      ).toBeInTheDocument();
    });

    it('terminada: la celda Enlace dice "No" aunque el backend siga devolviendo la URL', async () => {
      const user = userEvent.setup();
      // El endpoint agrupado NO anula captureUrl en estados terminales: el enlace llega pero no sirve.
      mocks.listTenantBiometricPersons.mockResolvedValue(
        personsResponse([
          {
            ...ROW_APROBADA,
            captureUrl: 'https://capture.kyverum.co/kyv_viejo',
            linkExpiresAt: LINK_FUTURO,
          },
        ]),
      );

      renderValidaciones();
      await screen.findByText('TRM-2026-000001');

      expect(screen.getByText('No')).toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: /acciones de validación/i }));
      expect(screen.queryByRole('menuitem', { name: /copiar enlace/i })).not.toBeInTheDocument();
      expect(screen.queryByRole('menuitem', { name: /abrir captura/i })).not.toBeInTheDocument();
    });

    it('en proceso con el enlace vencido: la fila se lee "Expirado", como lo cuenta el KPI', async () => {
      // El backend puede seguir teniendo status='en_proceso' mientras el worker no la marca; `expired`
      // ya aplica la regla real. La fila debe decir lo mismo que el contador, o no cuadran.
      mocks.listTenantBiometricPersons.mockResolvedValue(
        personsResponse([{ ...ROW_EN_PROCESO, expired: true, linkExpiresAt: LINK_VENCIDO }]),
      );

      renderValidaciones();
      await screen.findByText('TRM-2026-000003');

      const fila = screen.getByRole('table', { name: /^validaciones de identidad$/i });
      expect(within(fila).getByText('Expirado')).toBeInTheDocument();
      expect(within(fila).queryByText('En proceso')).not.toBeInTheDocument();
    });

    it('en vuelo pero con el enlace ya vencido: tampoco es utilizable', async () => {
      const user = userEvent.setup();
      mocks.listTenantBiometricPersons.mockResolvedValue(
        personsResponse([{ ...ROW_EN_PROCESO, linkExpiresAt: LINK_VENCIDO }]),
      );

      renderValidaciones();
      await screen.findByText('TRM-2026-000003');

      expect(screen.getByText('No')).toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: /acciones de validación/i }));
      expect(screen.queryByRole('menuitem', { name: /copiar enlace/i })).not.toBeInTheDocument();
    });
  });

  /**
   * Reenviar invalida el enlace anterior y genera uno nuevo: no tiene sentido cuando la identidad ya está
   * aprobada (no hay nada que capturar). En proceso SÍ se ofrece (correo equivocado o enlace perdido).
   */
  describe('cuándo se ofrece Reenviar', () => {
    /** Prevalidación standalone (sin trámite): es la única gestionable desde esta pantalla. */
    const STANDALONE: TenantBiometricValidation = {
      ...ROW_EN_PROCESO,
      id: 'pv-x',
      instanceId: null,
      referenceNumber: null,
      modalidad: null,
      partyRole: null,
      name: 'Sara Standalone',
    };

    async function abrirAcciones(row: TenantBiometricValidation) {
      const user = userEvent.setup();
      mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([row]));
      renderValidaciones();
      await screen.findByText(row.name);
      await user.click(screen.getByRole('button', { name: /acciones de validación/i }));
    }

    it('en proceso: SÍ ofrece Reenviar (invalida el enlace anterior y genera uno nuevo)', async () => {
      await abrirAcciones({ ...STANDALONE, status: 'en_proceso' });

      expect(screen.getByRole('menuitem', { name: /^reenviar validación$/i })).toBeInTheDocument();
      // Bug #14674: el enlace nunca se ofrece en la UI.
      expect(screen.queryByRole('menuitem', { name: /copiar enlace/i })).not.toBeInTheDocument();
    });

    it('aprobada: NO ofrece Reenviar, ofrece crear una prevalidación nueva', async () => {
      await abrirAcciones({ ...STANDALONE, status: 'aprobado', captureUrl: null });

      expect(screen.queryByRole('menuitem', { name: /^reenviar validación$/i })).not.toBeInTheDocument();
      expect(screen.getByRole('menuitem', { name: /nueva prevalidación/i })).toBeInTheDocument();
    });

    it.each(['enviado', 'rechazado', 'expirado', 'error_envio'] as const)(
      '%s: SÍ ofrece Reenviar',
      async (status) => {
        await abrirAcciones({ ...STANDALONE, status, captureUrl: null });

        expect(screen.getByRole('menuitem', { name: /^reenviar validación$/i })).toBeInTheDocument();
      },
    );

    it('expirada standalone: Reenviar habilitado (es el caso para el que existe)', async () => {
      await abrirAcciones({ ...STANDALONE, status: 'expirado', expired: true, captureUrl: null });

      const reenviar = screen.getByRole('menuitem', { name: /^reenviar validación$/i });
      expect(reenviar).toBeInTheDocument();
      expect(reenviar).not.toBeDisabled();
    });

    it('rechazada de un trámite: "Reenviar" lanza una validación nueva (sin ella el trámite se atasca)', async () => {
      const user = userEvent.setup();
      mocks.iniciarBiometric.mockResolvedValue({ validation: { id: 'val-nueva' } });
      await abrirAcciones({ ...ROW_EN_PROCESO, status: 'rechazado', captureUrl: null });

      // Mismo rótulo que en las standalone, pero por dentro no es un reenvío por id (el backend lo
      // prohíbe en validaciones de trámite): lanza una validación nueva para la parte.
      // Bug #15314 — «Editar» solo informa que los datos se corrigen desde el trámite.
      expect(screen.getByRole('menuitem', { name: /^editar$/i })).toBeInTheDocument();
      await user.click(screen.getByRole('menuitem', { name: /^reenviar validación$/i }));
      await user.click(screen.getByRole('button', { name: /confirmar reenvío/i }));

      await waitFor(() =>
        expect(mocks.iniciarBiometric).toHaveBeenCalledWith('inst-3', { parte: 'vendedor' }, undefined),
      );
      expect(mocks.resendPrevalidacion).not.toHaveBeenCalled();
    });

    it('vencida de un trámite: mismo rótulo "Reenviar", sin vocabulario aparte', async () => {
      await abrirAcciones({ ...ROW_EN_PROCESO, status: 'expirado', expired: true, captureUrl: null });

      expect(screen.getByRole('menuitem', { name: /^reenviar validación$/i })).toBeInTheDocument();
      expect(screen.queryByRole('menuitem', { name: /reiniciar|reintentar/i })).not.toBeInTheDocument();
    });

    it('trámite ya radicado: el 409 explica que hay que abrir una subsanación', async () => {
      const user = userEvent.setup();
      const { TramitesApiError } = await import('@/lib/api/tramites-client');
      mocks.iniciarBiometric.mockRejectedValueOnce(
        new TramitesApiError(409, 'Solo se puede iniciar biométrica en borrador o con subsanación activa.', null),
      );
      await abrirAcciones({ ...ROW_EN_PROCESO, status: 'rechazado', captureUrl: null });

      await user.click(screen.getByRole('menuitem', { name: /^reenviar validación$/i }));
      await user.click(screen.getByRole('button', { name: /confirmar reenvío/i }));

      expect(await screen.findByRole('alert')).toHaveTextContent(/abre una subsanación/i);
    });

    it('en proceso de un trámite: no ofrece reintentar (el enlace vigente sigue sirviendo)', async () => {
      await abrirAcciones(ROW_EN_PROCESO);

      expect(screen.queryByRole('menuitem', { name: /reintentar|reiniciar/i })).not.toBeInTheDocument();
      expect(screen.queryByRole('menuitem', { name: /copiar enlace/i })).not.toBeInTheDocument();
    });

    it('ya no se pinta el candado de solo lectura en las filas de trámite', async () => {
      mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([ROW_APROBADA]));

      renderValidaciones();
      await screen.findByText('TRM-2026-000001');

      expect(screen.queryByText(/solo lectura/i)).not.toBeInTheDocument();
    });
  });
});

describe('HU #12164 — reenvío administrativo de una validación de trámite (AC1/AC2)', () => {
  /** Trámite con la identidad PENDIENTE (enviada, aún sin completar): antes de esta HU no tenía
   *  NINGUNA acción de reenvío en este módulo (solo se podía desde el Dashboard). */
  const ROW_PENDIENTE_TRAMITE: TenantBiometricValidation = {
    ...ROW_EN_PROCESO,
    id: 'v-4',
    status: 'enviado',
    captureUrl: null,
    linkExpiresAt: null,
  };

  const REENVIABLES_UNA_PERSONA = {
    personas: [
      {
        validationId: 'v-4',
        partyRole: 'vendedor',
        ordinal: 1,
        name: 'Carlos Vendedor',
        email: 'carlos.vendedor@correo.co',
        status: 'enviado',
        captureUrl: null,
        captureExpiresAt: null,
        esFlujoManual: false,
      },
    ],
  };

  async function abrirAccionesFila(row: TenantBiometricValidation) {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([row]));
    renderValidaciones();
    await screen.findByText(row.name);
    await user.click(screen.getByRole('button', { name: /acciones de validación/i }));
    return user;
  }

  it('AC1: sin el permiso administrativo, una validación PENDIENTE de trámite no ofrece Reenviar', async () => {
    mocks.hasPermission.mockReturnValue(false);
    await abrirAccionesFila(ROW_PENDIENTE_TRAMITE);

    expect(screen.queryByRole('menuitem', { name: /^reenviar validación$/i })).not.toBeInTheDocument();
  });

  it('AC1: con el permiso, ofrece "Reenviar" (igual que el Dashboard) y llama al endpoint administrativo', async () => {
    mocks.hasPermission.mockReturnValue(true);
    mocks.adminListValidacionesReenviables.mockResolvedValue(REENVIABLES_UNA_PERSONA);
    mocks.adminReenviarValidacionesLote.mockResolvedValue({
      items: [
        {
          validationId: 'v-4',
          ok: true,
          queued: false,
          captureUrl: 'https://kyverum.local/x',
          emailActualizado: false,
          email: 'carlos.vendedor@correo.co',
          error: null,
          mensaje: null,
        },
      ],
    });

    const user = await abrirAccionesFila(ROW_PENDIENTE_TRAMITE);
    await user.click(screen.getByRole('menuitem', { name: /^reenviar validación$/i }));

    const dialog = await screen.findByRole('dialog', { name: /reenviar validación de identidad/i });
    // La fila ya identificó la validación vía `initialValidationId`: llega marcada.
    expect(
      await within(dialog).findByRole('checkbox', { name: 'Vendedor · Carlos Vendedor' }),
    ).toBeChecked();
    // Y se ve a qué correo se reenviará.
    expect(within(dialog).getByText('carlos.vendedor@correo.co')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Reenviar' }));

    await waitFor(() =>
      expect(mocks.adminReenviarValidacionesLote).toHaveBeenCalledWith(
        'inst-3',
        [{ validationId: 'v-4', partyRole: 'vendedor', ordinal: 1, email: null }],
        undefined,
      ),
    );
    // No es el mecanismo standalone ni el de "lanzar validación nueva": ninguno de los dos se toca.
    expect(mocks.resendPrevalidacion).not.toHaveBeenCalled();
    expect(mocks.iniciarBiometric).not.toHaveBeenCalled();
    expect(await within(dialog).findByText('Validación de identidad reenviada.')).toBeInTheDocument();
    // HU #13822 — el modal no se cierra tras reenviar: muestra el resultado, sin enlace (Bug #14674).
    expect(within(dialog).queryByRole('button', { name: /copiar/i })).not.toBeInTheDocument();
    expect(within(dialog).queryByText(/kyverum\.local/)).not.toBeInTheDocument();
  });

  /**
   * Corrección QA — regresión del bug real: la condición original reutilizaba `estadoAdmiteReenvio`
   * (diseñada para el mecanismo STANDALONE, que excluye 'en_proceso' porque ahí reenviar invalidaría
   * el enlace que la persona ya está usando). Para el reenvío ADMINISTRATIVO esa exclusión no aplica —
   * el propio backend (`AdminReenviarValidacionIdentidadHandler`) solo bloquea `Status == Aprobado` —
   * y 'en_proceso' es precisamente el caso de negocio central de esta HU (correo equivocado en una
   * validación que sigue en curso). `ROW_PENDIENTE_TRAMITE` (status 'enviado') no ejercitaba este caso.
   */
  it('AC1 (regresión) — validación de trámite EN PROCESO también ofrece "Reenviar" administrativo', async () => {
    mocks.hasPermission.mockReturnValue(true);

    await abrirAccionesFila(ROW_EN_PROCESO);

    expect(screen.getByRole('menuitem', { name: /^reenviar validación$/i })).toBeInTheDocument();
  });

  it('AC2: el correo es opcional, pero si se escribe debe tener formato válido para habilitar "Reenviar"', async () => {
    mocks.hasPermission.mockReturnValue(true);
    mocks.adminListValidacionesReenviables.mockResolvedValue(REENVIABLES_UNA_PERSONA);

    const user = await abrirAccionesFila(ROW_PENDIENTE_TRAMITE);
    await user.click(screen.getByRole('menuitem', { name: /^reenviar validación$/i }));

    const dialog = await screen.findByRole('dialog', { name: /reenviar validación de identidad/i });
    const correoInput = await within(dialog).findByLabelText(/nuevo correo/i);
    const reenviarBtn = within(dialog).getByRole('button', { name: 'Reenviar' });

    // Vacío (default): habilitado — reenvía al correo ya registrado (AC1 de HU #12161).
    expect(reenviarBtn).not.toBeDisabled();

    // Copiar/pegar funciona nativo porque es un `<input type="email">` sin `onPaste` bloqueado (no
    // hay nada que testear ahí); lo que valida esta prueba es el formato exigido por AC2.
    await user.type(correoInput, 'correo-sin-arroba');
    expect(reenviarBtn).toBeDisabled();
    expect(await within(dialog).findByText('Correo inválido.')).toBeInTheDocument();

    await user.clear(correoInput);
    await user.type(correoInput, 'nuevo@correo.com');
    expect(reenviarBtn).not.toBeDisabled();
    expect(within(dialog).queryByText('Correo inválido.')).not.toBeInTheDocument();
  });
});

// HU #11007/#11008 — proceso en panel lateral (tabla compacta).
describe('Validaciones — proceso de identidad (HU #11007/#11008)', () => {
  it('AC1: "Ver proceso" abre el historial de LA PERSONA (todas sus validaciones y sus bitácoras)', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(FULL);
    // El detalle trae el desglose por validación: es ahí donde vive lo que ya no se repite en la grilla.
    mocks.listPersonBiometricValidations.mockResolvedValue({
      documentType: ROW_APROBADA.documentType,
      documentNumber: ROW_APROBADA.documentNumber,
      name: ROW_APROBADA.name,
      validations: [
        {
          id: ROW_APROBADA.id,
          partyRole: ROW_APROBADA.partyRole,
          name: ROW_APROBADA.name,
          documentType: ROW_APROBADA.documentType,
          documentNumber: ROW_APROBADA.documentNumber,
          email: ROW_APROBADA.email,
          status: ROW_APROBADA.status,
          intentos: 1,
          maxIntentos: 3,
          score: ROW_APROBADA.score,
          expiresAt: '2026-07-28T10:00:00Z',
          validatedAt: ROW_APROBADA.validatedAt,
          expired: false,
          provider: ROW_APROBADA.provider,
          captureUrl: null,
        },
      ],
      page: 1,
      pageSize: 50,
      total: 1,
      allTerminal: true,
    });
    mocks.getBiometricAuditByValidation.mockResolvedValue({
      validationId: ROW_APROBADA.id,
      events: [],
      referencedFromOtherProcedure: false,
    });

    renderValidaciones();
    await screen.findByText('TRM-2026-000001');

    const [primerMenu] = screen.getAllByRole('button', { name: /acciones de validación/i });
    await user.click(primerMenu);
    await user.click(screen.getByRole('menuitem', { name: /ver proceso/i }));

    expect(await screen.findByRole('dialog', { name: /historial y tracking de identidad/i })).toBeInTheDocument();
    expect(await screen.findByText('Tracking de la validación')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /actualizar estado/i })).toBeInTheDocument();
    await waitFor(() =>
      expect(mocks.listPersonBiometricValidations).toHaveBeenCalledWith(
        ROW_APROBADA.documentType,
        ROW_APROBADA.documentNumber,
        expect.anything(),
      ),
    );
  });

  it('Bug #14674: el detalle de una validación de trámite NO muestra QR ni enlace de captura', async () => {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([ROW_EN_PROCESO]));
    mocks.listPersonBiometricValidations.mockResolvedValue({
      documentType: ROW_EN_PROCESO.documentType,
      documentNumber: ROW_EN_PROCESO.documentNumber,
      name: ROW_EN_PROCESO.name,
      validations: [
        {
          id: ROW_EN_PROCESO.id,
          partyRole: ROW_EN_PROCESO.partyRole,
          name: ROW_EN_PROCESO.name,
          documentType: ROW_EN_PROCESO.documentType,
          documentNumber: ROW_EN_PROCESO.documentNumber,
          email: ROW_EN_PROCESO.email,
          status: ROW_EN_PROCESO.status,
          intentos: 1,
          maxIntentos: 3,
          score: null,
          expiresAt: '2026-07-28T10:00:00Z',
          validatedAt: null,
          expired: false,
          provider: 'kyverum',
          captureUrl: ROW_EN_PROCESO.captureUrl,
          procedureInstanceId: ROW_EN_PROCESO.instanceId,
          referenceNumber: ROW_EN_PROCESO.referenceNumber,
        },
      ],
      page: 1,
      pageSize: 50,
      total: 1,
      allTerminal: false,
    });
    mocks.getBiometricAuditByValidation.mockResolvedValue({
      validationId: ROW_EN_PROCESO.id,
      events: [],
      referencedFromOtherProcedure: false,
    });

    renderValidaciones();
    await screen.findByText('TRM-2026-000003');
    await user.click(screen.getByRole('button', { name: /acciones de validación de carlos vendedor/i }));
    await user.click(screen.getByRole('menuitem', { name: /ver proceso/i }));

    expect(await screen.findByText(/tracking de auditoría y proceso/i)).toBeInTheDocument();
    expect(screen.queryByTestId('identity-capture-qr')).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/código qr/i)).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /abrir captura/i })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /copiar enlace/i })).not.toBeInTheDocument();
  });

  it('Bug #14674: el detalle de prevalidación (sin trámite) NO muestra QR ni enlace de captura', async () => {
    const user = userEvent.setup();
    const standalone = {
      ...ROW_EN_PROCESO,
      instanceId: null,
      referenceNumber: null,
      modalidad: null,
      name: 'Marta Prevalidada',
      documentNumber: '990011',
    };
    mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([standalone]));
    mocks.listPersonBiometricValidations.mockResolvedValue({
      documentType: standalone.documentType,
      documentNumber: standalone.documentNumber,
      name: standalone.name,
      validations: [
        {
          id: standalone.id,
          partyRole: null,
          name: standalone.name,
          documentType: standalone.documentType,
          documentNumber: standalone.documentNumber,
          email: standalone.email,
          status: 'en_proceso',
          intentos: 1,
          maxIntentos: 3,
          score: null,
          expiresAt: '2026-07-28T10:00:00Z',
          validatedAt: null,
          expired: false,
          provider: 'kyverum',
          captureUrl: standalone.captureUrl,
          procedureInstanceId: null,
          referenceNumber: null,
        },
      ],
      page: 1,
      pageSize: 50,
      total: 1,
      allTerminal: false,
    });
    mocks.getBiometricAuditByValidation.mockResolvedValue({
      validationId: standalone.id,
      events: [],
      referencedFromOtherProcedure: false,
    });

    renderValidaciones();
    await screen.findByText('Prevalidación');
    await user.click(screen.getByRole('button', { name: /acciones de validación de marta prevalidada/i }));
    await user.click(screen.getByRole('menuitem', { name: /ver proceso/i }));

    expect(await screen.findByText(/tracking de auditoría y proceso/i)).toBeInTheDocument();
    expect(screen.queryByTestId('identity-capture-qr')).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/código qr/i)).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /abrir captura/i })).not.toBeInTheDocument();
  });

  it('HU #11069 — en el listado de Validaciones NO embebe trámites (van en el detalle)', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue(
      personsResponse([
        {
          ...ROW_APROBADA,
          instanceId: null,
          referenceNumber: null,
          modalidad: null,
          linkedProcedures: [
            {
              instanceId: 'inst-99',
              referenceNumber: 'TRM-2026-000099',
              status: 'borrador',
              modalidad: 'matricula_inicial',
            },
          ],
        },
      ]),
    );

    renderValidaciones();
    expect(await screen.findByText('Prevalidación')).toBeInTheDocument();
    expect(screen.queryByLabelText(/trámites asociados|otros trámites vinculados/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/Trámites:/i)).not.toBeInTheDocument();
  });
});

// ── HU #13825 — «Vencer» identidad aprobada y vigente (solo Super Admin) ─────────────────────────
describe('HU #13825 — Vencer una identidad aprobada y vigente', () => {
  const RESULTADO_BASE = {
    validationId: 'v-1',
    tenantId: 'tenant-a',
    procedureInstanceId: 'inst-1',
    vencidaAt: '2026-10-22T10:00:00Z',
    borradoresAfectados: 1,
    enlaceEnviado: true,
    nuevaValidacionId: 'v-9',
    tramiteBorradorId: 'inst-9',
    tramiteBorradorReferencia: 'TRM-2026-000009',
    enlaceCaptura: 'https://kyverum.local/captura/abc',
    enCola: false,
    motivoSinEnlace: null,
  };

  async function abrirAcciones(row: TenantBiometricValidation = ROW_APROBADA) {
    const user = userEvent.setup();
    mocks.listTenantBiometricPersons.mockResolvedValue(personsResponse([row]));
    renderValidaciones();
    await screen.findByText(row.name);
    await user.click(screen.getByRole('button', { name: /acciones de validación/i }));
    return user;
  }

  async function abrirModalVencer() {
    mocks.isSuperAdmin.mockReturnValue(true);
    const user = await abrirAcciones();
    await user.click(screen.getByRole('menuitem', { name: /^vencer$/i }));
    const dialog = await screen.findByRole('dialog', { name: /vencer identidad/i });
    return { user, dialog };
  }

  it('AC1: el Super Admin ve «Vencer» en una identidad aprobada y vigente', async () => {
    mocks.isSuperAdmin.mockReturnValue(true);
    await abrirAcciones();
    expect(screen.getByRole('menuitem', { name: /^vencer$/i })).toBeInTheDocument();
  });

  it('AC1: un rol de compañía no ve «Vencer» aunque la identidad esté aprobada y vigente', async () => {
    mocks.isSuperAdmin.mockReturnValue(false);
    mocks.hasPermission.mockReturnValue(true);
    await abrirAcciones();
    expect(screen.queryByRole('menuitem', { name: /^vencer$/i })).not.toBeInTheDocument();
  });

  it('AC1: no se ofrece en validaciones que no están aprobadas', async () => {
    mocks.isSuperAdmin.mockReturnValue(true);
    await abrirAcciones(ROW_EN_PROCESO);
    expect(screen.queryByRole('menuitem', { name: /^vencer$/i })).not.toBeInTheDocument();
  });

  it('AC4: no se ofrece en una identidad aprobada ya vencida', async () => {
    mocks.isSuperAdmin.mockReturnValue(true);
    await abrirAcciones({ ...ROW_APROBADA, daysRemaining: 0 });
    expect(screen.queryByRole('menuitem', { name: /^vencer$/i })).not.toBeInTheDocument();
  });

  it('AC2: pide confirmación, vence y avisa el envío, sin mostrar ni ofrecer copiar el enlace (Bug #14674)', async () => {
    mocks.vencerIdentidad.mockResolvedValue(RESULTADO_BASE);
    const { user, dialog } = await abrirModalVencer();
    expect(within(dialog).getByText('Trámites que ya salieron de borrador')).toBeInTheDocument();
    expect(within(dialog).getByText(/Los aprobados conservan su firma/)).toBeInTheDocument();
    expect(within(dialog).getByText('Esta acción no se puede deshacer.')).toBeInTheDocument();
    expect(mocks.vencerIdentidad).not.toHaveBeenCalled();
    const llamadasAntes = mocks.listTenantBiometricPersons.mock.calls.length;

    await user.click(within(dialog).getByRole('button', { name: 'Vencer identidad' }));

    await waitFor(() => expect(mocks.vencerIdentidad).toHaveBeenCalledWith('v-1'));
    expect(
      await within(dialog).findByText(
        'La identidad quedó vencida. Se envió un enlace nuevo para que la persona la vuelva a hacer.',
      ),
    ).toBeInTheDocument();
    expect(within(dialog).queryByLabelText('Enlace nuevo')).not.toBeInTheDocument();
    expect(within(dialog).queryByDisplayValue(/kyverum\.local/)).not.toBeInTheDocument();
    // La grilla se refresca tras vencer.
    await waitFor(() =>
      expect(mocks.listTenantBiometricPersons.mock.calls.length).toBeGreaterThan(llamadasAntes),
    );

    expect(within(dialog).queryByRole('button', { name: /copiar/i })).not.toBeInTheDocument();
  });

  it('AC2: con el proveedor mock (enlace relativo) tampoco se muestra el enlace', async () => {
    mocks.vencerIdentidad.mockResolvedValue({ ...RESULTADO_BASE, enlaceCaptura: '/biometric/tok123' });
    const { user, dialog } = await abrirModalVencer();
    await user.click(within(dialog).getByRole('button', { name: 'Vencer identidad' }));
    expect(await within(dialog).findByText(/se envió un enlace nuevo/i)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText('Enlace nuevo')).not.toBeInTheDocument();
    expect(within(dialog).queryByDisplayValue(/tok123/)).not.toBeInTheDocument();
  });

  it('AC2: si el envío quedó en cola lo dice y no muestra enlace', async () => {
    mocks.vencerIdentidad.mockResolvedValue({
      ...RESULTADO_BASE,
      enlaceEnviado: false,
      enlaceCaptura: null,
      enCola: true,
      motivoSinEnlace: 'proveedor_no_disponible',
    });
    const { user, dialog } = await abrirModalVencer();
    await user.click(within(dialog).getByRole('button', { name: 'Vencer identidad' }));
    expect(await within(dialog).findByText(/quedó en cola y se reintentará/i)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText('Enlace nuevo')).not.toBeInTheDocument();
  });

  it('AC3: sin trámites en borrador vence y avisa que no se envió enlace', async () => {
    mocks.vencerIdentidad.mockResolvedValue({
      ...RESULTADO_BASE,
      borradoresAfectados: 0,
      enlaceEnviado: false,
      enlaceCaptura: null,
      nuevaValidacionId: null,
      tramiteBorradorId: null,
      motivoSinEnlace: 'sin_borradores',
    });
    const { user, dialog } = await abrirModalVencer();
    await user.click(within(dialog).getByRole('button', { name: 'Vencer identidad' }));
    expect(
      await within(dialog).findByText(
        'La identidad quedó vencida. No hay trámites en borrador que la necesiten, no se envió enlace.',
      ),
    ).toBeInTheDocument();
    expect(within(dialog).queryByRole('button', { name: 'Copiar enlace' })).not.toBeInTheDocument();
  });

  it('AC3: si el enlace no salió por el proveedor, queda vencida y explica el motivo', async () => {
    mocks.vencerIdentidad.mockResolvedValue({
      ...RESULTADO_BASE,
      enlaceEnviado: false,
      enlaceCaptura: null,
      motivoSinEnlace: 'validacion_en_curso',
    });
    const { user, dialog } = await abrirModalVencer();
    await user.click(within(dialog).getByRole('button', { name: 'Vencer identidad' }));
    expect(
      await within(dialog).findByText(/quedó vencida, pero el enlace nuevo no salió: la persona ya tiene/i),
    ).toBeInTheDocument();
  });

  it('AC4: el 409 muestra el mensaje en el modal sin cerrarlo', async () => {
    mocks.vencerIdentidad.mockRejectedValue(
      new TramitesApiError(409, 'otro texto', { title: 'no_aprobada_vigente' }),
    );
    const { user, dialog } = await abrirModalVencer();
    await user.click(within(dialog).getByRole('button', { name: 'Vencer identidad' }));
    expect(
      await within(dialog).findByText('Esta validación no está aprobada y vigente. No hay nada que vencer.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('dialog', { name: /vencer identidad/i })).toBeInTheDocument();
  });

  it('Cancelar cierra el modal sin llamar al backend', async () => {
    const { user, dialog } = await abrirModalVencer();
    await user.click(within(dialog).getByRole('button', { name: 'Cancelar' }));
    await waitFor(() =>
      expect(screen.queryByRole('dialog', { name: /vencer identidad/i })).not.toBeInTheDocument(),
    );
    expect(mocks.vencerIdentidad).not.toHaveBeenCalled();
  });
});

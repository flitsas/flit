/**
 * Bug #15020 — «Actualizar desde Kyverum» en el detalle de Identidad (solo Super Admin y solo si
 * `kyverumRecuperable`) y el ID de Verify cancelado al activar el flujo manual.
 */
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  listPersonBiometricValidations: vi.fn(),
  listNetworkPersonIdentityValidations: vi.fn(),
  getBiometricAuditByValidation: vi.fn(),
  getNetworkBiometricAuditByValidation: vi.fn(),
  getNetworkIdentityAudit: vi.fn(),
  syncKyverumValidation: vi.fn(),
  isSuperAdmin: vi.fn(),
  isAdminCompany: () => false,
}));

vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: mocks }));
vi.mock('@/lib/api/client', () => ({ getToken: () => 'token' }));
vi.mock('@/lib/auth/jwt', () => ({
  decodeJwtPayload: () => ({}),
  isSuperAdmin: () => mocks.isSuperAdmin(),
}));

import { PersonIdentityDetailDrawer } from '@/components/atom/modules/PersonIdentityDetailDrawer';
import type { BiometricValidation } from '@/lib/api/types/procedure-runtime';

function validacion(overrides: Partial<BiometricValidation> = {}): BiometricValidation {
  return {
    id: 'v-1',
    partyRole: null,
    name: 'Persona de prueba',
    documentType: 'CC',
    documentNumber: '1000000001',
    email: 'prueba@example.com',
    status: 'manual_activo',
    intentos: 0,
    maxIntentos: 5,
    score: null,
    expiresAt: '2026-12-30T10:00:00Z',
    validatedAt: null,
    expired: false,
    provider: 'manual',
    captureUrl: null,
    createdAt: '2026-12-05T09:00:00Z',
    kyverumRecuperable: true,
    kyverumVerificationIdPrevious: 'kv-previo-123',
    ...overrides,
  };
}

function respuesta(...validations: BiometricValidation[]) {
  return {
    documentType: 'CC',
    documentNumber: '1000000001',
    name: 'Persona de prueba',
    validations,
    page: 1,
    pageSize: 50,
    total: validations.length,
    allTerminal: true,
  };
}

function montar() {
  render(<PersonIdentityDetailDrawer documentType="CC" documentNumber="1000000001" onClose={() => {}} />);
}

const boton = () => screen.findByRole('button', { name: /actualizar desde kyverum/i });

beforeEach(() => {
  vi.clearAllMocks();
  mocks.isSuperAdmin.mockReturnValue(true);
  mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion()));
  mocks.getBiometricAuditByValidation.mockResolvedValue({ validationId: 'v-1', events: [], referencedFromOtherProcedure: false });
});

describe('Bug #15020: «Actualizar desde Kyverum»', () => {
  it('Super Admin con kyverumRecuperable: lo ve', async () => {
    montar();
    expect(await boton()).toBeInTheDocument();
  });

  it('no Super Admin: no lo ve', async () => {
    mocks.isSuperAdmin.mockReturnValue(false);
    montar();
    await screen.findByText('Tracking de la validación');
    expect(screen.queryByRole('button', { name: /actualizar desde kyverum/i })).not.toBeInTheDocument();
  });

  it('kyverumRecuperable false: no lo ve', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion({ kyverumRecuperable: false })));
    montar();
    await screen.findByText('Tracking de la validación');
    expect(screen.queryByRole('button', { name: /actualizar desde kyverum/i })).not.toBeInTheDocument();
  });

  it('aprobada: muestra el mensaje, usa el cargador mientras espera y refresca el detalle', async () => {
    const user = userEvent.setup();
    let resolver!: (v: unknown) => void;
    mocks.syncKyverumValidation.mockReturnValue(new Promise((r) => (resolver = r)));
    montar();
    await user.click(await boton());

    expect(await screen.findByTestId('identity-sync-cargando')).toBeInTheDocument();
    expect(mocks.syncKyverumValidation).toHaveBeenCalledWith('v-1');
    const llamadasAntes = mocks.listPersonBiometricValidations.mock.calls.length;

    resolver({ resultado: 'aprobada', kyverumStatus: 'approved', status: 'aprobado', provider: 'kyverum' });
    expect(
      await screen.findByText('Kyverum confirmó la aprobación. La firma y el certificado se cargan en unos segundos.'),
    ).toBeInTheDocument();
    expect(screen.queryByTestId('identity-sync-cargando')).not.toBeInTheDocument();
    await vi.waitFor(() =>
      expect(mocks.listPersonBiometricValidations.mock.calls.length).toBeGreaterThan(llamadasAntes),
    );
  });

  it('sin_cambios: informa el estado de Kyverum y no refresca', async () => {
    const user = userEvent.setup();
    mocks.syncKyverumValidation.mockResolvedValue({
      resultado: 'sin_cambios',
      kyverumStatus: 'pending',
      status: 'manual_activo',
      provider: 'manual',
    });
    montar();
    await user.click(await boton());
    const llamadasAntes = mocks.listPersonBiometricValidations.mock.calls.length;
    expect(
      await screen.findByText('Kyverum aún no aprueba esta validación (estado: pending). No se cambió nada.'),
    ).toBeInTheDocument();
    expect(mocks.listPersonBiometricValidations.mock.calls.length).toBe(llamadasAntes);
  });

  it('409 captura_manual_en_revision: mensaje claro como alerta', async () => {
    const user = userEvent.setup();
    mocks.syncKyverumValidation.mockRejectedValue({ status: 409, problem: { title: 'captura_manual_en_revision' } });
    montar();
    await user.click(await boton());
    const alerta = await screen.findByRole('alert');
    expect(alerta).toHaveTextContent('La persona ya envió la captura manual: se resuelve en Validaciones manuales.');
  });

  it('502: Kyverum no respondió', async () => {
    const user = userEvent.setup();
    mocks.syncKyverumValidation.mockRejectedValue({ status: 502, problem: { title: 'kyverum_no_disponible' } });
    montar();
    await user.click(await boton());
    expect(await screen.findByRole('alert')).toHaveTextContent('Kyverum no respondió. Intenta de nuevo en unos minutos.');
  });
});

describe('Bug #15020: ID de Verify cancelado', () => {
  it('validación manual con ID previo: lo muestra con su descripción y botón de copiar', async () => {
    montar();
    expect(await screen.findByText('kv-previo-123')).toBeInTheDocument();
    expect(screen.getByText(/cancelada al pasar al flujo manual/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /copiar número para buscarla en verify/i })).toBeInTheDocument();
  });

  it('sin ID previo: no muestra el bloque', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(
      respuesta(validacion({ kyverumVerificationIdPrevious: null })),
    );
    montar();
    await screen.findByText('Tracking de la validación');
    expect(screen.queryByText(/cancelada al pasar al flujo manual/)).not.toBeInTheDocument();
  });
});

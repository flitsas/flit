/**
 * «Reenviar» dentro del detalle de la persona: sale en la sesión más reciente, al otro lado de «Activar flujo
 * manual», y llama a la MISMA acción del menú de Acciones de la lista (la hace quien monta el detalle).
 */
// Uso de ejemplo: <PersonIdentityDetailDrawer ... reenvio={{ canAdminReenviar: true, onReenviar }} />
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  listPersonBiometricValidations: vi.fn(),
  listNetworkPersonIdentityValidations: vi.fn(),
  getBiometricAuditByValidation: vi.fn(),
  getNetworkBiometricAuditByValidation: vi.fn(),
  getNetworkIdentityAudit: vi.fn(),
  isSuperAdmin: vi.fn(),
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
    status: 'en_proceso',
    intentos: 0,
    maxIntentos: 5,
    score: null,
    expiresAt: '2026-12-30T10:00:00Z',
    validatedAt: null,
    expired: false,
    provider: 'kyverum',
    captureUrl: null,
    createdAt: '2026-12-05T09:00:00Z',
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

function montar(reenvio?: React.ComponentProps<typeof PersonIdentityDetailDrawer>['reenvio']) {
  render(
    <PersonIdentityDetailDrawer documentType="CC" documentNumber="1000000001" onClose={() => {}} reenvio={reenvio} />,
  );
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.isSuperAdmin.mockReturnValue(false);
  mocks.getBiometricAuditByValidation.mockResolvedValue({ validationId: 'v-1', events: [], referencedFromOtherProcedure: false });
});

describe('Detalle de Identidad: botón «Reenviar»', () => {
  it('en proceso: ofrece Reenviar y llama a la acción con la validación', async () => {
    const user = userEvent.setup();
    const onReenviar = vi.fn();
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion()));
    montar({ canAdminReenviar: false, onReenviar });

    await user.click(await screen.findByRole('button', { name: /^reenviar validación$/i }));

    expect(onReenviar).toHaveBeenCalledTimes(1);
    expect(onReenviar.mock.calls[0][0]).toMatchObject({ id: 'v-1', status: 'en_proceso' });
  });

  it('lo ve quien gestiona el módulo aunque no sea Super Admin', async () => {
    mocks.isSuperAdmin.mockReturnValue(false);
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion({ status: 'enviado' })));
    montar({ canAdminReenviar: false, onReenviar: vi.fn() });

    expect(await screen.findByRole('button', { name: /^reenviar validación$/i })).toBeInTheDocument();
    expect(screen.queryByText(/activar flujo manual/i)).not.toBeInTheDocument();
  });

  it('el Super Admin ve Reenviar y «Activar flujo manual» en la misma región', async () => {
    mocks.isSuperAdmin.mockReturnValue(true);
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion()));
    montar({ canAdminReenviar: false, onReenviar: vi.fn() });

    const reenviar = await screen.findByRole('button', { name: /^reenviar validación$/i });
    const activar = screen.getByRole('button', { name: /activar flujo manual/i });
    expect(reenviar.closest('[data-testid="identity-manual-flow"]')).toBe(
      activar.closest('[data-testid="identity-manual-flow"]'),
    );
    // Reenviar va primero (lado izquierdo) y «Activar flujo manual» al otro lado.
    expect(reenviar.compareDocumentPosition(activar) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('aprobada: no se ofrece', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(
      respuesta(validacion({ status: 'aprobado', validatedAt: '2026-12-05T10:00:00Z' })),
    );
    montar({ canAdminReenviar: true, onReenviar: vi.fn() });

    await screen.findByText('Sesión más reciente');
    expect(screen.queryByRole('button', { name: /^reenviar validación$/i })).not.toBeInTheDocument();
  });

  it('validación de trámite en proceso sin el permiso administrativo: no se ofrece; con permiso, sí', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(
      respuesta(validacion({ procedureInstanceId: 'inst-1', referenceNumber: 'T-1' })),
    );
    montar({ canAdminReenviar: false, onReenviar: vi.fn() });
    await screen.findByText('Sesión más reciente');
    expect(screen.queryByRole('button', { name: /^reenviar validación$/i })).not.toBeInTheDocument();
  });

  it('validación de trámite en proceso con el permiso administrativo: se ofrece', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(
      respuesta(validacion({ procedureInstanceId: 'inst-1', referenceNumber: 'T-1' })),
    );
    montar({ canAdminReenviar: true, onReenviar: vi.fn() });
    expect(await screen.findByRole('button', { name: /^reenviar validación$/i })).toBeInTheDocument();
  });

  it('con el tope/espera alcanzado se ve deshabilitado y explica el motivo', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion()));
    montar({ canAdminReenviar: false, motivoBloqueo: () => 'Disponible en 3 min.', onReenviar: vi.fn() });

    expect(await screen.findByRole('button', { name: /^reenviar validación$/i })).toBeDisabled();
    expect(screen.getByText('Disponible en 3 min.')).toBeInTheDocument();
  });

  it('solo la sesión más reciente lo muestra', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(
      respuesta(
        validacion({ id: 'v-nueva', createdAt: '2026-12-05T09:00:00Z' }),
        validacion({ id: 'v-vieja', status: 'rechazado', createdAt: '2026-11-01T09:00:00Z' }),
      ),
    );
    montar({ canAdminReenviar: false, onReenviar: vi.fn() });

    await screen.findByText('Sesión más reciente');
    expect(screen.getAllByRole('button', { name: /^reenviar validación$/i })).toHaveLength(1);
  });

  it('flujo manual: no ofrece Reenviar (tiene su propio «Regenerar enlace»)', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion({ provider: 'manual' })));
    montar({ canAdminReenviar: true, onReenviar: vi.fn() });

    await screen.findByText('Sesión más reciente');
    expect(screen.queryByRole('button', { name: /^reenviar validación$/i })).not.toBeInTheDocument();
  });

  it('sin la prop reenvio (p. ej. quien solo consulta) no hay botón', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta(validacion()));
    montar(undefined);

    await screen.findByText('Sesión más reciente');
    expect(screen.queryByRole('button', { name: /^reenviar validación$/i })).not.toBeInTheDocument();
  });
});

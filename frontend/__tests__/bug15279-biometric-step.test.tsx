/**
 * Bug #15279 — paso de identidad del asistente: una aprobada vencida no es «Firma OK»; se ofrece enviar
 * una validación nueva, sin envío automático y sin permiso de administración.
 */
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  getBiometricState: vi.fn(),
  getActors: vi.fn(),
  iniciarBiometric: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  getIdentitySendConflict: () => null,
}));

import { BiometricStep } from '@/components/operacion/BiometricStep';

const APROBADA = {
  id: 'v-1',
  partyRole: 'comprador',
  name: 'Ana',
  documentType: 'CC',
  documentNumber: '1000000001',
  email: 'ana@correo.co',
  status: 'aprobado',
  intentos: 0,
  maxIntentos: 3,
  score: 95,
  expiresAt: null,
  validatedAt: '2026-10-01T10:00:00Z',
  expired: false,
  provider: 'kyverum',
  captureUrl: null,
  createdAt: '2026-10-01T09:00:00Z',
};

beforeEach(() => {
  vi.clearAllMocks();
  mocks.getActors.mockResolvedValue([]);
  mocks.iniciarBiometric.mockResolvedValue({});
});

describe('Bug #15279 — BiometricStep con identidad vencida', () => {
  it('muestra «Identidad vencida» y el botón envía directo, una sola vez, sin confirmación', async () => {
    const user = userEvent.setup();
    mocks.getBiometricState.mockResolvedValue({
      validations: [{ ...APROBADA, identidadVencida: true }],
      provider: 'kyverum',
    });
    render(<BiometricStep instanceId="inst-1" modalidad="matricula_inicial" />);

    expect((await screen.findAllByText('Identidad vencida')).length).toBeGreaterThan(0);
    expect(screen.queryByText(/Firma OK/)).not.toBeInTheDocument();
    expect(mocks.iniciarBiometric).not.toHaveBeenCalled();

    await user.dblClick(screen.getByRole('button', { name: 'Enviar validación nueva' }));
    expect(screen.queryByRole('button', { name: 'Confirmar y enviar' })).not.toBeInTheDocument();

    await waitFor(() =>
      expect(mocks.iniciarBiometric).toHaveBeenCalledWith('inst-1', expect.objectContaining({ parte: 'comprador' })),
    );
    expect(mocks.iniciarBiometric).toHaveBeenCalledTimes(1);
  });

  it('una aprobada vigente sigue igual, sin botón', async () => {
    mocks.getBiometricState.mockResolvedValue({ validations: [APROBADA], provider: 'kyverum' });
    render(<BiometricStep instanceId="inst-1" modalidad="matricula_inicial" />);

    expect(await screen.findByText(/Firma OK/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Enviar validación nueva' })).not.toBeInTheDocument();
  });
});

describe('Bug #15279 — envío directo que falla', () => {
  it('muestra el error y deja el botón para reintentar', async () => {
    const user = userEvent.setup();
    mocks.getBiometricState.mockResolvedValue({
      validations: [{ ...APROBADA, identidadVencida: true }],
      provider: 'kyverum',
    });
    mocks.iniciarBiometric.mockRejectedValueOnce(new Error('El proveedor no respondió.'));
    render(<BiometricStep instanceId="inst-1" modalidad="matricula_inicial" />);

    const boton = await screen.findByRole('button', { name: 'Enviar validación nueva' });
    await user.click(boton);
    expect(await screen.findByText('El proveedor no respondió.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Enviar validación nueva' }));
    expect(mocks.iniciarBiometric).toHaveBeenCalledTimes(2);
  });
});

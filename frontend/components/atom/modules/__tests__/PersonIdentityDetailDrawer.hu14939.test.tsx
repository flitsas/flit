/**
 * Feature #14936 (HU #14939/#14940) — lectura del tracking de identidad en el modal «Historial y tracking».
 * Rechazo sin «completó», motivo + acción, tiempo contra el envío anterior, autor del reenvío,
 * «Intentos con este enlace: N de M», y los estados vacío / error con «Reintentar».
 */
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  listPersonBiometricValidations: vi.fn(),
  getBiometricAuditByValidation: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: {
    listPersonBiometricValidations: mocks.listPersonBiometricValidations,
    getBiometricAuditByValidation: mocks.getBiometricAuditByValidation,
  },
}));

import { PersonIdentityDetailDrawer } from '@/components/atom/modules/PersonIdentityDetailDrawer';
import type { BiometricValidation, IdentityAuditEvent } from '@/lib/api/types/procedure-runtime';

function validacion(overrides: Partial<BiometricValidation> = {}): BiometricValidation {
  return {
    id: 'v-1',
    partyRole: null,
    name: 'Ana Pérez',
    documentType: 'CC',
    documentNumber: '1000000001',
    email: 'ana@example.com',
    status: 'rechazado',
    intentos: 2,
    maxIntentos: 3,
    score: null,
    expiresAt: '2026-10-30T10:00:00Z',
    validatedAt: null,
    expired: false,
    provider: 'kyverum',
    captureUrl: null,
    createdAt: '2026-10-05T09:00:00Z',
    ...overrides,
  };
}

function evento(stage: string, occurredAt: string, extra: Partial<IdentityAuditEvent> = {}): IdentityAuditEvent {
  return {
    occurredAt, stage, outcome: 'ok', httpStatus: 200, signaturePresent: null, secretPresent: null,
    decryptOk: null, providerStatus: null, errorType: null, message: null, ...extra,
  };
}

function respuesta(validations: BiometricValidation[], name: string | null = 'Ana Pérez') {
  return { documentType: 'CC', documentNumber: '1000000001', name, validations, page: 1, pageSize: 50, total: validations.length, allTerminal: true };
}

const abrir = () => render(<PersonIdentityDetailDrawer documentType="CC" documentNumber="1000000001" onClose={() => {}} />);

beforeEach(() => {
  vi.clearAllMocks();
  mocks.getBiometricAuditByValidation.mockResolvedValue({ validationId: 'v-1', events: [] });
});

describe('PersonIdentityDetailDrawer — lectura del tracking', () => {
  it('«Intentos con este enlace: 2 de 3» y nunca «Requiere revisión»', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta([validacion()]));
    abrir();
    expect(await screen.findByText('Intentos con este enlace')).toBeInTheDocument();
    expect(screen.getByText('2 de 3')).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/Requiere revisión/i);
  });

  it('rechazo: no dice «completó»; motivo, nota de acción y tiempo contra el envío anterior; reenvío con autor', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta([validacion()]));
    mocks.getBiometricAuditByValidation.mockResolvedValue({
      validationId: 'v-1',
      events: [
        evento('send', '2026-10-05T10:12:00Z'),
        evento('webhook_received', '2026-10-05T10:32:00Z', { outcome: 'received' }),
        evento('webhook_applied', '2026-10-05T10:32:01Z', {
          outcome: 'rechazado',
          rejectionReasonLabel: 'La selfie corta la frente.',
          accionSugerida: 'pide que aleje la cámara.',
        }),
        evento('resend', '2026-10-05T10:42:00Z', { autor: 'Marta Ruiz' }),
      ],
    });
    abrir();
    expect(await screen.findByText('Identidad rechazada')).toBeInTheDocument();
    expect(screen.queryByText(/completó/i)).not.toBeInTheDocument();
    expect(screen.getByText('La selfie corta la frente.')).toBeInTheDocument();
    expect(screen.getByText('Acción: pide que aleje la cámara.')).toBeInTheDocument();
    expect(screen.getByText(/20 minutos después del envío anterior/)).toBeInTheDocument();
    expect(screen.getByText('Se reenvió el enlace')).toBeInTheDocument();
    expect(screen.getByText('Reenviado por Marta Ruiz')).toBeInTheDocument();
  });

  it('sin autor no hay línea «Reenviado por»', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta([validacion()]));
    mocks.getBiometricAuditByValidation.mockResolvedValue({
      validationId: 'v-1',
      events: [evento('resend', '2026-10-05T10:42:00Z')],
    });
    abrir();
    expect(await screen.findByText('Se reenvió el enlace')).toBeInTheDocument();
    expect(screen.queryByText(/Reenviado por/)).not.toBeInTheDocument();
  });

  it('vacío: «Sin validaciones para {nombre}.»', async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta([]));
    abrir();
    expect(await screen.findByText('Sin validaciones para Ana Pérez.')).toBeInTheDocument();
  });

  it('carga: muestra el aviso accesible mientras llega', () => {
    mocks.listPersonBiometricValidations.mockReturnValue(new Promise(() => {}));
    abrir();
    expect(screen.getAllByRole('status')[0]).toHaveTextContent('Cargando proceso…');
  });

  it('error de carga: «Reintentar» relanza la carga y se recupera', async () => {
    mocks.listPersonBiometricValidations.mockRejectedValueOnce(new Error('Sin conexión'));
    mocks.listPersonBiometricValidations.mockResolvedValue(respuesta([validacion()]));
    abrir();
    expect(await screen.findByText('No se pudo cargar el historial.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => expect(mocks.listPersonBiometricValidations).toHaveBeenCalledTimes(2));
    expect(await screen.findByText('Intentos con este enlace')).toBeInTheDocument();
    expect(screen.queryByText('No se pudo cargar el historial.')).not.toBeInTheDocument();
  });
});

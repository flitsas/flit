/**
 * Bug #14912 — el consolidado y el maestro se descargan con `{tipo}_{radicado}_{placa}.pdf`, nunca
 * con el GUID del blob ni `consolidado.pdf`; «Descargar todo» también sale con solo el maestro.
 * Datos ficticios.
 */
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  getAttachments: vi.fn(),
  fetchAttachmentPreviewUrl: vi.fn(),
  downloadAttachment: vi.fn(),
  entregarConsolidado: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
}));

import { TramiteDocumentosModal } from '@/components/operacion/TramiteDocumentosModal';

const ID = 'inst-1';
const maestro = {
  id: 'att-m',
  tipo: 'consolidado_maestro',
  filename: 'viejo.pdf',
  mimetype: 'application/pdf',
  sizeBytes: 1,
  sha256: 'a',
  source: 'system',
  uploadedAt: '2026-09-01T00:00:00Z',
};

function entrega(filename: string, tipo = 'consolidado_maestro') {
  return {
    document: { attachmentId: 'att-nuevo', tipo, filename, sha256: 's' },
    regenerado: false,
    incompleto: false,
    documentosFaltantes: null,
    avisosCascada: null,
    definitivoPorEstadoFinal: false,
    modo: 'vigente',
  };
}

let nombreGuardado: string | null = null;

beforeEach(() => {
  vi.clearAllMocks();
  nombreGuardado = null;
  mocks.getAttachments.mockResolvedValue([maestro]);
  // Sin Content-Disposition: el cliente devuelve el respaldo que se le pasó (o el id).
  mocks.downloadAttachment.mockImplementation(async (_i: string, id: string, _t?: string, fb?: string) => ({
    blob: new Blob(['%PDF'], { type: 'application/pdf' }),
    filename: fb || id,
  }));
  Object.defineProperty(URL, 'createObjectURL', { value: vi.fn(() => 'blob:x'), configurable: true });
  Object.defineProperty(URL, 'revokeObjectURL', { value: vi.fn(), configurable: true });
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    nombreGuardado = this.download;
  });
});

afterEach(() => {
  vi.restoreAllMocks();
});

function renderModal() {
  return render(
    <TramiteDocumentosModal open onClose={() => {}} instanceId={ID} referenceNumber="RAD-77" placa="ABC123" />,
  );
}

describe('Bug #14912 — Descargar todo con solo el maestro', () => {
  it('muestra el botón y pide la entrega del maestro', async () => {
    mocks.entregarConsolidado.mockResolvedValue(entrega('consolidado_maestro_RAD-77_ABC123.pdf'));
    renderModal();
    await userEvent.click(
      await screen.findByRole('button', { name: 'Descargar todo · Expediente consolidado (PDF)' }),
    );
    await waitFor(() => expect(nombreGuardado).toBe('consolidado_maestro_RAD-77_ABC123.pdf'));
    expect(mocks.entregarConsolidado).toHaveBeenCalledWith(ID, { tipo: 'consolidado_maestro' }, undefined);
  });

  it('sin consolidado ni maestro no hay botón', async () => {
    mocks.getAttachments.mockResolvedValue([{ ...maestro, tipo: 'fur', id: 'att-f' }]);
    renderModal();
    await screen.findByText(/viejo\.pdf/);
    expect(screen.queryByRole('button', { name: /Descargar todo/ })).toBeNull();
  });
});

describe('Bug #14912 — nombre sin Content-Disposition', () => {
  it('sin filename en la entrega usa tipo_radicado_placa, no el GUID ni consolidado.pdf', async () => {
    mocks.entregarConsolidado.mockResolvedValue(entrega(''));
    renderModal();
    await userEvent.click(await screen.findByRole('button', { name: /^Descargar (?!todo)/ }));
    await waitFor(() => expect(nombreGuardado).toBe('consolidado_maestro_RAD-77_ABC123.pdf'));
    expect(nombreGuardado).not.toBe('att-nuevo');
    expect(nombreGuardado).not.toBe('consolidado.pdf');
  });

  it('con filename en la entrega manda ese nombre sobre cualquier otro', async () => {
    mocks.entregarConsolidado.mockResolvedValue(entrega('consolidado_maestro_RAD-77_SIN-PLACA.pdf'));
    renderModal();
    await userEvent.click(await screen.findByRole('button', { name: /^Descargar (?!todo)/ }));
    await waitFor(() => expect(nombreGuardado).toBe('consolidado_maestro_RAD-77_SIN-PLACA.pdf'));
  });
});

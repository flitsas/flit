// HU #15255 — «Ver documentos» del listado: documentos anteriores dentro de cada fila, solo Super Admin.
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  getAttachments: vi.fn(),
  getDocumentoVersiones: vi.fn(),
}));
const permisos = vi.hoisted(() => ({ isSuperAdmin: true }));

vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: mocks }));
vi.mock('@/hooks/usePermissions', () => ({ usePermissions: () => permisos }));

import { TramiteDocumentosModal } from '../TramiteDocumentosModal';

const doc = {
  id: 'att-1',
  tipo: 'soat',
  filename: 'soat_nuevo.pdf',
  mimetype: 'application/pdf',
  sizeBytes: 1,
  sha256: 'x',
  source: 'user',
  uploadedAt: '2026-12-20T15:00:00Z',
};

const abrir = () =>
  render(
    <TramiteDocumentosModal open onClose={vi.fn()} instanceId="i1" referenceNumber="FT1-1" tenantId="t1" />,
  );

describe('TramiteDocumentosModal — documentos anteriores', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    permisos.isSuperAdmin = true;
    mocks.getAttachments.mockResolvedValue([
      { ...doc, id: 'att-0', filename: 'soat_viejo.pdf', isHistorico: true },
      doc,
    ]);
    mocks.getDocumentoVersiones.mockResolvedValue([
      {
        versionId: 'att-0',
        tipo: 'soat',
        nombre: 'SOAT',
        filename: 'soat_viejo.pdf',
        mimetype: 'application/pdf',
        sizeBytes: 1,
        replacedAt: '2026-12-20T20:40:00Z',
        replacedByUserId: 'u',
        replacedByName: 'Admin Demo',
        motivo: 'Vencida',
        replacementAttachmentId: 'att-1',
        uploadedAt: '2026-12-01T15:00:00Z',
      },
    ]);
  });

  it('el Super Admin las ve dentro de la fila del documento vigente, una sola vez', async () => {
    abrir();
    const lista = await screen.findByRole('list', { name: 'Documentos del trámite' });
    const resumen = await within(lista).findByText('Documentos anteriores (1)');
    await userEvent.click(resumen);
    expect(within(lista).getAllByText('soat_viejo.pdf')).toHaveLength(1);
    expect(within(lista).getByText('Motivo: Vencida')).toBeInTheDocument();
    expect(screen.queryByText('Versión anterior')).not.toBeInTheDocument();
  });

  it('otro rol no ve nada de la versión anterior', async () => {
    permisos.isSuperAdmin = false;
    abrir();
    expect(await screen.findByText(/soat_nuevo\.pdf/)).toBeInTheDocument();
    expect(screen.queryByText(/soat_viejo|Documentos anteriores|Versión anterior/)).not.toBeInTheDocument();
    expect(mocks.getDocumentoVersiones).not.toHaveBeenCalled();
  });
});

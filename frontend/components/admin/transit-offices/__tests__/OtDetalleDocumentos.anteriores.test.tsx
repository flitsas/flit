// HU #15255 — documentos anteriores en la vista del organismo abierta por un Super Admin.
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const api = vi.hoisted(() => ({
  fetchOtDocuments: vi.fn(),
  fetchOtAttachmentPreviewUrl: vi.fn(),
}));
const tramites = vi.hoisted(() => ({
  getDocumentoVersiones: vi.fn(),
  fetchDocumentoVersionPreviewUrl: vi.fn(),
}));
const permisos = vi.hoisted(() => ({ isSuperAdmin: true }));

vi.mock('@/lib/api/admin-ot', () => api);
vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: tramites }));
vi.mock('@/hooks/usePermissions', () => ({ usePermissions: () => permisos }));
vi.mock('@/components/admin/Toast', () => ({ useToast: () => ({ show: vi.fn() }) }));

import { OtDetalleDocumentos } from '../detalle/OtDetalleDocumentos';

describe('OtDetalleDocumentos — documentos anteriores', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    permisos.isSuperAdmin = true;
    api.fetchOtDocuments.mockResolvedValue({ data: [] });
    tramites.fetchDocumentoVersionPreviewUrl.mockRejectedValue(new Error('503'));
    tramites.getDocumentoVersiones.mockResolvedValue([
      {
        versionId: 'v1',
        tipo: 'soat',
        nombre: 'SOAT',
        filename: 'soat_retirado.pdf',
        mimetype: 'application/pdf',
        sizeBytes: 1,
        replacedAt: '2026-12-20T20:40:00Z',
        replacedByName: null,
        motivo: 'Cargado por error',
        replacementAttachmentId: null,
        uploadedAt: '2026-12-01T15:00:00Z',
      },
    ]);
  });

  it('con X-Tenant-Id del cliente y abriendo por los endpoints de versiones', async () => {
    render(<OtDetalleDocumentos procedureId="p1" clientTenantId="cli" />);
    await userEvent.click(await screen.findByText('Documentos anteriores (1)'));
    const lista = screen.getByRole('list', { name: 'Documentos anteriores de SOAT' });
    await userEvent.click(within(lista).getByRole('button', { name: /^Ver documento anterior/ }));
    expect(tramites.getDocumentoVersiones).toHaveBeenCalledWith('p1', 'cli');
    expect(tramites.fetchDocumentoVersionPreviewUrl).toHaveBeenCalledWith('p1', 'v1', 'cli');
    expect(api.fetchOtAttachmentPreviewUrl).not.toHaveBeenCalled();
  });

  it('el usuario del organismo no ve la sección ni pide las versiones', async () => {
    permisos.isSuperAdmin = false;
    render(<OtDetalleDocumentos procedureId="p1" clientTenantId="cli" />);
    expect(await screen.findByText('Este trámite no tiene documentos adjuntos.')).toBeInTheDocument();
    expect(screen.queryByText(/anterior/i)).not.toBeInTheDocument();
    expect(tramites.getDocumentoVersiones).not.toHaveBeenCalled();
  });
});

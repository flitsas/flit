// Épica #14781 — «Descargar PDF» de la trazabilidad de identidad (mismo origen que la bitácora).
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  audit: vi.fn(),
  pdf: vi.fn(),
  guardar: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: {
    getBiometricAuditByValidation: mocks.audit,
    getNetworkIdentityAudit: mocks.audit,
    downloadIdentityAuditPdf: mocks.pdf,
  },
}));
vi.mock('@/lib/guardar-blob', () => ({ guardarBlob: mocks.guardar }));

import { IdentityValidationTrackingPanel } from '@/components/atom/IdentityValidationTrackingPanel';

const evento = {
  occurredAt: '2026-07-20T10:00:00Z', stage: 'send', outcome: 'ok', httpStatus: 200,
  signaturePresent: true, secretPresent: true, decryptOk: true, providerStatus: null, errorType: null, message: null,
};

beforeEach(() => vi.clearAllMocks());

describe('IdentityValidationTrackingPanel — PDF', () => {
  it('con eventos ofrece el botón, pide el PDF con validación y compañía dueña y lo guarda', async () => {
    mocks.audit.mockResolvedValue({ validationId: 'v1', events: [evento] });
    const blob = new Blob(['x']);
    mocks.pdf.mockResolvedValue({ blob, filename: 'trazabilidad-identidad-FT1-1.pdf', mimetype: 'application/pdf' });
    render(<IdentityValidationTrackingPanel validationId="v1" tenantId="t1" embebido />);
    await userEvent.click(await screen.findByRole('button', { name: /descargar pdf/i }));
    expect(mocks.pdf).toHaveBeenCalledWith('v1', 't1');
    expect(mocks.guardar).toHaveBeenCalledWith(blob, 'trazabilidad-identidad-FT1-1.pdf');
    expect(await screen.findByText('Descarga iniciada: trazabilidad-identidad-FT1-1.pdf')).toBeInTheDocument();
  });

  it('si el servidor rechaza muestra su texto en alerta y no guarda nada', async () => {
    mocks.audit.mockResolvedValue({ validationId: 'v1', events: [evento] });
    mocks.pdf.mockRejectedValue(new Error('No se pudo generar el PDF del tracking: fallo al armar el archivo.'));
    render(<IdentityValidationTrackingPanel validationId="v1" embebido />);
    await userEvent.click(await screen.findByRole('button', { name: /descargar pdf/i }));
    expect(await screen.findByRole('alert')).toHaveTextContent('fallo al armar el archivo');
    expect(mocks.guardar).not.toHaveBeenCalled();
  });

  it('sin botón si la bitácora no cargó, si no hay eventos o si es de la red', async () => {
    mocks.audit.mockRejectedValueOnce(new Error('No se pudo cargar la bitácora.'));
    const { unmount } = render(<IdentityValidationTrackingPanel validationId="v1" embebido />);
    await screen.findByRole('alert');
    expect(screen.queryByRole('button', { name: /descargar pdf/i })).toBeNull();
    unmount();

    mocks.audit.mockResolvedValueOnce({ validationId: 'v1', events: [] });
    const r2 = render(<IdentityValidationTrackingPanel validationId="v1" embebido />);
    await screen.findByText('Sin eventos registrados todavía.');
    expect(screen.queryByRole('button', { name: /descargar pdf/i })).toBeNull();
    r2.unmount();

    mocks.audit.mockResolvedValueOnce({ validationId: 'v1', events: [evento] });
    render(<IdentityValidationTrackingPanel validationId="v1" network embebido />);
    await screen.findAllByText(/./);
    await new Promise((r) => setTimeout(r, 50));
    expect(screen.queryByRole('button', { name: /descargar pdf/i })).toBeNull();
  });

  it('si un «Refrescar» falla con eventos viejos en pantalla, se retira el botón', async () => {
    mocks.audit.mockResolvedValueOnce({ validationId: 'v1', events: [evento] });
    render(<IdentityValidationTrackingPanel validationId="v1" defaultOpen />);
    expect(await screen.findByRole('button', { name: /descargar pdf/i })).toBeInTheDocument();
    mocks.audit.mockRejectedValueOnce(new Error('No se pudo cargar la bitácora.'));
    await userEvent.click(screen.getByRole('button', { name: /refrescar bitácora/i }));
    await screen.findByText('No se pudo cargar la bitácora.');
    expect(screen.queryByRole('button', { name: /descargar pdf/i })).toBeNull();
  });
});

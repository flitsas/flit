// Épica #14781 — «Descargar PDF» en el tracking de una validación del módulo Identidad (un PDF por validación).
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { BiometricValidation } from '@/lib/api/types/procedure-runtime';

const mocks = vi.hoisted(() => ({ audit: vi.fn(), netAudit: vi.fn(), pdf: vi.fn(), guardar: vi.fn() }));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: {
    getBiometricAuditByValidation: mocks.audit,
    getNetworkIdentityAudit: mocks.netAudit,
    downloadIdentityAuditPdf: mocks.pdf,
  },
}));
vi.mock('@/lib/guardar-blob', () => ({ guardarBlob: mocks.guardar }));

import { IdentidadTrackingTimeline } from '../IdentidadTrackingTimeline';

const validation = { id: 'val-1', name: 'Ana Pérez', email: 'ana@test.co' } as unknown as BiometricValidation;
const evento = {
  occurredAt: '2026-07-20T10:00:00Z', stage: 'send', outcome: 'ok', httpStatus: 200,
  signaturePresent: true, secretPresent: true, decryptOk: true, providerStatus: null, errorType: null, message: null,
};
const boton = () => screen.queryByRole('button', { name: /descargar pdf/i });

beforeEach(() => vi.clearAllMocks());

describe('IdentidadTrackingTimeline — PDF', () => {
  it('con eventos ofrece el botón: pide el PDF de ESA validación con la compañía dueña y lo guarda', async () => {
    mocks.audit.mockResolvedValue({ validationId: 'val-1', events: [evento] });
    const blob = new Blob(['x']);
    mocks.pdf.mockResolvedValue({ blob, filename: 'trazabilidad-identidad-val-1.pdf', mimetype: 'application/pdf' });
    render(<IdentidadTrackingTimeline validation={validation} tenantId="t-7" />);
    await userEvent.click(await screen.findByRole('button', { name: /descargar pdf/i }));
    expect(mocks.pdf).toHaveBeenCalledWith('val-1', 't-7');
    expect(mocks.guardar).toHaveBeenCalledWith(blob, 'trazabilidad-identidad-val-1.pdf');
    expect(await screen.findByText('Descarga iniciada: trazabilidad-identidad-val-1.pdf')).toBeInTheDocument();
  });

  it('si el servidor rechaza muestra su texto en alerta y no guarda nada', async () => {
    mocks.audit.mockResolvedValue({ validationId: 'val-1', events: [evento] });
    mocks.pdf.mockRejectedValue(new Error('No puedes descargar el tracking de este trámite: está fuera de tu alcance.'));
    render(<IdentidadTrackingTimeline validation={validation} />);
    await userEvent.click(await screen.findByRole('button', { name: /descargar pdf/i }));
    expect(await screen.findByRole('alert')).toHaveTextContent('fuera de tu alcance');
    expect(mocks.guardar).not.toHaveBeenCalled();
  });

  it('sin botón: ruta de red (no hay PDF de red), sin eventos o con la carga fallida', async () => {
    mocks.netAudit.mockResolvedValue({ validationId: 'val-1', events: [evento] });
    const red = render(<IdentidadTrackingTimeline validation={validation} network />);
    await screen.findByText(/Se envió el enlace|Todavía no hay movimientos/);
    expect(boton()).toBeNull();
    red.unmount();

    mocks.audit.mockResolvedValueOnce({ validationId: 'val-1', events: [] });
    const vacio = render(<IdentidadTrackingTimeline validation={validation} />);
    await screen.findByText('Todavía no hay movimientos que mostrar.');
    expect(boton()).toBeNull();
    vacio.unmount();

    mocks.audit.mockRejectedValueOnce(new Error('boom'));
    render(<IdentidadTrackingTimeline validation={validation} />);
    await screen.findByText('No se pudo cargar el historial de esta validación.');
    expect(boton()).toBeNull();
  });
});

describe('IdentidadTrackingTimeline — lectura (Feature #14936)', () => {
  const ev = (stage: string, occurredAt: string, extra: Record<string, unknown> = {}) => ({ ...evento, stage, occurredAt, ...extra });

  it('envío 10:12, rechazo 10:32, reenvío 10:42: «20 minutos después del envío anterior», sin «completó», en orden descendente', async () => {
    mocks.audit.mockResolvedValue({
      validationId: 'val-1',
      events: [
        ev('send', '2026-07-20T10:12:00Z'),
        ev('webhook_received', '2026-07-20T10:32:00Z', { outcome: 'received' }),
        ev('webhook_applied', '2026-07-20T10:32:01Z', { outcome: 'rechazado', rejectionReasonLabel: 'Foto borrosa' }),
        ev('resend', '2026-07-20T10:42:00Z'),
      ],
    });
    render(<IdentidadTrackingTimeline validation={validation} />);
    expect(await screen.findByText('Identidad rechazada')).toBeInTheDocument();
    expect(screen.queryByText(/completó/i)).not.toBeInTheDocument();
    expect(screen.getByText(/20 minutos después del envío anterior/)).toBeInTheDocument();
    expect(screen.getByText('Foto borrosa')).toBeInTheDocument();
    expect(screen.getByText('Se puede enviar un enlace nuevo.')).toBeInTheDocument();
    const titulos = screen.getAllByRole('listitem').map((li) => li.querySelector('p')?.textContent);
    expect(titulos).toEqual(['Se reenvió el enlace', 'Identidad rechazada', 'Se envió el enlace']);
  });
});

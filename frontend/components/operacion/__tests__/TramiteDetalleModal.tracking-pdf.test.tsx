// Épica #14781 — «Descargar PDF» en la línea de tiempo del detalle del trámite (gestor/SA).
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { InstanceSummary } from '@/lib/api/types/procedure-runtime';

const mocks = vi.hoisted(() => ({
  getInstance: vi.fn(),
  getStatusHistory: vi.fn(),
  getNetworkInstance: vi.fn(),
  getAttachments: vi.fn(),
  getNetworkAttachments: vi.fn(),
  getChecklist: vi.fn(),
  getActors: vi.fn(),
  getCommercial: vi.fn(),
  getPrenda: vi.fn(),
  getPreflight: vi.fn(),
  listBiometricExpediente: vi.fn(),
  fetchAttachmentPreviewUrl: vi.fn(),
  downloadAttachment: vi.fn(),
  downloadNetworkAttachment: vi.fn(),
  downloadBiometricCertificado: vi.fn(),
  startSubsanacion: vi.fn(),
  downloadTrackingPdf: vi.fn(),
  guardarBlob: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  setActiveTramitesTenant: vi.fn(),
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
}));
vi.mock('@/lib/guardar-blob', () => ({ guardarBlob: mocks.guardarBlob }));
vi.mock('next/navigation', () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));

import { TramiteDetalleModal } from '@/components/operacion/TramiteDetalleModal';

const item = {
  id: 'inst-1', referenceNumber: 'FT1-1', modalidad: 'TRASPASO', estado: 'entregado', placa: 'AAA111',
  tenantId: 't-1', pasoActual: 2, totalPasos: 6, createdAt: '2026-06-18T00:00:00Z', fuente: 'dashboard',
} as unknown as InstanceSummary;

const detalle = {
  id: 'inst-1', referenceNumber: 'FT1-1', status: 'entregado', procedureTypeId: 'pt', tenantId: 't-1',
  createdAt: '2026-06-18T00:00:00Z', statusHistory: [], fieldValues: [], actors: [], events: [],
};
const pagina = (n: number, total: number) => ({
  items: [], total, page: 1, pageSize: 20,
  modificaciones: Array.from({ length: n }, (_, i) => ({
    id: `m${i}`, etiqueta: 'Cambio de estado', campo: 'estado', anterior: 'a', nuevo: 'b',
    changedAt: '2026-06-18T10:00:00Z', changedByName: 'Usuario Demo', changedByCompania: 'Demo',
  })),
  modificacionesTotal: total,
});

const abrir = (props: Record<string, unknown> = {}) =>
  render(<TramiteDetalleModal open instanceId="inst-1" tenantId="t-9" item={item} onClose={() => undefined} initialPanel="timeline" {...props} />);
const boton = () => screen.queryByRole('button', { name: /descargar pdf/i });

beforeEach(() => {
  vi.clearAllMocks();
  mocks.getInstance.mockResolvedValue(detalle);
  mocks.getNetworkInstance.mockResolvedValue(detalle);
  mocks.getAttachments.mockResolvedValue([]);
  mocks.getNetworkAttachments.mockResolvedValue([]);
  mocks.getChecklist.mockResolvedValue({ items: [] });
  mocks.getActors.mockResolvedValue([]);
  mocks.getPrenda.mockResolvedValue([]);
  mocks.listBiometricExpediente.mockResolvedValue({ validations: [], firmaBaulPartes: [], firmaBaulActores: [] });
  mocks.getStatusHistory.mockResolvedValue(pagina(1, 1));
});

describe('TramiteDetalleModal — PDF del tracking', () => {
  it('clic feliz: pide el PDF con instanceId y tenantId y lo guarda', async () => {
    const blob = new Blob(['x']);
    mocks.downloadTrackingPdf.mockResolvedValue({ blob, filename: 'tracking-FT1-1.pdf', mimetype: 'application/pdf' });
    abrir();
    await userEvent.click(await screen.findByRole('button', { name: /descargar pdf/i }));
    expect(mocks.downloadTrackingPdf).toHaveBeenCalledWith('inst-1', 't-9');
    expect(mocks.guardarBlob).toHaveBeenCalledWith(blob, 'tracking-FT1-1.pdf');
    expect(await screen.findByText('Descarga iniciada: tracking-FT1-1.pdf')).toBeInTheDocument();
  });

  it('un 404 de alcance se muestra tal cual en alerta y no se guarda nada', async () => {
    mocks.downloadTrackingPdf.mockRejectedValue(new Error('No puedes descargar el tracking de este trámite: está fuera de tu alcance.'));
    abrir();
    await userEvent.click(await screen.findByRole('button', { name: /descargar pdf/i }));
    expect(await screen.findByRole('alert')).toHaveTextContent('fuera de tu alcance');
    expect(mocks.guardarBlob).not.toHaveBeenCalled();
  });

  it('en modo consulta no hay botón ni aviso', async () => {
    abrir({ consultaMode: true, readOnly: true });
    await screen.findByRole('dialog');
    await waitFor(() => expect(mocks.getNetworkInstance).toHaveBeenCalled());
    expect(boton()).toBeNull();
    expect(screen.queryByText(/No se ofrece descarga exitosa/)).toBeNull();
  });

  it('si la 1.ª página falla: aviso y sin botón', async () => {
    mocks.getStatusHistory.mockRejectedValue(new Error('boom'));
    abrir();
    expect(await screen.findByText('No se ofrece descarga exitosa: el tracking no cargó en pantalla.')).toBeInTheDocument();
    expect(boton()).toBeNull();
  });

  it('mientras la 1.ª página carga no hay botón ni aviso', async () => {
    mocks.getStatusHistory.mockReturnValue(new Promise(() => {}));
    abrir();
    await screen.findByRole('dialog');
    expect(boton()).toBeNull();
    expect(screen.queryByText(/No se ofrece descarga exitosa/)).toBeNull();
  });

  it('si falla «Ver más» con filas ya cargadas, la descarga sigue disponible y sin aviso', async () => {
    mocks.getStatusHistory.mockResolvedValueOnce(pagina(1, 5)).mockRejectedValueOnce(new Error('boom'));
    abrir();
    await userEvent.click(await screen.findByRole('button', { name: /ver más/i }));
    await waitFor(() => expect(mocks.getStatusHistory).toHaveBeenCalledTimes(2));
    expect(await screen.findByRole('button', { name: /descargar pdf/i })).toBeInTheDocument();
    expect(screen.queryByText(/No se ofrece descarga exitosa/)).toBeNull();
  });
});

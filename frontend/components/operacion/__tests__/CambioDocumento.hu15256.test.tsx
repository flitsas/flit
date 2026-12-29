// HU #15256 — «Cambio de documento» en el historial del trámite, la línea de tiempo y los nombres
// del consolidado. AC1 (historial) y AC3 (otro rol); la Auditoría (AC2) va en Auditoria.hu15256.
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import { TramiteTrackingModal } from '@/components/operacion/TramiteTrackingModal';
import {
  mapEventsToTimelineNodes,
  mapModificacionesToTimelineNodes,
} from '@/components/operacion/detalle/timeline-mappers';
import { documentLabel } from '@/lib/tramites/document-labels';
import { mensajeErrorConsolidadoAmigable } from '@/lib/tramites/errores-consolidado';
import type {
  InstanceSummary,
  ProcedureInstanceEvent,
  StatusHistoryModification,
} from '@/lib/api/types/procedure-runtime';

const getStatusHistory = vi.fn();
const getInstance = vi.fn();
let superAdmin = false;

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: {
    getStatusHistory: (...args: unknown[]) => getStatusHistory(...args),
    getInstance: (...args: unknown[]) => getInstance(...args),
  },
}));
vi.mock('@/hooks/usePermissions', () => ({
  usePermissions: () => ({ isSuperAdmin: superAdmin, permissions: [] }),
}));
vi.mock('@/components/operacion/TramiteMuroMensajesCard', () => ({
  TramiteMuroMensajesCard: () => null,
}));

const evento: ProcedureInstanceEvent = {
  tipo: 'documento_cargado_admin',
  createdAt: '2026-12-28T20:40:00Z',
  createdByName: 'Ana Admin',
  createdByRol: 'Super Admin',
  documentoTipo: 'soat',
  documentoFilename: 'soat-nuevo.pdf',
  estadoAlMomento: 'aprobado',
  observacion: 'La póliza estaba vencida.',
};

const retiro: StatusHistoryModification = {
  id: 'm-retiro',
  etiqueta: 'Documento',
  campo: 'documento',
  anterior: 'Cargado · factura · factura-vieja.pdf',
  nuevo: 'Retirado · factura · factura-vieja.pdf',
  motivo: 'Factura de otro vehículo.',
  changedAt: '2026-12-28T21:00:00Z',
  changedByUserId: 'u-1',
  changedByName: 'Ana Admin',
  changedByCompania: null,
  changedByRol: 'Super Admin',
};

const cargaAdmin: StatusHistoryModification = {
  id: 'm-carga',
  etiqueta: 'Documento actualizado por el administrador',
  campo: 'documento_admin',
  anterior: '',
  nuevo: 'soat-nuevo.pdf · Observación: La póliza estaba vencida.',
  changedAt: '2026-12-28T20:40:00Z',
  changedByUserId: 'u-1',
  changedByName: 'Ana Admin',
  changedByCompania: null,
  changedByRol: 'Super Admin',
  documento: { tipo: 'soat', attachmentId: 'a-2', filename: 'soat-nuevo.pdf' },
};

const item = {
  id: 'inst-1',
  referenceNumber: 'FT1-0000101',
  modalidad: 'TRASPASO',
  estado: 'aprobado',
  createdAt: '2026-12-01T10:00:00Z',
} as InstanceSummary;

const historial = () => screen.findByRole('list', { name: 'Historial de estados del trámite' });

beforeEach(() => {
  superAdmin = false;
  getStatusHistory.mockReset().mockResolvedValue({
    items: [],
    total: 0,
    page: 1,
    pageSize: 50,
    modificaciones: [retiro],
  });
  getInstance.mockReset().mockResolvedValue({ events: [evento] });
});

describe('HU15256 — historial de estados del trámite', () => {
  it('AC1: «Cambio de documento», documento, «Ejecutado por», motivo y fecha', async () => {
    render(<TramiteTrackingModal open item={item} onClose={() => undefined} />);

    const lista = await historial();
    const fila = within(lista).getByText('Cambio de documento · SOAT').closest('li')!;
    expect(within(fila).getByText('Ejecutado por Ana Admin')).toBeInTheDocument();
    expect(within(fila).getByText('Motivo: La póliza estaba vencida.')).toBeInTheDocument();
    expect(within(fila).getByText(/28\/12\/2026/)).toBeInTheDocument();
  });

  it('AC1: el retiro del Super Admin también queda, con su motivo', async () => {
    render(<TramiteTrackingModal open item={item} onClose={() => undefined} />);

    const lista = await historial();
    const fila = within(lista).getByText('Cambio de documento · Factura').closest('li')!;
    expect(within(fila).getByText('Ejecutado por Ana Admin')).toBeInTheDocument();
    expect(within(fila).getByText('Motivo: Factura de otro vehículo.')).toBeInTheDocument();
  });

  it('AC3: otro rol ve la línea con el motivo, sin archivos ni acceso al anterior', async () => {
    render(<TramiteTrackingModal open item={item} onClose={() => undefined} />);

    const lista = await historial();
    expect(within(lista).getByText('Motivo: La póliza estaba vencida.')).toBeInTheDocument();
    expect(lista).not.toHaveTextContent('.pdf');
    expect(within(lista).queryByRole('button')).not.toBeInTheDocument();
  });

  it('las modificaciones de documento de otros roles no se suman al historial', async () => {
    getStatusHistory.mockResolvedValue({
      items: [],
      total: 0,
      page: 1,
      pageSize: 50,
      modificaciones: [{ ...retiro, changedByRol: null }],
    });
    getInstance.mockResolvedValue({ events: [] });
    render(<TramiteTrackingModal open item={item} onClose={() => undefined} />);

    expect(await screen.findByText('Todavía no hay movimientos registrados.')).toBeInTheDocument();
  });
});

describe('HU15256 — línea de tiempo', () => {
  it('usa el rol del servidor y nombra el cambio, el ejecutor y el motivo', () => {
    const [nodo] = mapModificacionesToTimelineNodes([cargaAdmin]);

    expect(nodo!.label).toBe('Cambio de documento · SOAT');
    expect(nodo!.info).toMatchObject({
      rol: 'Super Admin',
      gestorLabel: 'Ejecutado por',
      observacion: 'La póliza estaba vencida.',
      observacionLabel: 'Motivo',
    });
  });

  it('sin rol en el evento conserva el respaldo de siempre', () => {
    const [nodo] = mapModificacionesToTimelineNodes([{ ...cargaAdmin, changedByRol: null }]);
    const [porEvento] = mapEventsToTimelineNodes([{ ...evento, createdByRol: null }]);

    expect(nodo!.info.rol).toBe('Gestor');
    expect(porEvento!.info.rol).toBe('Cargado por Ana Admin');
  });

  it('el retiro lleva documento y motivo', () => {
    const [nodo] = mapModificacionesToTimelineNodes([retiro]);

    expect(nodo!.label).toBe('Cambio de documento · Factura');
    expect(nodo!.info.observacion).toBe('Factura de otro vehículo.');
    expect(nodo!.info.observacionLabel).toBe('Motivo');
  });

  it('el evento del detalle también usa el rol del servidor', () => {
    const [nodo] = mapEventsToTimelineNodes([evento]);

    expect(nodo!.label).toBe('Cambio de documento · SOAT');
    expect(nodo!.info.rol).toBe('Super Admin');
    expect(nodo!.info.gestorLabel).toBe('Ejecutado por');
  });
});

describe('HU15256 — consolidado', () => {
  it('los dos consolidados tienen nombre legible', () => {
    expect(documentLabel('consolidado')).toBe('Consolidado');
    expect(documentLabel('consolidado_maestro')).toBe('Consolidado maestro');
  });

  it('consolidado_no_generado se explica en texto claro', () => {
    expect(mensajeErrorConsolidadoAmigable(new Error('consolidado_no_generado'))).toBe(
      'El trámite aún no tiene consolidado generado. Si se cambió un documento, el anterior se retiró del trámite.',
    );
  });
});

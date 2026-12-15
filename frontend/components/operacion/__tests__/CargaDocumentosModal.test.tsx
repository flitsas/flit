import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { CargaDocumentosModal } from '../CargaDocumentosModal';
import {
  fuenteSimulada,
  usarFuenteCargaDocumentos,
  type FuenteCargaDocumentos,
} from '@/lib/tramites/carga-documentos/fuente';
import type { ItemFaltantes, TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

const tramites: TramiteMarcado[] = [
  { id: 'i-1', referenceNumber: 'TR-0001', placa: 'ABC123', estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Traspaso' },
  { id: 'i-2', referenceNumber: 'TR-0002', placa: null, estado: 'subsanacion', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Matrícula' },
];

const item = (instanceId: string, labels: string[]): ItemFaltantes => ({
  instanceId, procedureId: 'traspaso', id: instanceId, placa: null, vin: null, estado: 'borrador', yaCargados: [],
  faltantes: labels.map((label, i) => ({
    docTipo: `d${i}`, label, obligatorio: true, origen: 'checklist', cargableEnLote: true,
    motivoNoCargable: null, sugerenciaNombreArchivo: `d${i}.pdf`, tieneOcr: true,
  })),
});

beforeEach(() => usarFuenteCargaDocumentos(fuenteSimulada));
afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

const montar = (extra: Partial<React.ComponentProps<typeof CargaDocumentosModal>> = {}) =>
  render(
    <CargaDocumentosModal open onClose={vi.fn()} tramites={tramites} noElegibles={0} excedidos={0} {...extra} />,
  );

describe('CargaDocumentosModal (HU 5.1)', () => {
  it('ventana normal con título, ayuda y las dos pestañas', async () => {
    montar();
    expect(
      screen.getByRole('dialog', { name: 'Cargar documentos · 2 trámites' }),
    ).toBeInTheDocument();
    expect(screen.getByText(/PDF, JPG, PNG o WEBP · hasta 20 MB por archivo/)).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Por trámite' })).toHaveAttribute(
      'aria-selected',
      'true',
    );
    expect(screen.getByRole('tab', { name: 'Zip con plantilla' })).toBeInTheDocument();
    await screen.findByText('TR-0001');
  });

  it('estado cargando: muestra el cargador del carrito', () => {
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerFaltantes: () => new Promise(() => {}) });
    montar();
    expect(
      screen.getByRole('status', { name: 'Buscando lo que falta en tus trámites…' }),
    ).toBeInTheDocument();
  });

  it('estado lleno: ID, placa, tipo, estado y faltantes', async () => {
    const fuente: FuenteCargaDocumentos = {
      ...fuenteSimulada,
      obtenerFaltantes: async () => ({ items: [item('i-1', ['SOAT', 'Cédula']), item('i-2', [])], noDisponibles: [] }),
    };
    usarFuenteCargaDocumentos(fuente);
    montar();
    expect(await screen.findByText(/Falta · SOAT/)).toBeInTheDocument();
    expect(screen.getByText('Cédula')).toBeInTheDocument();
    expect(screen.getByText('ABC123')).toBeInTheDocument();
    expect(screen.getByText('En subsanación')).toBeInTheDocument();
    expect(screen.getByText('Completo · sin pendientes')).toBeInTheDocument();
  });

  it('estado error: mensaje, y «Reintentar» vuelve a consultar', async () => {
    const user = userEvent.setup();
    const obtenerFaltantes = vi
      .fn()
      .mockRejectedValueOnce(new Error('red'))
      .mockResolvedValueOnce({ items: [item('i-1', ['SOAT'])], noDisponibles: [] });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerFaltantes });
    montar();
    expect(
      await screen.findByText('No se pudieron consultar los documentos pendientes'),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByText(/SOAT/)).toBeInTheDocument();
    expect(obtenerFaltantes).toHaveBeenCalledTimes(2);
  });

  it('estado vacío: sin trámites no hay tabla', async () => {
    montar({ tramites: [] });
    expect(await screen.findByText('No hay trámites para cargar.')).toBeInTheDocument();
  });

  it('avisos de recorte: no elegibles y más de 100 (con salida al zip)', async () => {
    const user = userEvent.setup();
    montar({ noElegibles: 2, excedidos: 1 });
    expect(
      screen.getByText(
        '2 trámites no admiten carga (solo borrador y subsanación) y quedaron fuera.',
      ),
    ).toBeInTheDocument();
    expect(screen.getByText(/Máximo 100 trámites por carga/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ir al zip' }));
    expect(screen.getByRole('tab', { name: 'Zip con plantilla' })).toHaveAttribute(
      'aria-selected',
      'true',
    );
    await waitFor(() => expect(screen.getByText(/Sube el zip completo/)).toBeVisible());
  });

  it('Super Admin: muestra la compañía; «Analizar documentos» aún deshabilitado; «Volver» cierra', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    montar({ companiaNombre: 'Cía A', onClose });
    expect(screen.getByText('Compañía: Cía A')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Volver' }));
    expect(onClose).toHaveBeenCalled();
  });
});

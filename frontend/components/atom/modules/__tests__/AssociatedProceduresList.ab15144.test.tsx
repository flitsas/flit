/**
 * AB#15144 — lista de trámites asociados: una línea por trámite, cerrada al abrir el detalle, orden por estado con el del
 * enlace actual primero, y buscador a partir de 16.
 */
import { describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { AssociatedProceduresList, ordenarTramites } from '@/components/atom/modules/AssociatedProceduresList';
import { tramitesDeValidaciones } from '@/components/atom/modules/DatosDesdeTramiteDialog';

const tramite = (n: number, status?: string) => ({
  instanceId: `inst-${n}`,
  referenceNumber: `FT2-${String(n).padStart(7, '0')}`,
  modalidad: 'traspaso',
  status,
});

const CINCO = [
  tramite(1, 'anulado'),
  tramite(2, 'aprobado'),
  tramite(3, 'entregado'),
  tramite(4, 'borrador'),
  tramite(5, 'entregado'),
];

const referencias = () => screen.getAllByRole('listitem').map((li) => within(li).getByRole('link').textContent);

describe('AssociatedProceduresList — AB#15144', () => {
  it('ordena el del enlace primero, luego por estado y los anulados al final', () => {
    expect(ordenarTramites(CINCO, 'inst-3').map((p) => p.instanceId)).toEqual([
      'inst-3',
      'inst-4',
      'inst-5',
      'inst-2',
      'inst-1',
    ]);
  });

  it('sale cerrado y al abrirlo muestra todos, con el del enlace marcado', async () => {
    render(<AssociatedProceduresList procedures={CINCO} currentId="inst-1" />);

    const titulo = screen.getByRole('button', { name: /Trámites asociados \(5\)/ });
    expect(titulo).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('listitem')).not.toBeInTheDocument();

    await userEvent.click(titulo);
    expect(referencias()).toEqual(['FT2-0000001', 'FT2-0000004', 'FT2-0000003', 'FT2-0000005', 'FT2-0000002']);
    expect(within(screen.getAllByRole('listitem')[0]).getByText('Este enlace')).toBeInTheDocument();
    expect(screen.queryByRole('searchbox')).not.toBeInTheDocument();

    await userEvent.click(titulo);
    expect(screen.queryByRole('listitem')).not.toBeInTheDocument();
  });

  it('con más de 15 permite buscar por número', async () => {
    const muchos = Array.from({ length: 16 }, (_, i) => tramite(i + 1, 'borrador'));
    render(<AssociatedProceduresList procedures={muchos} defaultOpen />);

    const buscador = screen.getByRole('searchbox', { name: 'Buscar por número de trámite' });
    await userEvent.type(buscador, '0000016');
    expect(referencias()).toEqual(['FT2-0000016']);

    await userEvent.clear(buscador);
    await userEvent.type(buscador, 'zzz');
    expect(screen.getByRole('status')).toHaveTextContent('Ningún trámite coincide');
  });

  it('completa el estado de un trámite que primero llegó sin él', () => {
    const unidos = tramitesDeValidaciones([
      { procedureInstanceId: 'inst-1', referenceNumber: 'FT2-0000001', modalidad: 'traspaso' },
      {
        procedureInstanceId: null,
        referenceNumber: null,
        modalidad: null,
        linkedProcedures: [{ instanceId: 'inst-1', referenceNumber: 'FT2-0000001', status: 'borrador' }],
      },
    ]);
    expect(unidos).toEqual([expect.objectContaining({ instanceId: 'inst-1', status: 'borrador', modalidad: 'traspaso' })]);
  });
});

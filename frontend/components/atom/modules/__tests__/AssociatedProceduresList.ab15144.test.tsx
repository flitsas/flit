/**
 * AB#15144 — lista de trámites asociados: una línea por trámite, 3 a la vista, orden por estado con el del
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

  it('muestra 3, marca el del enlace y despliega el resto', async () => {
    render(<AssociatedProceduresList procedures={CINCO} currentId="inst-1" />);

    expect(screen.getByText('Trámites asociados (5)')).toBeInTheDocument();
    expect(referencias()).toEqual(['FT2-0000001', 'FT2-0000004', 'FT2-0000003']);
    expect(within(screen.getAllByRole('listitem')[0]).getByText('Este enlace')).toBeInTheDocument();
    expect(screen.getByText('Borrador')).toBeInTheDocument();
    expect(screen.queryByRole('searchbox')).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Ver los 5 trámites' }));
    expect(screen.getAllByRole('listitem')).toHaveLength(5);

    await userEvent.click(screen.getByRole('button', { name: 'Ver menos' }));
    expect(screen.getAllByRole('listitem')).toHaveLength(3);
  });

  it('con 3 o menos no hay botón', () => {
    render(<AssociatedProceduresList procedures={CINCO.slice(0, 3)} />);
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    expect(screen.queryByText('Este enlace')).not.toBeInTheDocument();
  });

  it('con más de 15 permite buscar por número, también entre los no visibles', async () => {
    const muchos = Array.from({ length: 16 }, (_, i) => tramite(i + 1, 'borrador'));
    render(<AssociatedProceduresList procedures={muchos} />);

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

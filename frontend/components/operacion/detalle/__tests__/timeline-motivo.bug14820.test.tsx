// Bug #14820 — la línea de tiempo del detalle muestra el motivo de cada paso de estado.
import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { TimelineTrackPanel } from '../TimelineTrackPanel';
import { mapModificacionesToTimelineNodes } from '../timeline-mappers';
import type { StatusHistoryModification } from '@/lib/api/types/procedure-runtime';

const estado = (motivo?: string | null): StatusHistoryModification => ({
  id: 'e1',
  etiqueta: 'Estado',
  campo: 'estado',
  anterior: 'preparado',
  nuevo: 'anulado',
  changedAt: '2026-11-18T19:00:00Z',
  changedByUserId: 'u1',
  changedByName: 'Ana Gestora',
  changedByCompania: 'Empresa Demo FLIT',
  motivo,
});

describe('Línea de tiempo — motivo de un paso de estado (Bug #14820)', () => {
  it('el motivo va en observacion, y Detalle solo dice el cambio de estado', () => {
    const [nodo] = mapModificacionesToTimelineNodes([estado('Error en la placa')]);
    expect(nodo.info.extra).toBe('Anulado desde Preparado');
    expect(nodo.info.observacion).toBe('Error en la placa');
  });

  it('sin motivo no hay observación y el detalle queda igual', () => {
    const [nodo] = mapModificacionesToTimelineNodes([estado(null)]);
    expect(nodo.info.extra).toBe('Anulado desde Preparado');
    expect(nodo.info.observacion).toBeUndefined();
  });

  it('un motivo solo con espacios no genera observación', () => {
    const [nodo] = mapModificacionesToTimelineNodes([estado('   ')]);
    expect(nodo.info.observacion).toBeUndefined();
  });

  it('el panel muestra Observación en fila propia, separada de Detalle', () => {
    const nodes = mapModificacionesToTimelineNodes([estado('Error en la placa')]);
    render(<TimelineTrackPanel title="Línea de tiempo" nodes={nodes} />);
    expect(screen.getByText('Observación')).toBeInTheDocument();
    expect(screen.getByText('Error en la placa')).toBeInTheDocument();
    expect(screen.getByText('Detalle')).toBeInTheDocument();
    expect(screen.getByText('Anulado desde Preparado')).toBeInTheDocument();
  });

  it('una modificación de dato no toma motivo aunque venga', () => {
    const [nodo] = mapModificacionesToTimelineNodes([
      { ...estado('no debe salir'), campo: 'placa', etiqueta: 'Placa', anterior: 'AAA111', nuevo: 'BBB222' },
    ]);
    expect(nodo.info.extra).toBe('AAA111 → BBB222');
    expect(nodo.info.observacion).toBeUndefined();
  });
});

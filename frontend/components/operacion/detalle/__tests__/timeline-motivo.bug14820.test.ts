// Bug #14820 — la línea de tiempo del detalle muestra el motivo de cada paso de estado.
import { describe, expect, it } from 'vitest';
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
  it('muestra el motivo entre paréntesis después del desde', () => {
    const [nodo] = mapModificacionesToTimelineNodes([estado('Error en la placa')]);
    expect(nodo.info.extra).toBe('Anulado desde Preparado (Error en la placa)');
  });

  it('sin motivo deja el texto de siempre', () => {
    const [nodo] = mapModificacionesToTimelineNodes([estado(null)]);
    expect(nodo.info.extra).toBe('Anulado desde Preparado');
  });

  it('un motivo solo con espacios no se muestra', () => {
    const [nodo] = mapModificacionesToTimelineNodes([estado('   ')]);
    expect(nodo.info.extra).toBe('Anulado desde Preparado');
  });

  it('una modificación de dato no toma motivo aunque venga', () => {
    const [nodo] = mapModificacionesToTimelineNodes([
      { ...estado('no debe salir'), campo: 'placa', etiqueta: 'Placa', anterior: 'AAA111', nuevo: 'BBB222' },
    ]);
    expect(nodo.info.extra).toBe('AAA111 → BBB222');
  });
});

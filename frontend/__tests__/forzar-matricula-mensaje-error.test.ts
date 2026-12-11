import { describe, it, expect } from 'vitest';
import { mensajeErrorForzar } from '@/components/operacion/ForzarMatriculaModal';

describe('mensajeErrorForzar', () => {
  it('403 -> solo Admin FLIT', () => {
    expect(mensajeErrorForzar({ status: 403 })).toBe('Solo el Admin FLIT puede forzar la matrícula.');
  });
  it('422 con FORZAR_MATRICULA_NO_APLICA -> no admite forzar', () => {
    expect(mensajeErrorForzar({ status: 422, problem: { title: 'FORZAR_MATRICULA_NO_APLICA' } })).toBe(
      'Este trámite no admite forzar la matrícula.',
    );
  });
  it('422 con otro title usa el detail del problem', () => {
    expect(
      mensajeErrorForzar({ status: 422, problem: { title: 'OTRO', detail: 'La placa es inválida.' } }),
    ).toBe('La placa es inválida.');
  });
  it('422 sin detail -> genérico', () => {
    expect(mensajeErrorForzar({ status: 422, problem: { title: 'OTRO' } })).toBe(
      'No se pudo forzar la matrícula. Reintenta.',
    );
    expect(mensajeErrorForzar({ status: 422 })).toBe('No se pudo forzar la matrícula. Reintenta.');
  });
  it('DUPLICATE_ACTIVE_PROCEDURE y 409', () => {
    expect(mensajeErrorForzar({ status: 409, problem: { title: 'DUPLICATE_ACTIVE_PROCEDURE' } })).toContain(
      'Ya existe un trámite activo',
    );
    expect(mensajeErrorForzar({ status: 409 })).toContain('ya no es un borrador');
  });
  it('error desconocido -> genérico', () => {
    expect(mensajeErrorForzar(undefined)).toBe('No se pudo forzar la matrícula. Reintenta.');
  });
});

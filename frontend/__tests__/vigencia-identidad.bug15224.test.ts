import { describe, expect, it } from 'vitest';
import { vigenciaDeIdentidad } from '@/lib/identity/vigencia';

// Aprobada el 22/12/2026: vale hasta la medianoche que abre el 21/01/2027 (hora Colombia).
const aprobada = { status: 'aprobado' as const, vigenciaHasta: '2027-01-21T05:00:00Z' };
const en = (iso: string) => vigenciaDeIdentidad(aprobada, Date.parse(iso));

describe('Bug #15224: contador de vigencia de la identidad', () => {
  it.each([
    ['2026-12-22T17:00:00-05:00', 'vigente', 30],
    ['2027-01-12T10:00:00-05:00', 'vigente', 9],
    ['2027-01-14T10:00:00-05:00', 'por_vencer', 7],
    ['2027-01-20T23:00:00-05:00', 'vence_hoy', 1],
    ['2027-01-21T00:00:00-05:00', 'vencida', 0],
  ])('el %s está %s con %i días', (ahora, estado, dias) => {
    expect(en(ahora)).toEqual({ estado, dias, fecha: '20/01/2027' });
  });

  it('vencida por un administrador no tiene días, aunque la fecha original no haya llegado', () => {
    const v = { ...aprobada, vencidaPorAdminAt: '2026-12-23T16:00:00Z' };
    expect(vigenciaDeIdentidad(v, Date.parse('2026-12-24T00:00:00Z'))).toEqual({
      estado: 'vencida',
      dias: 0,
      fecha: '23/12/2026',
    });
  });

  it('sin aprobar o sin fecha de fin no hay contador', () => {
    expect(vigenciaDeIdentidad({ status: 'enviado' })).toBeNull();
    expect(vigenciaDeIdentidad({ status: 'aprobado' })).toBeNull();
  });
});
